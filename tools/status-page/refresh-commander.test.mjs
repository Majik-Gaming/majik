// Tests of refresh-commander.mjs, with stubs for git, gh, dotnet and pwsh:
//   tools/test-slot.sh --light -- node --test tools/status-page/refresh-commander.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { assemble, changes, format, refresh } from './refresh-commander.mjs';
import { priorityNames } from './commander-progress.mjs';

const published = fs.readFileSync(new URL('commander-progress.json', import.meta.url), 'utf8').replaceAll('\r', '');
const head = 'b'.repeat(40);
const now = Date.parse('2030-01-02T12:00:00Z');
const hour = 60 * 60 * 1000;

/** The published figures with the old date, so a run "today" is a new day. */
const current = () => {
  const progress = JSON.parse(published);
  progress.priority.measured = progress.other.measured = '2030-01-01';
  return progress;
};
const measuredRows = progress => [...progress.priority.decks, ...progress.other.decks].map(deck => ({
  ...structuredClone(deck),
  twoSeats: { ...deck.twoSeats, problems: deck.twoSeats.refusedCards + deck.twoSeats.deckProblems },
  fourSeats: { ...deck.fourSeats, problems: deck.fourSeats.refusedCards + deck.fourSeats.deckProblems },
}));
const acceptanceFor = (rows, revision = head) => ({
  identity: { sourceRevision: revision }, outcome: 'AdmissionBlocked', observedGames: 0,
  admission: rows.filter(r => priorityNames.includes(r.name)).flatMap(r => [[2, r.twoSeats], [4, r.fourSeats]]
    .map(([seats, c]) => ({ deck: r.name, seats, problems: c.problems, formatProblems: c.deckProblems, refusedCards: c.refusedCards }))),
});

/** A world: what main publishes, what the engine now measures, and what the commands were asked. */
function world({ edit = () => {}, open = [], diff = 'Majik.Core/Cards/Card.cs\n', fail = {}, audit = 1, state,
  main = current } = {}) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'refresh-commander-'));
  const stateDir = path.join(root, 'state');
  const fixtures = path.join(root, 'fixtures');
  fs.mkdirSync(fixtures);
  fs.mkdirSync(stateDir);
  for (const name of ['majik-four-precons-full-lists.json', 'majik-selected-40-local-fixture.json'])
    fs.writeFileSync(path.join(fixtures, name), '[]');
  if (state) fs.writeFileSync(path.join(stateDir, 'state.json'), JSON.stringify(state));
  const rows = measuredRows(main());
  edit(rows);
  const calls = [];
  const said = [];
  let committed;
  let body;
  const run = (command, args, options = {}) => {
    const line = `${command} ${args.join(' ')}`;
    calls.push(line);
    const ok = (stdout = '', status = 0) => ({ status, stdout, stderr: '' });
    const failed = Object.entries(fail).find(([part]) => line.includes(part));
    if (failed) return { status: failed[1], stdout: '', stderr: 'stub failure' };
    const value = flag => args[args.indexOf(flag) + 1];
    if (command === 'git') {
      if (args.includes('rev-parse')) return ok(head);
      if (args.includes('merge-base')) return ok();
      if (args.includes('show')) return ok(JSON.stringify(main()));
      if (args.includes('diff')) return ok(diff);
      if (args.includes('worktree') && args.includes('add'))
        fs.mkdirSync(path.join(args.at(-2), 'tools', 'status-page'), { recursive: true });
      if (args.includes('commit'))
        committed = fs.readFileSync(path.join(args[1], 'tools', 'status-page', 'commander-progress.json'), 'utf8');
      return ok();
    }
    if (command === 'gh') {
      if (args[1] === 'list') return ok(JSON.stringify(open));
      body = fs.readFileSync(value('--body-file'), 'utf8');
      return ok('https://github.com/Majik-Gaming/majik/pull/1\n');
    }
    if (command === 'dotnet') {
      if (args.includes('commander-audit')) return ok('', audit);
      if (args.includes('commander-acceptance-evidence')) {
        fs.writeFileSync(value('--out'), JSON.stringify(acceptanceFor(rows)));
        return ok('', 1);
      }
      return ok();
    }
    assert.equal(command, 'pwsh');
    fs.writeFileSync(value('-Out'), JSON.stringify(rows));
    return ok();
  };
  return {
    root, stateDir, fixtures, calls, said,
    run: (args = [], at = now, env = { MAJIK_COMMANDER_STATE: stateDir, MAJIK_COMMANDER_FIXTURES: fixtures }) =>
      refresh({ args, env, run, now: at, repoRoot: path.join(root, 'repo'), say: m => said.push(m) }),
    ran: part => calls.filter(c => c.includes(part)).length,
    committed: () => committed,
    body: () => body,
    state: () => JSON.parse(fs.readFileSync(path.join(stateDir, 'state.json'), 'utf8')),
    text: () => said.join('\n'),
  };
}

const oneFewer = name => rows => {
  const row = rows.find(r => r.name === name);
  for (const seats of ['twoSeats', 'fourSeats']) { row[seats].refusedCards--; row[seats].problems--; }
};

test('an unchanged result opens nothing, removes the worktree and is not measured again', () => {
  const w = world();
  assert.equal(w.run(), 0, w.text());
  assert.match(w.text(), /No count changed; no pull request/);
  assert.equal(w.ran('dotnet build'), 1);
  assert.equal(w.ran('git -C ' + path.join(w.root, 'repo') + ' push'), 0);
  assert.equal(w.ran('gh pr create'), 0);
  assert.equal(w.ran('worktree remove'), 2);
  assert.ok(!fs.existsSync(path.join(w.stateDir, 'lock')));
  assert.deepEqual(fs.readdirSync(w.stateDir).sort(), ['refresh.log', 'state.json'], 'no worktree or scratch is left');

  assert.equal(w.run([], now + 30 * 60 * 1000), 0);
  assert.match(w.said.at(-1), /less than an hour ago/);
  assert.equal(w.ran('dotnet build'), 1);
});

test('a merge that cannot change a count is not measured', () => {
  const w = world({ diff: 'docs/reference/proofs.md\ntools/pr-shepherd.sh\nMajik.Core.Tests/A.cs\n' });
  assert.equal(w.run(), 0);
  assert.match(w.text(), /Nothing that can change a count merged/);
  assert.equal(w.ran('dotnet'), 0);
  assert.equal(w.ran('gh '), 0);
});

test('a changed count in a priority deck opens one draft pull request', () => {
  const w = world({ edit: oneFewer('Temur Roar') });
  assert.equal(w.run(), 0, w.text());
  assert.equal(w.ran('gh pr create --repo Majik-Gaming/majik --draft --base main --head chore/commander-progress-bbbbbbbbb'), 1);
  assert.equal(w.ran('commit --quiet -s'), 1);
  assert.equal(w.ran('merge --'), 0);
  const written = JSON.parse(w.committed());
  assert.equal(written.priority.revision, head);
  assert.equal(written.priority.measured, '2030-01-02');
  assert.equal(format(written), w.committed());
  assert.match(w.body(), /Temur Roar: \d+ \/ \d+ to \d+ \/ \d+ cards refused/);
  assert.match(w.body(), /^Project item: /m);
  assert.match(w.body(), /^Built by: Claude$/m);
  assert.match(w.body(), /^Client impact: none$/m);
  assert.ok(!w.body().includes(w.root) && !w.committed().includes(w.root), 'no local path is published');
  assert.equal(w.state().revision, head);
});

test('an open refresh pull request stops the run before it builds', () => {
  const w = world({ edit: oneFewer('Temur Roar'), open: [{ number: 7, headRefName: 'chore/commander-progress-aaaaaaaaa' }] });
  assert.equal(w.run(), 0);
  assert.match(w.text(), /#7 is still open/);
  assert.equal(w.ran('dotnet'), 0);
  assert.equal(w.ran('gh pr create'), 0);
});

test('a change in the other decks alone is published at most once a day', () => {
  const other = current().other.decks[0].name;
  const w = world({ edit: oneFewer(other) });
  const today = Date.parse('2030-01-01T12:00:00Z');
  assert.equal(w.run([], today), 0, w.text());
  assert.match(w.text(), /waiting for tomorrow/);
  assert.equal(w.ran('gh pr create'), 0);
  assert.equal(w.state().deferred, true);

  const quiet = world({ edit: oneFewer(other), diff: '', state: w.state() });
  assert.equal(quiet.run([], today + 2 * hour), 0);
  assert.match(quiet.text(), /Nothing that can change a count/);
  assert.equal(quiet.run([], today + 24 * hour), 0, quiet.text());
  assert.equal(quiet.ran('gh pr create'), 1);
});

test('a failed push or pull request is tried again', () => {
  const w = world({ edit: oneFewer('Temur Roar'), fail: { 'pr create': 1 } });
  assert.equal(w.run(), 2);
  assert.match(w.text(), /Opening the pull request failed/);
  assert.equal(w.state().revision, undefined);
});

for (const [name, setup, reason] of [
  ['no fixture folder', w => w.run([], now, { MAJIK_COMMANDER_STATE: w.stateDir }), /No fixture folder/],
  ['a missing fixture', w => {
    fs.rmSync(path.join(w.fixtures, 'majik-selected-40-local-fixture.json'));
    return w.run();
  }, /fixtures are missing: majik-selected-40-local-fixture\.json\./],
  ['another copy running', w => {
    fs.writeFileSync(path.join(w.stateDir, 'lock'), String(process.pid));
    const code = w.run([], Date.now());
    assert.ok(fs.existsSync(path.join(w.stateDir, 'lock')), "the holder's lock stays");
    return code;
  }, /Another refresh is running/],
  ['an unknown option', w => w.run(['--merge']), /Unknown/],
]) {
  test(`refuses ${name}, running nothing and naming no local path`, () => {
    const w = world();
    assert.equal(setup(w), 2);
    assert.match(w.text(), reason);
    assert.ok(!w.text().includes(w.root), w.text());
    assert.equal(w.calls.length, 0);
  });
}

test("a killed run's locked worktree and scratch folder do not stop the next one", () => {
  const w = world();
  fs.mkdirSync(path.join(w.stateDir, 'run-killed'));
  assert.equal(w.run(), 0, w.text());
  assert.equal(w.ran('worktree remove --force --force '), 2);
  assert.ok(!fs.existsSync(path.join(w.stateDir, 'run-killed')));
});

test("a fork's branch with the refresh name does not stop the refresh", () => {
  const w = world({ edit: oneFewer('Temur Roar'),
    open: [{ number: 8, headRefName: 'chore/commander-progress-aaaaaaaaa', isCrossRepository: true }] });
  assert.equal(w.run(), 0, w.text());
  assert.equal(w.ran('gh pr create'), 1);
});

test('a report of games played earlier is published on main as it is now, on no local branch', () => {
  const played = 'a'.repeat(40);
  const rows = measuredRows(current());
  const w = world({ edit: oneFewer('Temur Roar') });
  oneFewer('Temur Roar')(rows);
  const report = path.join(w.root, 'report.json');
  fs.writeFileSync(report, JSON.stringify(acceptanceFor(rows, played)));
  assert.equal(w.run(['--acceptance', report]), 0, w.text());
  assert.equal(w.ran(`switch --quiet --detach ${head}`), 1);
  assert.equal(w.ran('--force-create'), 0);
  assert.equal(JSON.parse(w.committed()).priority.revision, played);
});

test("a dead run's lock is taken over", () => {
  const w = world();
  fs.writeFileSync(path.join(w.stateDir, 'lock'), '999999999');
  assert.equal(w.run(), 0, w.text());
});

for (const [name, edit, reason] of [
  ['a missing deck', rows => rows.pop(), /not the 40 published decks \(missing: /],
  ['a renamed deck', rows => { rows.at(-1).name = 'Other'; }, /unexpected: Other/],
  ['a deck twice', rows => rows.push(structuredClone(rows.at(-1))), /not the 40 published decks/],
]) {
  test(`refuses ${name} and writes nothing`, () => {
    const w = world({ edit });
    assert.equal(w.run(), 2);
    assert.match(w.text(), reason);
    assert.equal(w.ran(' push '), 0);
    assert.equal(w.ran('gh pr create'), 0);
    assert.equal(w.ran('worktree remove'), 2);
  });
}

test('refuses a revision mismatch and a disagreement with the stock acceptance report', () => {
  const rows = measuredRows(current());
  const inputs = { rows, current: current(), revision: head, measured: '2030-01-02' };
  assert.doesNotThrow(() => assemble({ ...inputs, acceptance: acceptanceFor(rows) }));
  assert.throws(() => assemble({ ...inputs, acceptance: acceptanceFor(rows, 'c'.repeat(40)) }), /another revision/);
  for (const field of ['problems', 'formatProblems', 'refusedCards']) {
    const acceptance = acceptanceFor(rows);
    acceptance.admission.at(-1)[field]++;
    assert.throws(() => assemble({ ...inputs, acceptance }), /disagrees with the stock acceptance report/);
  }
  const short = acceptanceFor(rows);
  short.admission.pop();
  assert.throws(() => assemble({ ...inputs, acceptance: short }), /disagrees/);
});

const clear = rows => {
  for (const row of rows.filter(r => priorityNames.includes(r.name)))
    row.twoSeats = row.fourSeats = { refusedCards: 0, deckProblems: 0, problems: 0 };
};
/** Admitted decks, and one refused card fewer in one of the other 36. */
const otherMoved = rows => { clear(rows); oneFewer(current().other.decks[0].name)(rows); };
const published18 = () => {
  const progress = current();
  for (const deck of progress.priority.decks) deck.twoSeats = deck.fourSeats = { refusedCards: 0, deckProblems: 0 };
  progress.priority.games = { outcome: 'Verified', observedGames: 18 };
  return progress;
};
const health = w => fs.readFileSync(path.join(w.stateDir, 'health'), 'utf8');

test('admitted decks without recorded games still publish the other 36 and ask for the games', () => {
  const w = world({ audit: 0, edit: otherMoved });
  assert.equal(w.run(['--timed']), 0, w.text());
  assert.match(w.text(), new RegExp(`tools/commander-acceptance\\.ps1 -ExpectedRevision ${head}`));
  const written = JSON.parse(w.committed());
  // The page must not go on showing refusals the decks no longer have.
  assert.deepEqual(written.priority.games, { outcome: 'AwaitingGames', observedGames: 0 });
  assert.equal(written.priority.revision, head);
  assert.ok(written.priority.decks.every(d => d.twoSeats.refusedCards === 0 && d.fourSeats.refusedCards === 0));
  assert.equal(written.other.revision, head);
  assert.equal(written.other.measured, '2030-01-02');
  assert.match(w.body(), /on 2030-01-02\. Counts only/);
  assert.match(w.body(), /still to be recorded/);
  assert.equal(w.ran('commander-acceptance-evidence'), 0);
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 1\n`);
  // The next merge is measured again: no day's wait.
  assert.equal(w.run(['--timed'], now + 2 * hour), 0, w.text());
  assert.equal(w.ran('dotnet build'), 2);
});

test('after a published Verified result a timed run publishes the other 36 and asks for nothing', () => {
  const w = world({ audit: 0, edit: otherMoved, main: published18 });
  assert.equal(w.run(['--timed']), 0, w.text());
  assert.doesNotMatch(w.text(), /commander-acceptance/);
  assert.deepEqual(JSON.parse(w.committed()).priority, published18().priority);
  assert.equal(JSON.parse(w.committed()).other.revision, head);
  assert.doesNotMatch(w.body(), /still to be recorded/);
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 0\n`);
});

test('a published wait for the games is kept, with its own revision and date, and still asks for them', () => {
  const awaiting = () => {
    const progress = published18();
    progress.priority.games = { outcome: 'AwaitingGames', observedGames: 0 };
    return progress;
  };
  const w = world({ audit: 0, edit: otherMoved, main: awaiting });
  assert.equal(w.run(['--timed']), 0, w.text());
  assert.match(w.text(), /commander-acceptance/);
  assert.deepEqual(JSON.parse(w.committed()).priority, awaiting().priority);
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 1\n`);
});

test('an emptied health file is armed again by a timed run that then fails', () => {
  const w = world({ fail: { 'dotnet build': 1 } });
  fs.writeFileSync(path.join(w.stateDir, 'health'), '');
  assert.equal(w.run(['--timed']), 2);
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 0\n`);
});

test('a priority deck refused again after Verified is published as blocked', () => {
  const w = world({ audit: 1, edit: oneFewer('Temur Roar') });
  w.run(['--timed']);
  assert.equal(JSON.parse(w.committed()).priority.games.outcome, 'AdmissionBlocked');
});

test('refuses a measurement that disagrees with a passing audit', () => {
  const w = world({ audit: 0 });
  assert.equal(w.run(), 2);
  assert.match(w.text(), /disagrees with the stock admission audit/);
  assert.equal(w.ran('gh pr create'), 0);
});

test('a timed run that fails leaves its last success to grow old, and a later one renews it', () => {
  const failing = world({ fail: { 'dotnet build': 1 } });
  assert.equal(failing.run(['--timed']), 2);
  assert.equal(health(failing), `succeeded ${now / 1000}\nperson 0\n`, 'armed by the first run');
  assert.equal(failing.run(['--timed'], now + 30 * 60 * 1000), 0);
  assert.equal(failing.run(['--timed'], now + 30 * hour), 2);
  assert.equal(health(failing), `succeeded ${now / 1000}\nperson 0\n`, 'neither a failure nor the hour wait renews it');

  const w = world({ diff: '' });
  fs.writeFileSync(path.join(w.stateDir, 'health'), 'succeeded 1\nperson 0\n');
  assert.equal(w.run(), 0, w.text());
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 0\n`, 'also a run by hand, or with nothing to do');
});

test('a run with nothing to do keeps the need for a person until the result is published', () => {
  for (const [main, person] of [[current, 1], [published18, 0]]) {
    const w = world({ diff: '', main });
    fs.writeFileSync(path.join(w.stateDir, 'health'), 'succeeded 1\nperson 1\n');
    assert.equal(w.run(['--timed']), 0, w.text());
    assert.equal(health(w), `succeeded ${now / 1000}\nperson ${person}\n`);
  }
});

test('only a timed run arms the report, also when it cannot start', () => {
  const byHand = world({ diff: '' });
  assert.equal(byHand.run(), 0);
  assert.ok(!fs.existsSync(path.join(byHand.stateDir, 'health')));
  const w = world();
  assert.equal(w.run(['--timed'], now, { MAJIK_COMMANDER_STATE: w.stateDir }), 2);
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 0\n`);
});

test('the report of games played before a published refresh keeps the newer figures of the other 36', () => {
  const played = 'a'.repeat(40);
  const rows = measuredRows(current());
  const w = world({ audit: 0, edit: otherMoved,
    fail: { [`merge-base --is-ancestor ${current().other.revision}`]: 1 } });
  otherMoved(rows);
  const report = path.join(w.root, 'report.json');
  fs.writeFileSync(report, JSON.stringify({ ...acceptanceFor(rows, played), outcome: 'Verified', observedGames: 18 }));
  assert.equal(w.run(['--acceptance', report]), 0, w.text());
  assert.equal(JSON.parse(w.committed()).priority.revision, played);
  assert.deepEqual(JSON.parse(w.committed()).other, current().other);
});

test('the report of the recorded games publishes the full-game outcome', () => {
  const rows = measuredRows(current());
  clear(rows);
  const w = world({ edit: clear, audit: 0 });
  const report = path.join(w.root, 'report.json');
  fs.writeFileSync(report, JSON.stringify({ ...acceptanceFor(rows), outcome: 'Verified', observedGames: 18 }));
  assert.equal(w.run(['--acceptance', report]), 0, w.text());
  assert.equal(JSON.parse(w.committed()).priority.games.outcome, 'Verified');

  const short = world({ edit: clear, audit: 0 });
  fs.writeFileSync(report, JSON.stringify({ ...acceptanceFor(rows), outcome: 'GameplayFailed', observedGames: 17 }));
  assert.equal(short.run(['--acceptance', report]), 2);
  assert.match(short.text(), /needs 18 recorded games/);
});

test('a failed build refuses and still removes the worktree', () => {
  const w = world({ fail: { 'dotnet build': 1 } });
  assert.equal(w.run(), 2);
  assert.match(w.text(), /The Release build failed \(exit 1\)/);
  assert.equal(w.ran('worktree remove'), 2);
});

test('--no-pr writes the figures to a file and leaves no state', () => {
  const w = world({ edit: oneFewer('Temur Roar') });
  const out = path.join(w.root, 'out.json');
  assert.equal(w.run(['--no-pr', '--out', out]), 0, w.text());
  assert.equal(JSON.parse(fs.readFileSync(out, 'utf8')).priority.revision, head);
  assert.equal(w.ran('gh '), 0);
  assert.ok(!fs.existsSync(path.join(w.stateDir, 'state.json')));
});

test('the written file is the published format, and only counts are a change', () => {
  assert.equal(format(JSON.parse(published)), published);
  const next = current();
  next.priority.revision = next.other.revision = head;
  next.priority.measured = next.other.measured = '2031-01-01';
  assert.deepEqual(changes(current(), next), { priority: [], other: [] });
  next.other.decks[0].twoSeats.deckProblems++;
  assert.equal(changes(current(), next).other.length, 1);
});
