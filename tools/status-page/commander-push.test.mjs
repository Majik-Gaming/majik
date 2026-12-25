// Tests of the push of refresh-commander.mjs with the real git and a local bare repository in place of GitHub;
// gh, the build and the measurement are stand-ins:
//   tools/test-slot.sh --light -- node --test tools/status-page/commander-push.test.mjs
import test, { afterEach } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { format, priorityNames } from './commander-progress.mjs';
import { refresh, runner } from './refresh-commander.mjs';
import { pwshCall, unfinished } from './test-stubs.mjs';

const branch = 'refs/heads/status-data';
const published = () => unfinished(JSON.parse(fs.readFileSync(new URL('commander-progress.json', import.meta.url), 'utf8')));

/** pwsh calls the stub did not know. */
const unknown = [];
afterEach(() => assert.deepEqual(unknown.splice(0), []));

/** A clone with a person's identity and unrelated files, its "GitHub", and refresh() with real git. */
function world(t) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'commander-push-'));
  t.after(() => fs.rmSync(root, { recursive: true, force: true, maxRetries: 3 }));
  const [bare, clone, state, fixtures] = ['remote.git', 'clone', 'state', 'fixtures'].map(name => path.join(root, name));
  // Every git call here and in refresh() goes to the bare repository instead of GitHub.
  const config = {
    [`url.${bare.replaceAll('\\', '/')}.insteadOf`]: 'https://github.com/Majik-Gaming/majik.git',
    // A mistake here must never reach the real repository.
    'protocol.https.allow': 'never',
    'user.name': 'Private Person', 'user.email': 'private@example.invalid', 'core.autocrlf': 'true',
    'commit.gpgsign': 'true', 'push.followTags': 'true',
  };
  const env = { GIT_CONFIG_COUNT: String(Object.keys(config).length), TZ: 'JST-9' };
  Object.entries(config).forEach(([key, value], i) => {
    env[`GIT_CONFIG_KEY_${i}`] = key;
    env[`GIT_CONFIG_VALUE_${i}`] = value;
  });
  const git = (cwd, ...args) => execFileSync('git', ['-C', cwd, ...args], { encoding: 'utf8', env: { ...process.env, ...env } }).trim();
  const commit = message => {
    git(clone, 'add', '-A');
    git(clone, 'commit', '-q', '--no-gpg-sign', '--allow-empty', '-m', message);
    git(clone, 'push', '-q', bare, 'HEAD:refs/heads/main');
    return git(clone, 'rev-parse', 'HEAD');
  };
  for (const folder of [bare, clone, fixtures]) fs.mkdirSync(folder);
  git(bare, 'init', '-q', '--bare');
  git(clone, 'init', '-q', '-b', 'main');
  for (const name of ['majik-four-precons-full-lists.json', 'majik-selected-40-local-fixture.json'])
    fs.writeFileSync(path.join(fixtures, name), '["Secret Card"]');
  const measured = commit('measured');
  const figures = published();
  figures.priority.revision = figures.other.revision = measured;
  figures.priority.measured = figures.other.measured = '2026-12-01';
  // One refused card in each priority deck, whatever the page shows today.
  for (const deck of figures.priority.decks) deck.twoSeats = deck.fourSeats = { refusedCards: 1, deckProblems: 0 };
  figures.priority.games = { outcome: 'AdmissionBlocked', observedGames: 0 };
  fs.mkdirSync(path.join(clone, 'tools', 'status-page'), { recursive: true });
  fs.writeFileSync(path.join(clone, 'tools', 'status-page', 'commander-progress.json'), format(figures));
  const first = commit('page');
  // Work in progress in the checkout, staged and not: none of it may be published.
  fs.writeFileSync(path.join(clone, 'private.txt'), 'Secret Card');
  fs.writeFileSync(path.join(clone, 'staged.txt'), 'Secret Card');
  git(clone, 'add', 'staged.txt');

  const world = { root, bare, clone, state, first, figures, dispatched: 0, during: () => {}, after: () => {} };
  world.git = (...args) => git(bare, ...args);
  world.merge = () => {
    const tree = git(clone, 'rev-parse', 'HEAD^{tree}');
    const next = git(clone, 'commit-tree', tree, '-p', git(bare, 'rev-parse', 'refs/heads/main'), '-m', 'merge');
    git(clone, 'push', '-q', bare, `${next}:refs/heads/main`);
    return next;
  };
  const rows = () => [...figures.priority.decks, ...figures.other.decks].map(deck => ({ ...deck,
    ...Object.fromEntries(['twoSeats', 'fourSeats'].map(seats =>
      [seats, { ...deck[seats], problems: deck[seats].refusedCards + deck[seats].deckProblems }])) }));
  const run = (command, args, options = {}) => {
    const value = flag => args[args.indexOf(flag) + 1];
    const ok = (status = 0) => ({ status, stdout: '', stderr: '' });
    if (command === 'git') {
      const result = runner(command, args, { ...options, env: { ...env, ...options.env } });
      if (args.includes('push')) world.after();
      return result;
    }
    if (command === 'gh') return world.dispatched++, ok(world.dispatchFails ? 1 : 0);
    if (command === 'pwsh') {
      if (pwshCall(args, unknown) === 'build') return ok();
      fs.writeFileSync(value('-Out'), JSON.stringify(rows()));
      world.during();
      return ok();
    }
    if (args.includes('commander-acceptance-evidence'))
      fs.writeFileSync(value('--out'), JSON.stringify({
        identity: { sourceRevision: value('--expect-revision') }, outcome: 'AdmissionBlocked', observedGames: 0,
        admission: rows().filter(r => priorityNames.includes(r.name)).flatMap(r => [[2, r.twoSeats], [4, r.fourSeats]]
          .map(([seats, c]) => ({ deck: r.name, seats, problems: c.problems, formatProblems: c.deckProblems, refusedCards: c.refusedCards }))),
      }));
    return ok(args[0] === 'build' ? 0 : 1);
  };
  world.said = [];
  // As on the Windows PC that runs the refresh, wherever the tests run: the build goes through pwsh.
  world.run = (...args) => refresh({ args, run, repoRoot: clone, say: m => world.said.push(m), platform: 'win32',
    env: { MAJIK_COMMANDER_STATE: state, MAJIK_COMMANDER_FIXTURES: fixtures } });
  world.count = n => { figures.other.decks[0].twoSeats.refusedCards = figures.other.decks[0].fourSeats.refusedCards = n; };
  return world;
}

test('a publication is one commit with one file, a neutral identity and no other content', t => {
  const w = world(t);
  assert.equal(w.run('--force'), 0, w.said.join('\n'));
  w.count(3);
  assert.equal(w.run('--force'), 0, w.said.join('\n'));
  assert.equal(w.git('rev-list', '--count', branch), '2');
  assert.equal(w.git('for-each-ref', '--format=%(refname)'), `refs/heads/main\n${branch}`);
  assert.equal(w.git('rev-parse', 'refs/heads/main'), w.first, 'main is not touched');
  for (const commit of w.git('rev-list', branch).split('\n')) {
    assert.match(w.git('ls-tree', '-r', commit), /^100644 blob [0-9a-f]{40}\tcommander-progress\.json$/);
    const [headers, message] = w.git('cat-file', 'commit', commit).split('\n\n');
    // The whole commit: no signature, no local time zone, nobody's name.
    assert.match(headers, new RegExp('^tree [0-9a-f]{40}\\n(parent [0-9a-f]{40}\\n)?' +
      'author Majik status refresh <status-refresh@majik\\.invalid> \\d+ \\+0000\\n' +
      'committer Majik status refresh <status-refresh@majik\\.invalid> \\d+ \\+0000$'));
    assert.equal(message, `Commander deck counts at ${w.first.slice(0, 9)}`);
  }
  const text = w.git('show', `${branch}:commander-progress.json`);
  assert.ok(!text.includes('Secret') && !text.includes('\r'));
  assert.equal(JSON.parse(text).other.decks.find(d => d.name === w.figures.other.decks[0].name).twoSeats.refusedCards, 3);
  assert.equal(w.dispatched, 2);
});

test('a push that lost a race is refused, and the next run publishes on top of the winner', t => {
  const w = world(t);
  assert.equal(w.run('--force'), 0, w.said.join('\n'));
  w.count(3);
  let winner;
  w.during = () => {
    winner = w.git('-c', 'user.name=x', '-c', 'user.email=x@invalid', 'commit-tree', `${branch}^{tree}`, '-p', branch, '-m', 'other');
    w.git('update-ref', branch, winner);
  };
  assert.equal(w.run('--force'), 2);
  assert.match(w.said.at(-1), /Pushing the figures failed/);
  assert.equal(w.git('rev-parse', branch), winner);
  assert.equal(w.dispatched, 1);
  w.during = () => {};
  assert.equal(w.run('--force'), 0, w.said.join('\n'));
  assert.equal(w.git('rev-parse', `${branch}~1`), winner);
});

test('a run killed after its push leaves the page build to the next one', t => {
  const w = world(t);
  // A kill runs no handler: keep the state as it was at the push.
  const stateFile = path.join(w.state, 'state.json');
  let atPush;
  w.after = () => { atPush = fs.readFileSync(stateFile, 'utf8'); };
  assert.equal(w.run('--force'), 0, w.said.join('\n'));
  fs.writeFileSync(stateFile, atPush);
  w.after = () => {};
  assert.equal(w.run(), 0, w.said.join('\n'));
  assert.equal(w.dispatched, 2);
  assert.equal(JSON.parse(fs.readFileSync(stateFile, 'utf8')).dispatch, false);
});

test('an older measurement that ends later does not replace a newer one', t => {
  const w = world(t);
  assert.equal(w.run('--force'), 0, w.said.join('\n'));
  // A newer revision is published while this run still measures the old one.
  const text = JSON.parse(w.git('show', `${branch}:commander-progress.json`));
  w.count(3);
  let newest;
  w.during = () => {
    const newer = w.merge();
    text.priority.revision = text.other.revision = newer;
    const file = path.join(w.root, 'newer.json');
    fs.writeFileSync(file, format(text));
    const blob = w.git('hash-object', '-w', '--no-filters', file);
    const tree = execFileSync('git', ['-C', w.bare, 'mktree'], { encoding: 'utf8', input: `100644 blob ${blob}\tcommander-progress.json\n` }).trim();
    newest = w.git('commit-tree', tree, '-p', branch, '-m', 'newer');
    w.git('update-ref', branch, newest);
  };
  assert.equal(w.run('--force'), 2);
  assert.equal(w.git('rev-parse', branch), newest);
});
