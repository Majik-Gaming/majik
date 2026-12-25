#!/usr/bin/env python3
"""Proves that a head is the merge workflow's own table merge of main on top of an
approved head, so that tools/pr-shepherd.sh may carry the approval over to it.

The proof is the content, never a name: author and committer can be forged. The
head must have exactly two parents, the approved head first and a commit of main
second; merging the two again here, with this checkout's row driver and the
attributes of that main commit, must give the head's tree; the only paths git could
not merge as text must be generated row tables; no row of a table may have changed on
both sides, not even to the same text (the driver takes the lower of two counts, which
is a decision and no merge); and the main brought in must not change the driver, the
merge workflow or the watcher.

The objects are read in a bare repository of its own (DIR/carry.git), with no
user or system git configuration for the merges. Head and main are fetched from
--url; --alternate names an object folder to borrow from, so that a fetch is small
(an object is its own hash, wherever it is read from).

    pr-shepherd-carry.py --url URL --dir DIR --approved SHA --head SHA [--alternate OBJECTS]

Prints "CARRY <main sha> <commit time of the approved head>" and exits 0, or
"NO <why>" and exits 1. Anything that cannot be read is NO.
"""

import argparse
import fnmatch
import importlib.util
import os
import re
import subprocess
import sys
import tempfile

SCRIPTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'scripts')
DRIVER = os.path.join(SCRIPTS, 'merge-rows.py')
FACTS = 'Majik.Core/CardData/Catalog/Facts'
# A main commit that changes one of these needs a new review: they decide what a
# table merge is, and who accepts it.
GUARDED = (
    '.gitattributes', '*/.gitattributes',
    '.github/workflows/merge-rows.yml',
    'tools/merge-rows-branches.py',
    'tools/pr-refresh.sh',
    'tools/pr-shepherd*',
    'scripts/merge-rows.py',
    'scripts/card_records.py',
    'scripts/generated-tables.tsv',
)
FETCH_TIMEOUT = 120
MERGE_TIMEOUT = 300


class No(Exception):
    pass


class Repo:
    def __init__(self, folder):
        self.path = os.path.abspath(os.path.join(folder, 'carry.git'))
        empty = os.path.join(self.path, 'no-config')
        if not os.path.isfile(os.path.join(self.path, 'HEAD')):
            self.run(['init', '--quiet', '--bare', self.path], repo=False)
        with open(empty, 'w'):
            pass
        # For everything but the fetch: what this machine has configured (drivers,
        # attributes, replace refs, merge settings) takes no part in the proof.
        self.isolated = {k: v for k, v in os.environ.items() if not k.startswith('GIT_')}
        self.isolated.update(GIT_CONFIG_NOSYSTEM='1', GIT_CONFIG_GLOBAL=empty, GIT_ATTR_NOSYSTEM='1',
                             GIT_NO_REPLACE_OBJECTS='1', XDG_CONFIG_HOME=self.path,
                             MAJIK_PYTHON=sys.executable, MAJIK_ROWS=os.path.abspath(DRIVER))
        self.attributes_file = empty

    def run(self, args, repo=True, fetch=False, ok=(0,), timeout=MERGE_TIMEOUT):
        """git's standard output as bytes, and its status; No for a status not in ok."""
        command = ['git']
        if repo:
            command += ['--git-dir', self.path]
        if not fetch and repo:
            command += ['-c', 'core.attributesFile=' + self.attributes_file, '-c', 'core.quotePath=false']
        env = self.isolated if repo else None
        if fetch:
            # Nobody is there to answer a question.
            env = dict(os.environ, GIT_TERMINAL_PROMPT='0', GCM_INTERACTIVE='never')
        # Files, no pipes: git's own children keep a pipe open after git is killed, and
        # the wait for its end would outlast the time limit, and hold up the watcher.
        with tempfile.TemporaryFile() as out, tempfile.TemporaryFile() as err:
            try:
                done = subprocess.run(command + args, env=env, stdin=subprocess.DEVNULL,
                                      stdout=out, stderr=err, timeout=timeout)
            except (OSError, subprocess.TimeoutExpired) as error:
                raise No('git %s could not run (%s)' % (args[0], type(error).__name__))
            out.seek(0)
            err.seek(0)
            if done.returncode not in ok:
                said = err.read().decode('utf-8', 'replace').strip().splitlines()
                raise No('git %s failed: %s' % (args[0] if args[0] != '-c' else 'merge', said[-1] if said else done.returncode))
            return out.read(), done.returncode

    def text(self, args, **more):
        return self.run(args, **more)[0].decode('utf-8', 'replace')


def names(out):
    return [p for p in out.decode('utf-8', 'surrogateescape').split('\0') if p]


def families(paths):
    """The catalog families whose facts are among the paths (tools/pr-refresh.sh, fact_families)."""
    found = set()
    for path in paths:
        match = re.search(r'/(?:family-([a-z0-9-]+)|partition-([a-z0-9-]+)--[0-9a-f]+)\.tsv$', path)
        if match:
            found.add(match[1] or match[2])
    return found


def rows_changed_twice(repo, paths, base, ours, theirs):
    """The tables among the paths in which one row (by its key) differs from the base on
    both sides. A table that is missing on a side counts too."""
    spec = importlib.util.spec_from_file_location('merge_rows', DRIVER)
    driver = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(driver)
    found = []
    for path in sorted(paths):
        table = driver.table_of(path)
        if table is None:
            continue
        sides = []
        for commit in (base, ours, theirs):
            blob, status = repo.run(['cat-file', 'blob', '%s:%s' % (commit, path)], ok=(0, 128))
            sides.append(None if status else driver.keyed(driver.split(blob.decode('utf-8')), table[0]))
        if None in sides:
            found.append(path)
            continue
        was, mine, yours = sides
        if any(mine.get(key) != was.get(key) != yours.get(key) for key in {**was, **mine, **yours}):
            found.append(path)
    return found


def prove(url, folder, approved, head, alternate, fetch_timeout):
    for sha in (approved, head):
        if not re.fullmatch(r'[0-9a-f]{40}', sha):
            raise No('not a full commit sha: %r' % sha)
    if not os.path.isfile(DRIVER):
        raise No('the row driver is not beside the watcher')
    os.makedirs(folder, exist_ok=True)
    repo = Repo(folder)
    if alternate and os.path.isdir(alternate):
        os.makedirs(os.path.join(repo.path, 'objects', 'info'), exist_ok=True)
        with open(os.path.join(repo.path, 'objects', 'info', 'alternates'), 'w', newline='\n') as f:
            f.write(os.path.abspath(alternate).replace('\\', '/') + '\n')

    # A main left by an earlier call must never answer for this one.
    repo.run(['update-ref', '-d', 'refs/carry/main'])
    # One call to GitHub for both.
    repo.run(['fetch', '--quiet', '--no-tags', url, '+refs/heads/main:refs/carry/main', head], fetch=True, timeout=fetch_timeout)

    line = repo.text(['rev-list', '--parents', '-n', '1', head]).split()
    if len(line) != 3 or line[0] != head:
        raise No('the head is not a merge of two commits')
    first, second = line[1], line[2]
    if first != approved:
        raise No('the approved head is not the first parent of the head: exactly one merge on top of it is carried')
    if repo.run(['merge-base', '--is-ancestor', second, 'refs/carry/main'], ok=(0, 1))[1] != 0:
        raise No('the second parent %s is not a commit of main' % second[:7])

    bases = repo.text(['merge-base', '--all', first, second]).split()
    if len(bases) != 1:
        raise No('the two parents have %d merge bases, not one' % len(bases))
    base = bases[0]
    theirs = set(names(repo.run(['diff', '--name-only', '--no-renames', '-z', base, second])[0]))
    ours = set(names(repo.run(['diff', '--name-only', '--no-renames', '-z', base, first])[0]))
    guarded = sorted(p for p in theirs if any(fnmatch.fnmatchcase(p, g) for g in GUARDED))
    if guarded:
        raise No('the main it merged changes %s' % ', '.join(guarded[:3]))
    facts = [p for p in ours if p.startswith(FACTS + '/')], [p for p in theirs if p.startswith(FACTS + '/')]
    both = families(facts[0]) & families(facts[1])
    if both:
        raise No('both sides changed the catalog facts of %s' % ', '.join(sorted(both)[:3]))

    # The attributes are main's, as in the workflow's checkout: never the branch's.
    os.makedirs(os.path.join(repo.path, 'info'), exist_ok=True)
    with open(os.path.join(repo.path, 'info', 'attributes'), 'wb') as f:
        f.write(repo.run(['cat-file', 'blob', second + ':.gitattributes'])[0])

    out, status = repo.run(['-c', 'merge.majik-rows.driver=git merge-file %A %O %B', 'merge-tree',
                            '--write-tree', '--name-only', '--no-messages', '-z', first, second], ok=(0, 1))
    if status == 0:
        raise No('the two parents merge without a conflict: the merge workflow makes no such merge')
    conflicted = names(out)[1:]  # the first is the tree
    if not conflicted:
        raise No('git named no conflicted path')
    attributes = repo.run(['check-attr', '-z', 'merge', '--'] + conflicted)[0]
    fields = attributes.decode('utf-8', 'surrogateescape').split('\0')
    tables = {fields[i] for i in range(0, len(fields) - 2, 3) if fields[i + 2] == 'majik-rows'}
    outside = [p for p in conflicted if p not in tables]
    if outside:
        raise No('conflicts outside the generated tables: %s' % ', '.join(outside[:3]))
    twice = rows_changed_twice(repo, ours & theirs, base, first, second)
    if twice:
        raise No('both sides changed one row of %s' % ', '.join(twice[:3]))

    out, status = repo.run(['-c', 'merge.majik-rows.driver="$MAJIK_PYTHON" -I "$MAJIK_ROWS" %O %A %B %P', 'merge-tree',
                            '--write-tree', '--no-messages', first, second], ok=(0, 1))
    if status != 0:
        raise No('the row merge does not resolve every conflict')
    merged = out.decode('ascii', 'replace').split()
    tree = repo.text(['rev-parse', '--verify', head + '^{tree}']).strip()
    if not merged or merged[0] != tree:
        raise No('merging the parents again gives another tree than the head has')
    when = repo.text(['show', '-s', '--format=%ct', first]).strip()
    if not when.isdigit():
        raise No('the commit time of the approved head could not be read')
    return 'CARRY %s %s' % (second, when)


def main():
    parser = argparse.ArgumentParser()
    for name in ('url', 'dir', 'approved', 'head'):
        parser.add_argument('--' + name, required=True)
    parser.add_argument('--alternate', default='')
    parser.add_argument('--fetch-timeout', type=int, default=FETCH_TIMEOUT)
    args = parser.parse_args()
    try:
        print(prove(args.url, args.dir, args.approved, args.head, args.alternate, args.fetch_timeout))
        return 0
    except No as why:
        print('NO %s' % re.sub(r'[\x00-\x1f]+', ' ', str(why))[:300])
    except Exception as error:  # unknown is no
        print('NO the proof failed: %s' % type(error).__name__)
    return 1


if __name__ == '__main__':
    # A path may hold any character; the reader's encoding is this machine's.
    sys.stdout.reconfigure(newline='\n', encoding='ascii', errors='backslashreplace')
    sys.exit(main())
