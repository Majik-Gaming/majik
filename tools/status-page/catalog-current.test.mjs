import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { downloadPublication, PreviousCatalog, reports, verifyPublication, writeRevision } from './catalog-current.mjs';

const sha = 'a'.repeat(40);
const other = 'b'.repeat(40);
const summary = 'metric\tdone\ttotal\ncards playable\t1\t2\n';
const ranks = 'rank\tunit\tunlocks\n1\tfamily:alpha\t1\n';

async function fixture(t) {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'majik-catalog-'));
  t.after(() => fs.rm(root, { recursive: true, force: true }));
  const built = path.join(root, 'built');
  const published = path.join(root, 'published');
  await fs.mkdir(built);
  for (const file of reports) {
    const content = file === 'summary.tsv' ? summary : file === 'next.tsv' ? ranks : 'key\tvalue\nalpha\t1\n';
    await fs.writeFile(path.join(built, file), content);
  }
  await fs.cp(built, published, { recursive: true });
  await writeRevision(published, sha);
  return { built, published, download: path.join(root, 'download') };
}

test('verifies a complete, revision-labelled publication', async t => {
  const { built, published } = await fixture(t);
  await verifyPublication(built, published, sha);
});

test('prepares a catalog when started through a folder link', async t => {
  const { built, published } = await fixture(t);
  const linked = path.join(path.dirname(built), 'status-page-link');
  await fs.symlink(fileURLToPath(new URL('.', import.meta.url)), linked, 'junction');
  const script = path.join(linked, 'catalog-current.mjs');
  const options = { encoding: 'utf8', env: { ...process.env, GITHUB_STEP_SUMMARY: '' } };
  const run = spawnSync(process.execPath, [script, 'prepare', built, sha], options);
  assert.equal(run.status, 0, run.stderr);
  const revision = path.join(built, 'revision.json');
  assert.equal(JSON.parse(await fs.readFile(revision, 'utf8')).sha, sha);
  await fs.unlink(revision);
  const verifyScript = process.platform === 'win32' ? path.join(linked.toUpperCase(), 'CATALOG-CURRENT.mjs') : script;
  const verify = spawnSync(process.execPath, [verifyScript, 'verify', built, published, sha], options);
  assert.equal(verify.status, 0, verify.stderr);
  assert.match(verify.stdout, /Catalog publication matches/);
});

test('rejects a different SHA and a missing file without changing the publication', async t => {
  const { built, published } = await fixture(t);
  const revision = path.join(published, 'revision.json');
  const wrong = (await fs.readFile(revision, 'utf8')).replace(sha, other);
  await fs.writeFile(revision, wrong);
  await assert.rejects(verifyPublication(built, published, sha), /revision\.json.*published b+.*expected a+/);
  assert.equal(await fs.readFile(revision, 'utf8'), wrong);

  await fs.writeFile(revision, wrong.replace(other, sha));
  const file = path.join(published, 'pairs.tsv');
  await fs.rm(file);
  await assert.rejects(verifyPublication(built, published, sha), /pairs\.tsv.*missing/);
  await assert.rejects(fs.access(file), { code: 'ENOENT' });
});

for (const [file, stale, key] of [
  ['summary.tsv', summary.replace('1\t2', '0\t2'), 'cards playable'],
  ['next.tsv', ranks.replace('family:alpha', 'family:beta'), 'family:alpha'],
]) {
  test(`rejects stale ${file} bytes even with the correct SHA`, async t => {
    const { built, published } = await fixture(t);
    const target = path.join(published, file);
    await fs.writeFile(target, stale);
    await assert.rejects(verifyPublication(built, published, sha),
      error => error.message.includes(file) && error.message.includes(key) && error.message.includes(sha));
    assert.equal(await fs.readFile(target, 'utf8'), stale);
  });
}

test('rejects extra report names and keeps their bytes', async t => {
  const { built, published } = await fixture(t);
  const extra = path.join(published, 'obsolete.tsv');
  await fs.writeFile(extra, 'old');
  await assert.rejects(verifyPublication(built, published, sha), /obsolete\.tsv.*unexpected/);
  assert.equal(await fs.readFile(extra, 'utf8'), 'old');
  await fs.rm(path.join(built, 'rows.tsv'));
  await assert.rejects(writeRevision(built, sha), /rows\.tsv.*missing/);
});

test('downloads without using cached copies and detects deployment during the read', async t => {
  const { built, published, download } = await fixture(t);
  const url = 'https://example.invalid/catalog/';
  const respond = async address => {
    const { pathname, searchParams } = new URL(address);
    assert.ok(searchParams.has('revision'));
    return new Response(await fs.readFile(path.join(published, path.basename(pathname))));
  };
  await downloadPublication(url, download, sha, respond);
  await verifyPublication(built, download, sha);

  let revisions = 0;
  await assert.rejects(downloadPublication(url, download, sha, async address => {
    if (address.pathname.endsWith('/revision.json') && ++revisions === 2)
      return new Response(JSON.stringify({ sha: other, files: reports }));
    return respond(address);
  }), /deployment changed during download/);
  await assert.rejects(downloadPublication(url, download, sha, address =>
    address.pathname.endsWith('/pairs.tsv') ? new Response(null, { status: 404 }) : respond(address)),
  /pairs\.tsv.*HTTP 404/);
  await assert.rejects(downloadPublication(url, download, sha, async address => {
    if (address.pathname.endsWith('/summary.tsv')) throw new Error('network unavailable');
    return respond(address);
  }), /summary\.tsv.*network unavailable/);
});

test('recognizes the previous publication before it tries to download the two new reports', async t => {
  const { download } = await fixture(t);
  const previous = reports.filter(name => name !== 'needs.tsv' && name !== 'parts.tsv');
  const check = (published, files) => downloadPublication('https://example.invalid/catalog/', download, sha, address => {
    assert.match(address.pathname, /revision\.json$/);
    return new Response(JSON.stringify({ sha: published, files }));
  });
  await assert.rejects(check(other, previous), PreviousCatalog);
  await assert.rejects(check(sha, previous), /needs\.tsv.*missing/);
  await assert.rejects(check(other, previous.slice(1)), /published .* expected/);
});
