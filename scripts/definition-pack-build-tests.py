"""Exercise the definition-pack targets through a real SDK project graph."""
import base64
import collections
import importlib.util
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile


REPO = Path(__file__).resolve().parent.parent
LEAF = "Majik.DefinitionPack"
TOOL = LEAF + ".Tool"
PACK = "Majik.Core.CardData.definitions.pack"
PROJECTS = (TOOL, LEAF, "Library", "Host")


def write(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")


def project(root, name, items="", body="", *, executable=False):
    folder = root / name
    output = "<OutputType>Exe</OutputType>" if executable else ""
    write(folder / f"{name}.csproj", f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>{output}
  </PropertyGroup>
  <ItemGroup>{items}</ItemGroup>{body}
</Project>
""")


def definition(folder, key, value):
    write(folder / f"{key}.def.json", json.dumps(dict(
        version=1, classKey=key, name=key, definition=dict(value=value))))


def run(root, *args, succeeds=True):
    command = ["dotnet", *args]
    result = subprocess.run(command, cwd=root, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            text=True, encoding="utf-8", errors="replace")
    assert (result.returncode == 0) == succeeds, (command, "\n".join(line for line in result.stdout.splitlines() if "error " in line)[-8000:])
    return result.stdout


def snapshot(path):
    return path.stat().st_mtime_ns, path.read_bytes()


def git(root, *args):
    subprocess.run(["git", "-c", "user.name=Build Test", "-c", "user.email=build@example.invalid",
                    "-c", "commit.gpgsign=false", *args], cwd=root, check=True,
                   stdout=subprocess.PIPE, stderr=subprocess.PIPE)


def compile_counts(log):
    counts = collections.Counter()
    for line in log.splitlines():
        if 'Target "CoreCompile:' in line:
            project_file = re.search(r'(?:in|from) project "([^"]+\.csproj)"', line)
            if project_file:
                project_name = Path(project_file[1]).stem
        if re.search(r'\bTask "Csc"', line):
            counts[project_name] += 1
    return tuple(counts[p] for p in PROJECTS)


def fixture(root):
    for build_file in ("Directory.Build.props", "Directory.Build.targets"):
        shutil.copyfile(REPO / build_file, root / build_file)
    for path in (f"{LEAF}/DefinitionPack.targets", f"{LEAF}/DefinitionPackMarker.cs",
                 f"{TOOL}/{TOOL}.csproj", f"{TOOL}/Program.cs",
                 "Majik.Core/Definitions/Storage/DefinitionPackWriter.cs"):
        (root / path).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(REPO / path, root / path)
    project(root, LEAF, f"""
      <EmbeddedResource Include="../data/records/*.tsv" LogicalName="%(Filename)%(Extension)" />
      <DefinitionPackSource Include="../data/definitions/*.def.json" />
      <ProjectReference Include="../{TOOL}/{TOOL}.csproj" ReferenceOutputAssembly="false"
                        Private="false" OutputItemType="_DefinitionPackTool" />
    """, '<Import Project="DefinitionPack.targets" />')
    project(root, "Library", f'<ProjectReference Include="../{LEAF}/{LEAF}.csproj" />')
    write(root / "Library/Reader.cs", f"""using Majik.Core.CardData;
using System.Buffers.Binary;
using System.Security.Cryptography;
public static class Reader
{{
    public static void Read()
    {{
        var assembly = typeof(DefinitionPackMarker).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Order())
        {{
            using var resource = assembly.GetManifestResourceStream(name)!;
            if (name == "{PACK}")
            {{
                using var reader = new BinaryReader(resource);
                var prefix = reader.ReadBytes(20);
                var checksum = reader.ReadBytes(32);
                var indexEnd = BinaryPrimitives.ReadInt32LittleEndian(prefix.AsSpan(16));
                var body = reader.ReadBytes((int)resource.Length - 52);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                hash.AppendData(prefix);
                hash.AppendData(body.AsSpan(0, indexEnd - 52));
                if (!hash.GetHashAndReset().AsSpan().SequenceEqual(checksum))
                    throw new FormatException("Invalid definition pack index checksum.");
                Console.WriteLine(BinaryPrimitives.ReadInt32LittleEndian(prefix.AsSpan(8)));
                Console.WriteLine(Convert.ToBase64String(body));
            }}
            else
            {{
                using var reader = new StreamReader(resource);
                Console.WriteLine(name + "=" + reader.ReadToEnd());
            }}
        }}
    }}
}}
""")
    project(root, "Host", '<ProjectReference Include="../Library/Library.csproj" />', executable=True)
    write(root / "Host/Program.cs", "Reader.Read();\n")
    definitions = root / "data/definitions"
    definitions.mkdir(parents=True)
    record = root / "data/records/proof.tsv"
    write(record, "r0")
    definition(definitions, "First", "d0")
    definition(definitions, "Second", "d1")
    return definitions, record


def verify(root):
    # The production pack must use the same stamp policy as the fixture.
    pack_project = f"{LEAF}/{LEAF}.csproj"
    stamp_property = "-getProperty:IncludeSourceRevisionInInformationalVersion"
    for options, expected in (
        (("-p:GITHUB_ACTIONS=false", "-p:ContinuousIntegrationBuild=false", "-p:MajikStampCommit=false"), "false"),
        (("-p:MajikStampCommit=true",), "true"),
        (("-p:GITHUB_ACTIONS=true",), "true"),
        (("-p:ContinuousIntegrationBuild=true",), "true"),
    ):
        assert run(REPO, "msbuild", pack_project, stamp_property, *options).strip() == expected, options

    definitions, record = fixture(root)
    git(root, "init", "-q", "-b", "base")
    git(root, "remote", "add", "origin", "https://github.com/example/definition-pack.git")
    git(root, "add", ".")
    git(root, "commit", "-qm", "Fixture")
    out = root / "Host/bin/Debug/net10.0"
    obj = root / LEAF / "obj/Debug/net10.0"
    stable = (obj / "ref" / (LEAF + ".dll"), out / "Library.dll", out / "Host.dll")
    state = None
    spec = importlib.util.spec_from_file_location("covering_tests", REPO / "scripts/covering-tests.py")
    selector = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(selector)

    def stale():
        return selector.stale_builds(root, ["Host"])

    def build(label, expected, *, count=2, proof="proof.tsv=r0", succeeds=True, pack_runs=False):
        nonlocal state
        log = run(root, "build", "Host", "-m:1", "-v:diag", "--nologo",
                  "-p:GITHUB_ACTIONS=false", "-p:ContinuousIntegrationBuild=false", succeeds=succeeds)
        counts = compile_counts(log)
        assert counts == expected, (label, counts, expected)
        print(f"{label}: {' / '.join(map(str, counts))}", flush=True)
        if not succeeds:
            return log
        assert ('Task "Exec"' in log) == pack_runs, label
        assert not stale(), stale()
        host = run(out, "Host.dll")
        assert host.splitlines()[0] == str(count), host
        assert host.splitlines()[2:] == [proof], host
        assert not any(out.glob(f"{TOOL}.*"))
        current = [snapshot(path) for path in stable]
        if state is not None:
            assert current == state, label
        state = current
        return host

    leaf = (0, 1, 0, 0)
    noop = (0, 0, 0, 0)
    host = build("clean", (1, 1, 1, 1), pack_runs=True)
    run(root, "msbuild", LEAF, "-t:PrepareResources", "-p:Configuration=Design",
        "-p:DesignTimeBuild=true", "-m:1", "-v:q")
    assert not list((root / LEAF / "obj").glob("Design/**/definitions.*"))
    outputs = (*stable, out / (LEAF + ".dll"), *(obj.glob("definitions.*")), obj / "records.inputs")
    original = [snapshot(path) for path in outputs]
    assert host == build("no-op", noop)
    assert [snapshot(path) for path in outputs] == original

    git(root, "commit", "-qm", "Empty", "--allow-empty")
    assert host == build("empty commit", noop)
    git(root, "switch", "-qc", "records")
    write(record, "merged")
    git(root, "commit", "-qm", "Record change", "--", str(record))
    git(root, "switch", "-q", "base")
    git(root, "merge", "-q", "--no-ff", "records")
    build("record-only merge", leaf, proof="proof.tsv=merged")
    write(record, "r0")
    host = build("restore fixture record", leaf)

    definition(definitions, "First", "d2")
    changed = build("one definition", leaf, pack_runs=True)
    assert changed != host
    host = changed

    for number in range(20):
        definition(definitions, f"Extra{number}", "new")
    assert "new: data/definitions/Extra0.def.json" in stale()
    host = build("twenty adds", leaf, count=22, pack_runs=True)
    for number in range(20):
        definition(definitions, f"Extra{number}", "edited")
    edited = build("twenty edits", leaf, count=22, pack_runs=True)
    assert base64.b64decode(edited.splitlines()[1]).count(b'"value":"edited"') == 20

    before = snapshot(record)
    write(record, "r1")
    os.utime(record, ns=(before[0], before[0] - 10_000_000_000))
    assert "changed: data/records/proof.tsv" in stale()
    build("older same-size record", leaf, count=22, proof="proof.tsv=r1")
    record.rename(record.with_name("renamed.tsv"))
    record = record.with_name("renamed.tsv")
    assert {"deleted: data/records/proof.tsv", "new: data/records/renamed.tsv"} <= set(stale())
    build("record rename", leaf, count=22, proof="renamed.tsv=r1")

    for source in definitions.glob("Extra*.json"):
        source.unlink()
    host = build("definition deletions", leaf, proof="renamed.tsv=r1", pack_runs=True)
    first = definitions / "First.def.json"
    before = snapshot(first)
    definition(definitions, "First", "d3")
    os.utime(first, ns=(before[0], before[0] - 10_000_000_000))
    assert "changed: data/definitions/First.def.json" in stale()
    run(root, "build", "Host", "--no-dependencies", "-m:1", "-v:q",
        "-p:GITHUB_ACTIONS=false", "-p:ContinuousIntegrationBuild=false")
    assert run(out, "Host.dll") == host
    assert "changed: data/definitions/First.def.json" in stale()
    changed = build("older same-size definition", leaf, proof="renamed.tsv=r1", pack_runs=True)
    assert changed != host
    host = changed
    first.write_bytes(first.read_bytes() + b"\n")
    assert host == build("same pack bytes", noop, proof="renamed.tsv=r1", pack_runs=True)
    assert host == build("same bytes then no-op", noop, proof="renamed.tsv=r1")

    (definitions / "Second.def.json").unlink()
    definition(definitions, "Renamed", "d1")
    renamed = build("definition rename", leaf, proof="renamed.tsv=r1", pack_runs=True)
    assert renamed != host
    host = renamed
    build("before broken file", noop, proof="renamed.tsv=r1")
    write(first, '{\n"version": }')
    log = build("broken definition", noop, succeeds=False)
    assert re.search(r'First\.def\.json\(2,\d+\): error MJP001:', log), log[-8000:]
    assert run(out, "Host.dll") == host and stale()
    definition(definitions, "First", "repaired")
    repaired = build("repaired definition", leaf, proof="renamed.tsv=r1", pack_runs=True)
    assert repaired != host
    host = repaired
    (out / (LEAF + ".dll")).unlink()
    assert any(reason.endswith("/" + LEAF + ".dll") for reason in stale())
    assert host == build("missing copy", noop, proof="renamed.tsv=r1")

    run(root, "clean", "Host", "-m:1", "-v:q")
    assert not any(path.exists() for path in outputs), outputs
    state = None
    assert host == build("after clean", (1, 1, 1, 1), proof="renamed.tsv=r1", pack_runs=True)
    stamped = ("build", "Host", "-m:1", "-v:diag", "--nologo", "-p:MajikStampCommit=true")
    assert compile_counts(run(root, *stamped)) == (1, 1, 1, 1)
    git(root, "commit", "-qm", "Stamped empty commit", "--allow-empty")
    assert compile_counts(run(root, *stamped)) == (1, 1, 1, 1)
    published = root / "published"
    debug = [snapshot(path) for path in outputs]
    run(root, "publish", "Host", "-c", "Release", "-o", str(published), "-m:1", "-v:q")
    assert (root / LEAF / "obj/Release/net10.0/definitions.pack").exists()
    assert [snapshot(path) for path in outputs] == debug
    assert not any(published.glob(f"{TOOL}.*"))
    (root / "data").rename(root / "moved-data")
    assert run(published, "Host.dll") == host


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="majik-definition-pack-") as folder:
        verify(Path(folder))
    print("Definition pack build fixture passed.")
