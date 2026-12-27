"""Select the C# inputs of a local, filtered test build."""

import collections
import fnmatch
import hashlib
import os
import pathlib
import re
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET


IDENTIFIER = r"[A-Za-z_]\w*"
NAMESPACE = re.compile(r"\bnamespace\s+([\w.]+)\s*([;{])")
TYPE = re.compile(r"\b(?:class|record(?:\s+(?:class|struct))?|struct|interface|enum)\s+(" +
                  IDENTIFIER + r")\b(?=[\s<{(:;])")
BODY = re.compile(r"[{;]")
DELEGATE = re.compile(r"\bdelegate\s+[\w.<>,?\[\] ]+?\s+(" + IDENTIFIER + r")\s*[<(]")
EXTENSION = re.compile(r"\b(" + IDENTIFIER + r")(?:<[^>()]*>)?\s*\(\s*this\s")
MEMBER = re.compile(r"\.\s*(" + IDENTIFIER + r")")
TEST = re.compile(r"\[\s*(?:[\w.]+\.)?\w*(?:Fact|Theory)(?:Attribute)?\b")
TRAIT = re.compile(r'\b(?:Trait|TraitAttribute)\s*\(\s*"Category"\s*,\s*"Guard"\s*\)')
COLLECTION = re.compile(r"[\[,]\s*(?:Xunit\.)?(Collection(?:Definition)?)(?:Attribute)?\s*\(\s*([^,)\n]+)")
XUNIT_TYPE = re.compile(
    r'\b(?:TestFramework|TestCaseOrderer|TestCollectionOrderer|XunitTestCaseDiscoverer|'
    r'DataDiscoverer|TraitDiscoverer)(?:Attribute)?\s*\(\s*"([\w.+]+)"'
)
# A C# 14 extension block: `extension(T value) { public int Member => ...; }`.
EXTENSION_BLOCK = re.compile(r"\bextension\s*(?:<[^>()]*>)?\s*\(")
MEMBER_HEADER = re.compile(r"\b(?:public|internal)\b(.*?)(?=\{|=>|;)", re.S)
DECLARED = re.compile(r"\b(" + IDENTIFIER + r")\s*(?:<[^()]*>)?\s*(?=\(|$)")
ALWAYS = re.compile(r"\[\s*assembly\s*:|\bModuleInitializer(?:Attribute)?\b|\bglobal\s+using\b")
# The corresponding name rule lives in Majik.TestSupport/GuardClasses.cs.
GUARD_NAME = re.compile(
    r"(Guard|Tripwire|Inventory|Ratchet|Ceiling|Baseline|Drift|Audit|Classification|Scan|Parity|AllowList)"
    r"(Unit|Policy|Shape)?Tests?$"
)
SWEEP = re.compile(
    r"\b(?:GetTypes|GetExportedTypes|DefinedTypes|GetExecutingAssembly|GetCallingAssembly|"
    r"EnumerateFiles|GetFiles|EnumerateDirectories|GetDirectories|EnumerateFileSystemEntries|"
    r"GetFileSystemEntries)\b"
)
SOURCE_READ = re.compile(r"\b(?:ReadAll(?:Text|Lines|Bytes)(?:Async)?|ReadLines|OpenRead)\s*\(")
REPOSITORY = re.compile(r'"(?:Majik\.sln|[^"\n]*\.cs)"|\bCallerFilePath\b')
MISSING_TYPE = re.compile(r"\berror CS(?:0246|0234|0305|0400|0103): .*?'([\w.]+)'")
STRING_START = re.compile(r'''//|/\*|'|@\$"|(?:\$+@?|@?)"+''')


class Problem(Exception):
    pass


def code_only(source):
    """Mask comments and literal text, leaving code in interpolation holes and preserving offsets."""
    code = list(source)
    end = len(source)

    def mask(first, last):
        code[first:last] = ["\n" if c == "\n" else " " for c in source[first:last]]

    def scan(pos, close=""):
        if not close:
            while match := STRING_START.search(source, pos):
                pos = literal(match)
            return end
        depth = 0
        while pos < end:
            if depth == 0 and source.startswith(close, pos):
                mask(pos, pos + len(close))
                return pos + len(close)
            match = STRING_START.match(source, pos)
            if match:
                pos = literal(match)
                continue
            if source[pos] == "{":
                depth += 1
            elif source[pos] == "}":
                depth -= 1
            pos += 1
        return pos

    def literal(match):
        start, pos = match.span()
        opening = match.group()
        if opening in ("//", "/*"):
            marker = "\n" if opening == "//" else "*/"
            stop = source.find(marker, pos)
            pos = end if stop < 0 else stop + len(marker)
            mask(start, pos)
            return pos

        quotes = len(opening) - len(opening.rstrip('"'))
        raw = quotes >= 3
        if not raw and quotes == 2:
            mask(start, pos)
            return pos
        delimiter = opening if opening == "'" else '"' * max(1, quotes)
        verbatim = "@" in opening
        braces = opening.count("$")
        hole = "{" * braces
        mask(start, pos)
        while pos < end:
            if not raw and verbatim and source.startswith('""', pos):
                mask(pos, pos + 2)
                pos += 2
            elif not raw and not verbatim and source[pos] == "\\":
                mask(pos, min(pos + 2, end))
                pos += 2
            elif source.startswith(delimiter, pos):
                mask(pos, pos + len(delimiter))
                return pos + len(delimiter)
            elif braces and source.startswith(hole, pos):
                if not raw and source.startswith("{{", pos):
                    mask(pos, pos + 2)
                    pos += 2
                else:
                    mask(pos, pos + braces)
                    pos = scan(pos + braces, "}" * braces)
            else:
                mask(pos, pos + 1)
                pos += 1
        return pos

    scan(0)
    return "".join(code)


def source_paths(project):
    """The SDK's default C# files and explicit C# inputs linked from other folders."""
    folder = project.parent
    paths = set()
    for current, dirs, files in os.walk(folder):
        dirs[:] = [d for d in dirs if not d.startswith(".") and d.lower() not in ("obj", "bin")]
        paths.update(pathlib.Path(current) / f for f in files if f.endswith(".cs"))
    for item in ET.parse(project).iter("Compile"):
        for spec in item.get("Include", "").replace("\\", "/").split(";"):
            if spec.endswith(".cs"):
                if "$(" in spec:
                    raise Problem(f"cannot locate Compile input {spec}; use the whole build")
                paths.update(path for path in folder.glob(spec) if path.is_file())
    return sorted(pathlib.Path(os.path.relpath(path, folder)).as_posix() for path in paths)


def matching_source(pattern, code, source):
    """Match attributes with literal arguments only when their name is actual code."""
    return (match for match in pattern.finditer(source) if code[match.start()].strip())


def collection_key(text):
    return re.sub(r"\s+", "", text)


def test_declarations(code):
    """Count test methods by declaring type, including nested and partial types."""
    opens = {}
    file_namespace = ""
    for found in NAMESPACE.finditer(code):
        if found[2] == ";":
            file_namespace = found[1]
        else:
            opens[found.end() - 1] = (found[1], ".")
    for found in TYPE.finditer(code):
        body = BODY.search(code, found.end())
        if body and body[0] == "{":
            opens[body.start()] = (found[1], "+")
    tests = {found.start() for found in TEST.finditer(code)}
    groups = collections.Counter()
    qualified = f"{file_namespace}." if file_namespace else ""
    stack = []
    active = None
    for offset in sorted(tests | {m.start() for m in re.finditer(r"[{}]", code)}):
        if code[offset] == "{":
            stack.append((qualified, active))
            if offset in opens:
                name, separator = opens[offset]
                if separator == "+":
                    active = qualified + name
                qualified += name + separator
        elif code[offset] == "}":
            if stack:
                qualified, active = stack.pop()
        elif active:
            groups[active] += 1
    return groups


def extension_block_members(code):
    """The names the extension blocks declare, and whether one declares an operator."""
    names, operator = set(), False
    for found in EXTENSION_BLOCK.finditer(code):
        start = code.find("{", found.end())
        if start < 0:
            continue
        depth, end = 0, start
        for brace in re.finditer(r"[{}]", code[start:]):
            depth += 1 if brace[0] == "{" else -1
            if not depth:
                end = start + brace.start()
                break
        for header in MEMBER_HEADER.findall(code[start + 1:end]):
            names.update(DECLARED.findall(header.rstrip()))
            operator = operator or "operator" in header.split()
    return names, operator


class Index:
    def __init__(self, project):
        self.declarations = collections.defaultdict(set)
        self.extensions = collections.defaultdict(set)
        self.collections = collections.defaultdict(set)
        self.classes = collections.defaultdict(set)
        self.guard = set()
        self.sweep = set()
        self.always = set()
        self.mentions = {}
        self.case_counts = collections.Counter()
        for path in source_paths(project):
            source = (project.parent / path).read_text(encoding="utf-8-sig", errors="replace")
            code = code_only(source)
            if ALWAYS.search(code):
                self.always.add(path)
            if next(matching_source(TRAIT, code, source), None):
                self.guard.add(path)
            if SWEEP.search(code) or (SOURCE_READ.search(code) and REPOSITORY.search(source)):
                self.sweep.add(path)
            names = TYPE.findall(code)
            # Most files have no tests. Only walk their braces if they declare one.
            if TEST.search(code):
                tests = test_declarations(code)
                self.case_counts.update(tests)
                for qualified in tests:
                    self.classes[qualified].add(path)
            for name in names + DELEGATE.findall(code):
                self.declarations[name].add(path)
            members, operator = extension_block_members(code)
            if operator:
                self.always.add(path)  # An operator is used without naming it.
            for name in members.union(EXTENSION.findall(code)):
                self.extensions[name].add(path)
            used_collections = set()
            for kind, value in (m.groups() for m in matching_source(COLLECTION, code, source)):
                key = collection_key(value)
                if kind == "CollectionDefinition":
                    self.collections[key].add(path)
                else:
                    used_collections.add(key)
            words = set(re.findall(IDENTIFIER, code))
            # xUnit v2 also resolves framework, orderer and discoverer types by string name.
            words.update(re.split(r"[.+]", m[1])[-1] for m in matching_source(XUNIT_TYPE, code, source))
            self.mentions[path] = words, set(MEMBER.findall(code)), used_collections

    def select(self, globs):
        classes = set()
        for glob in globs:
            found = {
                name for name, paths in self.classes.items()
                if any(fnmatch.fnmatchcase(value, glob)
                       for value in (name, name.replace("+", "."), re.split(r"[.+]", name)[-1], *paths))
            }
            if not found:
                raise Problem(f"no test class matches {glob!r}")
            classes.update(found)
        seeds = set().union(*(self.classes[name] for name in classes))
        for name in sorted(classes):
            paths = self.classes[name]
            if GUARD_NAME.search(name) or paths & self.guard:
                raise Problem(f"{name} is a guard; use the whole build")
        return sorted(classes), seeds

    def collection_files(self, key):
        """The definition a [Collection] names. A name that leads to none, such as a
        constant kept elsewhere, takes every definition: a collection left out runs
        without its fixtures and its serialization, and nothing says so."""
        if found := self.collections.get(key):
            return found
        definitions = set().union(*self.collections.values())
        if any(self.declarations.get(word, set()) & definitions for word in re.findall(IDENTIFIER, key)):
            return set()  # Its type is named, so its file is followed as any other.
        return definitions

    def closure(self, seeds):
        included = set(seeds) | self.always
        pending = list(included)
        while pending:
            words, members, collections_used = self.mentions[pending.pop()]
            dependencies = set()
            for word in words:
                dependencies.update(self.declarations.get(word, ()), self.declarations.get(word + "Attribute", ()))
            for name in members:
                dependencies.update(self.extensions.get(name, ()))
            for key in collections_used:
                dependencies.update(self.collection_files(key))
            pending.extend(dependencies - included)
            included.update(dependencies)
        return included


def run_slot(args, env, capture=False):
    command = [env["MAJIK_FOCUS_BASH"], "tools/test-slot.sh"]
    if args[0] == "test":
        command += ["--full", "focus-build.sh selected test classes"]
    command += ["--", "dotnet", *args]
    if not capture:
        return subprocess.run(command, env=env).returncode, ""
    with subprocess.Popen(command, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                          text=True, errors="replace") as build:
        lines = []
        for line in build.stdout:
            print(line, end="", flush=True)
            lines.append(line)
        return build.wait(), "".join(lines)


def focus(project, globs):
    index = Index(project)
    classes, seeds = index.select(globs)
    files = index.closure(seeds)
    if seeds & index.sweep:
        suspect = ", ".join(sorted(seeds & index.sweep))
        raise Problem(f"selection reads a test assembly or source tree ({suspect}); use the whole build")
    env = dict(os.environ, MAJIK_FOCUS_PROJECT=project.stem, MAJIK_FOCUS_CLASSES=";".join(classes))
    for attempt in range(2):
        omitted = sum(index.case_counts.values()) - sum(index.case_counts[name] for name in classes)
        print(f"focus-build: {len(classes)} class(es), {len(files)}/{len(index.mentions)} C# files, "
              f"{omitted} test declarations left out (theory rows are discovered at runtime)", flush=True)
        if any(any(c in path for c in ";%$@?*") for path in files):
            # MSBuild interprets these characters inside item lists.
            raise Problem("selection contains a path with MSBuild wildcard or escape characters; use the whole build")
        manifest = ";".join(sorted(files))
        key = hashlib.sha256(manifest.encode()).hexdigest()[:16]
        env["MAJIK_FOCUS_KEY"] = key
        intermediate = project.parent / "obj" / "focus" / key
        intermediate.mkdir(parents=True, exist_ok=True)
        with (intermediate / "run.lock").open("a+b") as lock:
            # Keep a second command for this same list from replacing its assembly
            # between build and test. Closing the file releases the operating-system lock.
            try:
                if os.name == "nt":
                    import msvcrt
                    msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
                else:
                    import fcntl
                    fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            except OSError as exc:
                raise Problem("this selection is already building or running in this checkout") from exc
            listing = intermediate / "compile.txt"
            if not listing.exists() or listing.read_text(encoding="utf-8") != manifest:
                listing.write_text(manifest, encoding="utf-8")
            status, output = run_slot(["build", project.as_posix(), "--nologo"], env, capture=True)
            if status == 0:
                return run_tests(project, classes, intermediate, env)
        missing = {m.rsplit(".", 1)[-1] for m in MISSING_TYPE.findall(output)}
        extra = set().union(*(index.declarations.get(name, set()) for name in missing)) - files
        if attempt or not extra:
            print("focus-build: build failed; use the whole build to check the selection", file=sys.stderr)
            return status
        print(f"focus-build: retrying with {', '.join(sorted(extra))}", flush=True)
        files = index.closure(files | extra)


def run_tests(project, classes, intermediate, env):
    with tempfile.TemporaryDirectory(prefix="results-", dir=intermediate) as results_dir:
        filter_ = "Category!=Guard&(" + "|".join(f"FullyQualifiedName~{name}." for name in classes) + ")"
        args = ["test", project.as_posix(), "--no-build", "--nologo", "--filter", filter_,
                "--results-directory", results_dir, "--logger", "trx;LogFileName=focus.trx",
                "--", "RunConfiguration.TreatNoTestsAsError=true"]
        status, _ = run_slot(args, env)
        if status:
            return status
        report = pathlib.Path(results_dir) / "focus.trx"
        if not report.is_file():
            raise Problem("no test results were written")
        data = ET.parse(report)
        names = {test.get("id"): method.get("className")
                 for test in data.findall(".//{*}UnitTest") for method in test.findall("{*}TestMethod")}
        results = data.findall(".//{*}UnitTestResult")
        outcomes = collections.Counter(t.get("outcome") for t in results)
        if outcomes.keys() - {"Passed", "NotExecuted"}:
            raise Problem("the test report has failures or incomplete results")
        ran = {names.get(t.get("testId")) for t in results}
        if missing := set(classes) - ran:
            raise Problem(f"no tests reported for {', '.join(sorted(missing))}")
        if unexpected := ran - set(classes):
            raise Problem(f"{len(unexpected)} unexpected class(es) in the test results")
        print(f"focus-build: {outcomes['Passed']} passed, {outcomes['NotExecuted']} skipped")
    return 0


def main(args):
    if len(args) < 2:
        raise Problem("usage: tools/focus-build.sh <project> <test class or glob>...")
    project = pathlib.Path(args[0])
    if len(project.parts) == 1 and project.suffix != ".csproj":
        project = project / f"{project.name}.csproj"
    if (len(project.parts) != 2 or not re.fullmatch(r"[\w.]+\.Tests[\w.]*", project.stem)
            or project.stem != project.parent.name or not project.is_file()):
        raise Problem(f"{args[0]!r} is not a test project in this checkout")
    return focus(project, args[1:])


if __name__ == "__main__":
    try:
        status = main(sys.argv[1:])
    except KeyboardInterrupt:
        status = 130
    except (Problem, OSError, ValueError, ET.ParseError) as exc:
        print(f"focus-build: {exc}", file=sys.stderr)
        status = 2
    finally:
        print("focus-build: focused run only. Use a whole build and full-check for pull request evidence.", flush=True)
    sys.exit(status)
