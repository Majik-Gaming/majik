import { RELEASE_DIRECTORY, newestPlayable, readBeingChecked } from './latest-work.mjs';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { test } from 'node:test';

/** A repository with one commit on main; `head` commits the files given on top of it (null removes one). */
function repository(t, base) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'latest-work-'));
  t.after(() => fs.rmSync(root, { recursive: true, force: true }));
  const git = (...args) => spawnSync('git', ['-C', root, '-c', 'user.name=Test', '-c', 'user.email=test@majik.invalid',
    '-c', 'core.autocrlf=false', '-c', 'commit.gpgsign=false', ...args], { encoding: 'utf8' });
  const must = (...args) => {
    const result = git(...args);
    assert.equal(result.status, 0, result.stderr);
    return result.stdout.trim();
  };
  const commit = files => {
    for (const [name, text] of Object.entries(files)) {
      const file = path.join(root, name);
      fs.mkdirSync(path.dirname(file), { recursive: true });
      if (text === null) fs.rmSync(file);
      else fs.writeFileSync(file, text);
    }
    must('add', '-A');
    must('commit', '-q', '-m', 'change');
    return must('rev-parse', 'HEAD');
  };
  must('init', '-q');
  const main = commit(base);
  const head = files => {
    must('checkout', '-q', '--detach', main);
    return commit(files);
  };
  return { git, main, head };
}

const pr = (number, headRefOid, more) =>
  ({ number, headRefOid, author: { login: 'writer' }, isCrossRepository: false, ...more });
const answers = (prs, calls = []) => (_command, args) => {
  calls.push(args);
  return { status: 0, stdout: JSON.stringify(args[0] === 'pr' ? prs : [[
    { login: 'Writer', permissions: { push: true } }, { login: 'reader', permissions: { push: false } }]]) };
};
const release = name => RELEASE_DIRECTORY + name;

test('being checked reads each card once from the release files that writable same-repository PRs add', t => {
  const { git, main, head } = repository(t, { [release('old.txt')]: 'Refused again\nPlayable\n', [release('gone.txt')]: 'Deleted\n' });
  const prs = [
    pr(1, head({ [release('a batch.txt')]: "# note\r\nCard A\r\nCard A\r\ncard a\r\nPlayable\r\nUnknown\r\nFiremind's Research\r\n" })),
    pr(2, head({ [release('é.txt')]: 'Card A\nVeyran, Voice of Duality\nLim-Dûl the Necromancer\nFront // Back\nFront' })),
    // Not an added release file: another folder or type, a changed, renamed or deleted one, an empty one.
    pr(3, head({ [release('deep/x.txt')]: 'Card B\n', [release('x.md')]: 'Card B\n', 'other/x.txt': 'Card B\n', [release('empty.txt')]: '',
      [release('old.txt')]: 'Refused again\nPlayable\nCard B\n' })),
    pr(4, head({ [release('old.txt')]: null, [release('new-name.txt')]: 'Refused again\nPlayable\n', [release('gone.txt')]: null })),
    pr(5, head({ [release('fork.txt')]: 'Card B\n' }), { isCrossRepository: true }),
    pr(6, head({ [release('reader.txt')]: 'Card B\n' }), { author: { login: 'reader' } }),
  ];
  const calls = [];
  const fetched = [];
  const names = ['Card A', 'Card B', "Firemind's Research", 'Front // Back', 'Lim-Dûl the Necromancer', 'Veyran, Voice of Duality'];
  const read = readBeingChecked({ run: answers(prs, calls), git, main, fetch: (...heads) => fetched.push(...heads),
    pool: new Set([...names, 'Playable', 'Refused again', 'Deleted']), playable: new Set(['Playable']) });
  assert.deepEqual(read, names.filter(name => name !== 'Card B'));
  assert.equal(calls.length, 2, 'two calls however many pull requests are open');
  assert.deepEqual(fetched, prs.slice(0, 4).map(row => row.headRefOid), 'nothing of a fork or a reader is fetched');
});

test('a pull request too large for GitHub to show its diff is read like any other', t => {
  const { git, main, head } = repository(t, { 'readme.txt': 'x' });
  const many = Object.fromEntries(Array.from({ length: 301 }, (_, i) => [`records/${i}.tsv`, `${i}\n`]));
  const large = head({ ...many, [release('large.txt')]: 'Card A\n' });
  assert.deepEqual(readBeingChecked({ run: answers([pr(1, large)]), git, main, fetch() {} }), ['Card A']);
});

test('no open PRs needs no permission lookup and an API failure refuses the entire reading', () => {
  let calls = 0;
  const run = () => { calls++; return { status: 0, stdout: '[]' }; };
  assert.deepEqual(readBeingChecked({ run }), []);
  assert.equal(calls, 1);
  assert.throws(() => readBeingChecked({ run: () => ({ status: 1, stderr: 'private details' }) }),
    { message: 'GitHub could not read the open pull requests.' });
});

test('a head that cannot be fetched, read or named omits the whole reading', t => {
  const { git, main, head } = repository(t, { 'readme.txt': 'x' });
  const good = head({ [release('good.txt')]: 'Card A\n' });
  const read = (oid, fetch = () => {}) => () => readBeingChecked({ run: answers([pr(1, good), pr(2, oid)]), git, main, fetch });
  assert.throws(read(good, () => { throw new Error('not fetched'); }), /not fetched/);
  assert.throws(read('f'.repeat(40)), /could not be read/);
  assert.throws(read('--output=x'), /no head commit/);
});

test('the newest cards are ordered by their records, on a day with a loss too', () => {
  const root = 'Majik.Core/CardData/Records/';
  const git = () => ({ status: 0, stdout: `20\n${root}newer.tsv\n10\n${root}older.tsv\n` });
  const previous = new Set(['Already playable']);
  const current = new Set(['Older', 'Newer', ...previous]);
  assert.deepEqual(newestPlayable(git, 'revision', 'baseline', current, previous), ['Newer', 'Older']);
  // A card refused since does not hide the others.
  assert.deepEqual(newestPlayable(git, 'revision', 'baseline', current, new Set([...previous, 'Lost'])), ['Newer', 'Older']);
});
