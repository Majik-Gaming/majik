#!/usr/bin/env bash
# Fixture suite: the slot double checks the exact build/run contract without starting a testhost.
set -euo pipefail
tools=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
cd "$tmp"
mkdir Standalone
cp "$tools/../Directory.Build.targets" .
cat >Standalone/Directory.Build.props <<'XML'
<Project>
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <BaseIntermediateOutputPath>cache/</BaseIntermediateOutputPath>
  </PropertyGroup>
</Project>
XML
cat >Standalone/Standalone.csproj <<'XML'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <RunCommand>dotnet</RunCommand>
    <RunArguments>--version</RunArguments>
  </PropertyGroup>
</Project>
XML
# Exercise dotnet run's evaluation of an out-of-solution project with its own
# props. Its RunCommand makes this a pure evaluation check with no compilation.
for project in '' Fixture.Tests Standalone; do
    version=$(MAJIK_FOCUS_PROJECT=$project MAJIK_FOCUS_KEY=1234567890abcdef \
        dotnet run --project Standalone --no-build --no-restore)
    [[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+ ]]
done

mkdir -p tools Fixture.Tests/{obj,bin/Debug/net10.0}
python=python
command -v "$python" >/dev/null || python=python3
cp "$tools/focus-build.sh" "$tools/focus-build.py" tools/
printf '<Project Sdk="Microsoft.NET.Sdk"/>\n' >Fixture.Tests/Fixture.Tests.csproj
printf 'whole assembly\n' >Fixture.Tests/bin/Debug/net10.0/Fixture.Tests.dll
printf 'whole inputs\n' >Fixture.Tests/bin/Debug/net10.0/Fixture.Tests.build-inputs
printf 'whole intermediate state\n' >Fixture.Tests/obj/marker
cat >Fixture.Tests/Selected.cs <<'CS'
namespace Fixture.Tests;
[FixtureTag, Collection("fixture")]
public partial class SelectedTests
{
    [Fact] public void One() => new Helper().Extension($"// \" {new Interpolated()} {"ab".Half}");
}
CS
printf 'namespace Fixture.Tests; partial class SelectedTests { [Collection(Names.Serial)] private class Nested { } }\n' >Fixture.Tests/Partial.cs
# A collection named through a constant, and a C# 14 extension block: neither is named by its user.
printf 'static class Names { public const string Serial = "by-constant"; }\n' >Fixture.Tests/Names.cs
printf '[CollectionDefinition("by-constant")] class NamedElsewhere { }\n' >Fixture.Tests/NamedElsewhere.cs
printf 'static class Blocks { extension(string text) { public int Half => text.Length / 2; } }\n' >Fixture.Tests/Blocks.cs
printf 'class Helper { }\n' >Fixture.Tests/Helper.cs
printf 'class Interpolated { }\n' >Fixture.Tests/Interpolated.cs
printf 'class FixtureTagAttribute { }\n' >Fixture.Tests/Tag.cs
printf 'static class Extensions { public static void Extension(this Helper _, string text) { } }\n' >Fixture.Tests/Ext.cs
printf '[CollectionDefinition("fixture")] class FixtureCollection : ICollectionFixture<FixtureState> { }\n' >Fixture.Tests/Collection.cs
printf 'class FixtureState { }\n' >Fixture.Tests/State.cs
printf 'global using Xunit;\n' >Fixture.Tests/Always.cs
printf '[assembly: TestFramework("Fixture.Tests.Framework", "Fixture.Tests")]\n' >Fixture.Tests/FrameworkRegistration.cs
printf 'namespace Fixture.Tests; class Framework { }\n' >Fixture.Tests/Framework.cs
printf 'class MissingFromIndex { }\n' >Fixture.Tests/Retry.cs
printf 'namespace Fixture.Tests; class OtherTests { [Fact] public void Other() { } }\n' >Fixture.Tests/Other.cs
printf 'namespace Fixture.Tests; [Trait("Category", "Guard")] class HiddenTests { [Fact] public void Guarded() { } }\n' >Fixture.Tests/Guard.cs
printf 'namespace Fixture.Tests; class ReflectionTests { [Fact] public void Test() => typeof(ReflectionTests).Assembly.GetTypes(); }\n' >Fixture.Tests/Reflection.cs
printf 'namespace Fixture.Tests; class TreeTests { [Fact] public void Test() => Directory.EnumerateFiles("."); }\n' >Fixture.Tests/Tree.cs
cat >tools/test-slot.sh <<'SH'
#!/usr/bin/env bash
set -euo pipefail
if [[ $1 == --full ]]; then
    [[ $2 == 'focus-build.sh selected test classes' && $5 == test ]]
    shift 2
else
    [[ $3 == build ]]
fi
[[ $# -ge 4 && $1 == -- && $2 == dotnet && $4 == Fixture.Tests/Fixture.Tests.csproj ]]
[[ ${MAJIK_FOCUS_PROJECT-} == Fixture.Tests && ${MAJIK_FOCUS_KEY-} =~ ^[[:xdigit:]]{16}$ ]]
case $3 in
  build)
    [[ "$*" == '-- dotnet build Fixture.Tests/Fixture.Tests.csproj --nologo' ]]
    list="Fixture.Tests/obj/focus/$MAJIK_FOCUS_KEY/compile.txt"
    [[ -f $list ]]
    readarray -td ';' files < <(cat "$list"; printf ';')
    printf '%s\n' "${files[@]}" >last-compile
    if [[ ${RETRY-} == 1 ]] && ! grep -Fxq Retry.cs last-compile; then
        echo "Test.cs(1,1): error CS0246: The type or namespace name 'MissingFromIndex' could not be found"
        exit 1
    fi
    ;;
  test)
    shift 4
    results=
    while (($#)); do
        case $1 in
            --no-build | --nologo) ;;
            --filter) [[ $2 == 'Category!=Guard&(FullyQualifiedName~Fixture.Tests.SelectedTests.)' ]]; shift ;;
            --results-directory) results=$2; shift ;;
            --logger) [[ $2 == 'trx;LogFileName=focus.trx' ]]; shift ;;
            --) [[ $# == 2 && $2 == 'RunConfiguration.TreatNoTestsAsError=true' ]]; break ;;
            *) exit 91 ;;
        esac
        shift
    done
    [[ $results ]]
    if [[ ${TEST_EXIT-} ]]; then exit "$TEST_EXIT"; fi
    mkdir -p "$results"
    result='<UnitTestResult testId="one" outcome="Passed"/>'
    if [[ ${NO_TESTS-} ]]; then result=; fi
    printf '<TestRun><TestDefinitions><UnitTest id="one"><TestMethod className="Fixture.Tests.SelectedTests" /></UnitTest></TestDefinitions><Results>%s</Results></TestRun>' "$result" >"$results/focus.trx"
    ;;
  *) exit 92 ;;
esac
SH
chmod +x tools/test-slot.sh

run() { tools/focus-build.sh Fixture.Tests "$@"; }
snapshot() {
    "$python" -E -c 'import hashlib, pathlib; p=pathlib.Path("Fixture.Tests"); print([(str(f), f.stat().st_mtime_ns, hashlib.sha256(f.read_bytes()).hexdigest()) for f in sorted(p.rglob("*")) if f.is_file() and ("Debug" in f.parts or f.name == "marker") and "focus" not in f.parts])'
}
whole=$(snapshot)
run SelectedTests >output
grep -q 'focused run' output
for file in Always.cs Blocks.cs NamedElsewhere.cs Names.cs Collection.cs Ext.cs Framework.cs FrameworkRegistration.cs Helper.cs Interpolated.cs Partial.cs Selected.cs State.cs Tag.cs; do
    grep -Fxq "$file" last-compile
done
! grep -Eq 'Other.cs|Guard.cs' last-compile
RETRY=1 run 'Fixture.Tests.Select*Tests' >output
grep -Fxq Retry.cs last-compile
mv Fixture.Tests/Helper.cs Fixture.Tests/RenamedHelper.cs
run SelectedTests >output
grep -Fxq RenamedHelper.cs last-compile
! grep -Fxq Helper.cs last-compile
printf 'namespace Fixture.Tests; partial class SelectedTests { private class Added { } }\n' >Fixture.Tests/Added.cs
run SelectedTests >output
grep -Fxq Added.cs last-compile
rm Fixture.Tests/Added.cs
run SelectedTests >output
! grep -Fxq Added.cs last-compile
if TEST_EXIT=7 run SelectedTests >output 2>&1; then exit 1; else [[ $? == 7 ]]; fi
if NO_TESTS=1 run SelectedTests >output 2>&1; then exit 1; fi
grep -qi 'no test' output
for unsafe in HiddenTests ReflectionTests TreeTests; do
    if run "$unsafe" >output 2>&1; then exit 1; fi
    grep -qi 'whole' output
done
if run SelectedTests UnknownTests >output 2>&1; then exit 1; fi
[[ $whole == "$(snapshot)" ]]

git init -q
git config core.autocrlf false
git add tools Fixture.Tests/*.cs Fixture.Tests/Fixture.Tests.csproj
git -c user.name='Test fixture' -c user.email='fixture@example.invalid' commit --no-verify --no-gpg-sign -qm 'Focus build fixture'
git worktree add -q --detach second HEAD
run SelectedTests >output &
first=$!
(cd second && run SelectedTests >output) &
second=$!
wait "$first"
wait "$second"
[[ $whole == "$(snapshot)" ]]
echo 'focus-build fixture tests passed'
