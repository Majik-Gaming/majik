// Tests of build-status.mjs against a small catalog of its own:
//   tools/test-slot.sh --light -- node --test tools/status-page/build-status.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { arrange, finishedSummary, parseFocus, renderCommanderProgress } from './commander-progress.mjs';
import { deckCounts } from './history.mjs';
import { renderProgress } from './progress.mjs';
import { figures as progress } from './test-stubs.mjs';

const source = path.dirname(fileURLToPath(import.meta.url));
const fixtureTool = fs.mkdtempSync(path.join(path.dirname(source), '.status-test-'));
const script = path.join(fixtureTool, 'build-status.mjs');
fs.cpSync(source, fixtureTool, { recursive: true });
fs.writeFileSync(path.join(fixtureTool, 'commander-progress.json'), JSON.stringify(progress()));
test.after(() => fs.rmSync(fixtureTool, { recursive: true, force: true }));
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

const focusFile = () => fs.readFileSync(new URL('focus-decks.json', import.meta.url), 'utf8');

/** Writes the tables to a new folder and runs the generator on them. */
function build(catalog, sha = '0123456789abcdef0123456789abcdef01234567', tool = script) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'status-page-'));
  for (const [file, rows] of Object.entries(catalog))
    fs.writeFileSync(path.join(dir, file), rows.map(r => r.join('\t')).join('\n') + '\n');
  const out = path.join(dir, 'site', 'index.html');
  const run = spawnSync(process.execPath, [tool, out, dir], {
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
  assert.doesNotThrow(() => new Function(html.split('<script>').at(-1).split('</script>')[0]));
});

test('outside CI the page shows the HEAD of this checkout', () => {
  const { status, stderr, html } = build(tables(), '');
  assert.equal(status, 0, stderr);
  assert.match(embedded(html).commit, /^[0-9a-f]{40}$/);
});

const seats = (refusedCards, deckProblems = 0) => ({ refusedCards, deckProblems });
const set = (deck, two, four = two) => Object.assign(deck, { twoSeats: two, fourSeats: four });
const verify = (data, ...decks) => {
  data.verifiedDecks = [...(data.verifiedDecks ?? []), ...decks.map(({ name: deck }) => ({
    deck, revision: data.other.revision,
  }))].sort((a, b) => a.deck.localeCompare(b.deck, 'en-US'));
};
/** The first four finished and verified; every other deck at its own count, 40 upwards. */
function settled() {
  const data = progress();
  for (const deck of data.priority.decks) set(deck, seats(0));
  data.priority.games = { outcome: 'Verified', observedGames: 18 };
  data.other.decks.forEach((deck, i) => {
    Object.assign(deck, { name: `Deck ${String(i + 1).padStart(2, '0')}`, distinctCards: 90 });
    set(deck, seats(40 + i));
  });
  return data;
}
const between = (html, from, to) => html.slice(html.indexOf(from), to ? html.indexOf(to) : undefined);
const parts = (data, focus, options) => {
  const html = renderCommanderProgress(data, focus, "", options);
  return {
    html,
    next: between(html, '<section id="commander"', '<section id="finished"'),
    finished: between(html, '<section id="finished"', '<section id="other-precons"'),
    other: between(html, '<section id="other-precons"'),
  };
};
const nextNames = section => [...section.matchAll(/<h3>(.*?)<\/h3>/g)].map(m => m[1].replace(/^<span aria-hidden="true">\d+\. <\/span>/, ''));

function checkDeckFilters(matches, count) {
  const element = () => ({
    handlers: {}, attributes: {}, value: '',
    addEventListener(event, handler) { this.handlers[event] = handler; },
    setAttribute(attribute, value) { this.attributes[attribute] = String(value); },
  });
  const elements = new Map();
  const get = id => elements.get(id) ?? elements.set(id, element()).get(id);
  const rows = matches.map(([, deck, name]) => ({
    dataset: { deck }, querySelector: () => ({ firstChild: { textContent: name } }),
  }));
  const filters = ['all', 'unfinished', 'finished'].map(deckFilter => ({ ...element(), dataset: { deckFilter } }));
  const document = { querySelector: get, querySelectorAll: selector => selector === '#decks [data-deck]' ? rows : filters };
  const client = fs.readFileSync(new URL('status-client.js', import.meta.url), 'utf8').split('const modes = ')[0];
  new Function('document', client + '\nenhanceDeckExplorer();')(document);

  const visible = () => rows.filter(row => !row.hidden);
  const status = () => get('#deck-count').textContent;
  assert.equal(visible().length, 10);
  filters[2].handlers.click();
  assert.equal(filters[2].attributes['aria-pressed'], 'true');
  assert.equal(visible().length, Math.min(count, 10));
  if (count > 10) {
    get('#deck-next').handlers.click();
    assert.equal(visible().length, Math.min(count - 10, 10));
  }
  if (count) {
    const noun = count === 1 ? 'deck' : 'decks';
    assert.ok(status().endsWith(`of ${count} ${noun}`));
    get('#deck-search').value = matches.find(([, deck]) => deck === 'finished')[2];
    get('#deck-search').handlers.input();
    assert.equal(visible().length, 1);
    filters[1].handlers.click();
    assert.equal(visible().length, 0);
  } else {
    assert.equal(status(), '0 decks');
  }
}

for (const count of [0, 5, 18, 40]) {
  test(`the heading, meter, list, complete table and latest history agree at ${count} finished decks`, () => {
    const data = settled();
    if (!count) data.priority.games = { outcome: 'AwaitingGames', observedGames: 0 };
    const done = data.other.decks.slice(0, Math.max(0, count - 4));
    for (const deck of done) set(deck, seats(0));
    if (done.length) verify(data, ...done);
    const focus = focusDeck(3);
    const readings = [{ time: Date.UTC(2026, 11, 26), ...deckCounts(data) }];
    const graphs = renderProgress({ decks: readings });
    const html = renderCommanderProgress(data, focus, graphs.html);
    assert.match(finishedSummary(data), new RegExp(`^${count} of 40 Commander decks finished$`));
    assert.equal([...between(html, '<div class="deck-meter"', '<section id="commander"').matchAll(/class="meter-block\b/g)].length, 40);
    assert.equal([...between(html, '<div class="deck-meter"', '<section id="commander"').matchAll(/class="meter-block finished"/g)].length, count);
    assert.match(html, new RegExp(`role="img" aria-label="${count} finished,`));
    assert.match(html, new RegExp(`Finished decks \\(${count}\\)`));
    assert.equal([...html.matchAll(/<li data-finished-deck>/g)].length, count);
    assert.equal(html.includes(`Show all ${count}`), count > 8);
    const rows = [...html.matchAll(/<tr data-deck="([^"]+)">\s*<th scope="row">([^<]+)</g)];
    assert.deepEqual(rows.map(row => row[2]).sort(), [...data.priority.decks, ...data.other.decks].map(d => d.name).sort());
    assert.equal(rows.filter(row => row[1] === 'finished').length, count);
    checkDeckFilters(rows, count);
    assert.equal(graphs.data.decks.at(-1).finished, count);
    assert.ok(html.indexOf('id="finished"') < html.indexOf('id="progress"'));
    assert.ok(html.indexOf('id="progress"') < html.indexOf('id="other-precons"'));
  });
}

test('leads with the current deck, then the finished ones, the rest and the catalog', () => {
  const { html, status, stderr } = build(tables());
  assert.equal(status, 0, stderr);
  const at = ['commander', 'finished', 'other-precons', 'catalog'].map(id => html.indexOf(`<section id="${id}"`));
  assert.ok(at.every((position, i) => position !== -1 && (!i || position > at[i - 1])));
  const data = progress();
  assert.ok(html.includes(`<h1>${finishedSummary(data)}</h1>`));
  for (const id of ['commander', 'finished', 'other-precons']) assert.ok(html.includes(`<a href="#${id}">`), id);
  assert.equal(nextNames(parts(data, parseFocus(focusFile(), data)).next)[0], JSON.parse(focusFile()).deck);
  assert.doesNotMatch(html, /catalog uses a different revision/);
});

test('without an override the closest deck leads and up next shows the next three', () => {
  const data = settled();
  data.other.decks[20].distinctCards = 67;
  set(data.other.decks[20], seats(1));
  const { next, other, finished } = parts(data);
  assert.deepEqual(nextNames(next), ['Deck 21', 'Deck 01', 'Deck 02', 'Deck 03']);
  assert.match(next, /<strong>1<\/strong> card left of 67/);
  assert.match(next, /aria-label=\"66 work; 1 left\"/);
  assert.match(next, /width:55\.56%/);
  assert.match(next, /40 cards left of 90/);
  assert.match(next, /The deck with the fewest cards left goes first/);
  assert.equal((other.match(/<tr data-deck=/g) ?? []).length, 40);
  assert.equal((finished.match(/<li data-finished-deck>/g) ?? []).length, 4);
  assert.doesNotMatch(finished, /First four decks|What the 18 games cover/);
});
test('decks with the same cards left are ordered by name', () => {
  const data = settled();
  data.other.decks.forEach((deck, i) => { deck.name = `Deck ${String(36 - i).padStart(2, '0')}`; set(deck, seats(45)); });
  assert.deepEqual(nextNames(parts(data).next), ['Deck 01', 'Deck 02', 'Deck 03', 'Deck 04']);
});

test('cards left is the count at the table size that refuses more', () => {
  const data = settled();
  set(data.other.decks[35], seats(1), seats(2));
  set(data.other.decks[34], seats(3), seats(0));
  const { next } = parts(data);
  assert.deepEqual(nextNames(next).slice(0, 2), ['Deck 36', 'Deck 35']);
  assert.match(next, /<strong>2<\/strong> cards left[\s\S]+?1 left at 2 seats, 2 at 4 seats/);
  assert.match(next, /3 cards left[\s\S]+?3 left at 2 seats, 0 at 4 seats/);
});

test('a deck with no refused card but deck problems is not finished', () => {
  const data = settled();
  set(data.other.decks[9], seats(0), seats(0, 2));
  const { next, finished } = parts(data);
  assert.equal(nextNames(next)[0], 'Deck 10');
  assert.match(next, /<strong>0<\/strong> cards left[\s\S]+?0 \/ 2 other issues \(2 \/ 4 seats\)/);
  assert.doesNotMatch(finished, /Deck 10/);
});

test('a finished deck with a card refused again returns to the unfinished ones, and the page says so', () => {
  const data = settled();
  const [first, second] = data.priority.decks;
  set(first, seats(1));
  set(second, seats(80 > second.distinctCards ? second.distinctCards : 80));
  data.priority.games = { outcome: 'AdmissionBlocked', observedGames: 0 };
  const { next, finished, other } = parts(data, null, { previouslyVerified: new Set([first.name, second.name]) });
  assert.ok(nextNames(next).includes(first.name));
  assert.match(next, /Finished before, back again/);
  assert.ok(finished.includes(`${first.name} is no longer finished: it has 1 card left again.`));
  assert.ok(finished.includes(`${second.name} is no longer finished:`), 'also when it is not among the next');
  assert.ok(!finished.includes(`<strong>${first.name}</strong>`));
  assert.ok(other.includes(`<th scope="row">${second.name}<`));
  assert.match(other, /Finished before, back again/);
  assert.doesNotMatch(finished, /full games verified/);
});

test('the heading, meter, list, table and graph agree when a deck fell back and the others stay', () => {
  const data = settled();
  const [kept, fallen] = data.other.decks;
  set(kept, seats(0));
  verify(data, kept);
  set(fallen, seats(2));
  const { html, finished } = parts(data, focusDeck(1), { previouslyVerified: new Set([fallen.name]) });
  const rows = [...html.matchAll(/<tr data-deck="([^"]+)">\s*<th scope="row">([^<]+)</g)];
  assert.equal(finishedSummary(data), '5 of 40 Commander decks finished');
  assert.match(html, /aria-label="5 finished, 1 being worked on, 34 to come"/);
  assert.match(finished, /Finished decks \(5\)/);
  assert.equal([...finished.matchAll(/<li data-finished-deck>/g)].length, 5);
  assert.equal(rows.filter(row => row[1] === 'finished').length, 5);
  checkDeckFilters(rows, 5);
  assert.equal(deckCounts(data).finished, 5);
  assert.ok(finished.includes(`${fallen.name} is no longer finished: it has 2 cards left again.`));
});

test('with fewer than four unfinished decks the page shows only those and keeps the whole table', () => {
  const data = settled();
  data.other.decks.slice(2).forEach(deck => set(deck, seats(0)));
  verify(data, ...data.other.decks.slice(2));
  const { next, finished, other } = parts(data);
  assert.deepEqual(nextNames(next), ['Deck 01', 'Deck 02']);
  assert.match(next, /Up next/);
  assert.match(finished, /Finished decks \(38\)/);
  assert.equal([...other.matchAll(/<tr data-deck="upcoming">/g)].length, 1);
  set(data.other.decks[1], seats(0));
  verify(data, data.other.decks[1]);
  assert.doesNotMatch(parts(data).next, /Up next/);
});

test('with no unfinished deck the page says all are finished', () => {
  const data = settled();
  for (const deck of data.other.decks) set(deck, seats(0));
  verify(data, ...data.other.decks);
  const { html, next, finished } = parts(data);
  assert.match(next, /Every selected deck is finished\./);
  assert.doesNotMatch(next, /<ul|<span>cards left/);
  assert.equal((finished.match(/<li data-finished-deck>/g) ?? []).length, 40);
  assert.match(finishedSummary(data), /^40 of 40 /);
  assert.doesNotMatch(html, /NaN|undefined/);
});

test('deck names are escaped and a very long one can wrap', () => {
  const data = settled();
  data.other.decks[0].name = `<Test & ${'x'.repeat(200)}>`;
  data.other.decks[20].name = '<Other & deck>';
  const { html, next, other } = parts(data);
  assert.ok(next.includes(`<h3>&lt;Test &amp; ${'x'.repeat(200)}&gt;</h3>`));
  assert.match(other, /&lt;Other &amp; deck&gt;/);
  assert.doesNotMatch(html, /<Test|<Other/);
  const css = fs.readFileSync(new URL('status.css', import.meta.url), 'utf8');
  for (const rule of [/\.next-deck,[^\{]+\{[^}]*overflow-wrap: anywhere/, /\.finished-list \{[^}]*overflow-wrap: anywhere/]) assert.match(css, rule);
});

test('a missing figure, or one that fails the check, is refused rather than shown', () => {
  for (const spoil of [
    deck => delete deck.fourSeats,
    deck => delete deck.twoSeats.refusedCards,
    deck => { deck.distinctCards = 0; },
    deck => { deck.twoSeats.refusedCards = null; },
  ]) {
    const data = settled();
    spoil(data.other.decks[0]);
    assert.throws(() => renderCommanderProgress(data), /Unexpected fields|Invalid count/);
    assert.throws(() => finishedSummary(data), /Unexpected fields|Invalid count/);
  }
});

test('one measurement line shows the newest date and its revision', () => {
  const data = settled();
  data.priority.revision = 'a'.repeat(40);
  data.other.revision = 'b'.repeat(40);
  for (const [first, last] of [[data.priority, data.other], [data.other, data.priority]]) {
    first.measured = '2026-12-22T12:30Z';
    last.measured = '2026-12-22T13:30Z';
    const { html } = parts(data);
    assert.ok(html.includes(`>${last.revision.slice(0, 9)}</a>`));
    assert.ok(html.includes(`<time datetime="${last.measured}">`));
    assert.equal((html.match(/class="revision commander-measured"/g) ?? []).length, 1);
    assert.match(html, /measured after every merge and published when a count changes/);
  }
});

test('reports different seat results and format issues in the all-decks table', () => {
  const data = settled();
  set(data.other.decks[10], seats(50, 1), seats(55, 2));
  const { other } = parts(data);
  const row = other.match(/<th scope="row">Deck 11<\/th>([\s\S]+?)<\/tr>/);
  assert.match(row[1], /refusal">50 of 90<\/td><td class="numeric refusal">55 of 90<\/td>[\s\S]+?numeric">1 \/ 2<\/td>/);
  assert.match(other, /Cards left<span>2 seats<\/span>/);
  assert.match(other, /Cards left<span>4 seats<\/span>/);
  assert.match(other, /Other deck issues<span>2 \/ 4 seats<\/span>/);
});

test('the table combines equal seat results and omits the issue column when no deck has an issue', () => {
  const { html } = parts(settled());
  assert.match(html, /Cards left<span>2 &amp; 4 seats<\/span>/);
  assert.doesNotMatch(html, /Other deck issues|refused/i);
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
  assert.doesNotMatch(renderCommanderProgress(data), /First four decks/);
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
  assert.doesNotThrow(() => new Function(html.split('<script>').at(-1).split('</script>')[0]));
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
  // The other decks that have finished are listed there too, so none may be.
  const data = progress();
  for (const deck of data.priority.decks) deck.twoSeats = deck.fourSeats = { refusedCards: 0, deckProblems: 0 };
  data.priority.games = { outcome: 'AwaitingGames', observedGames: 0 };
  const priority = renderCommanderProgress(data).split('<section id="other-precons"')[0];
  assert.match(priority, /waiting for recorded games/);
  assert.match(priority, /All cards work\. The full games are still to be played\./);
  assert.equal((priority.match(/Full games still to run/g) ?? []).length, 3);
  assert.match(parts(data).other, /Full games still to run/);
  assert.doesNotMatch(priority, /waiting for deck validation|gameplay (verified|checks failed)/);
  data.priority.games.observedGames = 18;
  assert.throws(() => renderCommanderProgress(data), /game gate/);
  data.priority.games.observedGames = 0;
  data.priority.decks[0].twoSeats = { refusedCards: 1, deckProblems: 0 };
  assert.throws(() => renderCommanderProgress(data), /game gate/);
});

const focusDeck = number => ({ started: '2026-12-22', deck: `Deck ${String(number).padStart(2, '0')}` });

test('the current deck is marked once in the meter and table', () => {
  const { html, next } = parts(settled());
  assert.match(next, />Working on now<\/h2>/);
  assert.match(html, /role="img" aria-label="4 finished, 1 being worked on, 35 to come"/);
  assert.equal([...html.matchAll(/data-deck="working"/g)].length, 1);
});

test('a deck of the first four proved only by a named run has that run\'s date, not the group\'s', () => {
  const data = progress();
  for (const deck of data.priority.decks) set(deck, seats(0));
  data.priority.games = { outcome: 'AwaitingGames', observedGames: 0 };
  data.priority.revision = 'f'.repeat(40);
  data.verifiedDecks = [{ deck: 'Temur Roar', revision: 'e'.repeat(40) }];
  const dates = new Map([['f'.repeat(40), '2026-12-22'], ['e'.repeat(40), '2026-12-26']]);
  assert.match(parts(data, null, { dates }).finished, /<strong>Temur Roar<\/strong>\s*<time datetime="2026-12-26">/);
});

test('an override starts one deck; it stays current until verified and does not retake the lead if it falls back', () => {
  const data = settled();
  const override = focusDeck(20);
  const chosen = data.other.decks[19];
  const working = () => arrange(data, override);
  assert.equal(working().current.name, chosen.name);
  assert.deepEqual(working().upcoming.map(d => d.name), ['Deck 01', 'Deck 02', 'Deck 03']);
  data.focus = working().focus;
  set(chosen, seats(0));
  assert.equal(working().current.name, chosen.name);
  assert.match(parts(data, override).next, /All cards work\. The full games are still to be played\./);
  verify(data, chosen);
  assert.equal(working().current.name, 'Deck 01');
  data.focus = working().focus;
  set(chosen, seats(1));
  assert.equal(working().current.name, 'Deck 01');
  const overrideAgain = { ...override, started: '2026-12-26' };
  assert.equal(arrange(data, overrideAgain).current.name, chosen.name);
  const { finished } = parts(data, overrideAgain, { previouslyVerified: new Set([chosen.name]) });
  assert.match(finished, /Deck 20 is no longer finished/);
});

test('the three card states partition the current deck and public lists are escaped', () => {
  const data = settled();
  const names = Array.from({ length: 9 }, (_, i) => i ? `Card ${i}` : '<name>&');
  const { html, next } = parts(data, null, {
    checking: 3, checked: { names, measured: '2026-12-26' }, newest: [],
  });
  assert.match(next, /aria-label="50 work; 3 built, being checked; 37 still to build"/);
  assert.equal((next.match(/class="meter-block /g) ?? []).length, 90);
  assert.match(html, /Built, being checked: 9 cards/);
  assert.match(html, /Newest playable cards: 0 in the last day/);
  assert.match(html, /<summary>Show all 9<\/summary>/);
  assert.match(html, /&lt;name&gt;&amp;/);
  assert.doesNotMatch(html, /<name>/);
  assert.doesNotMatch(html, /stopped being playable/);
  assert.match(parts(data, null, { newest: names, reopened: 1 }).html, /Newest first\. 1 card stopped being playable\./);
});

test('the focus file accepts one published name and a start date, or no file', () => {
  const data = settled();
  for (const text of [undefined, '', ' \n']) assert.equal(parseFocus(text, data), null);
  assert.deepEqual(parseFocus(JSON.stringify(focusDeck(1)), data), focusDeck(1));
  const refuse = (value, reason) => assert.throws(() => parseFocus(JSON.stringify(value), data), reason);
  refuse(focusDeck(99), /Unknown focus deck/);
  refuse({ ...focusDeck(1), started: 'soon' }, /start date/);
  refuse({ decks: ['Deck 01'], started: '2026-12-26' }, /Unexpected fields/);
  assert.throws(() => parseFocus('{', data), SyntaxError);
});

test('the build rejects a bad focus file and chooses the closest unfinished deck if the file is absent', () => {
  const tool = fs.mkdtempSync(path.join(path.dirname(path.dirname(script)), '.status-copy-'));
  try {
    fs.cpSync(path.dirname(script), tool, { recursive: true });
    const run = () => build(tables(), '0123456789abcdef0123456789abcdef01234567', path.join(tool, 'build-status.mjs'));
    fs.writeFileSync(path.join(tool, 'focus-decks.json'), JSON.stringify(focusDeck(99)));
    assert.match(run().stderr, /focus-decks\.json: Unknown focus deck/);
    fs.rmSync(path.join(tool, 'focus-decks.json'));
    const { status, stderr, html } = run();
    assert.equal(status, 0, stderr);
    assert.match(html, /<a href="#commander">Working on now<\/a>/);
  } finally {
    fs.rmSync(tool, { recursive: true, force: true });
  }
});

test('a later admitted deck still needs full-game evidence to finish', () => {
  const data = settled();
  const deck = data.other.decks.find(row => row.name === 'Deck 01');
  deck.twoSeats = deck.fourSeats = { refusedCards: 0, deckProblems: 0 };
  assert.doesNotMatch(parts(data).finished, /<strong>Deck 01<\/strong>/);
  assert.match(parts(data).next, /All cards work\. The full games are still to be played/);
  data.verifiedDecks = [{ deck: deck.name, revision: data.other.revision }];
  assert.match(parts(data).finished, /<strong>Deck 01<\/strong>/);
});
