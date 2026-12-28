
import test from 'node:test';
import assert from 'node:assert/strict';
import { landedTimes, reconcileHistory, releaseHeading } from './card-verdicts.mjs';
import { dailyBars, groupDays, listedTotal } from './completed-days.mjs';
import { plainSubject, readChecking, readPublishedWork } from './latest-work.mjs';
import { renderProgress } from './progress.mjs';
import { renderChecking, workMeter } from './render-work.mjs';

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
    : args[1] === 'graphql' ? [{ data: { repository: { pullRequests: { nodes: [] } } } }]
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

test('one account builds, reviews and approves: approved for the exact head or queued is about to land', () => {
  const head = 'a'.repeat(40);
  const comment = (body, minute, login = 'writer') => ({ body, author: { login }, lastEditedAt: null,
    isMinimized: false, createdAt: '2026-12-28T10:0' + minute + ':00Z', updatedAt: '2026-12-28T10:0' + minute + ':00Z' });
  const start = comment('<!-- review:start --> Review started.', 1);
  const approval = comment('<!-- review:approved ' + head + ' -->\nChecked.', 2);
  const state = ({ comments = [], queued = false, draft = false, green = true }) => {
    const run = (_, args) => ({ status: 0, stdout: JSON.stringify(args[0] === 'pr'
      ? [{ number: 1, isCrossRepository: false, author: { login: 'writer' }, title: 'Return a card', headRefOid: head,
        isDraft: draft, autoMergeRequest: null, reviewDecision: '', mergeStateStatus: 'CLEAN',
        statusCheckRollup: green ? [{ conclusion: 'SUCCESS' }] : [{ conclusion: 'FAILURE' }] }]
      : args[1] === 'graphql' ? [{ data: { repository: { pullRequests: { nodes: [
        { number: 1, mergeQueueEntry: queued ? { state: 'QUEUED' } : null, comments: { nodes: comments } }] } } } }]
        : [[{ login: 'writer', permissions: { push: true } }]]) });
    return readChecking({ run, fetch: () => {}, judge: () => ({ edges: [{ before: [], after: ['One card'] }],
      pool: new Set(['One card']), playable: new Set() }) })[0].state;
  };
  assert.equal(state({ comments: [start, approval] }), 'checked, about to land');
  assert.equal(state({ queued: true, green: false }), 'checked, about to land');
  assert.equal(state({}), 'being checked');
  assert.equal(state({ draft: true }), 'being built');
  assert.equal(state({ comments: [start, approval], green: false }), 'being checked');
  assert.equal(state({ comments: [approval] }), 'being checked', 'no review start');
  assert.equal(state({ comments: [start, { ...approval, lastEditedAt: approval.createdAt }] }), 'being checked');
  assert.equal(state({ comments: [start, approval, comment(start.body, 3)] }), 'being checked', 'a later start');
  assert.equal(state({ comments: [start, comment('<!-- review:approved ' + 'b'.repeat(40) + ' -->', 2)] }), 'being checked');
  assert.equal(state({ comments: [comment(start.body, 1, 'stranger'), comment(approval.body, 2, 'stranger')] }),
    'being checked');
});

test('the figure at the head, the list and the graph count by the same days', () => {
  const entries = [entry(now, ['After']), entry(now - 2000, ['Before', 'Also before']),
    entry(now - 7 * 86_400_000, ['Too old'])];
  for (const zone of ['UTC', 'America/New_York']) {
    const days = groupDays(entries, now, zone);
    const bars = dailyBars(days);
    assert.deepEqual(bars.map(bar => bar.added), days.map(d => d.net).reverse());
    assert.deepEqual(bars.map(bar => bar.from), days.map(d => Date.parse(d.date)).reverse());
    assert.equal(listedTotal(days), 3);
    assert.match(bars.at(-1).label, /^28 Dec so far$/);
  }
  assert.match(workMeter(3, 4, entries, now), /<strong id="week-total">3<\/strong>/);
  const catalog = { readings: [{ time: now - 86_400_000, playable: 1, total: 4 }], openOneOff: 0 };
  const late = now + 86_400_000;
  const { data } = renderProgress({ catalog, completed: entries, asOf: late });
  assert.deepEqual(data.cards.bars, dailyBars(groupDays(entries, late, 'UTC')));
});

test('a change is dated by its merge, a commit without one keeps its own time', () => {
  const node = (oid, mergedAt) => ({ oid, associatedPullRequests: { nodes: mergedAt ? [
    { mergedAt: '2026-01-01T00:00:00Z', mergeCommit: { oid: 'other' } }, { mergedAt, mergeCommit: { oid } }] : [] } });
  const pages = [
    { nodes: [node('first', '2026-12-28T05:10:00Z')], pageInfo: { hasNextPage: true, endCursor: 'next' } },
    { nodes: [node('second')], pageInfo: { hasNextPage: true, endCursor: 'more' } },
  ];
  let calls = 0;
  const times = landedTimes((_, args) => {
    assert.equal(args.includes('endCursor=next'), calls === 1);
    return { status: 0, stdout: JSON.stringify({ data: { repository: { object: { history: pages[calls++] } } } }) };
  }, 'f'.repeat(40), ['first', 'second']);
  assert.equal(calls, 2);
  assert.deepEqual([...times], [['first', Date.parse('2026-12-28T05:10:00Z')]]);
  assert.throws(() => landedTimes(() => ({ status: 1 }), 'f'.repeat(40), ['first']), /could not say when/);
});

test('a commit subject shown to players loses its codes and keeps a card name', () => {
  assert.equal(plainSubject('Read draws (U26 4f) (#7361)'), 'Read draws');
  assert.equal(plainSubject('Track mana (Rain of Riches slice 1) (#1)'), 'Track mana');
  assert.equal(plainSubject('feat(engine): "you may pay" as one instruction (#7126)'), '"you may pay" as one instruction');
  assert.equal(plainSubject('U70 slice 1 — Count extra triggers (#7190)'), 'Count extra triggers');
  assert.equal(plainSubject('Padeem: the greatest mana value (unit 31 slice 3a) (#7128)'), 'Padeem: the greatest mana value');
});
