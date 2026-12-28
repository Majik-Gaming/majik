
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { DAY } from './estimate.mjs';

const records = 'Majik.Core/CardData/Records';
const poolFile = 'Majik.Core/CardData/Embedded/modern-cards.json.gz';
export const releaseDirectory = 'Majik.Core.Api.Tests/Definitions/released-cards';
const sha = /^[0-9a-f]{40}$/;
const zero = '0'.repeat(40);
const ordered = names => [...names].sort((a, b) => a.localeCompare(b, 'en-US') || (a < b ? -1 : Number(a > b)));
const difference = (left, right) => [...left].filter(name => !right.has(name));
const read = result => {
  if (result.status !== 0) throw new Error('The history of the card pool could not be read.');
  return result.stdout;
};

function deltas(text) {
  const parts = text.split('\0');
  const result = [];
  for (let i = 0; i < parts.length; i++) {
    const row = parts[i].trim();
    if (!row) continue;
    const match = /^:(000000|100644|100755) (000000|100644|100755) ([a-f0-9]{40}) ([a-f0-9]{40}) ([AMD])$/.exec(row);
    if (!match || !parts[i + 1]) throw new Error('A card change had an unexpected file type.');
    const [, , , old, next, status] = match;
    result.push({ file: parts[++i], old: old === zero ? null : old, next: next === zero ? null : next, status });
  }
  return result;
}

function firstParents(git, revision, time) {
  // Eight UTC dates cover the seven displayed dates, including time zones on either side of UTC.
  const cutoff = new Date(time - 8 * DAY).toISOString();
  const log = read(git('log', '--first-parent', '--since-as-filter=' + cutoff, '--diff-merges=first-parent',
    '--no-renames', '--raw', '--no-abbrev', '-z', '--format=%x1e%H%x00%P%x00%ct%x00%s%x00', revision,
  ));
  return log.split('\x1e').slice(1).map(chunk => {
    const start = chunk.split('\0', 4);
    const [id, parents, seconds, subject] = start;
    if (!sha.test(id) || !/^\d+$/.test(seconds) || !sha.test(parents.split(' ')[0]))
      throw new Error('A first-parent change could not be read.');
    const diff = chunk.slice(start.reduce((size, field) => size + field.length + 1, 0));
    return { id, parent: parents.split(' ')[0], time: Number(seconds) * 1000, subject, delta: relevantDeltas(diff) };
  });
}

// Other repository paths have no bearing on these counts and can have modes such as submodule or symlink.
function relevantDeltas(text) {
  const fields = text.split('\0');
  const relevant = [];
  for (let i = 0; i < fields.length; i++) {
    if (!fields[i].trim()) continue;
    const file = fields[++i];
    if (file === poolFile || file?.startsWith(records + '/') || file?.startsWith(releaseDirectory + '/'))
      relevant.push(fields[i - 1], file);
  }
  return deltas(relevant.join('\0'));
}

const poolAt = (git, revision) => read(git('rev-parse', revision + ':' + poolFile)).trim();
function recordsAt(git, revision) {
  return read(git('ls-tree', '-r', '-z', revision, '--', records)).split('\0').filter(Boolean)
    .filter(row => row.endsWith('.tsv')).map(row => {
      const match = /^100644 blob ([0-9a-f]{40})\t/.exec(row);
      if (!match) throw new Error('A card record was not a regular file.');
      return match[1];
    });
}

function patch(git, base, head, delta, beforePool, afterPool) {
  const full = beforePool !== afterPool;
  const changed = delta.filter(row => row.file.startsWith(records + '/') && row.file.endsWith('.tsv'));
  return {
    full,
    before: { pool: beforePool, records: full ? recordsAt(git, base) : changed.map(row => row.old).filter(Boolean) },
    after: { pool: afterPool, records: full ? recordsAt(git, head) : changed.map(row => row.next).filter(Boolean) },
    releases: delta.filter(row => row.status === 'A' && row.file.startsWith(releaseDirectory + '/') &&
      /\.(txt|tsv)$/.test(row.file)).map(row => row.next),
  };
}

function readBlobs(git, ids) {
  if (!ids.length) return new Map();
  const bytes = read(git('cat-file', '--batch', { input: ids.join('\n') + '\n', encoding: null }));
  const blobs = new Map();
  let offset = 0;
  for (const id of ids) {
    const end = bytes.indexOf(10, offset);
    const [object, kind, count] = bytes.toString('ascii', offset, end).split(' ');
    const size = Number(count);
    if (end < 0 || object !== id || kind !== 'blob' || !Number.isSafeInteger(size) ||
        size < 0 || bytes[end + 1 + size] !== 10) throw new Error('A card data object could not be read.');
    blobs.set(id, bytes.subarray(end + 1, end + 1 + size));
    offset = end + 2 + size;
  }
  if (offset !== bytes.length) throw new Error('The card data objects did not match the requested reading.');
  return blobs;
}

const script = fileURLToPath(new URL('card-verdicts.ps1', import.meta.url));
function measure({ git, run, bin, revision, currentPool }, edges) {
  const queries = edges.flatMap(({ before, after }) => [before, after]);
  const needed = [...new Set([
    ...queries.flatMap(query => [...query.pool === currentPool ? [] : [query.pool], ...query.records]),
    ...edges.flatMap(edge => edge.releases),
  ])];
  if (needed.some(id => !sha.test(id))) throw new Error('A card data object had an invalid revision.');
  const blobs = readBlobs(git, needed);
  const scratch = fs.mkdtempSync(path.join(os.tmpdir(), 'majik-card-work-'));
  try {
    const objects = path.join(scratch, 'objects');
    const input = path.join(scratch, 'input.json');
    const output = path.join(scratch, 'verdicts.json');
    let offset = 0;
    const locations = Object.fromEntries([...blobs].map(([id, bytes]) => {
      const location = { offset, size: bytes.length };
      offset += bytes.length;
      return [id, location];
    }));
    fs.writeFileSync(objects, Buffer.concat([...blobs.values()], offset));
    fs.writeFileSync(input, JSON.stringify({ objects: locations, queries, currentPool }));
    const result = run('pwsh', ['-NoProfile', '-File', script, '-Bin', bin, '-Revision', revision,
      '-Out', output, '-Plan', input, '-Objects', objects]);
    if (result.status !== 0) throw new Error('The public card verdicts could not be read.');
    const { pool, playable, sides } = JSON.parse(fs.readFileSync(output, 'utf8'));
    if (sides.length !== queries.length) throw new Error('The card verdicts did not match the requested reading.');
    return { pool: new Set(pool), playable: new Set(playable), edges: edges.map((edge, index) => ({
      ...edge, before: sides[index * 2], after: sides[index * 2 + 1],
      heading: edge.releases.map(id => releaseHeading(blobs.get(id).toString('utf8'))).find(Boolean),
    })) };
  } finally {
    fs.rmSync(scratch, { recursive: true, force: true });
  }
}

export function releaseHeading(text) {
  const heading = /^# ([^\u0000-\u001f\u007f]{1,180})(?:\r?\n|$)/.exec(text.replace(/^\uFEFF/, ''))?.[1].trim();
  return heading || null;
}

export function reconcileHistory(edges, playable) {
  let current = new Set(playable);
  return edges.map(({ before, after, full, time, subject, heading, id }) => {
    const earlier = new Set(before);
    const later = new Set(after);
    const gains = ordered(difference(later, earlier));
    const losses = ordered(difference(earlier, later));
    const total = current.size;
    if (after.some(name => !current.has(name)) || losses.some(name => current.has(name)) ||
        (full && later.size !== total)) throw new Error('The card verdicts disagree with the playable total.');
    if (full) current = earlier;
    else {
      for (const name of later) current.delete(name);
      for (const name of earlier) current.add(name);
    }
    if (total - current.size !== gains.length - losses.length)
      throw new Error('The change and playable totals disagree.');
    return { id, subject, heading, time, gains, losses, beforeTotal: current.size, afterTotal: total };
  });
}

const landedQuery = `query($owner: String!, $name: String!, $revision: GitObjectID!, $endCursor: String) {
  repository(owner: $owner, name: $name) {
    object(oid: $revision) { ... on Commit { history(first: 100, after: $endCursor) {
      pageInfo { hasNextPage endCursor }
      nodes { oid associatedPullRequests(first: 5) { nodes { mergedAt mergeCommit { oid } } } }
    } } }
  }
}`;

/**
 * When each commit reached main: the time its pull request merged. The commit's own time is when the merge queue made
 * it to test it, often 20 minutes earlier, which can be the day before. One request reads 100 commits. A commit
 * without a merged pull request keeps its own time.
 */
export function landedTimes(run, revision, commits) {
  const wanted = new Set(commits);
  const times = new Map();
  let cursor = null;
  try {
    while (wanted.size) {
      const result = run('gh', ['api', 'graphql', '-f', 'query=' + landedQuery, '-f', 'owner=Majik-Gaming',
        '-f', 'name=majik', '-f', 'revision=' + revision, ...cursor ? ['-f', 'endCursor=' + cursor] : []]);
      if (result.status !== 0) throw new Error();
      const { nodes, pageInfo } = JSON.parse(result.stdout).data.repository.object.history;
      for (const { oid, associatedPullRequests } of nodes) {
        if (!wanted.delete(oid)) continue;
        const merged = Date.parse(associatedPullRequests.nodes.find(pr => pr.mergeCommit?.oid === oid)?.mergedAt);
        if (Number.isFinite(merged)) times.set(oid, merged);
      }
      if (!pageInfo.hasNextPage) break;
      cursor = pageInfo.endCursor;
    }
  } catch {
    throw new Error('GitHub could not say when the changes landed.');
  }
  return times;
}

export function pageCardWork({ git, run, bin, revision, time, total }) {
  const currentPool = poolAt(git, revision);
  let afterPool = currentPool;
  const edges = firstParents(git, revision, time).map(({ id, parent, delta, ...change }) => {
    const poolChange = delta.find(row => row.file === poolFile);
    if (poolChange && poolChange.next !== afterPool) throw new Error('The pool history did not join up.');
    const beforePool = poolChange?.old ?? afterPool;
    const edge = { ...change, id, ...patch(git, parent, id, delta, beforePool, afterPool) };
    afterPool = beforePool;
    return edge;
  });
  const measured = measure({ git, run, bin, revision, currentPool }, edges);
  if (measured.playable.size !== total) throw new Error('The playable names disagree with the catalog total.');
  const landed = landedTimes(run, revision, measured.edges.map(edge => edge.id));
  const changes = reconcileHistory(measured.edges, measured.playable)
    .map(change => ({ ...change, time: landed.get(change.id) ?? change.time }));
  return { pool: measured.pool, playable: measured.playable, changes };
}

export function judgeOpen({ git, run, main, bin }, heads) {
  const currentPool = poolAt(git, main);
  const patches = heads.map(head => {
    const base = read(git('merge-base', main, head)).trim();
    if (!sha.test(base) || !sha.test(head)) throw new Error('An open change has no readable merge base.');
    const delta = deltas(read(git('diff', '--raw', '--no-abbrev', '-z', '--no-renames', base, head, '--',
      records, poolFile, releaseDirectory)));
    return patch(git, base, head, delta, poolAt(git, base), poolAt(git, head));
  });
  return measure({ git, run, bin, revision: main, currentPool }, patches);
}
