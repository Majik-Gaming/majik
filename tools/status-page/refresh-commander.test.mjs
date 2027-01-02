// Tests of refresh-commander.mjs, with stubs for git, gh, dotnet and pwsh:
//   tools/test-slot.sh --light -- node --test tools/status-page/refresh-commander.test.mjs
import test, { afterEach } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { assemble, changes, format, refresh } from './refresh-commander.mjs';
import { manifestSetId } from './commander-acceptance.mjs';
import { priorityNames } from './commander-progress.mjs';
import { figures, isBuild, isCall, pwshCall } from './test-stubs.mjs';

const head = 'b'.repeat(40);
const now = Date.parse('2030-01-02T12:00:00Z');
const hour = 60 * 60 * 1000;
const remote = 'https://github.com/Majik-Gaming/majik.git';

test('the command line is reached through a folder link, including alternate case on Windows', t => {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'majik-move-repo-refresh-'));
  t.after(() => fs.rmSync(folder, { recursive: true, force: true }));
  const linked = path.join(folder, 'status-page-link');
  fs.symlinkSync(fileURLToPath(new URL('.', import.meta.url)), linked, 'junction');
  const script = path.join(linked, 'refresh-commander.mjs');
  const entries = process.platform === 'win32'
    ? [script, path.join(linked.toUpperCase(), 'REFRESH-COMMANDER.mjs')] : [script];
  for (const entry of entries) {
    const run = spawnSync(process.execPath, [entry, '--invalid'], {
      encoding: 'utf8', env: { ...process.env, MAJIK_COMMANDER_STATE: path.join(folder, 'state') },
    });
    assert.equal(run.status, 2, `entry: ${entry}\n${run.stderr}`);
    assert.match(run.stdout, /Refused: Unknown, repeated or incomplete option --invalid/);
  }
});

/** pwsh calls the stub did not know. */
const unknown = [];
afterEach(() => assert.deepEqual(unknown.splice(0), []));

/** The commands a test can make fail. */
const failures = {
  build: isBuild,
  dispatch: call => isCall(call, 'gh', 'workflow', 'run'),
  push: call => isCall(call, 'git', 'push'),
  workReading: call => isCall(call, 'gh', 'pr', 'list') && call.args.at(-1).includes('headRefOid'),
};

/**
 * The published deck names and sizes with the old date, so a run "today" is a new day, and with priority decks
 * still refused.
 */
const current = () => {
  const progress = figures();
  progress.priority.measured = progress.other.measured = '2030-01-01';
  for (const deck of progress.priority.decks) {
    const refusedCards = { 'Animated Army': 5, 'Reign of Dragons': 3, 'Temur Roar': 8 }[deck.name] ?? 0;
    deck.twoSeats = { refusedCards, deckProblems: 0 };
    deck.fourSeats = { refusedCards, deckProblems: 0 };
  }
  progress.priority.games = { outcome: 'AdmissionBlocked', observedGames: 0 };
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
  main = current, data = [], during = () => {}, raced = 0, notAncestor, missingCards } = {}) {
  for (const name of Object.keys(fail)) assert.ok(name in failures, name);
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
  /** The status-data branch: the published file of each commit, oldest first. */
  const branch = [...data];
  const commitId = index => String(index + 1).padStart(40, 'c');
  let blob;
  let pending;
  let tip = head;
  const run = (command, args, options = {}) => {
    const call = { command, args };
    calls.push(call);
    const ok = (stdout = '', status = 0) => ({ status, stdout, stderr: '' });
    const failed = Object.entries(fail).find(([name]) => failures[name](call));
    if (failed) return { status: failed[1], stdout: '', stderr: 'stub failure' };
    if (notAncestor && isCall(call, 'git', 'merge-base', '--is-ancestor', notAncestor)) return ok('', 1);
    if (raced && isCall(call, 'git', 'fetch') && args.at(-1).endsWith(':refs/remotes/origin/main') && raced--)
      return { status: 1, stdout: '', stderr: "error: cannot lock ref 'refs/remotes/origin/main': is at 1a but expected 2b\n" };
    const value = flag => args[args.indexOf(flag) + 1];
    if (command === 'git') {
      if (args.includes('rev-parse')) return ok(args.at(-1).endsWith('status-data') ? commitId(branch.length - 1) : tip);
      if (args.includes('merge-base')) return ok();
      if (args.includes('ls-remote')) return ok('', branch.length ? 0 : 2);
      if (args.includes('log')) return ok(branch.map((_, i) => commitId(i)).reverse().join('\n'));
      if (args.includes('show'))
        return ok(args.at(-1).startsWith(tip) ? JSON.stringify(main()) : branch[Number(args.at(-1).split(':')[0].replace(/^c+/, '')) - 1]);
      if (args.includes('diff')) return ok(args.at(-2) === args.at(-1) ? '' : diff);
      if (args.includes('hash-object')) return blob = fs.readFileSync(args.at(-1), 'utf8'), ok('1'.repeat(40));
      if (args.includes('mktree')) return ok('2'.repeat(40));
      if (args.includes('commit-tree')) return pending = blob, ok('3'.repeat(40));
      if (args.includes('push') && args.at(-1).endsWith('refs/heads/status-data')) return branch.push(pending), ok();
      if (args.includes('worktree') && args.includes('add'))
        fs.mkdirSync(path.join(args.at(-2), 'tools', 'status-page'), { recursive: true });
      if (args.includes('commit'))
        committed = fs.readFileSync(path.join(args[1], 'tools', 'status-page', 'commander-progress.json'), 'utf8');
      return ok();
    }
    if (command === 'gh') {
      if (args[0] === 'workflow') return ok();
      if (args[1] === 'list') return ok(JSON.stringify(open));
      body = fs.readFileSync(value('--body-file'), 'utf8');
      return ok('https://github.com/Majik-Gaming/majik/pull/1\n');
    }
    if (command === 'dotnet') {
      if (args.includes('commander-audit')) return during(api), ok('', audit);
      if (args.includes('commander-acceptance-evidence')) {
        fs.writeFileSync(value('--out'), JSON.stringify(acceptanceFor(rows, value('--expect-revision'))));
        return ok('', 1);
      }
      return ok();
    }
    assert.equal(command, 'pwsh');
    if (pwshCall(args, unknown) === 'build') return ok();
    fs.writeFileSync(value('-Out'), JSON.stringify({ rows, missingCards }));
    return ok();
  };
  const api = {
    root, stateDir, fixtures, calls, said, branch,
    merge: sha => { tip = sha; },
    published: () => branch.length ? JSON.parse(branch.at(-1)) : undefined,
    // As on the Windows PC that runs the refresh, wherever the tests run: the build goes through pwsh.
    run: (args = [], at = now, env = { MAJIK_COMMANDER_STATE: stateDir, MAJIK_COMMANDER_FIXTURES: fixtures },
      platform = 'win32') =>
      refresh({ args, env, run, now: at, repoRoot: path.join(root, 'repo'), say: m => said.push(m), pause: () => {},
        platform }),
    ran: (command, ...words) => calls.filter(call => isCall(call, command, ...words)).length,
    built: () => calls.filter(isBuild).length,
    committed: () => committed,
    body: () => body,
    state: () => JSON.parse(fs.readFileSync(path.join(stateDir, 'state.json'), 'utf8')),
    text: () => said.join('\n'),
  };
  return api;
}

const oneFewer = name => rows => {
  const row = rows.find(r => r.name === name);
  for (const seats of ['twoSeats', 'fourSeats']) { row[seats].refusedCards--; row[seats].problems--; }
};

const dispatch = ['gh', 'workflow', 'run', 'status-page.yml', '--repo', 'Majik-Gaming/majik', '--ref', 'main'];
/** The data branch as a first publication leaves it: the figures main has. */
const onBranch = (progress = current()) => {
  return [format({ ...progress,
    beingChecked: { revision: progress.other.revision, measured: progress.other.measured, count: 0, names: [],
      currentDeckCount: 0 } })];
};

test('an unchanged result publishes nothing, removes the worktree and is not measured again', () => {
  const w = world({ data: onBranch() });
  assert.equal(w.run(), 0, w.text());
  assert.match(w.text(), /No count changed; nothing to publish/);
  assert.equal(w.built(), 1);
  assert.equal(w.branch.length, 1);
  assert.equal(w.ran('gh', 'pr', 'list'), 1);
  assert.equal(w.ran('git', 'worktree', 'remove'), 2);
  assert.ok(!fs.existsSync(path.join(w.stateDir, 'lock')));
  assert.deepEqual(fs.readdirSync(w.stateDir).sort(), ['refresh.log', 'state.json'], 'no worktree or scratch is left');

  assert.equal(w.run([], now + 30 * 60 * 1000), 0);
  assert.match(w.said.at(-1), /Already measured/);
  assert.equal(w.built(), 1);
});

test('a scratch folder whose random name ends in gh is not a call of gh', t => {
  const made = fs.mkdtempSync;
  t.mock.method(fs, 'mkdtempSync', (prefix, ...more) => {
    if (path.basename(prefix) !== 'run-') return made(prefix, ...more);
    fs.mkdirSync(`${prefix}abcdgh`);
    return `${prefix}abcdgh`;
  });
  const w = world({ data: onBranch() });
  assert.equal(w.run(), 0, w.text());
  assert.ok(w.calls.some(call => call.args.some(arg => arg.endsWith('run-abcdgh'))), 'the folder was used');
  assert.equal(w.ran('gh', 'pr', 'list'), 1);
});

test('off Windows and in a CI job the build is dotnet itself, with no slot', () => {
  for (const [platform, env] of [['linux', {}], ['win32', { GITHUB_ACTIONS: 'true' }]]) {
    const w = world();
    assert.equal(w.run([], now, { MAJIK_COMMANDER_STATE: w.stateDir, MAJIK_COMMANDER_FIXTURES: w.fixtures, ...env },
      platform), 0, w.text());
    assert.equal(w.ran('dotnet', 'build'), 1, platform);
    assert.equal(w.ran('pwsh', '--'), 0, platform);
  }
});

test('a fetch of main that another fetch crossed is made again', () => {
  const w = world({ data: onBranch(), raced: 1 });
  assert.equal(w.run(), 0, w.text());
  assert.equal(w.ran('git', '+refs/heads/main:refs/remotes/origin/main'), 2);
});

test('a documentation merge and the scheduled run both refresh open work', () => {
  const w = world({ data: onBranch(), diff: 'docs/reference/proofs.md' });
  assert.equal(w.run(['--after-merge']), 0, w.text());
  assert.equal(w.run(['--timed']), 0, w.text());
  assert.equal(w.built(), 2);
  assert.equal(w.ran('gh', 'pr', 'list'), 2);
});
test('a changed count is pushed to the data branch and the page rebuilt, with no pull request', () => {
  const w = world({ edit: oneFewer('Temur Roar'), data: onBranch() });
  assert.equal(w.run(['--after-merge']), 0, w.text());
  assert.equal(w.branch.length, 2);
  const written = w.published();
  assert.equal(written.priority.revision, head);
  assert.equal(written.priority.measured, '2030-01-02T12:00Z');
  assert.equal(format(written), w.branch.at(-1));
  assert.ok(!w.branch.at(-1).includes(w.root), 'no local path is published');
  assert.equal(w.ran(...dispatch), 1);
  assert.equal(w.ran('gh', 'pr', 'create'), 0);
  assert.equal(w.ran('git', 'commit'), 0);
  assert.equal(w.ran('git', '--force', remote), 0);
  assert.equal(w.ran('git', 'push', '--quiet', remote, `${'3'.repeat(40)}:refs/heads/status-data`), 1);
  assert.equal(w.ran('git', 'commit-tree', '2'.repeat(40), '-p', '1'.padStart(40, 'c'), '-m',
    'Commander deck counts at bbbbbbbbb'), 1);
  assert.equal(w.state().revision, head);
});

test('the first publication creates the branch, counts changed or not', () => {
  const w = world();
  assert.equal(w.run(), 0, w.text());
  assert.equal(w.branch.length, 1);
  assert.equal(w.ran('git', 'commit-tree', '2'.repeat(40), '-m'), 1);
  assert.equal(w.ran(...dispatch), 1);
});

test('a bad tip is published over, and reported in the log', () => {
  const w = world({ data: [...onBranch(), '{"note":"Secret Card"}\n'] });
  assert.equal(w.run(), 0, w.text());
  assert.match(w.text(), /data branch failed the strict check/);
  assert.equal(w.branch.length, 3);
  assert.ok(!w.text().includes('Secret'));
});

test('a change in the other decks alone is published at once, and an open pull request does not stop it', () => {
  const w = world({ edit: oneFewer(current().other.decks[0].name), data: onBranch(),
    open: [{ number: 7, headRefName: 'chore/commander-progress-aaaaaaaaa' }] });
  assert.equal(w.run(['--timed']), 0, w.text());
  assert.equal(w.branch.length, 2);
  assert.equal(w.ran('gh', 'pr', 'create'), 0);
});

test('a merge arriving during a measurement is measured next, and only one runs at a time', () => {
  const newer = 'd'.repeat(40);
  let merged = false;
  const dated = current();
  dated.priority.measured = dated.other.measured = '2020-01-01';
  // The real time: the lock of the run under way must not look stale to the one that arrives.
  const w = world({ edit: oneFewer('Temur Roar'), data: onBranch(dated), during: inner => {
    if (merged) return;
    merged = true;
    inner.merge(newer);
    assert.equal(inner.run(['--after-merge'], Date.now()), 0, inner.text());
  } });
  assert.equal(w.run(['--after-merge'], Date.now()), 0, w.text());
  assert.match(w.text(), /will measure the newest revision next/);
  assert.equal(w.built(), 2);
  // The same counts at the newer revision: measured, and nothing more to publish.
  assert.equal(w.state().revision, newer);
  assert.equal(w.branch.length, 2);
  assert.ok(!fs.existsSync(path.join(w.stateDir, 'wanted')));
  assert.ok(!fs.existsSync(path.join(w.stateDir, 'lock')));
});

test('each measurement of one run is published with its own time', t => {
  t.mock.timers.enable({ apis: ['Date'], now });
  let rows;
  const w = world({ edit: r => { rows = r; }, data: onBranch(), during: inner => {
    oneFewer('Temur Roar')(rows);
    if (inner.branch.length > 1) return;
    t.mock.timers.tick(10 * 60 * 1000);
    inner.merge('d'.repeat(40));
    fs.writeFileSync(path.join(inner.stateDir, 'wanted'), '');
  } });
  assert.equal(w.run(['--after-merge'], null), 0, w.text());
  assert.deepEqual(w.branch.slice(1).map(text => JSON.parse(text).other.measured),
    ['2030-01-02T12:00Z', '2030-01-02T12:10Z']);
});

test('figures that fail the strict check are not pushed', () => {
  const w = world({ edit: rows => { rows.find(r => r.name === 'Temur Roar').distinctCards = 'Secret Card'; } });
  assert.equal(w.run(['--timed']), 2);
  assert.equal(w.ran('git', 'push'), 0);
  assert.equal(w.ran('gh', 'pr', 'list'), 1);
  assert.equal(w.ran('gh', 'workflow'), 0);
  assert.equal(w.ran('gh', 'pr', 'create'), 0);
  assert.ok(!w.text().includes('Secret'), w.text());
});

test('a failed push is tried again, and reported until a run succeeds', () => {
  const fail = { push: 1 };
  const w = world({ edit: oneFewer('Temur Roar'), data: onBranch(), fail });
  assert.equal(w.run(['--timed']), 2);
  assert.match(w.text(), /Pushing the figures failed/);
  assert.equal(w.state().revision, undefined);
  assert.equal(w.state().dispatch, false);
  assert.equal(w.ran(...dispatch), 0);
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 0\nfailed 1\n`);
  delete fail.push;
  assert.equal(w.run(['--timed'], now + hour), 0, w.text());
  assert.equal(w.branch.length, 2);
  assert.equal(health(w), `succeeded ${(now + hour) / 1000}\nperson 0\n`);
});

test('a failed run after a merge is reported without a timed task', () => {
  const w = world({ fail: { build: 1 } });
  assert.equal(w.run(['--after-merge']), 2);
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 0\nfailed 1\n`);
});

test('a run after a merge that cannot start is reported too', () => {
  const w = world();
  fs.rmSync(path.join(w.fixtures, 'majik-selected-40-local-fixture.json'));
  assert.equal(w.run(['--after-merge']), 2);
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 0\nfailed 1\n`);
});

test('a failed dispatch is tried again, with nothing left to measure', () => {
  const fail = { dispatch: 1 };
  const w = world({ edit: oneFewer('Temur Roar'), data: onBranch(), fail });
  assert.equal(w.run(), 2);
  assert.match(w.text(), /Starting the page build failed/);
  assert.equal(w.branch.length, 2);
  delete fail.dispatch;
  assert.equal(w.run([], now + hour), 0, w.text());
  assert.equal(w.ran(...dispatch), 2);
  assert.equal(w.built(), 1);
  assert.equal(w.run([], now + 2 * hour), 0);
  assert.equal(w.ran(...dispatch), 2);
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
  assert.equal(w.ran('git', 'worktree', 'remove', '--force', '--force'), 2);
  assert.ok(!fs.existsSync(path.join(w.stateDir, 'run-killed')));
});

const reportFor = (w, rows, revision) => {
  const file = path.join(w.root, 'report.json');
  fs.writeFileSync(file, JSON.stringify(acceptanceFor(rows, revision)));
  return ['--acceptance', file];
};

for (const [name, open, created] of [
  ["a fork's branch with the refresh name does not stop a recorded result",
    [{ number: 8, headRefName: 'chore/commander-progress-aaaaaaaaa', isCrossRepository: true }], 1],
  ['an open refresh pull request stops a recorded result before it builds',
    [{ number: 7, headRefName: 'chore/commander-progress-aaaaaaaaa' }], 0],
]) {
  test(name, () => {
    const rows = measuredRows(current());
    oneFewer('Temur Roar')(rows);
    const w = world({ edit: oneFewer('Temur Roar'), open });
    assert.equal(w.run(reportFor(w, rows, head)), 0, w.text());
    assert.equal(w.ran('gh', 'pr', 'create'), created);
    assert.equal(w.built(), created);
  });
}

test('a report of games played earlier is published on main as it is now, on no local branch', () => {
  const played = 'a'.repeat(40);
  const rows = measuredRows(current());
  const w = world({ edit: oneFewer('Temur Roar') });
  oneFewer('Temur Roar')(rows);
  const report = path.join(w.root, 'report.json');
  fs.writeFileSync(report, JSON.stringify(acceptanceFor(rows, played)));
  assert.equal(w.run(['--acceptance', report]), 0, w.text());
  assert.equal(w.ran('git', 'switch', '--quiet', '--detach', head), 1);
  assert.equal(w.ran('git', '--force-create'), 0);
  assert.equal(JSON.parse(w.committed()).priority.revision, played);
  // A recorded result is reviewed: it never goes to the data branch.
  assert.equal(w.branch.length, 0);
  assert.equal(w.ran(...dispatch), 0);
  assert.equal(w.ran('gh', 'pr', 'create', '--repo', 'Majik-Gaming/majik', '--draft', '--base', 'main', '--head',
    'chore/commander-progress-aaaaaaaaa'), 1);
  assert.match(w.body(), /^Project item: /m);
  assert.match(w.body(), /^Built by: Claude$/m);
  assert.match(w.body(), /^Client impact: none$/m);
  assert.match(w.body(), /Temur Roar: \d+ \/ \d+ to \d+ \/ \d+ cards refused/);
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
    assert.equal(w.ran('git', 'push'), 0);
    assert.equal(w.ran('gh', 'pr', 'create'), 0);
    assert.equal(w.ran('git', 'worktree', 'remove'), 2);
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

test('a newly measured count of different cards is a change even with the same deck totals', () => {
  const current = published18();
  const rows = measuredRows(current);
  const next = assemble({ rows, missingCards: 1000, current, acceptance: null, revision: head, measured: '2030-01-02' });
  assert.equal(next.missingCards, 1000);
  assert.deepEqual(changes(current, next), { priority: [], other: ['Different missing cards: unmeasured to 1000'] });
  assert.deepEqual(changes({ ...current, missingCards: 1000 }, next), { priority: [], other: [] });
});

test('merging the changed measurement script publishes the new count once', () => {
  const w = world({ main: published18, data: [format(published18())], audit: 0, missingCards: 1000,
    diff: 'tools/status-page/commander-measure.ps1\n' });
  assert.equal(w.run(), 0, w.text());
  assert.equal(w.published().missingCards, 1000);
  assert.equal(w.ran('git', 'push'), 1);
  assert.equal(w.run(['--force']), 0, w.text());
  assert.equal(w.ran('git', 'push'), 1);
});
const health = w => fs.readFileSync(path.join(w.stateDir, 'health'), 'utf8');

test('admitted decks without recorded games still publish the other 36 and ask for the games', () => {
  const w = world({ audit: 0, edit: otherMoved });
  assert.equal(w.run(['--timed']), 0, w.text());
  assert.match(w.text(), new RegExp(`tools/commander-acceptance\\.ps1 -ExpectedRevision ${head}`));
  const written = w.published();
  // The page must not go on showing refusals the decks no longer have.
  assert.deepEqual(written.priority.games, { outcome: 'AwaitingGames', observedGames: 0 });
  assert.equal(written.priority.revision, head);
  assert.ok(written.priority.decks.every(d => d.twoSeats.refusedCards === 0 && d.fourSeats.refusedCards === 0));
  assert.equal(written.other.revision, head);
  assert.equal(written.other.measured, '2030-01-02T12:00Z');
  assert.equal(w.ran('dotnet', 'commander-acceptance-evidence'), 0);
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 1\n`);
  // The next merge is measured again: no day's wait.
  w.merge('d'.repeat(40));
  assert.equal(w.run(['--timed'], now + 2 * hour), 0, w.text());
  assert.equal(w.built(), 2);
});

test('after a published Verified result a timed run publishes the other 36 and asks for nothing', () => {
  const w = world({ audit: 0, edit: otherMoved, main: published18 });
  assert.equal(w.run(['--timed']), 0, w.text());
  assert.doesNotMatch(w.text(), /commander-acceptance/);
  assert.deepEqual(w.published().priority, published18().priority);
  assert.equal(w.published().other.revision, head);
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
  assert.deepEqual(w.published().priority, awaiting().priority);
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 1\n`);
});

test('an emptied health file is armed again by a timed run that then fails', () => {
  const w = world({ fail: { build: 1 } });
  fs.writeFileSync(path.join(w.stateDir, 'health'), '');
  assert.equal(w.run(['--timed']), 2);
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 0\nfailed 1\n`);
});

test('a priority deck refused again after Verified is published as blocked', () => {
  const w = world({ audit: 1, edit: oneFewer('Temur Roar') });
  w.run(['--timed']);
  assert.equal(w.published().priority.games.outcome, 'AdmissionBlocked');
});

test('refuses a measurement that disagrees with a passing audit', () => {
  const w = world({ audit: 0 });
  assert.equal(w.run(), 2);
  assert.match(w.text(), /disagrees with the stock admission audit/);
  assert.equal(w.ran('gh', 'pr', 'create'), 0);
});

test('a timed run that fails leaves its last success to grow old, and a later one renews it', () => {
  const failing = world({ fail: { build: 1 } });
  assert.equal(failing.run(['--timed']), 2);
  assert.equal(health(failing), `succeeded ${now / 1000}\nperson 0\nfailed 1\n`, 'armed by the first run');
  assert.equal(failing.run(['--timed'], now + 30 * 60 * 1000), 2);
  assert.equal(failing.run(['--timed'], now + 30 * hour), 2);
  assert.equal(health(failing), `succeeded ${now / 1000}\nperson 0\nfailed 1\n`, 'no failure renews it');

  const w = world({ diff: '' });
  fs.writeFileSync(path.join(w.stateDir, 'health'), 'succeeded 1\nperson 0\n');
  assert.equal(w.run(), 0, w.text());
  assert.equal(health(w), `succeeded ${now / 1000}\nperson 0\n`, 'also a run by hand, or with nothing to do');
});

test('a run with nothing to do keeps the need for a person until the result is published', () => {
  for (const [main, person] of [[current, 1], [published18, 0]]) {
    const w = world({ state: { revision: head }, main });
    fs.writeFileSync(path.join(w.stateDir, 'health'), 'succeeded 1\nperson 1\n');
    assert.equal(w.run(), 0, w.text());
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
  const w = world({ audit: 0, edit: otherMoved, notAncestor: current().other.revision });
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
  const w = world({ fail: { build: 1 } });
  assert.equal(w.run(), 2);
  assert.match(w.text(), /The Release build failed \(exit 1\)/);
  assert.equal(w.ran('git', 'worktree', 'remove'), 2);
});

test('--no-pr writes the figures to a file and leaves no state', () => {
  const w = world({ edit: oneFewer('Temur Roar') });
  const out = path.join(w.root, 'out.json');
  assert.equal(w.run(['--no-pr', '--out', out]), 0, w.text());
  assert.equal(JSON.parse(fs.readFileSync(out, 'utf8')).priority.revision, head);
  assert.equal(w.ran('gh', 'pr', 'list'), 1);
  assert.equal(w.ran('gh', 'workflow'), 0);
  assert.equal(w.ran('gh', 'pr', 'create'), 0);
  assert.ok(!fs.existsSync(path.join(w.stateDir, 'state.json')));
});

test('the written file is the published format, and only counts are a change', () => {
  const published = fs.readFileSync(new URL('commander-progress.json', import.meta.url), 'utf8').replaceAll('\r', '');
  assert.equal(format(JSON.parse(published)), published);
  const next = current();
  next.priority.revision = next.other.revision = head;
  next.priority.measured = next.other.measured = '2031-01-01';
  assert.deepEqual(changes(current(), next), { priority: [], other: [] });
  next.other.decks[0].twoSeats.deckProblems++;
  assert.equal(changes(current(), next).other.length, 1);
});

test('named evidence from a different revision is refused', () => {
  const data = current();
  assert.throws(() => assemble({
    rows: measuredRows(data), current: data, revision: head, measured: '2030-01-02',
    acceptance: { schemaVersion: 2, identity: { sourceRevision: 'a'.repeat(40) } },
  }), /another revision/);
});

test('a verified named report records only its selected deck', () => {
  const data = current();
  const deck = 'Keen Engineering';
  const rows = measuredRows(data);
  for (const row of rows.filter(row => [deck, ...priorityNames].includes(row.name)))
    row.twoSeats = row.fourSeats = { refusedCards: 0, deckProblems: 0, problems: 0 };
  const opponents = [...priorityNames].sort().slice(0, 3);
  const acceptance = {
    schemaVersion: 2, identity: { sourceRevision: head, manifestSetId, runId: 'b'.repeat(32) },
    decks: [deck], outcome: 'Verified', gamesVerified: true,
    admission: [deck, ...opponents].flatMap(name => [2, 4].map(seats =>
      ({ deck: name, seats, problems: 0, formatProblems: 0, refusedCards: 0 }))),
    games: [2, 4].flatMap(seats => {
      const order = [deck, ...opponents.slice(0, seats - 1)];
      return [0, 1].map(seed => ({ deck, seed, deckOrder: seed ? [order.at(-1), ...order.slice(0, -1)] : order,
        starter: 'A', winner: 'A', turns: 6, failures: [] }));
    }),
  };
  const next = () => assemble({ rows, acceptance, current: data, revision: head, measured: '2030-01-02' });
  assert.deepEqual(next().verifiedDecks, [{ deck, revision: head }]);
  assert.deepEqual(next().priority, data.priority);
  assert.deepEqual(next(), JSON.parse(format(next())));
  acceptance.games[0].failures = ['ContainedFault'];
  acceptance.games[0].winner = null;
  assert.throws(next, /does not match/);
  acceptance.outcome = 'GameplayFailed';
  acceptance.gamesVerified = false;
  assert.equal(next().verifiedDecks, undefined);
});

test('a failed work reading clears the old list and publishes the deck figures', () => {
  const w = world({ data: onBranch(), fail: { workReading: 1 } });
  assert.equal(w.run(['--force']), 0, w.text());
  assert.equal(w.branch.length, 2);
  assert.match(w.text(), /Work being checked is unavailable/);
  assert.equal(w.published().beingChecked, undefined);
  assert.equal(w.published().focus, undefined);
  assert.equal(w.ran(...dispatch), 1);
});
