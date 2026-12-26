#!/usr/bin/env bash
# Exercise the release driver in a throwaway checkout with a stand-in slot wrapper.
set -euo pipefail
dir=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

cd "$work"
unset GITHUB_ACTIONS
mkdir -p scripts tools bin Majik.Core.Tests Majik.Core/CardData/Records
cp "$dir/../scripts/"{release-cohort,covering-tests,merge-rows}.py scripts/
cp "$dir/release-cohort.sh" tools/
cat >bin/dotnet <<'EOF'
#!/usr/bin/env bash
set -eu
[[ $1 = test ]] || exit 0
[[ $* == *'FullyQualifiedName=Majik.Core.Tests.Inventory.Write'* ]]
if [[ ${EXPECT_WHOLE-} == 1 ]]; then
    [[ ${MAJIK_RELEASE_COHORT_CARDS-unset} == unset ]]
else
    grep -qx 'Test Card' "$MAJIK_RELEASE_COHORT_CARDS"
fi
[[ $MAJIK_UPDATE_ENTERS_INVENTORY = 1 ]]
[[ ${MAJIK_UPDATE_CATALOG-unset} = unset ]]
printf '# card\tverdict\n%s\n' "$ROW" >inventory.tsv
printf 'File\tChecks\tWhy\nFactory.cs\t1\tkept reason\n' >source-zone-checks.tsv
printf '# missing faces\nCard // Face\ttransform\tid\t["remaining"]\n' >missing-faces.tsv
[[ ${NO_RESULT-} != 1 ]] || exit 0
printf '<TestRun><Message>%s</Message><UnitTest name="Write" id="1"><TestMethod className="Majik.Core.Tests.Inventory" name="Write"/></UnitTest><UnitTestResult testId="1" outcome="Passed"/></TestRun>\n' "${CASE_MESSAGE-}" >cohort.trx.tmp
while [[ $1 != --results-directory ]]; do shift; done
mv cohort.trx.tmp "$2/cohort.trx"
EOF
cat >tools/test-slot.sh <<'EOF'
#!/usr/bin/env bash
shift 2
exec bash bin/dotnet "$@"
EOF
chmod +x tools/test-slot.sh bin/dotnet
export PATH="$work/bin:$PATH"

printf 'example\tinventory.tsv\t1\t2~unmeasured\tMAJIK_UPDATE_ENTERS_INVENTORY\tMajik.Core.Tests\tInventory.Write\tInventory\t-\t2\tpermanent\n' >scripts/generated-tables.tsv
printf 'sourcezones\tsource-zone-checks.tsv\t1\tratchet\tMAJIK_UPDATE_ENTERS_INVENTORY\tMajik.Core.Tests\t-\t-\t-\t2\tpermanent\n' >>scripts/generated-tables.tsv
printf 'File\tChecks\tWhy\nFactory.cs\t2\tkept reason\n' >source-zone-checks.tsv
printf 'missing-faces\tmissing-faces.tsv\t1\tratchet\tMAJIK_UPDATE_ENTERS_INVENTORY\tMajik.Core.Tests\t-\t-\t-\t2\tpermanent\n' >>scripts/generated-tables.tsv
printf '# missing faces\nCard // Face\ttransform\tid\t["remaining","proved"]\n' >missing-faces.tsv
touch Majik.Core.Tests/Majik.Core.Tests.csproj
cat >Majik.Core.Tests/Inventory.cs <<'EOF'
namespace Majik.Core.Tests;
public class Inventory
{
    [Fact]
    [Trait("ReleaseCohortFiltered", "MAJIK_UPDATE_ENTERS_INVENTORY")]
    public void Write() {}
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
grep -qx $'Factory.cs\t1\tkept reason' source-zone-checks.tsv
echo 'ok: a lower count with the same reason is kept'
grep -Fqx $'Card // Face\ttransform\tid\t["remaining"]' missing-faces.tsv
echo 'ok: proving one paragraph keeps the remaining missing-face row'

# A newly measured exception is printed, rejected and removed from the working file.
export ROW=$'Other Card\tunmeasured\nUnicode − Test\tunmeasured'
if tools/release-cohort.sh >out; then exit 1; fi
grep -q '^+Other Card' out
grep -q '^+Unicode − Test' out
grep -q 'needs a decision.*Other Card' out
! grep -q 'Other Card' inventory.tsv
echo 'ok: new exceptions are reported and the prior inventory is preserved'

if NO_RESULT=1 ROW= tools/release-cohort.sh >out; then exit 1; fi
grep -q 'no result for Majik.Core.Tests.Inventory.Write' out
echo 'ok: a successful host with a missing test result is a failure'

mkdir -p Majik.Core/CardData/Defined
printf '[CardName("Test Card")]\nnew EffectDef.Example();\n' >Majik.Core/CardData/Defined/Card.cs
CASE_MESSAGE='EffectDef.Example has no example:' ROW= tools/release-cohort.sh >out
grep -q 'Test Card: EffectDef.Example needs a definition example' out
echo 'ok: a missing example names the changed definition that uses it'

git restore -- Majik.Core/CardData/Records/card.tsv
rm Majik.Core/CardData/Defined/Card.cs
printf '// changed measurement\n' >>Majik.Core.Tests/Inventory.cs
EXPECT_WHOLE=1 ROW= tools/release-cohort.sh >out
grep -q 'Inventory.Write measures every card because Majik.Core.Tests/Inventory.cs changed' out
grep -q '0 changed cards' out
echo 'ok: changing a writer triggers an unfiltered measurement without changed cards'

sed -i '/Trait/d' Majik.Core.Tests/Inventory.cs
if tools/release-cohort.sh --check >out 2>&1; then exit 1; fi
grep -q 'missing declaration.*Inventory.Write' out
echo 'ok: a registered writer without a declaration fails the coverage check'
