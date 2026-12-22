// Tests of build-status.mjs against a small catalog of its own:
//   tools/test-slot.sh --light -- node --test tools/status-page/build-status.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { renderCommanderProgress } from './commander-progress.mjs';

const script = path.join(path.dirname(fileURLToPath(import.meta.url)), 'build-status.mjs');
const progress = () => JSON.parse(fs.readFileSync(new URL('commander-progress.json', import.meta.url), 'utf8'));

const tables = () => ({
  'summary.tsv': [
    ['metric', 'done', 'total'],
    ['rows', '2', '4'],
    ['cards playable', '2', '8'],
    ['lines', '3', '9'],
    ['rows on 2 or more cards', '1', '2'],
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

/** Writes the tables to a new folder and runs the generator on them. */
function build(catalog, sha = '0123456789abcdef0123456789abcdef01234567') {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'status-page-'));
  for (const [file, rows] of Object.entries(catalog))
    fs.writeFileSync(path.join(dir, file), rows.map(r => r.join('\t')).join('\n') + '\n');
  const out = path.join(dir, 'site', 'index.html');
  const run = spawnSync(process.execPath, [script, out, dir], {
    encoding: 'utf8',
    env: { ...process.env, GITHUB_SHA: sha },
  });
  const html = fs.existsSync(out) ? fs.readFileSync(out, 'utf8') : null;
  fs.rmSync(dir, { recursive: true, force: true });
  return { status: run.status, stderr: run.stderr, html };
}

const embedded = html => JSON.parse(/^const D=(.*);$/m.exec(html)[1]);

test('builds a page showing the commit, with catalog text escaped in the embedded data', () => {
  const { status, stderr, html } = build(tables());
  assert.equal(status, 0, stderr);
  assert.equal(embedded(html).commit, '0123456789abcdef0123456789abcdef01234567');
  assert.ok(!html.includes('</script><img'), 'catalog text must not close the script element');
  assert.equal(embedded(html).shared[0].text, 'Draw a card. </script><img src=x>');
});

test('preserves literal template markers in catalog text', () => {
  const catalog = tables();
  const text = 'Keep {{client}} {{commander}} {{data}} {{styles}} {{tiles}} {{date}} {{short}} {{commit}} as printed.';
  catalog['rows.tsv'][1][0] = text;
  const { status, stderr, html } = build(catalog);
  assert.equal(status, 0, stderr);
  assert.equal(embedded(html).shared[0].text, text);
  assert.doesNotThrow(() => new Function(html.split('<script>')[1].split('</script>')[0]));
});

test('outside CI the page shows the HEAD of this checkout', () => {
  const { status, stderr, html } = build(tables(), '');
  assert.equal(status, 0, stderr);
  assert.match(embedded(html).commit, /^[0-9a-f]{40}$/);
});

test('prioritizes the four precons, then all 36 other precons, then the catalog', () => {
  const { html, status, stderr } = build(tables());
  assert.equal(status, 0, stderr);
  const priority = html.indexOf('<section id="commander"');
  const other = html.indexOf('<section id="other-precons"');
  const catalog = html.indexOf('<section id="catalog"');
  assert.ok(priority !== -1 && priority < other && other < catalog);
  assert.equal((html.slice(priority, other).match(/scope="row"/g) ?? []).length, 4);
  assert.equal((html.slice(other, catalog).match(/scope="row"/g) ?? []).length, 36);
  assert.ok(html.slice(priority, other).includes(`Required games recorded</dt><dd><strong>${progress().priority.games.observedGames}</strong> <span>of 18</span>`));
  const { priority: group, other: rest } = progress();
  for (const [from, to, figures] of [[priority, other, group], [other, catalog, rest]]) {
    const section = html.slice(from, to);
    const shown = figures.measured.replace('T', ' ').replace('Z', ' UTC');
    assert.ok(section.includes(`Measured <time datetime="${figures.measured}">${shown}</time> at engine`), 'date');
    assert.match(section, /Measured separately from the card catalog and published only when a count changes, so its date and revision can be older\./);
  }
  assert.doesNotMatch(html, /catalog uses a different revision/);
});

test('shows separate seat counts only when those counts differ', () => {
  const data = progress();
  for (const deck of [...data.priority.decks, ...data.other.decks]) {
    deck.twoSeats = { refusedCards: 1, deckProblems: 0 };
    deck.fourSeats = { refusedCards: 1, deckProblems: 0 };
  }
  data.priority.games = { outcome: 'AdmissionBlocked', observedGames: 0 };
  data.priority.decks[0].fourSeats = { refusedCards: 0, deckProblems: 1 };
  data.other.revision = data.priority.revision;
  data.other.decks[0].name = '<Test & precon>';
  const html = renderCommanderProgress(data);
  const [priority, other] = html.split('<section id="other-precons"');
  assert.match(priority, /Cards refused by table size/);
  assert.equal((priority.match(/class="deck-bar deck-bar-split"/g) ?? []).length, 8);
  assert.match(priority, /class="chart-axis" aria-hidden="true"><span>0<\/span><span>5<\/span><span>10<\/span>/);
  assert.match(priority, /2 seats<\/span>[\s\S]+?width:10%/);
  assert.match(priority, /4 seats<\/span>[\s\S]+?width:0%/);
  assert.match(priority, /0 \/ 1 other issues \(2 \/ 4 seats\)/);
  assert.match(other, /Cards refused<span>2 &amp; 4 seats<\/span>/);
  assert.match(other, /&lt;Test &amp; precon&gt;/);
  assert.doesNotMatch(html, /<Test & precon>/);
});

test('reports different seat results and format issues in the other precons', () => {
  const data = progress();
  const deck = data.other.decks[0];
  deck.twoSeats = { refusedCards: 14, deckProblems: 1 };
  deck.fourSeats = { refusedCards: 19, deckProblems: 2 };
  const html = renderCommanderProgress(data);
  const other = html.split('<section id="other-precons"')[1];
  const row = other.match(/<tr data-deck data-at-two="14" data-at-four="19">([\s\S]+?)<\/tr>/);
  assert.match(row[1], /refusal">14<\/td><td class="numeric refusal">19<\/td>[\s\S]+?numeric">1 \/ 2<\/td>/);
  assert.match(other, /Cards refused<span>2 seats<\/span>/);
  assert.match(other, /Cards refused<span>4 seats<\/span>/);
  assert.match(other, /Other deck issues<span>2 \/ 4 seats<\/span>/);
});

test('does not treat the number of recorded games as a passing gate', () => {
  const data = progress();
  data.priority.games = { outcome: 'AdmissionBlocked', observedGames: 18 };
  assert.throws(() => renderCommanderProgress(data), /game gate disagrees/);
  for (const deck of data.priority.decks) {
    deck.twoSeats = { refusedCards: 0, deckProblems: 0 };
    deck.fourSeats = { refusedCards: 0, deckProblems: 0 };
  }
  data.priority.games.outcome = 'GameplayFailed';
  assert.match(renderCommanderProgress(data), /full-game gate did not pass/);
  for (const observedGames of [0, 17]) {
    data.priority.games.observedGames = observedGames;
    assert.throws(() => renderCommanderProgress(data), /game gate disagrees/);
  }
  data.priority.games.observedGames = 18;
  data.priority.games.outcome = 'Verified';
  assert.match(renderCommanderProgress(data), /All required games passed/);
});

test('rejects private detail fields, a missing date, invalid counts and duplicate decks', () => {
  const undated = progress();
  delete undated.other.measured;
  assert.throws(() => renderCommanderProgress(undated), /Unexpected fields/);
  const badDate = progress();
  badDate.priority.measured = 'yesterday';
  assert.throws(() => renderCommanderProgress(badDate), /measurement date/);
  const privateData = progress();
  privateData.other.decks[0].entries = [{ name: 'Private card detail' }];
  assert.throws(() => renderCommanderProgress(privateData), /Unexpected fields/);
  const invalidCount = progress();
  invalidCount.other.decks[0].fourSeats.refusedCards = 101;
  assert.throws(() => renderCommanderProgress(invalidCount), /Invalid count/);
  const duplicate = progress();
  duplicate.other.decks[0].name = duplicate.priority.decks[0].name;
  assert.throws(() => renderCommanderProgress(duplicate), /four priority decks and 36 different decks/);
});

test('"family proved" and "proved (own test)" rows both count as proved', () => {
  const { kinds, shared } = embedded(build(tables()).html);
  assert.equal(kinds.spell.rows.proved, 1);
  assert.equal(kinds.spell.pairs.proved, 5);
  assert.equal(kinds.keyword.rows.proved, 1);
  assert.equal(kinds.keyword.rows.partial, 1);
  assert.equal(kinds.keyword.rows.none, 1);
  assert.equal(shared[0].stage, 'proved');
  assert.equal(shared[0].cards, 5);
  assert.equal(shared[0].provedCards, 2);
});

for (const [file, column] of [['summary.tsv', 'total'], ['rows.tsv', 'status'], ['families.tsv', 'rows done']]) {
  test(`fails naming the column when ${file} has no "${column}"`, () => {
    const catalog = tables();
    const at = catalog[file][0].indexOf(column);
    catalog[file][0][at] = 'renamed';
    const { status, stderr, html } = build(catalog);
    assert.equal(status, 1);
    assert.match(stderr, new RegExp(`${file.replace('.', '\\.')}.*missing column.*${column}`));
    assert.equal(html, null);
  });
}

test('fails when summary.tsv has no row for a headline figure', () => {
  const catalog = tables();
  catalog['summary.tsv'] = catalog['summary.tsv'].filter(r => r[0] !== 'lines');
  const { status, stderr } = build(catalog);
  assert.equal(status, 1);
  assert.match(stderr, /summary\.tsv.*missing metric.*lines/);
});

test('fails on a row status it does not know, instead of showing it as not started', () => {
  const catalog = tables();
  catalog['rows.tsv'][1][5] = 'brand new status';
  const { status, stderr } = build(catalog);
  assert.equal(status, 1);
  assert.match(stderr, /unknown status.*brand new status/);
});

test('publishes reproducible figures, evidence and ranked work', () => {
  const catalog = tables();
  catalog['rows.tsv'][4][5] = 'implemented';
  const { html } = build(catalog);
  assert.equal(build(catalog).html, html);
  assert.match(html, /Complete card records<\/h3>\s*<div class="coverage-numbers"><strong class="coverage-value">25\.0%<\/strong>\s*<span class="coverage-denominator">2 of 8/);
  assert.match(html, /Rules-text lines covered<\/h3>\s*<div class="coverage-numbers"><strong class="coverage-value">33\.3%/);
  assert.match(html, /Search row, family or example cards/);
  const { kinds, families, next } = embedded(html);
  assert.equal(kinds.keyword.rows.record, 1);
  assert.equal(families.length, 1);
  assert.equal(families[0].pairs, 5);
  assert.deepEqual(next, [{ text: 'Flying', kind: 'candidate row', unlocks: 1, owner: '#14' }]);
  assert.doesNotMatch(html, /{{(?:styles|client|commander|tiles|data)}}/);
  assert.match(html, /@media \(prefers-color-scheme: dark\)/);
  // Parse the script without executing browser-only DOM calls.
  assert.doesNotThrow(() => new Function(html.split('<script>')[1].split('</script>')[0]));
});

test('an empty catalog has no percentages or invalid widths', () => {
  const catalog = tables();
  for (const row of catalog['summary.tsv'].slice(1)) row[1] = row[2] = '0';
  for (const name of ['rows.tsv', 'families.tsv', 'next.tsv']) catalog[name].length = 1;
  const { status, stderr, html } = build(catalog);
  assert.equal(status, 0, stderr);
  assert.equal(html.match(/<strong class="coverage-value">—<\/strong>/g).length, 4);
  assert.doesNotMatch(html, /NaN|Infinity/);
});

for (const [file, row, column, value, reason] of [
  ['summary.tsv', 1, 'done', '1', /disagrees/],
  ['summary.tsv', 4, 'total', '3', /disagrees/],
  ['summary.tsv', 4, 'done', '0', /disagrees/],
  ['summary.tsv', 2, 'total', '', /invalid/],
  ['summary.tsv', 3, 'done', '10', /invalid/],
  ['summary.tsv', 3, 'done', '3.5', /invalid/],
  ['summary.tsv', 3, 'total', '9007199254740992', /invalid/],
  ['rows.tsv', 1, 'cards', '-2', /invalid/],
  ['rows.tsv', 1, 'proved cards', '6', /invalid/],
  ['rows.tsv', 1, 'proved cards', 'abc', /invalid/],
  ['families.tsv', 1, 'cards', '4', /disagrees/],
  ['next.tsv', 1, 'unlocks', '1e0', /invalid/],
]) {
  test(`rejects ${file} row ${row} ${column} = "${value}"`, () => {
    const catalog = tables();
    catalog[file][row][catalog[file][0].indexOf(column)] = value;
    const { status, stderr, html } = build(catalog);
    assert.equal(status, 1);
    assert.ok(stderr.includes(file), stderr);
    assert.match(stderr, reason);
    assert.equal(html, null);
  });
}

for (const file of Object.keys(tables())) {
  test(`rejects duplicate keys in ${file}`, () => {
    const catalog = tables();
    catalog[file].push(catalog[file][1]);
    assert.match(build(catalog).stderr, /duplicate/);
  });
}

test('decks that pass with no recorded games wait for the games and show no refusals', () => {
  const data = progress();
  for (const deck of data.priority.decks) deck.twoSeats = deck.fourSeats = { refusedCards: 0, deckProblems: 0 };
  data.priority.games = { outcome: 'AwaitingGames', observedGames: 0 };
  const priority = renderCommanderProgress(data).split('<section id="other-precons"')[0];
  assert.match(priority, /Waiting for recorded games/);
  assert.match(priority, /<strong>4<\/strong> <span>of 4<\/span>/);
  assert.doesNotMatch(priority, /Waiting for deck validation|Gameplay (verified|checks failed)/);
  data.priority.games.observedGames = 18;
  assert.throws(() => renderCommanderProgress(data), /game gate/);
  data.priority.games.observedGames = 0;
  data.priority.decks[0].twoSeats = { refusedCards: 1, deckProblems: 0 };
  assert.throws(() => renderCommanderProgress(data), /game gate/);
});
