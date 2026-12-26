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
import { format } from './commander-progress.mjs';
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

test('the checked-in figures pass the check', () => {
  const text = fs.readFileSync(new URL('commander-progress.json', import.meta.url), 'utf8').replaceAll('\r', '');
  const figures = JSON.parse(text);
  assert.deepEqual(strict(text, { checkedIn: figures, isMerged: () => true, now: Date.now() }), figures);
});

test('the published form of valid figures is accepted', () => {
  assert.deepEqual(check(format(at(b))), at(b));
  assert.deepEqual(check(format(at(b, '2030-01-02'))), at(b, '2030-01-02'));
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
  // Refused again since the games were played: the old result does not come back.
  assert.deepEqual(effective(recorded(a), [awaiting(c), at(b)], isAncestor), awaiting(c));
  assert.deepEqual(effective(recorded(a), [at(b)], isAncestor), at(b));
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
  assert.deepEqual(read(), { progress: at(commits[2]), bad: false });
});

test('a bad tip leaves the last good figures up, and is reported', () => {
  const { commits, read } = repository(([, two]) => [format(at(two)), '{"note":"Secret Card"}\n']);
  assert.deepEqual(read(), { progress: at(commits[1]), bad: true });
});

test('a file that cannot be downloaded stops the build: older figures do not replace the page that is up', () => {
  const { read, lose } = repository(([, two, three]) => [format(at(two)), format(at(three))]);
  lose();
  assert.throws(() => read(), /^Error: The published figures could not be read\.$/);
});

test('a missing branch, or one with nothing good on it, leaves the checked-in figures', () => {
  const { commits, read } = repository(() => ['broken\n']);
  assert.deepEqual(read(), { progress: at(commits[0]), bad: true });
  assert.deepEqual(read('refs/heads/absent'), { progress: at(commits[0]), bad: false });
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
