// A real fetch that another fetch of the same clone crosses:
//   tools/test-slot.sh --light -- node --test tools/status-page/fetch-retry.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { retryRaced, waits } from './fetch-retry.mjs';

/** A clone one commit behind its origin, whose ref a hook can move while a fetch is under way. */
function scenario(t) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'fetch-retry-')).replaceAll('\\', '/');
  t.after(() => fs.rmSync(root, { recursive: true, force: true }));
  const env = { ...process.env, GIT_CONFIG_GLOBAL: `${root}/config`, GIT_CONFIG_NOSYSTEM: '1', GIT_AUTHOR_NAME: 't',
    GIT_AUTHOR_EMAIL: 't@example.invalid', GIT_COMMITTER_NAME: 't', GIT_COMMITTER_EMAIL: 't@example.invalid' };
  // The hook runs on the remote's side, after the fetch has read the local ref and before it writes it.
  fs.writeFileSync(`${root}/hook`, `#!/bin/sh
if [ ! -e "${root}/moved" ]; then
  : >"${root}/moved"
  ( unset GIT_DIR; git -C "${root}/clone" update-ref refs/remotes/origin/main \\
    "$(git -C "${root}/clone" commit-tree -m elsewhere "$(git -C "${root}/clone" mktree </dev/null)")" )
fi
exec "$@"
`, { mode: 0o755 });
  fs.writeFileSync(`${root}/config`, `[uploadpack]\n\tpackObjectsHook = ${root}/hook\n`);
  const git = (...args) => execFileSync('git', args, { env, encoding: 'utf8' }).trim();
  const commit = message => {
    git('-C', `${root}/seed`, 'commit', '-q', '--allow-empty', '-m', message);
    git('-C', `${root}/seed`, 'push', '-q', `${root}/origin.git`, 'main');
  };
  git('init', '-q', '--bare', '-b', 'main', `${root}/origin.git`);
  git('init', '-q', '-b', 'main', `${root}/seed`);
  commit('one');
  git('clone', '-q', `${root}/origin.git`, `${root}/clone`);
  commit('two');
  const paused = [];
  let attempts = 0;
  const fetch = (from = 'origin') => retryRaced(() => {
    attempts++;
    return spawnSync('git', ['-C', `${root}/clone`, 'fetch', '--quiet', from, '+refs/heads/main:refs/remotes/origin/main'],
      { env, encoding: 'utf8' });
  }, ms => paused.push(ms));
  return { root, fetch, paused, attempts: () => attempts,
    here: () => git('-C', `${root}/clone`, 'rev-parse', 'refs/remotes/origin/main'),
    there: () => git('-C', `${root}/seed`, 'rev-parse', 'main') };
}

test('a ref that moved during the fetch is fetched again', t => {
  const s = scenario(t);
  const result = s.fetch();
  assert.equal(result.status, 0, result.stderr);
  assert.ok(fs.existsSync(`${s.root}/moved`), 'the ref did move');
  assert.equal(s.attempts(), 2);
  assert.deepEqual(s.paused, waits.slice(0, 1));
  assert.equal(s.here(), s.there());
});

test('a lock that stays is refused as before, after the last wait', t => {
  const s = scenario(t);
  fs.writeFileSync(`${s.root}/clone/.git/refs/remotes/origin/main.lock`, '');
  const result = s.fetch();
  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /cannot lock ref/);
  assert.equal(s.attempts(), waits.length + 1);
  assert.deepEqual(s.paused, waits);
});

test('another failure is refused at once', t => {
  const s = scenario(t);
  assert.notEqual(s.fetch(`${s.root}/nowhere.git`).status, 0);
  assert.equal(s.attempts(), 1);
});

// What git says, and whether it is tried again. The umbrella's tools/fetch-retry.test.mjs has the same cases.
const ref = "error: cannot lock ref 'refs/remotes/origin/main':";
const cases = [
  [`${ref} is at 1a but expected 2b\n`, true],
  [`${ref} reference already exists\n`, true],
  [`${ref} Unable to create 'C:/x/.git/refs/remotes/origin/main.lock': File exists.\n`, true],
  ["error: cannot lock ref 'refs/remotes/origin/a/b': 'refs/remotes/origin/a' exists; cannot create 'refs/remotes/origin/a/b'\n", false],
  [`${ref} Unable to create 'C:/x/.git/refs/remotes/origin/main.lock': Permission denied\n`, false],
  ["fatal: couldn't find remote ref refs/heads/main\n", false],
  ["fatal: 'nowhere' does not appear to be a git repository\n", false],
  ["fatal: unable to access 'http://127.0.0.1:1/r.git/': Could not connect to server\n", false],
  ["fatal: could not read Username for 'https://github.com': terminal prompts disabled\n", false],
  ["fatal: Authentication failed for 'https://github.com/x/y.git/'\n", false],
];

test('only a crossed fetch is tried again, and no more often than there are waits', () => {
  for (const [stderr, raced] of cases) {
    const paused = [];
    let attempts = 0;
    const result = retryRaced(() => { attempts++; return { status: 128, stderr }; }, ms => paused.push(ms));
    assert.equal(result.stderr, stderr);
    assert.equal(attempts, raced ? waits.length + 1 : 1, stderr);
    assert.deepEqual(paused, raced ? waits : [], stderr);
  }
});
