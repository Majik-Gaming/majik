// Validate a publication against reports independently generated from one pinned revision.
import { spawnSync } from 'node:child_process';
import { createHash, randomUUID } from 'node:crypto';
import { existsSync, realpathSync } from 'node:fs';
import fs from 'node:fs/promises';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

export const reports = ['catalog-owners.tsv', 'families.tsv', 'needs.tsv', 'next.tsv', 'nodes.tsv', 'pairs.tsv', 'parts.tsv',
  'rows.tsv', 'summary.tsv'];
const previousReports = reports.filter(name => name !== 'needs.tsv' && name !== 'parts.tsv');
const revisionFile = 'revision.json';

export class PreviousCatalog extends Error {}

function requireNames(actual, expected, sha) {
  for (const name of expected)
    if (!actual.includes(name)) throw new Error(`${sha} ${name}: missing from catalog`);
  for (const name of actual)
    if (!expected.includes(name)) throw new Error(`${sha} ${name}: unexpected catalog file`);
  if (actual.length !== expected.length) throw new Error(`${sha} ${revisionFile}: duplicate report names`);
}

function requireSha(sha) {
  if (!/^[0-9a-f]{40}$/.test(sha)) throw new Error(`Invalid catalog revision: ${sha}`);
}

export async function writeRevision(directory, sha) {
  requireSha(sha);
  requireNames(await fs.readdir(directory), reports, sha);
  const hashes = {};
  for (const file of reports) {
    const content = await fs.readFile(path.join(directory, file));
    if (content.length === 0) throw new Error(`${sha} ${file}: empty report`);
    hashes[file] = digest(content);
  }
  await fs.writeFile(path.join(directory, revisionFile), JSON.stringify({ sha, files: reports, hashes }) + '\n', { flag: 'wx' });
}

const digest = content => createHash('sha256').update(content).digest('hex');

function checkRevision(content, sha, downloading = false) {
  let revision;
  try {
    revision = JSON.parse(content.toString('utf8'));
  } catch {
    throw new Error(`${sha} ${revisionFile}: invalid JSON`);
  }
  if (revision?.sha !== sha) {
    if (downloading && /^[0-9a-f]{40}$/.test(revision?.sha) && Array.isArray(revision.files) &&
        revision.files.length === previousReports.length && previousReports.every(name => revision.files.includes(name)))
      throw new PreviousCatalog(`The publication at ${revision.sha} precedes the new work reports for ${sha}.`);
    throw new Error(`${revisionFile}: published ${revision?.sha ?? 'unknown'}, expected ${sha}; publication may be in flight`);
  }
  if (!Array.isArray(revision.files) || !revision.files.every(name => typeof name === 'string'))
    throw new Error(`${sha} ${revisionFile}: invalid report names`);
  requireNames(revision.files, reports, sha);
  return revision;
}

function firstDifference(expected, actual, file) {
  const left = expected.toString('utf8').split('\n');
  const right = actual.toString('utf8').split('\n');
  const line = left.findIndex((row, i) => row !== right[i]);
  const index = line < 0 ? left.length : line;
  if (index === 0) return 'header';
  const fields = (left[index] || right[index] || '').split('\t');
  if (file === 'next.tsv' || file === 'parts.tsv') return fields[1] || '(end of file)';
  if (file === 'pairs.tsv') return fields.slice(1, 3).join(' / ') || '(end of file)';
  return fields[0] || '(end of file)';
}

export async function verifyPublication(built, published, sha) {
  requireSha(sha);
  requireNames(await fs.readdir(built), reports, sha);
  requireNames(await fs.readdir(published), [...reports, revisionFile], sha);
  const revision = checkRevision(await fs.readFile(path.join(published, revisionFile)), sha);
  for (const file of reports) {
    const [expected, actual] = await Promise.all([fs.readFile(path.join(built, file)), fs.readFile(path.join(published, file))]);
    if (!expected.equals(actual))
      throw new Error(`${sha} ${file}: bytes differ at key ${firstDifference(expected, actual, file)}`);
    if (digest(actual) !== revision.hashes?.[file])
      throw new Error(`${sha} ${file}: published digest does not match ${revisionFile}`);
  }
}

export async function downloadPublication(base, directory, sha, fetchReport = fetch) {
  const nonce = randomUUID();
  const download = async (file, request) => {
    const url = new URL(file, base);
    url.searchParams.set('revision', `${sha}-${nonce}-${request}`);
    let response;
    try {
      response = await fetchReport(url, { cache: 'no-store', signal: AbortSignal.timeout(30_000) });
    } catch (error) {
      throw new Error(`${sha} ${file}: ${error.message}`, { cause: error });
    }
    if (!response.ok) throw new Error(`${sha} ${file}: HTTP ${response.status}`);
    return Buffer.from(await response.arrayBuffer());
  };

  await fs.mkdir(directory, { recursive: true });
  const before = await download(revisionFile, 'before');
  await fs.writeFile(path.join(directory, revisionFile), before);
  checkRevision(before, sha, true);
  const downloads = await Promise.allSettled(reports.map(async file =>
    fs.writeFile(path.join(directory, file), await download(file, 'report'))));
  const after = await download(revisionFile, 'after');
  if (!before.equals(after))
    throw new Error(`${sha} ${revisionFile}: deployment changed during download; retry against current main`);
  const failure = downloads.find(result => result.status === 'rejected');
  if (failure) throw failure.reason;
}

/** A push to the data branch younger than this may still be deploying. */
const deploying = 30 * 60;

/**
 * Rebuilds the page from the figures the publication can hold and compares the bytes: those on
 * COMMANDER_DATA_REF, read again if they do not match, and the ones before them while the newest are young.
 */
export async function checkPage(published, expected, catalog, env = process.env) {
  const ref = env.COMMANDER_DATA_REF;
  if (!ref) throw new Error('COMMANDER_DATA_REF is not set');
  const script = name => path.join(import.meta.dirname, name);
  const git = (...args) => spawnSync('git', ['-C', import.meta.dirname, ...args], { encoding: 'utf8' });
  const hosted = await fs.readFile(published);
  const matches = async dataRef => {
    const build = spawnSync(process.execPath, [script('build-status.mjs'), expected, catalog],
      { encoding: 'utf8', env: { ...env, COMMANDER_DATA_REF: dataRef } });
    if (build.status !== 0) throw new Error(`The page could not be rebuilt: ${build.stderr}`);
    return hosted.equals(await fs.readFile(expected));
  };
  if (await matches(ref)) return;
  // Fails where there is no such remote branch; the ref read above then stands.
  // Tried three times only where the workflow's limit ended a transfer that stood still.
  const stalled = () => git('fetch', '--quiet', '--no-tags', 'origin', `+refs/heads/status-data:${ref}`)
    .stderr?.includes('Operation too slow');
  for (let tries = 1; stalled() && tries < 3; tries++) await new Promise(resolve => setTimeout(resolve, 5000 * tries));
  if (await matches(ref)) return;
  const committed = Number(git('log', '-1', '--format=%ct', ref, '--').stdout.trim());
  if (committed && Date.now() / 1000 - committed < deploying && await matches(`${ref}~1`)) return;
  throw new Error('Published status page differs from the rebuild of this revision.');
}

async function main([mode, first, second, sha, base]) {
  if (mode === 'page' && first && second && sha && !base) {
    await checkPage(first, second, sha);
    return;
  }
  if (mode === 'prepare' && first && second && !sha) {
    await writeRevision(first, second);
    return;
  }
  if (!first || !second || !sha || (mode !== 'verify' && (mode !== 'check' || !base)))
    throw new Error('usage: catalog-current.mjs prepare DIR SHA | verify BUILT PUBLISHED SHA | check BUILT DOWNLOAD SHA URL' +
      ' | page PUBLISHED_HTML EXPECTED_HTML DIR');
  if (mode === 'check') await downloadPublication(base, second, sha);
  await verifyPublication(first, second, sha);
  const message = `Catalog publication matches ${sha} (${reports.length} reports).`;
  console.log(message);
  if (process.env.GITHUB_STEP_SUMMARY) await fs.appendFile(process.env.GITHUB_STEP_SUMMARY, message + '\n');
}

if (process.argv[1] && existsSync(process.argv[1]) && import.meta.url === pathToFileURL(realpathSync(process.argv[1])).href) {
  try {
    await main(process.argv.slice(2));
  } catch (error) {
    const message = error.message.replace(/[\r\n]/g, ' ');
    if (error instanceof PreviousCatalog) {
      console.log(`::warning::${message}`);
      process.exitCode = 75;
    } else {
      console.error(`::error::${message.replaceAll('%', '%25')}`);
      if (process.env.GITHUB_STEP_SUMMARY)
        await fs.appendFile(process.env.GITHUB_STEP_SUMMARY, `## Catalog verification failed\n\n    ${message}\n`);
      process.exitCode = 1;
    }
  }
}
