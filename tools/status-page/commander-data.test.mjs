// Tests of commander-data.mjs, the strict check of the published Commander figures and the choice between
// the status-data branch and the checked-in copy:
//   tools/test-slot.sh --light -- node --test tools/status-page/commander-data.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { dataFile, effective, readFigures, strict } from './commander-data.mjs';
import { format, renderCommanderProgress } from './commander-progress.mjs';
import { deckCounts } from './history.mjs';
import { figures as published } from './test-stubs.mjs';

const now = Date.parse('2030-01-02T12:00:00Z');
const at = (revision, measured = '2030-01-02T11:00Z') => {
  const progress = published();
  progress.priority.revision = progress.other.revision = revision;
  progress.priority.measured = progress.other.measured = measured;
  // No recorded result.
  progress.priority.decks[1].twoSeats = { refusedCards: 1, deckProblems: 0 };
  progress.priority.games = { outcome: 'AdmissionBlocked', observedGames: 0 };
  return progress;
};
const [a, b, c] = ['a', 'b', 'c'].map(letter => letter.repeat(40));
/** History a, b, c on main, oldest first. */
const order = [a, b, c];
const isAncestor = (x, y) => order.includes(x) && order.includes(y) && order.indexOf(x) <= order.indexOf(y);
const check = (text, more) => strict(text, { checkedIn: at(a), isMerged: r => order.includes(r), now, ...more });

test('the published form of valid figures is accepted', () => {
  assert.deepEqual(check(format(at(b))), at(b));
  assert.deepEqual(check(format(at(b, '2030-01-02'))), at(b, '2030-01-02'));
});

test('different missing cards may be absent or a whole number between the largest deck count and their sum', () => {
  const progress = at(b);
  const left = [...progress.priority.decks, ...progress.other.decks]
    .map(deck => Math.max(deck.twoSeats.refusedCards, deck.fourSeats.refusedCards));
  const min = Math.max(...left);
  const max = left.reduce((sum, count) => sum + count, 0);
  for (const missingCards of [min, max]) {
    const counted = { ...progress, missingCards };
    assert.deepEqual(check(format(counted)), counted);
  }
  for (const missingCards of [min - 1, max + 1, min + 0.5, null, 'some card'])
    assert.throws(() => check(JSON.stringify({ ...progress, missingCards })), /unknown fields, counts, dates or words/);
});

const secret = 'Secret Card';
const edited = edit => {
  const progress = at(b);
  edit(progress);
  return format(progress);
};
for (const [name, text] of [
  ['text that is not JSON', `${secret}\n`],
  ['an unknown field', format(at(b)).replace('"priority": {', `"priority": {\n    "note": "${secret}",`)],
  ['a repeated key hiding a value', format(at(b)).replace('{"name":', `{"name":"${secret}","name":`)],
  ['added white space', `${format(at(b))} `],
  ['a card name as a deck name', edited(p => { p.other.decks[0].name = secret; })],
  ['a path as a deck name', edited(p => { p.other.decks[0].name = 'C:/private/list.json'; })],
  ['an unpublished priority deck', edited(p => { p.priority.decks[0].name = secret; })],
  ['free text as a count', edited(p => { p.other.decks[0].fourSeats.refusedCards = secret; })],
  ['a fraction', edited(p => { p.other.decks[0].fourSeats.refusedCards = 1.5; })],
  ['a count out of range', edited(p => { p.other.decks[0].fourSeats.deckProblems = 1001; })],
  ['more refused than the deck has', edited(p => { p.other.decks[0].fourSeats.refusedCards = 101; })],
  ['an unknown outcome word', edited(p => { p.priority.games.outcome = secret; })],
  ['a short commit id', edited(p => { p.other.revision = 'abc'; })],
  ['a commit that is not on main', edited(p => { p.other.revision = 'd'.repeat(40); })],
  ['a date that is free text', edited(p => { p.other.measured = secret; })],
  ['a date that does not exist', edited(p => { p.other.measured = '2030-02-31'; })],
  ['a time that does not exist', edited(p => { p.other.measured = '2030-01-01T25:00Z'; })],
  ['a date in the future', edited(p => { p.other.measured = '2031-01-01'; })],
  ['a time later today', edited(p => { p.other.measured = '2030-01-02T14:00Z'; })],
  ['tomorrow', edited(p => { p.other.measured = '2030-01-03'; })],
  ['a prototype key', format(at(b)).replace('"priority": {', `"priority": {\n    "__proto__": {"note":"${secret}"},`)],
  ['a prototype key at the top', format(at(b)).replace('{\n', `{\n  "__proto__": "${secret}",\n`)],
  ['a repeated group', format(at(b)).replace('{\n', `{\n  "other": "${secret}",\n`)],
  ['text before the figures', `\uFEFF${format(at(b))}`],
  ['text after the figures', `${format(at(b))}${secret}\n`],
  ['an escaped deck name', format(at(b)).replace('"Animated Army"', '"\\u0041nimated Army"')],
  ['a look-alike deck name', edited(p => { p.other.decks[0].name = p.other.decks[0].name.replace('e', '\u0435'); })],
  ['a hidden character in a deck name', edited(p => { p.other.decks[0].name += '\u200b'; })],
  ['two decks with one name', edited(p => { p.other.decks[0].name = p.other.decks[1].name; })],
  ['two published names in one deck', edited(p => {
    p.other.decks[0].name += `\n${p.other.decks[1].name}`;
    p.other.decks.splice(1, 1);
  })],
  ['a number written in another way', format(at(b)).replace(/"distinctCards":(\d+)/, '"distinctCards":$1.0')],
  ['a hidden sign', format(at(b)).replace('"deckProblems":0', '"deckProblems":-0')],
  ['a huge number', format(at(b)).replace(/"distinctCards":\d+/, '"distinctCards":1e400')],
  ['a number of many digits', format(at(b)).replace(/"distinctCards":\d+/, `"distinctCards":${'9'.repeat(400)}`)],
  ['a count as a string', edited(p => { p.other.decks[0].fourSeats.refusedCards = '"1"'; })],
  ['a list as a count', edited(p => { p.other.decks[0].fourSeats.refusedCards = `["${secret}"]`; })],
  ['a commit id with a line after it', edited(p => { p.other.revision = `${b}\\n`; })],
  ['a commit id in capitals', edited(p => { p.other.revision = b.toUpperCase(); })],
  ['a file that is too large', format(at(b)) + ' '.repeat(70000)],
  ['nothing', ''],
  ['null', 'null\n'],
]) {
  test(`refuses ${name}, without repeating what it holds`, () => {
    assert.throws(() => check(text), error => {
      assert.match(error.message, /^The figures /);
      assert.ok(!error.message.includes(secret) && !error.message.includes('private'), error.message);
      return true;
    });
  });
}

const recorded = revision => {
  const progress = at(revision);
  for (const deck of progress.priority.decks) deck.twoSeats = deck.fourSeats = { refusedCards: 0, deckProblems: 0 };
  progress.priority.games = { outcome: 'Verified', observedGames: 18 };
  return progress;
};
const awaiting = revision => {
  const progress = recorded(revision);
  progress.priority.games = { outcome: 'AwaitingGames', observedGames: 0 };
  return progress;
};

test('each group comes from whichever source measured the newer revision', () => {
  assert.deepEqual(effective(at(a), [at(b)], isAncestor), at(b));
  assert.deepEqual(effective(at(c), [at(b)], isAncestor), at(c));
  assert.deepEqual(effective(at(a), [], isAncestor), at(a));
  const mixed = at(c);
  mixed.other = at(a).other;
  assert.deepEqual(effective(mixed, [at(b)], isAncestor), { priority: mixed.priority, other: at(b).other });
});

test('a recorded result on main stays while the newer figures only wait for the games', () => {
  assert.deepEqual(effective(recorded(a), [awaiting(b)], isAncestor),
    { priority: recorded(a).priority, other: awaiting(b).other });
  // Refused again since the games were played: only that deck loses its proof.
  const blocked = awaiting(b);
  const fallen = blocked.priority.decks[0];
  fallen.fourSeats = { refusedCards: 1, deckProblems: 0 };
  blocked.priority.games = { outcome: 'AdmissionBlocked', observedGames: 0 };
  const duringRefusal = effective(recorded(a), [blocked], isAncestor);
  const after = effective(recorded(a), [awaiting(c), blocked], isAncestor);
  for (const figures of [duringRefusal, after]) {
    assert.equal(figures.verifiedDecks.length, 3);
    assert.ok(figures.verifiedDecks.every(({ deck }) => deck !== fallen.name));
    assert.equal(deckCounts(figures).finished, 3);
  }
  const html = renderCommanderProgress(duringRefusal, null, '', { previouslyVerified: new Set([fallen.name]) });
  assert.match(html, /aria-label="3 finished, 1 being worked on, 36 to come"/);
  assert.match(html, /Finished decks \(3\)/);
  assert.deepEqual([...html.matchAll(/<p class="notice">([^<]+) is no longer finished/g)].map(m => m[1]), [fallen.name]);
  assert.deepEqual(after.priority, awaiting(c).priority);
});

test('the count of different cards follows its groups even when the zero-card priority group keeps its games', () => {
  const newer = { ...awaiting(b), missingCards: 100 };
  const older = { ...recorded(a), missingCards: 101 };
  assert.equal(effective(older, [newer], isAncestor).missingCards, 100);
  assert.equal(effective(older, [awaiting(b)], isAncestor).missingCards, undefined);
  assert.equal(effective(at(c), [newer], isAncestor).missingCards, undefined);
  const mixed = { ...at(c), other: older.other };
  assert.equal(effective(mixed, [newer], isAncestor).missingCards, undefined);
  assert.equal(effective(older, [], isAncestor).missingCards, 101);
});

/** A repository whose data branch holds the given file contents, oldest first. */
function repository(contents) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'commander-data-'));
  const git = (args, input) => execFileSync('git', ['-C', root, '-c', 'user.name=t', '-c', 'user.email=t@invalid',
    '-c', 'commit.gpgsign=false', '-c', 'core.autocrlf=false', ...args], { encoding: 'utf8', input }).trim();
  git(['init', '-q', '-b', 'main']);
  const commits = ['one', 'two', 'three'].map(m => (git(['commit', '-q', '--allow-empty', '-m', m]), git(['rev-parse', 'HEAD'])));
  let parent;
  for (const text of contents(commits)) {
    const blob = git(['hash-object', '-w', '--stdin'], text);
    const tree = git(['mktree'], `100644 blob ${blob}\t${dataFile}\n`);
    parent = git(['commit-tree', tree, '-m', 'data', ...parent ? ['-p', parent] : []]);
    git(['update-ref', 'refs/heads/status-data', parent]);
  }
  const lose = () => {
    const blob = git(['rev-parse', `refs/heads/status-data:${dataFile}`]);
    fs.rmSync(path.join(root, '.git', 'objects', blob.slice(0, 2), blob.slice(2)), { force: true });
  };
  const read = (ref = 'refs/heads/status-data', more) => readFigures({
    git: (...args) => spawnSync('git', ['-C', root, ...args], { encoding: 'utf8' }),
    ref, checkedIn: at(commits[0]), mainRef: 'refs/heads/main', now, ...more,
  });
  return { commits, read, lose };
}

test('reads the newest good figures of the data branch', () => {
  const { commits, read } = repository(([, two, three]) => [format(at(two)), format(at(three))]);
  assert.deepEqual(read(), { progress: at(commits[2]), bad: false, previouslyVerified: new Set() });
});

test('a bad tip leaves the last good figures up, and is reported', () => {
  const { commits, read } = repository(([, two]) => [format(at(two)), '{"note":"Secret Card"}\n']);
  assert.deepEqual(read(), { progress: at(commits[1]), bad: true, previouslyVerified: new Set() });
});

test('a file that cannot be downloaded stops the build: older figures do not replace the page that is up', () => {
  const { read, lose } = repository(([, two, three]) => [format(at(two)), format(at(three))]);
  lose();
  assert.throws(() => read(), /^Error: The published figures could not be read\.$/);
});

test('a missing branch, or one with nothing good on it, leaves the checked-in figures', () => {
  const { commits, read } = repository(() => ['broken\n']);
  assert.deepEqual(read(), { progress: at(commits[0]), bad: true, previouslyVerified: new Set() });
  assert.deepEqual(read('refs/heads/absent'), { progress: at(commits[0]), bad: false, previouslyVerified: new Set() });
});

test('a later-group deck falls back, needs new games after readmission, then finishes again', () => {
  const deck = 'Jump Scare!';
  const figures = (revision, refusedCards, proof) => {
    const progress = recorded(revision);
    const row = progress.other.decks.find(row => row.name === deck);
    row.twoSeats = row.fourSeats = { refusedCards, deckProblems: 0 };
    if (proof) progress.verifiedDecks = [{ deck, revision }];
    return progress;
  };
  for (const [refused, reverified] of [[1, false], [0, false], [0, true]]) {
    const { commits, read } = repository(([one, two, three]) =>
      [format(figures(one, 0, true)), format(figures(two, 1)), format(figures(three, refused))]);
    const checkedIn = figures(reverified ? commits[2] : commits[0], 0, true);
    const { progress, previouslyVerified } = read(undefined, { checkedIn });
    const focus = { deck, started: '2026-12-22' };
    const html = renderCommanderProgress(progress, focus, '', { previouslyVerified });
    const count = reverified ? 5 : 4;
    assert.equal(deckCounts(progress).finished, count);
    assert.match(html, new RegExp(`Finished decks \\(${count}\\)`));
    assert.match(html, new RegExp(`aria-label="${count} finished,`));
    assert.equal([...html.matchAll(/<tr data-deck="finished">/g)].length, count);
    assert.equal([...html.matchAll(/<li data-finished-deck>/g)].length, count);
    if (reverified) {
      assert.doesNotMatch(html, /is no longer finished|Finished before, back again/);
    } else {
      assert.match(html, /<h3>Jump Scare!<\/h3>[\s\S]*?Finished before, back again/);
      assert.match(html, /<tr data-deck="working">\s*<th scope="row">Jump Scare!<span class="deck-size">Finished before, back again/);
      assert.match(html, refused ? /Jump Scare! is no longer finished: it has 1 card left again/
        : /Jump Scare! is no longer finished: its full games need to be verified again/);
    }
  }
});

test('a refusal older than the history window still voids the proof of its deck', () => {
  const deck = 'Jump Scare!';
  const figures = (revision, refusedCards) => {
    const progress = at(revision);
    progress.other.decks.find(row => row.name === deck).twoSeats = { refusedCards, deckProblems: 0 };
    progress.other.decks.find(row => row.name === deck).fourSeats = { refusedCards, deckProblems: 0 };
    return progress;
  };
  const proved = (refused) => {
    const { commits, read } = repository(([, two, three]) =>
      [format(figures(two, refused)), format(figures(two, 0)), format(figures(three, 0))]);
    const checkedInWithProof = { ...figures(commits[0], 0), verifiedDecks: [{ deck, revision: commits[0] }] };
    return read(undefined, { window: 2, checkedIn: checkedInWithProof }).progress.verifiedDecks;
  };
  assert.equal(proved(1), undefined);
  assert.equal(proved(0)?.length, 1);
});

test('the new fields accept only measured deck work and exact pool names', () => {
  const old = at(a);
  const progress = structuredClone(old);
  const deck = progress.other.decks.find(row => row.fourSeats.refusedCards > 0).name;
  progress.focus = { current: { deck, started: progress.other.measured }, override: null };
  progress.beingChecked = { revision: a, measured: progress.other.measured, count: 1,
    names: ['Card A'], currentDeckCount: 1 };
  const options = { checkedIn: old, isMerged: revision => revision === a, pool: new Set(['Card A']), now };
  assert.deepEqual(strict(format(progress), options), progress);
  assert.deepEqual(strict(format(old), options), old);
  for (const change of [
    figures => { figures.beingChecked.currentDeckCount = 2; },
    figures => { figures.beingChecked.count = 2; },
    figures => { figures.beingChecked.names = ['card a']; },
    figures => { figures.focus.current.deck = 'Unknown'; },
    figures => { figures.focus.current.extra = 'private'; },
  ]) {
    const invalid = structuredClone(progress);
    change(invalid);
    assert.throws(() => strict(JSON.stringify(invalid, null, 2) + '\n', options), /^Error: The figures /);
  }
  const invalid = { ...progress, beingChecked: { ...progress.beingChecked, names: ['card a'] } };
  assert.throws(() => strict(format(invalid), options), /outside the embedded pool/);
});

test('work read with older deck figures is left out, not shown with newer ones, even with every card working', () => {
  const done = revision => {
    const progress = at(revision);
    for (const deck of progress.other.decks) deck.twoSeats = deck.fourSeats = { refusedCards: 0, deckProblems: 0 };
    return progress;
  };
  const latest = done(a);
  latest.beingChecked = { revision: a, measured: latest.other.measured, count: 1, names: ['Card A'], currentDeckCount: 0 };
  assert.ok(effective(done(a), [latest], () => true).beingChecked);
  // Only main's copy of the other decks is newer.
  const checkedIn = done(b);
  checkedIn.priority.revision = a;
  const newer = effective(checkedIn, [latest], revision => revision !== b);
  assert.equal(newer.priority, latest.priority);
  assert.equal(newer.other.revision, b);
  assert.equal(newer.beingChecked, undefined);
  assert.doesNotThrow(() => renderCommanderProgress(newer));
});
