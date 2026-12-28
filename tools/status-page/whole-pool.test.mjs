
import test from 'node:test';
import assert from 'node:assert/strict';
import { reconcileHistory, releaseHeading } from './card-verdicts.mjs';
import { groupDays } from './completed-days.mjs';
import { readChecking, readPublishedWork } from './latest-work.mjs';
import { renderChecking } from './render-work.mjs';

const day = '2026-12-28';
const now = Date.parse(day + 'T05:00:01Z');
const entry = (time, gains = [], losses = []) => ({ time, gains, losses });

test('record losses, zero-card changes, and an edition change reconcile to the daily totals', () => {
  const changes = [
    { time: now, before: ['Retired'], after: ['New edition'], full: true },
    { time: now - 1, before: [], after: [] },
    { time: now - 2, before: ['Reopened'], after: [] },
  ];
  const result = reconcileHistory(changes, new Set(['New edition']));
  assert.deepEqual(result.map(({ gains, losses }) => [gains, losses]),
    [[['New edition'], ['Retired']], [[], []], [[], ['Reopened']]]);
  const [today, yesterday] = groupDays(result, now, 'UTC');
  assert.equal(today.net, -1);
  assert.equal(today.other.length, 1);
  assert.equal(yesterday.net, 0);
  assert.throws(() => reconcileHistory([{ ...changes[0], after: ['Wrong'] }], new Set()), /disagree/);
});

test('midnight changes the grouping and preserves the sums, including empty days', () => {
  const entries = [entry(now, ['After']), entry(now - 2000, ['Before'])];
  const utc = groupDays(entries, now, 'UTC');
  const ny = groupDays(entries, now, 'America/New_York');
  assert.equal(utc[0].date, day);
  assert.equal(ny[0].date, day);
  assert.deepEqual(utc.slice(0, 3).map(d => d.net), [2, 0, 0]);
  assert.deepEqual(ny.slice(0, 3).map(d => d.net), [1, 1, 0]);
  assert.equal(ny.length, 7);
});

test('open work has a unique total, skips forks and refuses a failed read', () => {
  const pr = (number, isCrossRepository = false) => ({
    number, isCrossRepository, author: { login: 'writer' }, title: 'Return a card',
    headRefOid: String(number).repeat(40), isDraft: false, statusCheckRollup: [],
  });
  const run = (_, args) => ({ status: 0, stdout: JSON.stringify(args[0] === 'pr'
    ? [pr(1), pr(2), pr(3, true)]
    : [[{ login: 'writer', permissions: { push: true } }]]) });
  const result = readChecking({ run, fetch: (...heads) => assert.equal(heads.length, 2),
    judge: heads => ({ edges: heads.map(() => ({ before: [], after: ['One card'] })),
      pool: new Set(['One card']), playable: new Set() }) });
  assert.equal(result.length, 2);
  assert.equal(new Set(result.flatMap(pr => pr.names)).size, 1);
  assert.throws(() => readChecking({ run: () => ({ status: 1 }) }), /could not read/);
});

test('an old publication still supplies the union, with no invented pull request details', () => {
  const measured = '2026-12-28T05:00:00Z';
  const legacy = { measured, names: ['Already works', 'Still open'] };
  const git = command => ({ status: command === 'show' ? 1 : 0, stdout: '' });
  assert.deepEqual(readPublishedWork({ git, ref: 'old', legacy,
    pool: new Set(legacy.names), playable: new Set(['Already works']) }),
  { measured, names: ['Still open'], entries: null });
});

test('a release heading is a first-line comment independent of the file suffix', () => {
  for (const lineEnding of ['\n', '\r\n'])
    assert.equal(releaseHeading('# Return an exiled card.' + lineEnding + 'Card A\tproof'), 'Return an exiled card.');
  assert.equal(releaseHeading('Card A\n# Too late.'), null);
  assert.equal(releaseHeading('# '), null);
});

test('the detailed reading agrees with the published union and is escaped in the page', () => {
  const measured = '2026-12-28T05:00Z';
  const revision = 'a'.repeat(40);
  const legacy = { measured, revision, names: ['One card', 'Two cards'] };
  const entries = [
    { number: 10, state: 'being built', names: ['One card'], heading: 'A <creature> returns' },
    { number: 11, state: 'checked, about to land', names: ['One card', 'Two cards'], heading: 'A second creature returns' },
  ];
  const git = () => ({ status: 0, stdout: JSON.stringify({ measured, revision, entries }) });
  const options = { git, ref: 'sample', legacy, pool: new Set(legacy.names), playable: new Set() };
  const html = renderChecking(readPublishedWork(options));
  assert.match(html, /Being built and checked · 2 cards/);
  assert.match(html, /A &lt;creature&gt; returns/);
  assert.doesNotMatch(html, /<creature>/);
  entries[0].names = ['One card', 'One card'];
  assert.throws(() => readPublishedWork(options), /failed its checks/);
});
