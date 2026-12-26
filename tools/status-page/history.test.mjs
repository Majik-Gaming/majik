// Tests of the readings behind the progress graphs, against a throwaway repository:
//   tools/test-slot.sh --light -- node --test tools/status-page/history.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { format } from './commander-progress.mjs';
import { deckCounts, historyFile, parseHistory, readCatalogHistory, readDeckHistory } from './history.mjs';
import { figures as progress } from './test-stubs.mjs';

const header = ['date', 'commit', 'cards playable done', 'cards playable total', 'lines done',
  'cards holding a node reading on one card only done'];
const line = (date, playable, { total = '32000', counted = '900', commit = 'abcdef123', lines = '5' } = {}) =>
  [date, commit, String(playable), total, lines, counted];
const file = (...lines) => [header, ...lines].map(fields => fields.join('\t')).join('\n') + '\n';

/** A repository with branches written one commit at a time, each at its own time. */
function repository(t) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'status-history-'));
  t.after(() => fs.rmSync(root, { recursive: true, force: true, maxRetries: 3 }));
  const run = (args, input, date) => execFileSync('git', ['-C', root, '-c', 'user.name=t', '-c', 'user.email=t@invalid',
    '-c', 'commit.gpgsign=false', '-c', 'core.autocrlf=false', ...args],
    { encoding: 'utf8', input, env: { ...process.env, ...date && { GIT_AUTHOR_DATE: date, GIT_COMMITTER_DATE: date } } }).trim();
  run(['init', '-q', '-b', 'main']);
  run(['commit', '-q', '--allow-empty', '-m', 'measured']);
  const head = run(['rev-parse', 'HEAD']);
  const tips = {};
  const commit = (branch, name, text, date) => {
    const tree = text === null ? run(['mktree'], '')
      : run(['mktree'], `100644 blob ${run(['hash-object', '-w', '--stdin'], text)}\t${name}\n`);
    tips[branch] = run(['commit-tree', tree, '-m', 'data', ...tips[branch] ? ['-p', tips[branch]] : []], '', date);
    run(['update-ref', `refs/heads/${branch}`, tips[branch]]);
  };
  const git = (...args) => spawnSync('git', ['-C', root, ...args], { encoding: 'utf8' });
  return { head, commit, git };
}

const times = readings => readings.map(r => new Date(r.time).toISOString());

test('a line without the newer counts is older counting and is not progress', () => {
  const rows = parseHistory(file(line('2026-12-09', 824, { counted: '' }), line('2026-12-10', 1592)));
  assert.deepEqual(rows.map(r => r.playable), [1592]);
});

test('the lines column is not read, so its changes of meaning change nothing', () => {
  const rows = lines => parseHistory(file(line('2027-01-01', 100, { lines })));
  assert.deepEqual(rows('15225'), rows('not a number'));
});

test('malformed lines are left out and a malformed file is refused without quoting it', () => {
  const bad = [
    line('yesterday', 1), line('2027-01-01', -1), line('2027-01-01', '1e3'), line('2027-01-01', 40_000),
    line('2027-01-01', 1, { total: '0' }), line('2027-01-01', 1, { total: '99999999' }),
    line('2027-01-01', 1, { commit: '<script>' }), [...line('2027-01-01', 1), 'extra'], ['2027-01-01'],
  ];
  assert.deepEqual(parseHistory(file(...bad, line('2027-01-02', 2))).map(r => r.playable), [2]);
  for (const text of ['', 'secret\tdata\n1\t2\n', file().replace('commit', 'date'), 'x'.repeat(5 * 1024 * 1024)])
    assert.throws(() => parseHistory(text), error => !error.message.includes('secret'));
});

test('a reading has the time of the commit that first held its line', t => {
  const { commit, git } = repository(t);
  const first = line('2027-01-01', 100);
  const second = line('2027-01-02', 200);
  commit('metrics', historyFile, file(first), '2027-01-01T12:00:00Z');
  // A commit that takes the file away is skipped, and a rewrite of old lines keeps their times.
  commit('metrics', historyFile, null, '2027-01-01T13:00:00Z');
  commit('metrics', historyFile, file(first), '2027-01-01T14:00:00Z');
  commit('metrics', historyFile, file(first, second).replace('lines done', 'lines'), '2027-01-02T11:00:00Z');
  const readings = readCatalogHistory({ git, ref: 'metrics', now: Date.parse('2027-02-01') });
  assert.deepEqual(times(readings), ['2027-01-01T12:00:00.000Z', '2027-01-02T11:00:00.000Z']);
  assert.deepEqual(readings.map(r => [r.playable, r.total]), [[100, 32000], [200, 32000]]);
});

test('a missing branch and a bad newest file are refused; a bad older one is passed over', t => {
  const { commit, git } = repository(t);
  const read = () => readCatalogHistory({ git, ref: 'metrics', now: Date.parse('2027-02-01') });
  assert.throws(read);
  commit('metrics', historyFile, 'garbage\n', '2027-01-01T12:00:00Z');
  assert.throws(read);
  commit('metrics', historyFile, file(line('2027-01-02', 200)), '2027-01-02T12:00:00Z');
  assert.equal(read().length, 1);
  // A file with its columns and no usable line is no history either: the page warns and leaves the graphs out.
  commit('metrics', historyFile, file(line('2027-01-03', 'many')), '2027-01-03T12:00:00Z');
  assert.throws(read, /no line that can be read/);
});

const figures = (head, fewer) => {
  const next = progress();
  next.priority.revision = next.other.revision = head;
  next.priority.measured = next.other.measured = '2026-12-22T05:00Z';
  for (const seats of ['twoSeats', 'fourSeats']) next.other.decks[0][seats].refusedCards -= fewer;
  return next;
};

test('deck readings count finished decks and cards missing, and leave out what fails the check', t => {
  const { head, commit, git } = repository(t);
  const name = 'commander-progress.json';
  commit('data', name, format(figures(head, 0)), '2026-12-22T06:00:00Z');
  commit('data', name, '{"other":"Secret Card"}\n', '2026-12-22T07:00:00Z');
  commit('data', name, format(figures('0'.repeat(40), 1)), '2026-12-22T08:00:00Z');
  commit('data', name, format(figures(head, 2)), '2026-12-22T09:00:00Z');
  const readings = readDeckHistory({ git, ref: 'data', checkedIn: progress(), mainRef: 'main', now: Date.parse('2027-01-01') });
  assert.deepEqual(times(readings), ['2026-12-22T06:00:00.000Z', '2026-12-22T09:00:00.000Z']);
  const before = deckCounts(figures(head, 0));
  assert.equal(before.decks, 40);
  assert.equal(readings[1].missing, before.missing - 2);
});

test('many deck readings are thinned to the last of each day', t => {
  const { head, commit, git } = repository(t);
  for (let i = 0; i < 62; i++) {
    const day = i < 31 ? 22 : 23;
    commit('data', 'commander-progress.json', format(figures(head, i % 3)),
      `2026-12-${day}T${String(6 + Math.floor((i % 31) / 4)).padStart(2, '0')}:${String(((i % 31) % 4) * 10).padStart(2, '0')}:00Z`);
  }
  const readings = readDeckHistory({ git, ref: 'data', checkedIn: progress(), mainRef: 'main', now: Date.parse('2027-01-01') });
  assert.deepEqual(times(readings), ['2026-12-22T13:20:00.000Z', '2026-12-23T13:20:00.000Z']);
});

test('an admitted deck first counts as finished in the publication with its full games', t => {
  const { head, commit, git } = repository(t);
  const admitted = figures(head, 0);
  for (const deck of admitted.priority.decks) deck.twoSeats = deck.fourSeats = { refusedCards: 0, deckProblems: 0 };
  admitted.priority.games = { outcome: 'Verified', observedGames: 18 };
  const [deck] = admitted.other.decks;
  deck.twoSeats = deck.fourSeats = { refusedCards: 0, deckProblems: 0 };
  commit('data', 'commander-progress.json', format(admitted), '2026-12-22T06:00:00Z');
  const verified = { ...admitted, verifiedDecks: [{ deck: deck.name, revision: head }] };
  commit('data', 'commander-progress.json', format(verified), '2026-12-22T07:00:00Z');
  const readings = readDeckHistory({ git, ref: 'data', checkedIn: verified, mainRef: 'main', now: Date.parse('2027-01-01') });
  assert.deepEqual(readings.map(reading => reading.finished), [4, 5]);
  assert.equal(readings[0].missing, readings[1].missing);
});
