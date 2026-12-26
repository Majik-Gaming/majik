// Tests of the status page's progress section and of the drawing of its graphs:
//   tools/test-slot.sh --light -- node --test tools/status-page/progress.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { DAY } from './estimate.mjs';
import { bars, daily, monthRange, renderCurrentDeckChart, renderProgress } from './progress.mjs';

const start = Date.parse('2027-01-01T12:00:00Z');
const reading = (day, playable, total = 10_000) => ({ time: start + day * DAY, playable, total });
const steady = Array.from({ length: 15 }, (_, i) => reading(i, 1000 + i * 100));
const decks = [{ time: start, decks: 40, finished: 1, missing: 1900 }, { time: start + DAY, decks: 40, finished: 4, missing: 1700 }];

test('a range of months reads as one month, one year or two years', () => {
  const at = text => Date.parse(text);
  assert.equal(monthRange(at('2027-04-01'), at('2027-04-30')), 'April 2027');
  assert.equal(monthRange(at('2027-04-01'), at('2027-09-01')), 'April to September 2027');
  assert.equal(monthRange(at('2027-11-01'), at('2028-02-01')), 'November 2027 to February 2028');
});

test('the daily bars take the last reading of a day, and a gap is one wider bar at its real rate', () => {
  const readings = [reading(0, 0), reading(0.25, 10), reading(1, 110), reading(3, 310)];
  assert.deepEqual(daily(readings).map(r => r.playable), [10, 110, 310]);
  assert.deepEqual(bars(readings).map(b => [b.added, Math.round(b.perDay)]), [[100, 133], [200, 100]]);
});

test('a reading within half a day of the next is not a bar of its own, and the newest stays', () => {
  const readings = [reading(0, 0), reading(1.4, 100), reading(1.6, 130)];
  assert.deepEqual(daily(readings).map(r => r.playable), [0, 130]);
});

test('the section says the estimate as a range of months with both assumptions, and nothing is a date typed in', () => {
  const { html, data } = renderProgress({ catalog: { readings: steady, openOneOff: 2000 }, decks });
  assert.match(html, /<strong>April to May 2027<\/strong><span>rough estimate for the whole pool/);
  for (const part of ['A rough estimate', 'moves every day', 'last 7 days (100 cards a day)',
    'last 14 days (100 a day), falling to a third for the 2,000 cards', 'a card in two decks counts twice'])
    assert.ok(html.includes(part), part);
  assert.equal((html.match(/<details>/g) ?? []).length, 4, 'every graph has a table');
  assert.equal((html.match(/class="chart-summary"/g) ?? []).length, 4, 'every graph has a summary');
  assert.equal(data.cards.bars.length, 14);
  assert.equal(data.decks.length, 2);
});

test('one reading draws what it can and says there is no estimate', () => {
  const { html, data } = renderProgress({ catalog: { readings: [reading(0, 1000)], openOneOff: 5 }, decks: [decks[0]] });
  assert.match(html, /<strong>No estimate<\/strong>/);
  assert.match(html, /A bar needs two readings/);
  assert.ok(!html.includes('NaN') && !html.includes('undefined') && !html.includes('Infinity'));
  assert.deepEqual(data.cards.bars, []);
});

test('the missing-card text gives both counts without changing the deck-by-deck graph', () => {
  const legacy = renderProgress({ decks });
  const measured = renderProgress({ decks, missingCards: 1500 });
  assert.deepEqual(measured.data, legacy.data);
  assert.match(measured.html, /1,500 different cards are still missing\. The graph adds them up deck by deck, 1,700, so a card in two decks counts twice\./);
  assert.match(legacy.html, /a card in two decks counts twice/);
  for (const { html } of [legacy, measured])
    assert.match(html, /<table class="data-table"><caption>Cards still missing at each reading, added up deck by deck<\/caption>/);
});

test('each source is left out on its own, and with neither there is no section', () => {
  assert.deepEqual(renderProgress({ catalog: null, decks: null }), { html: '', data: null });
  assert.deepEqual(renderProgress({ catalog: { readings: [], openOneOff: 0 }, decks: [] }), { html: '', data: null });
  assert.ok(!renderProgress({ catalog: null, decks }).html.includes('chart-playable'));
  assert.ok(!renderProgress({ catalog: { readings: steady, openOneOff: 0 }, decks: null }).html.includes('chart-missing'));
});

/** Enough of a document for the drawing code: it records every attribute, so a bad number shows. */
function fakeDocument(width) {
  const elements = new Map();
  const element = () => ({
    attributes: {}, children: [], style: {}, clientWidth: width, offsetWidth: 80, textContent: '', hidden: false,
    setAttribute(key, value) { this.attributes[key] = String(value); },
    append(...children) { this.children.push(...children); },
    getBoundingClientRect: () => ({ left: 0 }),
  });
  return {
    elements,
    createElement: element,
    createElementNS: element,
    getElementById: id => elements.get(id) ?? elements.set(id, element()).get(id),
  };
}
const flatten = node => [node, ...node.children.flatMap(flatten)];

test('the graphs draw with whole numbers at a narrow and a wide width, and answer to the keys and the pointer', () => {
  const source = fs.readFileSync(new URL('progress-charts.js', import.meta.url), 'utf8');
  const one = { catalog: { readings: [reading(0, 1000)], openOneOff: 0 }, decks: [decks[0]] };
  const loss = { catalog: { readings: [reading(0, 1000), reading(1, 900)], openOneOff: 0 }, decks };
  for (const input of [{ catalog: { readings: steady, openOneOff: 2000 }, decks }, one, loss]) {
    for (const width of [300, 1100]) {
      const document = fakeDocument(width);
      const { data } = renderProgress(input);
      new Function('D', 'document', 'window', source)({ progress: data }, document, { addEventListener() {} });
      assert.ok(document.elements.size >= 3);
      for (const [id, box] of document.elements) {
        const nodes = flatten(box);
        for (const node of nodes) {
          for (const value of Object.values(node.attributes)) assert.doesNotMatch(value, /NaN|Infinity|undefined/, id);
          assert.doesNotMatch(node.textContent, /NaN|Infinity|undefined/, id);
        }
        if (box.hidden || !box.onfocus) continue;
        const tip = nodes.find(n => n.className === 'chart-tip');
        box.onfocus();
        assert.ok(!tip.hidden && tip.textContent, id);
        box.onkeydown({ key: 'Home', preventDefault() {} });
        const first = tip.textContent;
        box.onkeydown({ key: 'End', preventDefault() {} });
        box.onkeydown({ key: 'Escape' });
        assert.ok(tip.hidden, id);
        box.onpointermove({ clientX: 0 });
        assert.equal(tip.textContent, first, id);
      }
    }
  }
});

test('decks finished is drawn as steps between whole decks, and the range stands clear above the pool line', () => {
  const source = fs.readFileSync(new URL('progress-charts.js', import.meta.url), 'utf8');
  for (const width of [300, 1100]) {
    const document = fakeDocument(width);
    const { data } = renderProgress({ catalog: { readings: steady, openOneOff: 2000 }, decks });
    new Function('D', 'document', 'window', source)({ progress: data }, document, { addEventListener() {} });
    const nodes = id => flatten(document.elements.get(id));
    const corners = id => nodes(id).find(n => n.attributes.class === 'series').attributes.d
      .split(/[ML]/).filter(Boolean).map(p => p.split(' ').map(Number));
    const finished = corners('chart-finished');
    assert.equal(finished.length, 3);
    assert.deepEqual([finished[1][1], finished[1][0]], [finished[0][1], finished[2][0]], 'flat until the next reading, then up');
    assert.equal(corners('chart-missing').length, 2);
    const chart = nodes('chart-playable');
    const range = chart.find(n => n.textContent === data.cards.range);
    const pool = chart.find(n => n.attributes.class === 'pool').attributes.d.match(/^M[\d.]+ ([\d.]+)/)[1];
    assert.ok(Number(range.attributes.y) < Number(pool) - 4, `${range.attributes.y} above ${pool}`);
  }
});

test('the keys start on the newest reading, and the values read as sentences', () => {
  const source = fs.readFileSync(new URL('progress-charts.js', import.meta.url), 'utf8');
  const document = fakeDocument(1100);
  const { data } = renderProgress({ catalog: { readings: steady, openOneOff: 2000 }, decks });
  new Function('D', 'document', 'window', source)({ progress: data }, document, { addEventListener() {} });
  const read = (id, ...keys) => {
    const box = document.elements.get(id);
    box.onfocus();
    for (const key of keys) box.onkeydown({ key, preventDefault() {} });
    return flatten(box).find(n => n.className === 'chart-tip').textContent;
  };
  assert.match(read('chart-playable'), /: 2,400 of 10,000 playable$/);
  assert.match(read('chart-playable', 'End'), /estimate: all 10,000$/);
  assert.match(read('chart-finished', 'Home'), /: 1 deck finished$/);
  assert.match(read('chart-finished', 'End'), /: 4 decks finished$/);
});

test('the current deck uses the shared chart styles and keeps its figures available in a table', () => {
  const result = renderCurrentDeckChart([
    { time: start, left: 40 }, { time: start + DAY, left: 36 }, { time: start + DAY + 1000, left: 32 },
  ]);
  assert.equal(result.daily, 8);
  assert.match(result.html, /id="chart-current-deck" class="chart"/);
  assert.match(result.html, /<table[\s\S]*>32<\/td>/);
  assert.deepEqual(result.readings.map(reading => reading.left), [40, 36, 32]);
});

test('the deck\'s last day ends at the page, not at an older reading, and a run of equal readings is listed once', () => {
  const hour = DAY / 24;
  const readings = [40, 36, 36, 36, 35, 35].map((left, i) => ({ time: start + i * hour, left }));
  const result = renderCurrentDeckChart(readings, start + 5 * hour);
  assert.equal(result.daily, undefined, 'no reading is a day old');
  assert.deepEqual(result.readings.map(r => [(r.time - start) / hour, r.left]), [[0, 40], [1, 36], [4, 35], [5, 35]]);
  assert.equal(renderCurrentDeckChart(readings, start + DAY + 2 * hour).daily, 1);
  assert.equal(renderCurrentDeckChart(readings, start + 3 * DAY).daily, 0, 'nothing finished in the last day');
});
