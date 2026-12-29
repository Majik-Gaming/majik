#!/usr/bin/env bash
# Exercise the release driver in a throwaway checkout with a stand-in slot wrapper.
set -euo pipefail
dir=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# This checkout first: every writer in the registry is declared on its test.
"$dir/release-cohort.sh" --check
echo 'ok: this checkout declares every registered writer'

cd "$work"
unset GITHUB_ACTIONS
mkdir -p scripts tools bin Majik.Core.Tests Majik.Core/CardData/Records
cp "$dir/../scripts/"{release-cohort,covering-tests,card_definitions,merge-rows}.py scripts/
cp "$dir/release-cohort.sh" tools/
cat >bin/dotnet <<'EOF'
#!/usr/bin/env bash
set -eu
if [[ $1 == build ]]; then
    printf '%s\n' "$2" >>build-order
    exit 0
fi
result() {
    printf '<TestRun><Message>%s</Message><UnitTest name="%s" id="1"><TestMethod className="Majik.Core.Tests.%s" name="%s"/></UnitTest><UnitTestResult testId="1" outcome="Passed"/></TestRun>\n' "${CASE_MESSAGE-}" "$1" "${CLASS-Inventory}" "$1" >cohort.trx.tmp
    shift
    while [[ $1 != --results-directory ]]; do shift; done
    RESULT_FILE="$2/cohort.trx"
    mv cohort.trx.tmp "$RESULT_FILE"
}
play=$([[ ${UNDECLARED-} == 1 ]] && echo 'FullyQualifiedName=Majik.Core.Tests.CardGames.Play' || echo 'ReleaseCohortFiltered=check')
if [[ $* == *"$play"* ]]; then
    [[ $* == *'FullyQualifiedName~Majik.Core.Tests.FastCardGuard.'* ]]
    [[ $* != *'Majik.Core.Tests.SlowCardGuard'* ]]
    grep -qx 'Test Card' "$MAJIK_GUARD_CARDS"
    [[ $MAJIK_RELEASE_COHORT_CHECKS = 1 ]]
    [[ -z ${MAJIK_UPDATE_ENTERS_INVENTORY-}${MAJIK_RELEASE_COHORT_CARDS-} ]]
    [[ ${MISSING_PLAY_RESULT-} != 1 ]] || exit 0
    CLASS=CardGames result Play "$@"
    if [[ ${MISSING_FAST_RESULT-} != 1 ]]; then
        sed -i 's|</TestRun>|<UnitTest id="2"><TestMethod className="Majik.Core.Tests.FastCardGuard" name="Check"/></UnitTest><UnitTestResult testId="2" outcome="Passed"/></TestRun>|' "$RESULT_FILE"
    fi
    if [[ ${NO_MATCH-} == 1 ]]; then
        sed -i 's|</TestRun>|<StdOut>release-cohort: no matching card for CardGames.Play</StdOut></TestRun>|' "$RESULT_FILE"
    fi
    if [[ ${MISSING_COMPARISON-} == 1 ]]; then
        sed -i 's|testId="2" outcome="Passed"|testId="2" outcome="Failed"|' "$RESULT_FILE"
        echo 'Test Card: the keyword Devoid has no comparison. Add its installation check in Majik.Core.Api.Tests/DoneRecords/ConstructedTriggers.cs'
        exit 1
    fi
    exit 0
fi
# A scheduled allowance is only checked: its writer switch is never set.
if [[ $* == *'FullyQualifiedName=Majik.Core.Tests.Inventory.Allow'* ]]; then
    [[ -z ${MAJIK_UPDATE_SOURCE_ZONE_CHECKS-} ]]
    echo checked >>allowance-checks
    result Allow "$@"
    exit 0
fi
[[ $* == *'FullyQualifiedName=Majik.Core.Tests.Inventory.Write'* ]]
if [[ ${EXPECT_WHOLE-} == 1 ]]; then
    [[ ${MAJIK_RELEASE_COHORT_CARDS-unset} == unset ]]
else
    grep -qx 'Test Card' "$MAJIK_RELEASE_COHORT_CARDS"
fi
[[ $MAJIK_UPDATE_ENTERS_INVENTORY = 1 ]]
[[ ${MAJIK_UPDATE_CATALOG-unset} = unset ]]
printf '# card\tverdict\n%s\n' "$ROW" >inventory.tsv
# A testhost that dies while it writes: a cut table, no result, a bad exit.
if [[ ${CRASH-} == 1 ]]; then
    printf '# ca' >inventory.tsv
    exit 1
fi
[[ ${NO_RESULT-} != 1 ]] || exit 0
result Write "$@"
EOF
cat >tools/test-slot.sh <<'EOF'
#!/usr/bin/env bash
if [[ $1 == --full ]]; then
    [[ $2 == 'release-cohort.sh selected writers and guards' && $5 == test ]] || exit 2
    shift 2
else
    [[ $3 == build ]] || exit 2
fi
shift 2
exec bash bin/dotnet "$@"
EOF
chmod +x tools/test-slot.sh bin/dotnet
export PATH="$work/bin:$PATH"

printf 'example\tinventory.tsv\t1\t2~unmeasured\tMAJIK_UPDATE_ENTERS_INVENTORY\tMajik.Core.Tests\tInventory.Write\tInventory\t-\t2\tpermanent\n' >scripts/generated-tables.tsv
printf 'sourcezones\tsource-zone-checks.tsv\t1\tratchet\tMAJIK_UPDATE_SOURCE_ZONE_CHECKS\tMajik.Core.Tests\tInventory.Allow\tInventory\t-\t2\tpermanent\n' >>scripts/generated-tables.tsv
touch Majik.Core.Tests/Majik.Core.Tests.csproj
printf '@cards\tMajik.Core.Tests\tclass\tFastCardGuard\t3\tboundary\n@cards\tMajik.Core.Tests\tclass\tSlowCardGuard\t3.01\toutside budget\n' >tools/covering-tests.tsv
cat >Majik.Core.Tests/CardGuards.cs <<'EOF'
namespace Majik.Core.Tests;
public class FastCardGuard
{
    [Fact]
    public void Check() {}
}
public class SlowCardGuard
{
    [Fact]
    public void Check() {}
}
EOF
cat >Majik.Core.Tests/Inventory.cs <<'EOF'
namespace Majik.Core.Tests;
public class Inventory
{
    [Fact]
    [Trait("ReleaseCohortFiltered", "MAJIK_UPDATE_ENTERS_INVENTORY")]
    public void Write() {}
    [Fact]
    [Trait("ReleaseCohort", "MAJIK_UPDATE_SOURCE_ZONE_CHECKS")]
    public void Allow() {}
}
EOF
printf '# card\tverdict\nTest Card\tunmeasured\n' >inventory.tsv
printf 'card\tline\nTest Card\t1\n' >Majik.Core/CardData/Records/card.tsv
git init -q
git config core.autocrlf false
git add .
git -c user.name=test -c user.email=test@example.invalid commit -qm base
git update-ref refs/remotes/origin/main HEAD

export MAJIK_UPDATE_CATALOG=1
tools/release-cohort.sh >out
grep -q 'no changed cards' out
echo 'ok: clean cohort is a no-op'

printf 'Test Card\t2\n' >>Majik.Core/CardData/Records/card.tsv
# First resolve a stale exception.
export ROW=
tools/release-cohort.sh >out
grep -q '^-[T]est Card' out
echo 'ok: the writer receives the card selection and its own switch'
grep -qx checked allowance-checks
grep -q '1 decision guards' out
echo 'ok: a scheduled allowance is checked without its writer switch'
if MISSING_FAST_RESULT=1 tools/release-cohort.sh >out; then exit 1; fi
grep -Fq 'no result for Majik.Core.Tests.FastCardGuard.' out
echo 'ok: cheap @cards rows run with the cohort and require a result'
sed -i 's/public void Check() {}/&\n    [ReleaseCardTheory]\n    public void Rows(string card) {}/' Majik.Core.Tests/CardGuards.cs
tools/release-cohort.sh --check >out 2>&1
grep -q 'warning:.*SlowCardGuard.Rows needs' out
if grep -q 'warning:.*FastCardGuard' out; then exit 1; fi
sed -i '/\[ReleaseCardTheory\]/,+1d' Majik.Core.Tests/CardGuards.cs
echo 'ok: a class that a cheap row takes whole is not asked for a declaration'
if MISSING_COMPARISON=1 tools/release-cohort.sh >out; then exit 1; fi
grep -Fq 'the keyword Devoid has no comparison' out
grep -Fq 'Majik.Core.Api.Tests/DoneRecords/ConstructedTriggers.cs' out
echo 'ok: an uncovered keyword fails the cohort and its diagnostic reaches the builder'

# A newly measured exception is printed, rejected and removed from the working file.
export ROW=$'Other Card\tunmeasured\nUnicode − Test\tunmeasured'
if tools/release-cohort.sh >out; then exit 1; fi
grep -q '^+Other Card' out
grep -q '^+Unicode − Test' out
grep -q 'needs a decision.*Other Card' out
grep -q 'kept the previous inventory.tsv; if the rows are right.*MAJIK_UPDATE_ENTERS_INVENTORY=1' out
! grep -q 'Other Card' inventory.tsv
echo 'ok: new exceptions are reported and the prior inventory is preserved'

if NO_RESULT=1 ROW= tools/release-cohort.sh >out; then exit 1; fi
grep -q 'no result for Majik.Core.Tests.Inventory.Write' out
echo 'ok: a successful host with a missing test result is a failure'

cp inventory.tsv kept.tsv
if CRASH=1 ROW= tools/release-cohort.sh >out; then exit 1; fi
cmp inventory.tsv kept.tsv
grep -q 'did not finish; its tables are as they were' out
echo 'ok: a writer that dies part way leaves no half-written table'

for python in python python3; do
    if "$python" -E -c 'import sys; sys.exit(sys.version_info < (3, 7))' >/dev/null 2>&1; then break; fi
done
cat >interrupt.py <<'EOF'
import importlib, pathlib, sys
root = pathlib.Path.cwd()
sys.path.insert(0, str(root / "scripts"))
cohort = importlib.import_module("release-cohort")

def interrupted(root, env, args):
    if args[0] == "test":
        (root / "inventory.tsv").write_text("# ca", encoding="utf-8")
        raise KeyboardInterrupt
    return 0

cohort.run = interrupted
try:
    cohort.release(root, "origin/main", *cohort.read_plan(root))
except KeyboardInterrupt:
    sys.exit(0)
sys.exit("the interrupt was lost")
EOF
"$python" -E interrupt.py >out
cmp inventory.tsv kept.tsv
rm interrupt.py kept.tsv
echo 'ok: an interrupted run puts the tables back'

mkdir -p Majik.Core/CardData/Defined
printf '[CardName("Test Card")]\nnew EffectDef.Example();\n' >Majik.Core/CardData/Defined/Card.cs
CASE_MESSAGE='EffectDef.Example has no example:' ROW= tools/release-cohort.sh >out
grep -q 'Test Card: EffectDef.Example needs a definition example' out
echo 'ok: a missing example names the changed definition that uses it'
# C# also names a type without "new": a static member, or an initialiser without parentheses.
printf '[CardName("Test Card")]\nCostDef.Shared.Instance; new EffectDef.Braced { Count = 1 };\n' >Majik.Core/CardData/Defined/Card.cs
CASE_MESSAGE='CostDef.Shared has no example: EffectDef.Braced has no example:' ROW= tools/release-cohort.sh >out
grep -q 'Test Card: CostDef.Shared needs a definition example' out
grep -q 'Test Card: EffectDef.Braced needs a definition example' out
echo 'ok: a missing example is found however C# mentions the type'

git restore -- Majik.Core/CardData/Records/card.tsv
rm Majik.Core/CardData/Defined/Card.cs
mkdir -p Majik.DefinitionPack Majik.Core/CardData/Defined/Generated
touch Majik.DefinitionPack/Majik.DefinitionPack.csproj
packed=Majik.Core/CardData/Defined/Generated/Card.def.json
cat >"$packed" <<'EOF'
{"version":1,"classKey":"Card","name":"Test Card","definition":{"faces":[{"printed":{"typeLine":"Other"}}],"spell":{"effect":{"$type":"Example"},"then":"Scalar","amount":"Amount","operands":["Listed"]},"text":"EffectDef.Unrelated"}}
EOF
: >build-order
CASE_MESSAGE='EffectDef.Example has no example: EffectDef.Unrelated has no example: EffectDef.Scalar has no example: QuantityDef.Amount has no example: ObjectFilter.Listed has no example:' ROW= tools/release-cohort.sh >out
grep -q 'Test Card: EffectDef.Example needs a definition example' out
! grep -q 'Test Card: EffectDef.Unrelated needs a definition example' out
grep -q 'Test Card: EffectDef.Scalar needs a definition example' out
# A record without members is a bare string in any slot, a list item too.
grep -q 'Test Card: QuantityDef.Amount needs a definition example' out
grep -q 'Test Card: ObjectFilter.Listed needs a definition example' out
[[ $(head -1 build-order) == Majik.DefinitionPack ]]
echo 'ok: packed input builds before the proof writer and identifies the missing type tag'
sed -i 's/"version":1/"version":2/' "$packed"
if tools/release-cohort.sh >out 2>&1; then exit 1; fi
grep -q "$packed.*format version 1" out
rm "$packed"
echo 'ok: a malformed packed definition stops the release before writing'
printf '// changed measurement\n' >>Majik.Core.Tests/Inventory.cs
EXPECT_WHOLE=1 ROW= tools/release-cohort.sh >out
grep -q 'Inventory.Write measures every card because Majik.Core.Tests/Inventory.cs changed' out
grep -q '0 changed cards' out
echo 'ok: changing a writer triggers an unfiltered measurement without changed cards'

sed -i '/ENTERS_INVENTORY/d' Majik.Core.Tests/Inventory.cs
if tools/release-cohort.sh --check >out 2>&1; then exit 1; fi
grep -q 'missing declaration.*Inventory.Write' out
echo 'ok: a registered writer without a declaration fails the coverage check'

git restore -- Majik.Core.Tests/Inventory.cs
printf 'Test Card\t2\n' >>Majik.Core/CardData/Records/card.tsv
cat >Majik.Core.Tests/CardGames.cs <<'EOF'
namespace Majik.Core.Tests;
public class CardGames
{
    [ReleaseCardTheory]
    [MemberData(nameof(Cards))] // A comment after a test attribute.
    public void Play(string name) {}
}
EOF
tools/release-cohort.sh --check >out 2>&1
grep -q 'warning:.*CardGames.Play needs.*ReleaseCohortFiltered' out
echo 'ok: a per-card theory without a cohort declaration is warned about, not failed'

ROW= UNDECLARED=1 tools/release-cohort.sh >out 2>&1
grep -q '2 decision guards over changed cards' out
echo 'ok: an undeclared per-card theory still runs, selected by name'

sed -i '/\[ReleaseCardTheory\]/a\    [Trait("ReleaseCohortFiltered", "check")]' Majik.Core.Tests/CardGames.cs
unset NO_RESULT CRASH EXPECT_WHOLE CASE_MESSAGE
export ROW=
NO_MATCH=1 tools/release-cohort.sh >out
grep -q '2 decision guards over changed cards' out
grep -q 'no matching card for CardGames.Play' out
echo 'ok: per-card checks receive the selection and report a valid empty match'

if MISSING_PLAY_RESULT=1 tools/release-cohort.sh >out; then exit 1; fi
grep -q 'no result for Majik.Core.Tests.CardGames.Play' out
echo 'ok: a per-card check without a test result fails the command'
