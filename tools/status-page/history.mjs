// The readings behind the status page's progress graphs: the catalog's daily history on the `metrics` branch and
// the Commander figures' history on the `status-data` branch. Both are data that could hold anything, so every
// value is checked, a bad one is left out, and no message quotes what was read.
import { dataFile, strict } from './commander-data.mjs';
import { arrange, cardsLeft } from './commander-progress.mjs';
import { DAY } from './estimate.mjs';

export const historyFile = 'catalog-history.tsv';
const maximumSize = 4 * 1024 * 1024;
const maximumCards = 1_000_000;
/** Above this many Commander readings only the last of each day is read. */
const everyReading = 60;
/** How far the writer's clock may be ahead of this one. */
const clockSkew = 60 * 60 * 1000;

const columns = {
  playable: 'cards playable done',
  total: 'cards playable total',
  // The catalog counts from before this column was added counted cards differently: a line without it is not
  // progress against the ones after it.
  counted: 'cards holding a node reading on one card only done',
};
const count = value => /^(0|[1-9]\d{0,6})$/.test(value ?? '') && +value <= maximumCards ? +value : null;

/** The history's usable lines as {key, playable, total}, or a refusal of the whole file. */
export function parseHistory(text) {
  const refuse = why => { throw new Error(`The catalog history ${why}.`); };
  if (text.length > maximumSize) refuse('is too large');
  const [header, ...lines] = text.split('\n').map(line => line.replace(/\r$/, '')).filter(Boolean);
  const names = header?.split('\t') ?? [];
  const at = Object.fromEntries(['date', 'commit', ...Object.values(columns)].map(name => [name, names.indexOf(name)]));
  if (Object.values(at).includes(-1) || new Set(names).size !== names.length) refuse('has not the columns it should');
  const rows = [];
  for (const line of lines) {
    const fields = line.split('\t');
    const date = fields[at.date];
    const commit = fields[at.commit];
    const playable = count(fields[at[columns.playable]]);
    const total = count(fields[at[columns.total]]);
    if (fields.length > names.length || !/^\d{4}-\d{2}-\d{2}$/.test(date) || !/^[0-9a-f]{7,40}$/.test(commit) ||
        playable === null || total === null || !total || playable > total || count(fields[at[columns.counted]]) === null)
      continue;
    rows.push({ key: `${date}\t${commit}\t${playable}`, playable, total });
  }
  return rows;
}

/** The commits of `ref` that write `file`, oldest first, as [commit, time in ms]; one that removes it is not one. */
function commitsOf(git, ref, file, now) {
  const log = git('log', '--reverse', '--diff-filter=AM', '--format=%H %ct', ref, '--', `:(top)${file}`);
  if (log.status !== 0) throw new Error('The branch could not be read.');
  return log.stdout.split('\n').filter(Boolean)
    .map(line => line.split(' '))
    .map(([commit, seconds]) => [commit, Number(seconds) * 1000])
    .filter(([, time]) => time > 0 && time <= now + clockSkew);
}

const show = (git, commit, file) => {
  const run = git('show', `${commit}:${file}`);
  return run.status === 0 ? run.stdout : null;
};

/**
 * The catalog's readings, oldest first, as {time, playable, total}. The lines are those of the newest file; the
 * time of each is that of the commit that first held it, which is when the reading was taken.
 */
export function readCatalogHistory({ git, ref, now = Date.now() }) {
  const commits = commitsOf(git, ref, historyFile, now);
  if (!commits.length) throw new Error('The branch holds no catalog history.');
  const times = new Map();
  let newest = null;
  for (const [commit, time] of commits) {
    const text = show(git, commit, historyFile);
    if (text === null) throw new Error('The catalog history could not be read.');
    let rows;
    try {
      rows = parseHistory(text);
    } catch (error) {
      if (commit === commits.at(-1)[0]) throw error;
      continue; // an older file that was wrong and has been put right
    }
    for (const row of rows) if (!times.has(row.key)) times.set(row.key, time);
    newest = rows;
  }
  if (!newest.length) throw new Error('The catalog history holds no line that can be read.');
  return newest.map(({ key, playable, total }) => ({ time: times.get(key), playable, total }))
    .sort((a, b) => a.time - b.time);
}

/** What one publication says: decks finished, and missing cards added up over all decks. */
export function deckCounts(progress) {
  const { total, finished, table } = arrange(progress);
  return {
    decks: total,
    finished: finished.length,
    missing: table.reduce((sum, deck) => sum + deck.left, 0),
  };
}

/**
 * The Commander readings, oldest first, as {time, decks, finished, missing}: each publication that passes the
 * strict check, or the last of each day once there are many. `checkedIn` and `mainRef` are the check's.
 */
export function readDeckHistory(options) {
  return readCommanderHistory(options).decks;
}

export function readCommanderHistory({ git, ref, checkedIn, mainRef, deckName, now = Date.now() }) {
  const commits = commitsOf(git, ref, dataFile, now);
  const main = git('rev-list', mainRef);
  if (main.status !== 0) throw new Error('main could not be read.');
  const merged = new Set(main.stdout.split('\n'));
  const slot = ([commit, time]) => commits.length > everyReading ? Math.floor(time / DAY) : commit;
  const readings = [];
  const taken = new Set();
  const selected = [];
  for (const entry of commits.toReversed()) {
    const [commit, time] = entry;
    if (!deckName && taken.has(slot(entry))) continue;
    const text = show(git, commit, dataFile);
    try {
      const progress = strict(text ?? '', { checkedIn, isMerged: revision => merged.has(revision), now });
      if (!taken.has(slot(entry))) {
        readings.push({ time, ...deckCounts(progress) });
        taken.add(slot(entry));
      }
      if (deckName) {
        const deck = [...progress.priority.decks, ...progress.other.decks].find(row => row.name === deckName);
        if (deck) selected.push({ time, left: cardsLeft(deck) });
      }
    } catch {
      // Not the published form: left out.
    }
  }
  return { decks: readings.reverse(), selected: selected.reverse() };
}
