import { RELEASE_DIRECTORY, newestPlayable, readBeingChecked } from './latest-work.mjs';
import assert from 'node:assert/strict';
import { test } from 'node:test';

test('being checked uses complete added release files from writable same-repository PRs', () => {
  const filename = RELEASE_DIRECTORY + 'batch.txt';
  const diff = names => [
    `diff --git a/${filename} b/${filename}`, 'new file mode 100644', 'index 0000000..1234567',
    '--- /dev/null', `+++ b/${filename}`, '@@ -0,0 +1,' + names.length + ' @@',
    ...names.map(name => '+' + name), '',
  ].join('\n');
  const prs = [
    { number: 1, author: { login: 'writer' }, isCrossRepository: false, changedFiles: 1 },
    { number: 2, author: { login: 'writer' }, isCrossRepository: true, changedFiles: 1 },
    { number: 3, author: { login: 'reader' }, isCrossRepository: false, changedFiles: 1 },
  ];
  const calls = [];
  const run = (_command, args) => {
    calls.push(args);
    const result = args[0] === 'pr' ? prs : args[1].includes('/collaborators?') ? [[
      { login: 'Writer', permissions: { push: true } }, { login: 'reader', permissions: { push: false } },
    ]] : null;
    return { status: 0, stdout: result ? JSON.stringify(result) : diff(['Card A', 'Card A', 'card a', 'Card B', 'Unknown']) };
  };
  const pool = new Set(['Card A', 'Card B']);
  assert.deepEqual(readBeingChecked({ run, pool, playable: new Set(['Card B']) }), ['Card A']);
  assert.equal(calls.length, 3);
  assert.match(calls[2].at(-1), /pulls\/1$/);
});

test('no open PRs needs no permission lookup and an API failure refuses the entire reading', () => {
  let calls = 0;
  const run = () => { calls++; return { status: 0, stdout: '[]' }; };
  assert.deepEqual(readBeingChecked({ run }), []);
  assert.equal(calls, 1);
  assert.throws(() => readBeingChecked({ run: () => ({ status: 1, stderr: 'private details' }) }),
    { message: 'GitHub could not read the open pull requests.' });
});

test('a large pull request is read once and a partial diff omits the whole reading', () => {
  const files = Array.from({ length: 102 }, (_, i) =>
    `diff --git a/file-${i} b/file-${i}\nnew file mode 100644\n`);
  const file = RELEASE_DIRECTORY + 'two words.txt';
  files.push(`diff --git a/${file} b/${file}\nnew file mode 100644\n--- /dev/null\n+++ b/${file}\t\n@@ -0,0 +1 @@\n+Card A\n`);
  const runWith = expected => {
    let requests = 0;
    const run = (_command, args) => {
      if (args[0] === 'pr') return { status: 0, stdout: JSON.stringify([{ number: 1,
        author: { login: 'writer' }, isCrossRepository: false, changedFiles: expected }]) };
      if (args.includes('--slurp')) return { status: 0, stdout: '[[{"login":"writer","permissions":{"push":true}}]]' };
      requests++;
      return { status: 0, stdout: files.join('') };
    };
    const read = () => readBeingChecked({ run, pool: new Set(['Card A']), playable: new Set() });
    if (expected === files.length) assert.deepEqual(read(), ['Card A']);
    else assert.throws(read, /incomplete file reading/);
    assert.equal(requests, 1);
  };
  runWith(files.length);
  runWith(files.length + 1);
});

test('the newest cards are ordered by their records and agree with the change in the count', () => {
  const root = 'Majik.Core/CardData/Records/';
  const git = () => ({ status: 0, stdout: `20\n${root}newer.tsv\n10\n${root}older.tsv\n` });
  const previous = new Set(['Already playable']);
  const current = new Set(['Older', 'Newer', ...previous]);
  assert.deepEqual(newestPlayable(git, 'revision', 'baseline', current, previous), ['Newer', 'Older']);
  assert.throws(() => newestPlayable(git, 'revision', 'baseline', current, new Set(['Lost'])), /both gained and lost/);
});
