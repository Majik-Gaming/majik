#!/usr/bin/env bash
# Generate the ability catalog reports from the pool, records and readers, and print the summary and the
# first 20 readings and work units (parts.tsv and next.tsv). Needs no network once the packages are restored.
#
#   tools/catalog.sh [--out DIR] [--history FILE]
#   tools/catalog.sh --update-facts
#   tools/catalog.sh --releasable [--check]
#   tools/catalog.sh --inventory <row id | node id>...
#   tools/catalog.sh --demand FILE [--decks FILE] [--all]
#
# --releasable prints the refused cards that the definition generator would write today (card, class, the lines no family
# claims yet, why the card is refused): what to release with `generate-definitions --card` (docs/reference/card-data.md).
# With --check it fails when a card of class `generate` is not on Majik.Core.Api.Tests/Definitions/releasable-held.tsv
# (card, reason), when a held row has no reason, and when the report cannot be read or names no card. Class
# `line not claimed` is listed and passes. .github/workflows/releasable-cards.yml runs it daily on main.
#
# The demand report writes Markdown to stdout. Use a local UTF-8 TSV of Commander-legal
# cards (rank, name, optional type; optional header), or fetch one with
# python tools/fetch-catalog-demand.py FILE. The optional JSON deck file is an array
# of {name, code, date, commanders, cards}, with card names in the two arrays.
# The report uses distinct cards, excludes basic lands, and keeps inputs local.
# Full rankings and card blockers are available with --all.
#
# --history FILE appends one line to FILE (date, commit, every figure of the summary and the throughput); the file
# is created with its header row. The scheduled workflow (.github/workflows/catalog-history.yml)
# keeps the history on the `metrics` branch; nothing is appended per merge.
#
# --inventory prints, for each row id (rows.tsv) or node id (nodes.tsv), every card that prints it, the distinct printed
# values, the other lines and sections of each card, its record status and how it is built today (line-shape proof design
# 9.3 and 10.2). It writes nothing to the catalog.
set -euo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
history=
inventory=()
demand=
decks=
all=0
output=
update=0
releasable=0
check=0
usage() {
    echo "usage: tools/catalog.sh [--out DIR] [--history FILE] | --update-facts | --releasable [--check] | --inventory <id>... | --demand FILE [--decks FILE] [--all]" >&2
    exit 2
}

input_path() {
    if command -v cygpath >/dev/null; then
        cygpath -aw "$1"
    else
        local directory
        directory=$(cd -- "$(dirname -- "$1")" && pwd) || return
        echo "$directory/$(basename -- "$1")"
    fi
}
while (($#)); do
    case $1 in
        --out)
            output=$(realpath -m -- "${2:?--out needs a directory}") || exit 2
            shift 2 ;;
        --history)
            history=$(realpath -m -- "${2:?--history needs a file}") || exit 2
            shift 2 ;;
        --update-facts) update=1; shift ;;
        --releasable) releasable=1; shift ;;
        --check) check=1; shift ;;
        --inventory) shift; (($#)) || { echo "usage: tools/catalog.sh --inventory <id>..." >&2; exit 2; }
            while (($#)); do inventory+=("$1"); shift; done ;;
        --demand) demand=$(input_path "${2:?--demand needs a file}"); shift 2 ;;
        --decks) decks=$(input_path "${2:?--decks needs a file}"); shift 2 ;;
        --all) all=1; shift ;;
        *) usage ;;
    esac
done

[[ ( -z $decks && $all == 0 ) || -n $demand ]] || usage
(( check == 0 || releasable == 1 )) || usage
if [[ -n $demand || ${#inventory[@]} != 0 || $update == 1 || $releasable == 1 ]]; then
    [[ -z $history && -z $output ]] || usage
    (( (${#inventory[@]} > 0) + (${#demand} > 0) + update + releasable == 1 )) || usage
fi

# judge_releasable <report> <held list>: the verdict of --releasable --check.
judge_releasable() {
    [[ -r $2 ]] || { echo "releasable check: no held list at $2" >&2; return 1; }
    awk -F'\t' -v header='card\tclass\tunclaimed lines\trefused because' '
        function fail(text) { print "releasable check: " text; failed = 1 }
        { sub(/\r$/, "") }
        FILENAME == ARGV[1] {
            if ($0 ~ /^#/) next
            if (NF != 2 || $1 == "" || $2 !~ /[^[:space:]]/) fail("a held row is a card, a tab and a reason: \"" $0 "\"")
            else held[$1] = $2
            next
        }
        FNR == 1 {
            if ($0 != header) { fail("the report has no header line, so it cannot be read"); unreadable = 1; exit }
            read = 1; next
        }
        NF != 4 || $1 == "" || ($2 != "generate" && $2 != "line not claimed") { fail("the report has a row that cannot be read: \"" $0 "\""); next }
        { seen[$1] = 1; rows++ }
        $2 == "line not claimed" { unclaimed[++u] = $1; next }
        { generate[$1] = 1; if ($1 in held) kept[++k] = $1 ": " held[$1]; else waiting[++w] = $1 }
        END {
            if (!read && !unreadable) fail("the report is empty")
            if (!read) exit 1
            # A report that found nothing looks the same as a pool with nothing left to release, so it is not a pass.
            if (!rows) fail("the report names no card: the report found nothing, or nothing is left to release and this check can be deleted")
            if (u) print "Not claimed yet (listed, not a failure): " u + 0
            for (i = 1; i <= u; i++) print "  " unclaimed[i]
            if (k) print "Releasable and held: " k
            for (i = 1; i <= k; i++) print "  " kept[i]
            for (card in held) if (!(card in seen)) print "Held but no longer releasable (delete the row): " card
            if (w) fail(w " releasable card(s) not held: release them (docs/reference/card-data.md) or hold them with the reason")
            for (i = 1; i <= w; i++) print "  " waiting[i]
            if (!failed) print "releasable check: passed"
            exit failed
        }' "$2" "$1"
}

cd "$root"
# The catalog reads the records embedded in Majik.Core: build first.
tools/test-slot.sh -- dotnet build Majik.Core.Api.Tests --nologo -v q -clp:ErrorsOnly >&2
slot=(tools/test-slot.sh --)
[[ -z ${CI:-} ]] || slot=()
test_args=(dotnet test Majik.Core.Api.Tests --no-build --blame-hang-timeout 5m --nologo -v q)

if [[ -n $demand ]]; then
    out=$(mktemp)
    trap 'rm -f "$out"' EXIT
    MAJIK_CATALOG_DEMAND="$demand" MAJIK_CATALOG_DECKS="$decks" \
        MAJIK_CATALOG_DEMAND_OUT="$(input_path "$out")" MAJIK_CATALOG_REPORT_ALL="$all" \
        "${slot[@]}" "${test_args[@]}" \
        --filter 'FullyQualifiedName=Majik.Core.Api.Tests.Catalog.CatalogDemandReport.WriteWhenRequested' >&2
    cat "$out"
    exit 0
fi

if ((${#inventory[@]})); then
    out=$(mktemp)
    trap 'rm -f "$out"' EXIT
    MAJIK_CATALOG_INVENTORY="${inventory[*]}" MAJIK_CATALOG_INVENTORY_OUT="$(input_path "$out")" \
        "${slot[@]}" "${test_args[@]}" --filter 'FullyQualifiedName~AbilityCatalogGuardTests.Inventory_IsWrittenWhenAsked' >&2
    cat "$out"
    exit 0
fi

if ((releasable)); then
    out=$(mktemp)
    trap 'rm -f "$out"' EXIT
    MAJIK_CATALOG_RELEASABLE_OUT="$(input_path "$out")" "${slot[@]}" "${test_args[@]}" \
        --filter 'FullyQualifiedName=Majik.Core.Api.Tests.Catalog.CatalogReleasableReport.WriteWhenRequested' >&2
    if ((check)); then
        judge_releasable "$out" Majik.Core.Api.Tests/Definitions/releasable-held.tsv
        exit
    fi
    cat "$out"
    exit 0
fi

if ((update)); then
    MAJIK_UPDATE_CATALOG=1 "${slot[@]}" "${test_args[@]}" --filter 'FullyQualifiedName~CatalogFactGuardTests.TheCatalog_IsCurrent'
    exit 0
fi

output=${output:-$root/artifacts/catalog}
mkdir -p -- "$output"
MAJIK_CATALOG_OUT="$(input_path "$output")" "${slot[@]}" "${test_args[@]}" \
    --filter 'FullyQualifiedName~CatalogReportExport.WriteWhenRequested'
summary=$output/summary.tsv
echo
echo "Ability catalog (done / total)"
awk -F'\t' 'NR > 1 { printf "  %-62s %7d / %-7d", $1, $2, $3; if ($1 ~ /^families/) print ""; else printf " %5.1f%%\n", ($3 ? 100 * $2 / $3 : 0) }' "$summary"

# The gate of owner decision D0 (#5375): cards wholly covered by node readings on 3 or more cards must be at
# least 1.5 times those covered by rows on 3 or more cards, or D0 goes back to the owner and L11 does not start.
awk -F'\t' '
    $1 == "cards wholly covered by rows on 3 or more cards" { rows = $2 }
    $1 == "cards wholly covered by node readings on 3 or more cards" { nodes = $2 }
    END {
        if (!rows) exit
        ratio = nodes / rows
        printf "\nD0 gate: node coverage at 3+ cards is %.2f times row coverage (%d / %d): %s\n", ratio, nodes, rows,
            (ratio >= 1.5 ? "PASS (at least 1.5)" : "FAIL (under 1.5; D0 goes back to the owner, L11 does not start)")
    }' "$summary"

echo
echo "Reading order, first 20 of $(($(wc -l <"$output/parts.tsv") - 1)) parts ($output/parts.tsv)"
awk -F'\t' 'NR <= 21 { printf "  %4s  %-12s %8s  %8s  %s\n", $1, $2, $3, $4, substr($7, 1, 90) }' "$output/parts.tsv"

echo
echo "Work list, first 20 of $(($(wc -l <"$output/next.tsv") - 1)) units ($output/next.tsv)"
awk -F'\t' 'NR <= 21 { printf "  %4s  %-28s %7s  %7s  %-9s %s\n", $1, $2, $4, $7, $9, substr($10, 1, 90) }' "$output/next.tsv"

if [[ -n $history ]]; then
    today=$(date -u +%F)
    commit=$(git rev-parse --short=9 HEAD)
    # The history is a table by column name: a column the summary has and the history has not is added at the end (older lines get
    # empty cells), a column the summary no longer has stays (new lines leave it empty), and a metric renamed in the summary is
    # carried over by the rename list, so that no figure ever moves to another column or is lost.
    # The throughput (9.4) is not in the summary, which only repeats what the repository holds: it is the change in the figures
    # of the history itself, over the last 7 and 30 days.
    tmp=$(mktemp)
    trap 'rm -f "$tmp"' EXIT
    awk -F'\t' -v OFS='\t' -v today="$today" -v commit="$commit" -v hist="$history" '
        function days(d,   y, m, dd, era, yoe, doy, doe) {      # days since 1970-01-01 of an ISO date
            split(d, p, "-"); y = p[1] + 0; m = p[2] + 0; dd = p[3] + 0
            if (m <= 2) y--
            era = int(y / 400); yoe = y - era * 400
            doy = int((153 * (m + (m > 2 ? -3 : 9)) + 2) / 5) + dd - 1
            doe = yoe * 365 + int(yoe / 4) - int(yoe / 100) + doy
            return era * 146097 + doe - 719468
        }
        function renamed(n) { return (n in rename) ? rename[n] : n }
        function add(n) { if (!(n in col)) { col[n] = ++ncol; name[ncol] = n } }
        BEGIN {
            rename["cards done"] = "cards playable done"; rename["cards total"] = "cards playable total"
            add("date"); add("commit")
            while ((getline line < hist) > 0) {
                if (++hl == 1) { n = split(line, hc, "\t"); for (i = 1; i <= n; i++) add(renamed(hc[i])); continue }
                rows[++nrows] = line
            }
            close(hist)
        }
        FNR == 1 && FILENAME == ARGV[1] { next }
        { add($1 " done"); add($1 " total"); val[$1 " done"] = $2; val[$1 " total"] = $3 }
        END {
            # the throughput columns follow the summary ones, in a fixed order
            split("cards playable|families proved", tp, "|")
            split("7 30", span, " ")
            for (t = 1; t <= 2; t++) for (s = 1; s <= 2; s++) add("throughput: " tp[t] " in " span[s] " days")
            cur["cards playable"] = val["cards playable done"]
            cur["families proved"] = val["families proved / cited (not progress) done"]
            histcol["cards playable"] = col["cards playable done"]
            histcol["families proved"] = col["families proved / cited (not progress) done"]
            val["date"] = today; val["commit"] = commit
            # old lines, by the header they were written with
            for (r = 1; r <= nrows; r++) {
                n = split(rows[r], f, "\t")
                for (i = 1; i <= n; i++) old[r, renamed(hc[i])] = f[i]
            }
            for (t = 1; t <= 2; t++) for (s = 1; s <= 2; s++) {
                best = ""
                for (r = 1; r <= nrows; r++) {
                    d = old[r, "date"]; v = old[r, name[histcol[tp[t]]]]
                    if (d != "" && v != "" && days(today) - days(d) >= span[s] && (best == "" || d > bestdate)) { best = v; bestdate = d }
                }
                val["throughput: " tp[t] " in " span[s] " days"] = (best == "" ? "" : cur[tp[t]] - best)
            }
            line = ""
            for (c = 1; c <= ncol; c++) line = line (c > 1 ? OFS : "") name[c]
            print line
            for (r = 1; r <= nrows; r++) {
                line = ""
                for (c = 1; c <= ncol; c++) line = line (c > 1 ? OFS : "") old[r, name[c]]
                print line
            }
            line = ""
            for (c = 1; c <= ncol; c++) line = line (c > 1 ? OFS : "") val[name[c]]
            print line
        }' "$summary" >"$tmp"
    mv "$tmp" "$history"
    trap - EXIT
    echo "appended to $history"
    awk -F'\t' 'NR == 1 { for (i = 1; i <= NF; i++) if ($i ~ /^throughput/) c[i] = $i; next } { last = $0 } END { n = split(last, f, "\t"); for (i in c) printf "  %-58s %s\n", c[i], (f[i] == "" ? "n/a (history is shorter)" : f[i]) }' "$history" | sort
fi
