import { RELEASE_DIRECTORY, readBeingChecked } from './latest-work.mjs';
import assert from 'node:assert/strict';
import { test } from 'node:test';

test('being checked uses complete added release files from writable same-repository PRs', () => {
  const files = names => [{
    filename: RELEASE_DIRECTORY + 'batch.txt', status: 'added', additions: names.length, deletions: 0,
    patch: '@@ -0,0 +1,' + names.length + ' @@\n' + names.map(name => '+' + name).join('\n'),
  }];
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
    ]] : files(['Card A', 'Card A', 'card a', 'Card B', 'Unknown']);
    return { status: 0, stdout: JSON.stringify(result) };
  };
  const pool = new Set(['Card A', 'Card B']);
  assert.deepEqual(readBeingChecked({ run, pool, playable: new Set(['Card B']) }), ['Card A']);
  assert.equal(calls.length, 3);
  assert.match(calls[2][1], /pulls\/1\/files/);
});

test('no open PRs needs no permission lookup and an API failure refuses the entire reading', () => {
  let calls = 0;
  const run = () => { calls++; return { status: 0, stdout: '[]' }; };
  assert.deepEqual(readBeingChecked({ run }), []);
  assert.equal(calls, 1);
  assert.throws(() => readBeingChecked({ run: () => ({ status: 1, stderr: 'private details' }) }),
    { message: 'GitHub could not read the open pull requests.' });
});
