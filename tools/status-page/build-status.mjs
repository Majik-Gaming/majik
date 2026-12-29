// Build a self-contained, reproducible page from the same checkout as the catalog. With COMMANDER_DATA_REF the
// Commander section takes the newer of the checked-in figures and those published to that ref
// (commander-data.mjs); COMMANDER_MAIN_REF (default HEAD) is main, for checking the commits they name.
// The progress graphs read the catalog's history from HISTORY_DATA_REF (the metrics branch) and the Commander
// figures' history from COMMANDER_DATA_REF (history.mjs); what cannot be read is left out with a warning.
import fs from 'node:fs';
import path from 'node:path';
import { execFileSync, spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { readFigures } from './commander-data.mjs';
import { deckCounts, readCatalogHistory, readDeckHistory } from './history.mjs';
import { renderProgress } from './progress.mjs';
import { arrange, renderCommanderProgress } from './commander-progress.mjs';

import { pageCardWork } from './card-verdicts.mjs';
import { readPublishedWork } from './latest-work.mjs';
import { renderChecking, renderCompleted, renderNext, workMeter } from './render-work.mjs';

const fail = message => { console.error(`build-status: ${message}`); process.exit(1); };
const [out, dir] = process.argv.slice(2);
if (!out || !dir) fail('usage: node build-status.mjs <out.html> <catalogDir>');

function table(file, key, columns) {
  const [header, ...rows] = fs.readFileSync(path.join(dir, file), 'utf8').split(/\r?\n/).filter(Boolean).map(l => l.split('\t'));
  const missing = [key, ...columns].filter(c => !header?.includes(c));
  if (missing.length) fail(`${file}: missing column(s): ${missing.join(', ')}`);
  if (new Set(header).size !== header.length) fail(`${file}: duplicate column`);
  const seen = new Set();
  return rows.map((fields, i) => {
    if (fields.length !== header.length) fail(`${file} line ${i + 2}: wrong column count`);
    const row = Object.fromEntries(header.map((k, j) => [k, fields[j]]));
    if (!row[key].trim() || seen.has(row[key])) fail(`${file}: empty or duplicate ${key} "${row[key]}"`);
    seen.add(row[key]);
    return row;
  });
}

function count(file, row, column, max = Number.MAX_SAFE_INTEGER) {
  const value = row[column];
  if (!/^(0|[1-9]\d*)$/.test(value) || !Number.isSafeInteger(+value) || +value > max)
    fail(`${file}: invalid ${column} "${value}" for ${Object.values(row)[0]}`);
  return +value;
}

const summary = Object.fromEntries(table('summary.tsv', 'metric', ['done', 'total']).map(r => {
  const total = count('summary.tsv', r, 'total');
  return [r.metric, [count('summary.tsv', r, 'done', total), total]];
}));
const headlines = [
  ['cards playable', 'Complete card records', 'Current proof for every line, including characteristics.'],
  ['lines', 'Rules-text lines covered', 'Every row on the line is proved. Excludes characteristics.'],
  ['rows', 'Ability rows proved', 'Distinct normalized abilities across the card pool.'],
  ['rows on 2 or more cards', 'Shared rows proved', 'The subset of rows found on at least two cards.'],
];
for (const [key] of headlines) if (!summary[key]) fail(`summary.tsv: missing metric: ${key}`);

// The catalog writer's "implemented" status only requires a record on a card with the row.
const stages = new Map([
  ['family proved', 'proved'],
  ['proved (own test)', 'proved'],
  ['implemented', 'record'],
  ['per-card games', 'partial'],
  ['reader exists', 'partial'],
  ['not started', 'none'],
]);
const empty = () => ({ proved: 0, partial: 0, record: 0, none: 0 });
const kinds = Object.create(null);
const groups = new Map();
const shared = [];
const rows = table('rows.tsv', 'row id', ['row', 'family', 'kind', 'cards', 'proved cards', 'examples', 'status', 'owner']);
const pool = summary['cards playable'][1];
let proved = 0;
for (const r of rows) {
  const cards = count('rows.tsv', r, 'cards', pool);
  const provedCards = count('rows.tsv', r, 'proved cards', cards);
  if (!cards || !r.kind.trim() || !r.row.trim() || !r.family.trim()) fail(`rows.tsv: invalid row ${r['row id']}`);
  const stage = stages.get(r.status) ?? fail(`rows.tsv: unknown status "${r.status}"`);
  const k = kinds[r.kind] ??= { rows: empty(), pairs: empty() };
  k.rows[stage]++;
  k.pairs[stage] += cards;
  const family = r.family.startsWith('candidate:') ? 'candidate' : r.family;
  const group = groups.get(family) ?? { rows: 0, done: 0, pairs: 0 };
  groups.set(family, group);
  group.rows++;
  group.pairs += cards;
  if (stage === 'proved') { proved++; group.done++; }
  if (cards >= 2) shared.push({
    text: r.row, kind: r.kind, cards, provedCards, stage, status: r.status,
    family: family === 'candidate' ? '' : family, owner: r.owner, examples: r.examples.replaceAll(' | ', ', '),
  });
}

function reconcile(key, done, total) {
  const [d, t] = summary[key];
  if (d !== done || t !== total) fail(`summary.tsv: ${key} ${d}/${t} disagrees with rows.tsv ${done}/${total}`);
}
reconcile('rows', proved, rows.length);
reconcile('rows on 2 or more cards', shared.filter(r => r.stage === 'proved').length, shared.length);
for (const [kind, { rows }] of Object.entries(kinds)) {
  const key = 'rows: ' + kind;
  if (summary[key]) reconcile(key, rows.proved, Object.values(rows).reduce((a, b) => a + b, 0));
}

const families = [];
for (const f of table('families.tsv', 'family', ['kind', 'rows', 'rows done', 'cards', 'status', 'owner', 'blocks'])) {
  const total = count('families.tsv', f, 'rows');
  const done = count('families.tsv', f, 'rows done', total);
  const pairs = count('families.tsv', f, 'cards');
  const group = groups.get(f.family);
  if (group?.rows !== total || group.done !== done || group.pairs !== pairs)
    fail(`families.tsv: ${f.family} disagrees with rows.tsv`);
  groups.delete(f.family);
  if (!['candidate', 'unique'].includes(f.family))
    families.push({ family: f.family, kind: f.kind, total, done, pairs, status: f.status, owner: f.owner, blocks: f.blocks });
}
if (groups.size) fail(`families.tsv: missing family ${groups.keys().next().value}`);

const parts = table('parts.tsv', 'node id', ['rank', 'finishes', 'finished', 'alone', 'reading', 'example']);
const next = [];
let finished = 0;
for (const [i, row] of parts.entries()) {
  if (count('parts.tsv', row, 'rank') !== i + 1) fail('parts.tsv: unexpected rank');
  const finishes = count('parts.tsv', row, 'finishes', pool);
  finished += finishes;
  if (count('parts.tsv', row, 'finished', pool) !== finished)
    fail('parts.tsv: unexpected total finished');
  count('parts.tsv', row, 'alone', finishes);
  if (!row.example.trim()) fail('parts.tsv: missing example');
  if (next.length < 5) next.push({ text: row.example, finishes });
}

const root = fileURLToPath(new URL('../../', import.meta.url));
const git = (...args) => execFileSync('git', ['-C', root, ...args], { encoding: 'utf8' }).trim();
const commit = process.env.GITHUB_SHA || git('rev-parse', 'HEAD');
if (!/^[0-9a-f]{40}$/.test(commit)) fail('invalid source revision');
const date = new Date(git('show', '-s', '--format=%cI', commit)).toISOString().slice(0, 16).replace('T', ' ');
const fmt = n => n.toLocaleString('en-US');
const tiles = headlines.slice(1).map(([key, label, note]) => {
  const [done, total] = summary[key];
  const percent = total ? 100 * done / total : 0;
  return `<article class="coverage-tile"><h3>${label}</h3>
    <div class="coverage-numbers"><strong class="coverage-value">${total ? percent.toFixed(1) + '%' : '—'}</strong>
      <span class="coverage-denominator">${fmt(done)} of ${fmt(total)}</span></div>
    <div class="bar" aria-hidden="true"><span class="proved" style="width:${percent}%"></span></div>
    <p>${note}</p></article>`;
}).join('\n');

const run = (file, args, options) => spawnSync(file, args, { encoding: 'utf8', maxBuffer: 256 * 1024 * 1024, ...options });
const gitIn = (...args) => {
  const options = typeof args.at(-1) === 'object' ? args.pop() : undefined;
  return run('git', ['-C', root, ...args], options);
};
const committed = Date.parse(git('show', '-s', '--format=%cI', commit));

/** The catalog's readings for the graphs, ending with this build's own figures, which count at the time of HEAD. */
function catalogReadings() {
  const ref = process.env.HISTORY_DATA_REF;
  let history;
  try {
    if (!ref) throw new Error('none');
    history = readCatalogHistory({ git: gitIn, ref });
  } catch {
    console.log('::warning::No history of the catalog was read; the page has no graphs of the card pool.');
    return null;
  }
  const open = 'cards not yet playable with a reading of one card only';
  if (!summary[open]) fail(`summary.tsv: missing metric: ${open}`);
  const [playable, total] = summary['cards playable'];
  // Later readings are left out, so that a page is the same however long after its commit it is rebuilt.
  return { readings: [...history.filter(r => r.time < committed), { time: committed, playable, total }], openOneOff: summary[open][0] };
}

function deckReadings(checkedIn, current) {
  const { COMMANDER_DATA_REF: ref, COMMANDER_MAIN_REF: mainRef = 'HEAD' } = process.env;
  if (!ref) return [];
  try {
    const figures = readDeckHistory({ git: gitIn, ref, checkedIn, mainRef });
    const last = figures.at(-1);
    if (!last) return figures;
    // A game result on main can reach the page before the next publication, or be voided by later refusals.
    // Leave each historical publication as it was and add the effective figures as the current page reading.
    const counts = deckCounts(current);
    if (last.finished !== counts.finished || last.missing !== counts.missing)
      figures.push({ time: Math.max(committed, last.time + 1), current: true, ...counts });
    return figures;
  } catch {
    console.log('::warning::No history of the Commander figures was read; the page has no graphs of the decks.');
    return [];
  }
}

function finishDates(progress) {
  const revisions = new Set(arrange(progress).finished.map(deck => deck.revision));
  const dates = new Map();
  for (const revision of revisions) {
    const result = gitIn('show', '-s', '--format=%cI', revision);
    const time = result.status === 0 ? Date.parse(result.stdout.trim()) : NaN;
    if (Number.isFinite(time)) dates.set(revision, new Date(time).toISOString().slice(0, 10));
  }
  return dates;
}

const data = { summary, kinds, shared, families, commit, progress: null };
const source = name => fs.readFileSync(new URL(name, import.meta.url), 'utf8');
const [playable, total] = summary['cards playable'];
const warn = message => console.log('::warning::' + message);
let slots;
try {
  const bin = process.env.STATUS_CARD_BIN;
  const cardWork = bin ? pageCardWork({ git: gitIn, run, bin, revision: commit, time: committed, total: playable }) : null;
  const progress = JSON.parse(source('commander-progress.json'));
  const { COMMANDER_DATA_REF: ref, COMMANDER_MAIN_REF: mainRef = commit } = process.env;
  const published = ref ? readFigures({ git: gitIn, ref, checkedIn: progress, mainRef, pool: cardWork?.pool }) : { progress };
  if (published.bad) warn('The newest published Commander figures failed the strict check; older ones are shown.');
  const current = published.progress;
  let checked;
  if (cardWork && !published.workUnavailable)
    checked = readPublishedWork({ git: gitIn, ref: published.source, legacy: current.beingChecked,
      pool: cardWork.pool, playable: cardWork.playable });
  // One time for the list, the figures and the graph: the newest of this commit, its landing and the open changes.
  const asOf = Math.max(committed, Date.parse(checked?.measured) || 0, ...cardWork?.changes.map(change => change.time) ?? []);
  const graphs = renderProgress({ catalog: catalogReadings(), decks: deckReadings(progress, current),
    missingCards: current.missingCards, completed: cardWork?.changes, asOf });
  data.progress = graphs.data;
  const headings = JSON.parse(source('work-summaries.json'));
  slots = {
    commit, short: commit.slice(0, 9), date, tiles,
    hero: workMeter(playable, total, cardWork?.changes, asOf, graphs.data?.cards?.range),
    completed: cardWork ? renderCompleted(cardWork.changes, asOf, headings) : '',
    checking: renderChecking(checked),
    next: renderNext(next), graphs: graphs.html,
    graphsLink: graphs.html ? '<a href="#progress">Progress</a>' : '',
    commander: renderCommanderProgress(current, graphs.commander, {
      dates: finishDates(current), previouslyVerified: published.previouslyVerified,
    }),
    data: JSON.stringify(data).replace(/</g, '\\u003c'),
    styles: source('status.css'),
    client: [source('status-client.js'), source('completed-days.mjs').replace(/^export /gm, ''),
      source('completed-client.js'), source('progress-charts.js')].join('\n'),
  };
} catch (error) {
  fail(error.message);
}
const html = source('status.html').replace(/\{\{(\w+)\}\}/g, (_, name) => {
  if (!Object.hasOwn(slots, name)) fail(`Unknown status page template slot: ${name}`);
  return slots[name];
});
fs.mkdirSync(path.dirname(path.resolve(out)), { recursive: true });
fs.writeFileSync(out, html);
console.log(`wrote ${path.basename(out)}: ${Math.round(Buffer.byteLength(html) / 1024)} KB, ${rows.length} rows, ${shared.length} shared, ${families.length} families, commit ${commit.slice(0, 9)}`);
