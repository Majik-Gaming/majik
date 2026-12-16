#!/usr/bin/env python3
"""The branches .github/workflows/merge-rows.yml may push to (#6178).

Reads the answer of `gh api --paginate repos/<repo>/pulls?state=open&base=main` on
standard input (pages as separate JSON arrays, or one array) and prints one branch
name a line: the open pull requests whose branch is in this repository, which are
no draft and carry no "hold" label. A draft is refreshed by the watcher
(tools/pr-shepherd.sh), which checks that its head did not move; a held pull
request is its holder's. Either way this workflow must not push to them.

    tools/merge-rows-branches.py < pulls.json
    tools/merge-rows-branches.py --self-test
"""
import json
import sys

HOLD_LABEL = 'hold'


def pulls(text):
    """Every pull request object in text: JSON arrays one after the other."""
    decoder, pos, found = json.JSONDecoder(), 0, []
    while True:
        while pos < len(text) and text[pos] in ' \t\r\n':
            pos += 1
        if pos >= len(text):
            return found
        value, pos = decoder.raw_decode(text, pos)
        found += value if isinstance(value, list) else [value]


def eligible(pr):
    head, base = pr.get('head') or {}, pr.get('base') or {}
    repo, base_repo = (head.get('repo') or {}).get('full_name'), (base.get('repo') or {}).get('full_name')
    labels = {label.get('name') for label in pr.get('labels') or [] if isinstance(label, dict)}
    ref = head.get('ref')
    return (bool(repo) and repo == base_repo and isinstance(ref, str) and ref != ''
            and not any(ord(c) < 32 or ord(c) == 127 for c in ref)
            and pr.get('state', 'open') == 'open' and pr.get('draft') is False and HOLD_LABEL not in labels)


def branches(text):
    seen = []
    for pr in pulls(text):
        if isinstance(pr, dict) and eligible(pr) and pr['head']['ref'] not in seen:
            seen.append(pr['head']['ref'])
    return seen


def self_test():
    def pr(ref, draft=False, labels=(), fork=False, **more):
        return {'state': 'open', 'draft': draft, 'labels': [{'name': n} for n in labels],
                'head': {'ref': ref, 'repo': {'full_name': 'someone/else' if fork else 'o/r'}},
                'base': {'repo': {'full_name': 'o/r'}}, **more}
    page1 = [pr('plain'), pr('drafty', draft=True), pr('held', labels=['hold']), pr('forked', fork=True)]
    page2 = [pr('other-label', labels=['needs-agent']), pr('both', draft=True, labels=['hold']), pr('plain')]
    cases = [
        ('pages one after the other', json.dumps(page1) + '\n' + json.dumps(page2), ['plain', 'other-label']),
        ('one array', json.dumps(page1 + page2), ['plain', 'other-label']),
        ('nothing', '[]', []),
        ('a draft is not pushed to', json.dumps([pr('d', draft=True)]), []),
        ('a held branch is not pushed to', json.dumps([pr('h', labels=['hold'])]), []),
        ('a fork is not pushed to', json.dumps([pr('f', fork=True)]), []),
        ('a missing draft flag is not "ready"', json.dumps([{'head': {'ref': 'x', 'repo': {'full_name': 'o/r'}}, 'base': {'repo': {'full_name': 'o/r'}}}]), []),
        ('a branch name with a control character is dropped', json.dumps([pr('a\nb')]), []),
        ('a label that only contains hold', json.dumps([pr('hold-auto', labels=['hold-auto'])]), ['hold-auto']),
    ]
    failed = 0
    for what, text, expected in cases:
        got = branches(text)
        print('%s %s' % ('ok  ' if got == expected else 'FAIL', what))
        failed += got != expected
    return 1 if failed else 0


if __name__ == '__main__':
    if sys.argv[1:] == ['--self-test']:
        sys.exit(self_test())
    sys.stdout.reconfigure(newline='\n')
    for name in branches(sys.stdin.read()):
        print(name)
