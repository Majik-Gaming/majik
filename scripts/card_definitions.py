"""Identity and example lookup for compiled and packed card definitions."""
import json
import re
import subprocess
import sys
from typing import NamedTuple

DEFINED = "Majik.Core/CardData/Defined/"
GENERATED = DEFINED + "Generated/"
DATA_SUFFIX = ".def.json"
FORM_PATH = "Majik.Core/CardText/DefinitionOutput.cs"
FORM_PATTERN = rb"ActiveForm = DefinitionForm\.(CSharp|Data)"
DATA_PATH = re.compile(re.escape(GENERATED) + r"[^/]+\.def\.json")
DEFINED_PATH = re.compile(rf"(?:{re.escape(DEFINED)}(?:[^/]+/)*[^/]+\.cs|{DATA_PATH.pattern})")
IDENT = r"[A-Za-z_][A-Za-z0-9_]*"
CARD_NAME_RE = re.compile(r'(?:\bconst\s+string\s+CardName\s*=\s*|\[CardName\(\s*)"((?:[^"\\\n]|\\.)*)"')
NAMED_BY_RE = re.compile(rf"\[CardName\(\s*({IDENT})\s*[,)]")
CONST_RE = re.compile(rf'\bconst\s+string\s+({IDENT})\s*=\s*"((?:[^"\\\n]|\\.)*)"')
# Members of a data file that hold prose or a name, never the tag of a record.
FREE_TEXT = frozenset(("name", "text", "description", "printedReference"))


class Definition(NamedTuple):
    class_key: str
    names: frozenset
    faces: tuple
    tags: frozenset
    source: "str | None" = None

    def uses_example(self, example):
        # C# names a type in more ways than "new X(": a static member, an initialiser.
        if self.source is not None:
            return re.search(rf"\b{re.escape(example)}\b", self.source) is not None
        # DefinitionSchema.Tag(slot, type) may omit the slot prefix.
        parts = example.split(".")
        return any(".".join(parts[i:]) in self.tags for i in range(len(parts)))


def code_names(text, *, attributed=False):
    """C# declarations use a literal name or a const referenced by [CardName(...)]."""
    consts = dict(CONST_RE.findall(text))
    literals = CARD_NAME_RE.finditer(text)
    names = [match[1] for match in literals if not attributed or match[0].startswith("[CardName")]
    names += [consts[i] for i in NAMED_BY_RE.findall(text) if i in consts]
    return {re.sub(r"\\(.)", r"\1", name) for name in names}


def class_key(path):
    filename = path.rsplit("/", 1)[-1]
    return filename[:-len(DATA_SUFFIX)] if DATA_PATH.fullmatch(path) else filename[:-len(".cs")]


def compiled_path(path):
    return path[:-len(DATA_SUFFIX)] + ".cs" if DATA_PATH.fullmatch(path) else path


def misplaced(path):
    """A data file the definition pack does not take (Majik.DefinitionPack.csproj): it is in no build, so its
    card would be gone without a word. C# in a folder below is compiled; data there is not."""
    lower = path.lower()
    looks_like_data = (path.startswith("Majik.Core/CardData/") and lower.endswith(DATA_SUFFIX)
                       or path.startswith(DEFINED) and lower.endswith(".json"))
    return looks_like_data and not DATA_PATH.fullmatch(path)


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"duplicate JSON member {key!r}")
        result[key] = value
    return result


def reject_constant(value):
    raise ValueError(f"{value} is not JSON")


def required_name(value):
    if (not isinstance(value, str) or not value.strip()
            or any(ord(c) < 32 or 0xD800 <= ord(c) <= 0xDFFF for c in value)):
        raise ValueError("expected a nonempty card name on one line")
    return value


def parse(path, source, *, examples=False):
    """Read the DefinitionText envelope or retain the existing C# name discovery."""
    key = class_key(path)
    if not DATA_PATH.fullmatch(path):
        return Definition(key, frozenset(code_names(source)), (), frozenset(), source if examples else None)

    tags = set()

    def read_object(pairs):
        obj = unique_object(pairs)
        if examples:
            # "$type", and any record without members, which is a bare string in its slot or list.
            for member, value in obj.items():
                if member not in FREE_TEXT:
                    tags.update(v for v in (value if isinstance(value, list) else (value,)) if isinstance(v, str))
        return obj

    try:
        if isinstance(source, bytes):
            source = source.decode("utf-8")
        doc = json.loads(source, object_pairs_hook=read_object, parse_constant=reject_constant)
        if not isinstance(doc, dict) or tuple(doc) != ("version", "classKey", "name", "definition"):
            raise ValueError("expected version, classKey, name and definition in the DefinitionText envelope")
        if type(doc["version"]) is not int or doc["version"] != 1:
            raise ValueError("expected definition format version 1")
        if doc["classKey"] != key:
            raise ValueError(f"classKey {doc['classKey']!r} does not match filename {key!r}")
        name = required_name(doc["name"])
        definition = doc["definition"]
        if definition.get("name", name) != name:
            raise ValueError("definition name does not match its envelope")
        faces = definition["faces"]
        if not isinstance(faces, list) or not faces:
            raise ValueError("expected at least one definition face")
        # DefinitionCardName fields equal to the envelope name are omitted by the writer.
        face_names = tuple(required_name(face["printed"].get("name", name)) for face in faces)
    except (ValueError, AttributeError, KeyError, TypeError, RecursionError) as error:
        raise ValueError(f"{path}: invalid definition data ({error})") from None
    return Definition(key, frozenset((name,)), face_names, frozenset(tags))


def read_source(root, path):
    """A missing file is a deletion. A packed file with unreadable bytes is an error."""
    try:
        file = root / path
        if file.is_symlink():
            raise ValueError(f"{path}: expected a regular definition file")
        return file.read_bytes()
    except FileNotFoundError:
        return None
    except OSError as error:
        raise ValueError(f"{path}: could not read definition data ({error.strerror})") from None


def tree_blobs(repo, tree, paths):
    """Read known paths in a revision with one Git process, including a tree written from the index."""
    if not paths:
        return
    requests = b"".join(tree.encode("ascii") + b":" + path.encode("utf-8") + b"\0" for path in paths)
    raw = subprocess.run(["git", "-C", repo, "cat-file", "-Z", "--batch"], input=requests,
                         stdout=subprocess.PIPE, check=True).stdout
    offset = 0
    for path in paths:
        end = raw.index(b"\0", offset)
        header = raw[offset:end].split()
        if len(header) != 3 or header[1] != b"blob":
            raise ValueError(f"{path}: could not read definition blob in {tree}")
        size = int(header[2])
        offset = end + 1 + size + 1
        yield path, raw[end + 1:offset - 1]


def active_form(repo, tree):
    paths = subprocess.check_output(["git", "-C", repo, "ls-tree", "--name-only", tree, "--", FORM_PATH])
    if not paths:
        return "CSharp"  # Branches predating the alternate writer.
    _, source = next(tree_blobs(repo, tree, [FORM_PATH]))
    forms = re.findall(FORM_PATTERN, source)
    if len(forms) != 1:
        raise ValueError(f"{FORM_PATH}: could not identify the active definition form in {tree}")
    return forms[0].decode("ascii")


def outside_data_form(repo, tree):
    files = subprocess.check_output(["git", "-C", repo, "ls-tree", "-r", "-z", "--name-only", tree, "--", GENERATED])
    return [path for path in files.decode("utf-8").split("\0") if path and not DATA_PATH.fullmatch(path)]


def require_data_paths(repo, tree):
    for path in outside_data_form(repo, tree):
        raise ValueError(f"{path}: the data revision {tree} still has a file outside the active definition form")


def has_definition(repo, tree, name):
    names = {name, name.split(" // ", 1)[0]}
    needles = names | {json.dumps(n, ensure_ascii=False)[1:-1] for n in names}
    args = [part for needle in sorted(needles) for part in ("-e", needle)]
    grep = subprocess.run(["git", "-C", repo, "grep", "-l", "-z", "-F", *args, tree, "--",
                           "Majik.Core/*.cs", f"{GENERATED}*{DATA_SUFFIX}"], stdout=subprocess.PIPE)
    if grep.returncode not in (0, 1):
        raise ValueError(f"could not search definitions in {tree}")
    paths = [entry.decode("utf-8").split(":", 1)[1] for entry in grep.stdout.split(b"\0") if entry]
    for path, source in tree_blobs(repo, tree, paths):
        if misplaced(path):
            raise ValueError(f"{path}: data definitions must be directly under {GENERATED}")
        if DATA_PATH.fullmatch(path):
            card = parse(path, source)
            if names.intersection((*card.names, *card.faces[:1])):
                return True
        else:
            declared = code_names(source.decode("utf-8"), attributed=True)
            if names.intersection(declared | {n.split(" // ", 1)[0] for n in declared}):
                return True
    return False


if __name__ == "__main__":
    try:
        command, repo, tree, value = sys.argv[1:]
        if command == "has-definition":
            sys.exit(not has_definition(repo, tree, value))
        if command == "same-form":
            actual = active_form(repo, tree)
            if actual != active_form(repo, value):
                sys.exit(1)
            if actual == "Data":
                require_data_paths(repo, value)
                # Merged with the switch by hand: the branch still has definitions to carry over.
                sys.exit(1 if outside_data_form(repo, tree) else 0)
            sys.exit(0)
        raise ValueError(f"unknown definition query {command}")
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        print(f"card_definitions: {error}", file=sys.stderr)
        sys.exit(2)
