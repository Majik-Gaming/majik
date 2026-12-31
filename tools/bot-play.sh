#!/usr/bin/env bash
# Full bot games over every playable card (Majik.Bot.Tests/BotPlay). Needs a built tree.
#
#   tools/bot-play.sh run [seed] [out dir]   play one cycle (.github/workflows/bot-play.yml does)
#   tools/bot-play.sh replay <case file>     play one recorded game again
#   tools/bot-play.sh replay <run id> <n>    the same, for case-<n>.json of a workflow run
#   MAJIK_BOTPLAY_REQUIRE_CLEAN=1 tools/bot-play.sh replay <case file>  require no findings on a repaired head
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
root=$(dirname "$here")

# A path the test process reads as this shell does.
absolute() {
  local path
  path=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
  if command -v cygpath >/dev/null 2>&1; then cygpath -m "$path"; else printf '%s\n' "$path"; fi
}

play() { # <test class and method>
  local slot=()
  # The slot wrapper keeps a shared PC to a few test runs; a hosted runner has one job.
  [[ ${GITHUB_ACTIONS:-} == true ]] || slot=("$here/test-slot.sh" --)
  "${slot[@]}" dotnet test "$root/Majik.Bot.Tests" --no-build ${BOTPLAY_CONFIGURATION:+-c "$BOTPLAY_CONFIGURATION"} \
    --filter "FullyQualifiedName~$1" --logger "console;verbosity=detailed"
}

case ${1:-} in
  run)
    out=${3:-bot-play}
    mkdir -p "$out"
    rm -f "$out/report.md"
    cycle=0
    MAJIK_BOTPLAY=1 MAJIK_BOTPLAY_SEED=${2:-1} MAJIK_BOTPLAY_OUT=$(absolute "$out") play BotPlayTests.ACycle || cycle=$?
    if [[ ! -s $out/report.md ]]; then
      echo "bot-play: no report was written, so no cycle ran" >&2
      cycle=1
    fi
    scan=0
    MAJIK_MANA_PAYMENT_SCAN=1 play ManaPaymentPoolScanTests.TheSearchStaysBoundedBesideEveryPlayablePermanent || scan=$?
    ((cycle == 0 && scan == 0))
    ;;
  replay)
    if [[ $# -eq 3 ]]; then
      dir=$(mktemp -d)
      gh run download "$2" --repo Majik-Gaming/majik --name bot-play --dir "$dir"
      file=$dir/case-$3.json
    else
      file=${2:?usage: tools/bot-play.sh replay <case file> | replay <run id> <n>}
    fi
    [[ -f $file ]] || { echo "bot-play: no case file $file" >&2; exit 2; }
    MAJIK_BOTPLAY_CASE=$(absolute "$file") play BotPlayTests.ACaseFile
    ;;
  *)
    echo "usage: tools/bot-play.sh run [seed] [out dir] | replay <case file> | replay <run id> <n>" >&2
    exit 2
    ;;
esac
