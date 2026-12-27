// Tests of how build-status.mjs and catalog-current.mjs take the Commander figures from the status-data branch,
// in a throwaway repository holding a copy of this folder:
//   tools/test-slot.sh --light -- node --test tools/status-page/commander-publication.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { format } from './commander-progress.mjs';
import { figures as progress } from './test-stubs.mjs';

const source = path.dirname(fileURLToPath(import.meta.url));
const dataRef = 'refs/heads/status-data';
const historyRef = 'refs/heads/metrics';

const tables = () => ({
  'summary.tsv': [
    ['metric', 'done', 'total'],
    ['rows', '2', '4'],
    ['cards playable', '2', '8'],
    ['lines', '3', '9'],
    ['rows on 2 or more cards', '1', '2'],
    ['cards not yet playable with a reading of one card only', '3', '6'],
  ],
  'rows.tsv': [
    ['row', 'family', 'kind', 'cards', 'examples', 'status', 'owner', 'row id', 'proved cards'],
    ['Draw a card. </script><img src=x>', 'draw-cards', 'spell', '5', 'A | B | C', 'family proved', '#12', '01', '2'],
    ['Flying', 'candidate:00ff', 'keyword', '2', 'D', 'per-card games', '', '00ff', '1'],
    ['Trample', 'unique', 'keyword', '1', 'E', 'proved (own test)', '', '02', '1'],
    ['Haste', 'unique', 'keyword', '1', 'F', 'not started', '', '03', '0'],
  ],
  'families.tsv': [
    ['family', 'kind', 'rows', 'rows done', 'cards', 'status', 'owner', 'blocks'],
    ['draw-cards', 'spell', '1', '1', '5', 'family proved', 'unowned', ''],
    ['candidate', 'keyword', '1', '0', '2', '-', '', ''],
    ['unique', 'keyword', '2', '1', '2', '-', '', ''],
  ],
  'next.tsv': [
    ['rank', 'unit', 'kind', 'unlocks', 'owner', 'unit text'],
    ['1', 'row:00ff', 'candidate row', '1', '#14', 'Flying'],
  ],
});

/** A repository whose main holds this folder; publish() adds a commit to its data branch. */
function repository(t, recordGames = () => {}) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'commander-page-'));
  t.after(() => fs.rmSync(root, { recursive: true, force: true, maxRetries: 3 }));
  const folder = path.join(root, 'tools', 'status-page');
  fs.cpSync(source, folder, { recursive: true });
  const git = (args, input, env) => execFileSync('git', ['-C', root, '-c', 'user.name=t', '-c', 'user.email=t@invalid',
    '-c', 'commit.gpgsign=false', '-c', 'core.autocrlf=false', ...args],
    { encoding: 'utf8', input, env: { ...process.env, ...env } }).trim();
  git(['init', '-q', '-b', 'main']);
  // The checked-in figures name a revision of the real repository.
  git(['commit', '-q', '--allow-empty', '-m', 'measured']);
  const measuredAt = git(['rev-parse', 'HEAD']);
  const checkedIn = progress();
  checkedIn.priority.revision = checkedIn.other.revision = measuredAt;
  recordGames(checkedIn, measuredAt);
  fs.writeFileSync(path.join(folder, 'commander-progress.json'), format(checkedIn));
  git(['add', '-A']);
  git(['commit', '-q', '-m', 'page']);
  const head = git(['rev-parse', 'HEAD']);

  const catalog = path.join(root, 'catalog');
  fs.mkdirSync(catalog);
  for (const [file, rows] of Object.entries(tables()))
    fs.writeFileSync(path.join(catalog, file), rows.map(r => r.join('\t')).join('\n') + '\n');

  /** A copy of the checked-in figures at head, with the other decks' first count lowered by `fewer`. */
  const figures = fewer => {
    const next = structuredClone(checkedIn);
    next.priority.revision = next.other.revision = head;
    next.other.measured = next.priority.measured = '2026-12-22T05:00Z';
    for (const seats of ['twoSeats', 'fourSeats']) next.other.decks[0][seats].refusedCards -= fewer;
    return next;
  };
  let parent;
  const publish = (text, ago = 0) => {
    const blob = git(['hash-object', '-w', '--stdin'], text);
    const tree = git(['mktree'], `100644 blob ${blob}\tcommander-progress.json\n`);
    const date = new Date(Date.now() - ago * 1000).toISOString();
    parent = git(['commit-tree', tree, '-m', 'data', ...parent ? ['-p', parent] : []], '',
      { GIT_AUTHOR_DATE: date, GIT_COMMITTER_DATE: date });
    git(['update-ref', dataRef, parent]);
  };
  const env = ref => ({ ...process.env, GITHUB_SHA: head, COMMANDER_DATA_REF: ref, COMMANDER_MAIN_REF: 'refs/heads/main',
    HISTORY_DATA_REF: historyRef, GITHUB_STEP_SUMMARY: '' });
  const build = (ref = dataRef) => {
    const out = path.join(root, 'site', 'index.html');
    const run = spawnSync(process.execPath, [path.join(folder, 'build-status.mjs'), out, catalog],
      { encoding: 'utf8', env: env(ref) });
    assert.equal(run.status, 0, run.stderr);
    return { html: fs.readFileSync(out, 'utf8'), said: run.stdout + run.stderr };
  };
  const page = html => {
    const published = path.join(root, 'published.html');
    fs.writeFileSync(published, html);
    return spawnSync(process.execPath, [path.join(folder, 'catalog-current.mjs'), 'page', published,
      path.join(root, 'expected.html'), catalog], { encoding: 'utf8', env: env(dataRef) });
  };
  /** Adds a line to the catalog history branch, at `date`. */
  let history;
  const lines = ['date\tcommit\tcards playable done\tcards playable total\tcards holding a node reading on one card only done'];
  const record = (playable, date) => {
    lines.push(`${date.slice(0, 10)}\tabcdef123\t${playable}\t8\t3`);
    const blob = git(['hash-object', '-w', '--stdin'], lines.join('\n') + '\n');
    const tree = git(['mktree'], `100644 blob ${blob}\tcatalog-history.tsv\n`);
    history = git(['commit-tree', tree, '-m', 'metrics', ...history ? ['-p', history] : []], '',
      { GIT_AUTHOR_DATE: date, GIT_COMMITTER_DATE: date });
    git(['update-ref', historyRef, history]);
  };
  return { head, figures, publish, record, build, page };
}

const measured = /Measured <time datetime="2026-12-22T05:00Z">2026-12-22 05:00 UTC<\/time> at engine/;

test('the page shows the figures of the data branch, their revision and time', t => {
  const { head, figures, publish, build } = repository(t);
  publish(format(figures(1)));
  const { html } = build();
  assert.match(html, measured);
  assert.ok(html.includes(`/commit/${head}">${head.slice(0, 9)}</a>`));
  assert.equal(build('').html.includes('05:00 UTC'), false, 'without a ref the checked-in copy is shown');
});

test('the three card states stay those of the measurement when the card names are not at hand or have moved on', t => {
  const { figures, publish, build } = repository(t);
  const next = figures(1);
  const override = JSON.parse(fs.readFileSync(new URL('focus-decks.json', import.meta.url), 'utf8'));
  const deck = next.other.decks.find(row => row.fourSeats.refusedCards > 1);
  const left = Math.max(deck.twoSeats.refusedCards, deck.fourSeats.refusedCards);
  next.focus = { current: { deck: deck.name, started: '2026-12-22' }, override };
  next.beingChecked = { revision: next.other.revision, measured: next.other.measured, count: 1, names: ['Card A'], currentDeckCount: 1 };
  publish(format(next));
  const { html } = build();
  assert.ok(html.includes(`<h3>${deck.name}</h3>`));
  assert.ok(html.includes(`aria-label="${deck.distinctCards - left} work; 1 built, being checked; ${left - 1} still to build"`));
  assert.doesNotMatch(html, /id="latest-work"|Card A/, 'no list without the judge of the build');
});

test('a missing branch or a bad file never fails the build or shows what it holds', t => {
  const { figures, publish, build } = repository(t);
  assert.doesNotMatch(build().html, /05:00 UTC/);
  publish(format(figures(1)));
  publish('{"note":"Secret Card"}\n');
  const { html, said } = build();
  assert.match(html, measured, 'the last good figures stay up');
  assert.match(said, /^::warning::The newest published Commander figures failed the strict check/m);
  assert.ok(!said.includes('Secret') && !html.includes('Secret'));
});

test('catalog-current accepts the page built from the published figures, and no other', t => {
  const { figures, publish, build, page } = repository(t);
  publish(format(figures(1)), 7200);
  const run = page(build().html);
  assert.equal(run.status, 0, run.stdout + run.stderr);
  assert.equal(page(build('').html).status, 1, 'a page without the published figures is stale');
});

test('catalog-current allows the previous figures only while the newer ones are being deployed', t => {
  for (const [ago, status] of [[60, 0], [7200, 1]]) {
    const { figures, publish, build, page } = repository(t);
    publish(format(figures(1)), 9000);
    const { html } = build();
    publish(format(figures(2)), ago);
    assert.equal(page(html).status, status, `${ago} s after the newer figures`);
  }
});

test('the page has the progress graphs, and without the history it builds with a warning and without them', t => {
  const { figures, publish, record, build } = repository(t);
  const without = build('');
  assert.match(without.said, /^::warning::No history of the catalog was read/m);
  assert.doesNotMatch(without.html, /<section id="progress"|<a href="#progress">/);
  publish(format(figures(1)));
  record(1, '2020-01-01T12:00:00Z');
  const { html, said } = build();
  assert.doesNotMatch(said, /No history/);
  assert.match(html, /<section id="progress"/);
  assert.match(html, /<a href="#progress">Progress<\/a>/);
  assert.ok(html.indexOf('<section id="commander"') < html.indexOf('<section id="progress"'));
  assert.ok(html.indexOf('<section id="finished"') < html.indexOf('<section id="progress"'));
  assert.ok(html.indexOf('<section id="progress"') < html.indexOf('<section id="other-precons"'));
  for (const id of ['chart-playable', 'chart-added', 'chart-missing', 'chart-finished']) assert.ok(html.includes(`id="${id}"`), id);
});

test('new checked-in games appear in the current reading without changing the older publication', t => {
  const { figures, publish, build } = repository(t, (checkedIn, revision) => {
    const deck = checkedIn.other.decks[0];
    deck.twoSeats = deck.fourSeats = { refusedCards: 0, deckProblems: 0 };
    checkedIn.verifiedDecks = [{ deck: deck.name, revision }];
  });
  const beforeGames = figures(0);
  delete beforeGames.verifiedDecks;
  publish(format(beforeGames), 3600);
  const { html } = build();
  assert.match(html, /<h1>5 of 40 Commander decks finished<\/h1>/);
  const embedded = JSON.parse(/^const D=(.*);$/m.exec(html)[1]);
  const readings = embedded.progress.decks;
  assert.deepEqual(readings.map(reading => reading.finished), [4, 5]);
  assert.equal(readings.at(-1).label, 'Current page');
  assert.equal(readings[0].missing, readings[1].missing);
});

test('a reading added after the built commit does not change the page, so catalog-current still accepts it', t => {
  const { figures, publish, record, build, page } = repository(t);
  publish(format(figures(1)), 7200);
  record(1, '2020-01-01T12:00:00Z');
  const { html } = build();
  record(2, new Date(Date.now() + 30 * 60 * 1000).toISOString());
  assert.equal(build().html, html);
  const run = page(html);
  assert.equal(run.status, 0, run.stdout + run.stderr);
});
