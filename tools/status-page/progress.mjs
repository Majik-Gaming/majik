// The status page's progress section: what the graphs hold, their text summaries and their tables. The graphs
// themselves are drawn in the browser (progress-charts.js) from the data returned here; without JavaScript the
// figures, summaries and tables still show. Everything comes from checked numbers and times.
import { DAY, estimate, pace } from './estimate.mjs';

const halfDay = DAY / 2;
const months = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October',
  'November', 'December'];
const number = new Intl.NumberFormat('en-US');
const fmt = n => number.format(Math.round(n) || 0);
const shortDate = time => `${new Date(time).getUTCDate()} ${months[new Date(time).getUTCMonth()].slice(0, 3)}`;
const stamp = time => `${shortDate(time)} ${new Date(time).toISOString().slice(11, 16)}`;
const month = time => ({ month: months[new Date(time).getUTCMonth()], year: new Date(time).getUTCFullYear() });

/** "April 2027", "April to September 2027" or "November 2027 to February 2028". */
export function monthRange(from, to) {
  const a = month(from);
  const b = month(to);
  if (a.year !== b.year) return `${a.month} ${a.year} to ${b.month} ${b.year}`;
  return a.month === b.month ? `${a.month} ${a.year}` : `${a.month} to ${b.month} ${b.year}`;
}

/**
 * The readings the daily bars are cut at: the last of each UTC day, and none followed by another within half a
 * day, which would turn a few hours into a rate. The newest reading always stays.
 */
export function daily(readings) {
  const day = r => Math.floor(r.time / DAY);
  const lasts = readings.filter((r, i) => i === readings.length - 1 || day(r) !== day(readings[i + 1]));
  return lasts.filter((r, i) => i === lasts.length - 1 || lasts[i + 1].time - r.time >= halfDay);
}

/** Cards added between those readings, and the rate by the real time between them: a missed day is one bar. */
export function bars(readings) {
  const points = daily(readings);
  return points.slice(1).map((r, i) => {
    const from = points[i];
    const added = r.playable - from.playable;
    return { from: from.time, to: r.time, added, perDay: added / ((r.time - from.time) / DAY) };
  });
}

const noEstimate = {
  short: 'There are not enough days of readings yet.',
  stalled: 'The number of playable cards has not grown over the period it is measured on.',
  far: 'At the present pace the end is more than ten years away, which says nothing useful.',
};

/** The estimate in words: its short value, and the assumptions behind it. */
export function estimateWords(result) {
  if (result.state === 'finished') return { value: 'Finished', note: 'Every card in the pool is playable.' };
  if (result.state === 'none') return { value: 'No estimate', note: noEstimate[result.why] };
  return {
    value: monthRange(result.from, result.to),
    note: `A rough estimate, not a promise, and it moves every day. One end of the range assumes the pace of the last 7 days (${fmt(result.pace.week)} cards a day) holds. The other assumes the pace of the last 14 days (${fmt(result.pace.fortnight)} a day), falling to a third for the ${fmt(result.openOneOff)} cards not yet playable that have an ability no other card has.`,
  };
}

const table = (caption, headings, rows, shown = false) => `<details>
      <summary>Show the numbers</summary>
      <div class="table-wrap chart-table" role="region" aria-label="${caption}" tabindex="0">
        <table class="data-table"><caption${shown ? '' : ' class="sr-only"'}>${caption}</caption>
          <thead><tr>${headings.map((h, i) => `<th scope="col"${i ? ' class="numeric"' : ''}>${h}</th>`).join('')}</tr></thead>
          <tbody>${rows.map(([head, ...cells]) =>
    `<tr><th scope="row">${head}</th>${cells.map(c => `<td class="numeric">${c}</td>`).join('')}</tr>`).join('\n')}</tbody>
        </table>
      </div>
    </details>`;

const panel = (id, title, summary, legend, numbers) => `<div class="panel chart-panel">
    <h3 id="${id}-title">${title}</h3>
    <p class="chart-summary" id="${id}-summary">${summary}</p>
    ${legend}
    <div class="chart" id="${id}" hidden></div>
    ${numbers}
  </div>`;

const legend = items => `<ul class="chart-legend">${items.map(([key, label]) =>
  `<li><span class="key ${key}" aria-hidden="true"></span>${label}</li>`).join('')}</ul>`;

function cardsPart(readings, openOneOff) {
  const first = readings[0];
  const last = readings.at(-1);
  const result = estimate({ readings, openOneOff });
  const words = estimateWords(result);
  const week = pace(readings, 7);
  const steps = bars(readings);
  const tile = (value, label) => `<li class="panel"><strong>${value}</strong><span>${label}</span></li>`;
  const stats = `<ul class="progress-stats">
      ${tile(fmt(last.playable), `of ${fmt(last.total)} cards playable (${(100 * last.playable / last.total).toFixed(1)}%)`)}
      ${tile(week === null ? '—' : fmt(week), 'cards added a day, last 7 days')}
      ${tile(words.value, result.state === 'range' ? 'rough estimate for the whole pool' : 'for the whole pool')}
    </ul>
    <p class="estimate-note">${words.note}</p>`;
  // Two readings of one day are told apart by their times.
  const when = shortDate(first.time) === shortDate(last.time) ? stamp : shortDate;
  const trend = readings.length > 1
    ? `Playable cards ${last.playable > first.playable ? 'rose' : 'went'} from ${fmt(first.playable)} on ${when(first.time)} to ${fmt(last.playable)} on ${when(last.time)}, of ${fmt(last.total)} in the pool.`
    : `${fmt(last.playable)} of ${fmt(last.total)} cards were playable on ${shortDate(last.time)}.`;
  const playable = panel('chart-playable', 'Playable cards over time',
    `${trend}${result.state === 'range' ? ` Rough estimate for the rest: ${words.value}.` : ''}`,
    legend([['playable', 'Playable cards'], ['pool', 'All cards'],
      ...result.state === 'range' ? [['guess', 'Estimate, not data']] : []]),
    table('Playable cards at each reading', ['Reading (UTC)', 'Playable', 'All cards'],
      readings.toReversed().map(r => [stamp(r.time), fmt(r.playable), fmt(r.total)])));
  const latest = steps.at(-1);
  const added = panel('chart-added', 'Cards added per day',
    steps.length
      ? `About ${fmt(latest.perDay)} cards a day up to ${shortDate(latest.to)}. Each bar covers the time between two readings, so a missed day makes a wider bar.`
      : 'A bar needs two readings on different days.',
    '',
    steps.length ? table('Cards added between readings', ['From (UTC)', 'To (UTC)', 'Added', 'Per day'],
      steps.toReversed().map(s => [stamp(s.from), stamp(s.to), fmt(s.added), fmt(s.perDay)])) : '');
  return {
    stats,
    panels: [playable, added],
    data: {
      readings: readings.map(r => ({ ...r, label: stamp(r.time) })),
      bars: steps.map(s => ({ ...s, label: `${shortDate(s.from)} to ${shortDate(s.to)}` })),
      estimate: result,
      range: result.state === 'range' ? words.value : '',
    },
  };
}

/**
 * The graph of one deck, and the net change in the 24 hours before the page or its last reading, whichever is later:
 * readings are published only when a count changes, so the last one can be days old. A run of equal readings is
 * drawn and listed once.
 */
export function renderCurrentDeckChart(all, now = 0) {
  const readings = all.filter((r, i) => i === 0 || i === all.length - 1 || r.left !== all[i - 1].left);
  if (!readings.length) return { html: '', readings: [], daily: undefined };
  const first = readings[0];
  const last = readings.at(-1);
  const label = reading => reading.current ? 'Current page' : stamp(reading.time);
  const before = all.findLast(r => r.time <= Math.max(now, last.time) - DAY);
  const daily = before ? before.left - last.left : undefined;
  const summary = readings.length > 1
    ? `From ${fmt(first.left)} on ${shortDate(first.time)} to ${fmt(last.left)} on ${shortDate(last.time)}.`
    : `${fmt(last.left)} left on ${shortDate(last.time)}.`;
  const numbers = table('Cards left in this deck each time the number changed', ['Reading (UTC)', 'Cards left'],
    readings.toReversed().map(r => [label(r), fmt(r.left)]));
  return {
    daily,
    readings: readings.map(r => ({ ...r, label: label(r) })),
    html: `<div class="current-deck-chart">
      <h4>Cards left in this deck</h4>
      <p id="chart-current-deck-summary">${summary}</p>
      <div id="chart-current-deck" class="chart"></div>
      ${numbers}
    </div>`,
  };
}

function deckPart(readings, missingCards) {
  const first = readings[0];
  const last = readings.at(-1);
  const label = reading => reading.current ? 'Current page' : stamp(reading.time);
  const latest = last.current ? 'on the current page' : `on ${shortDate(last.time)}`;
  const change = (from, to, unit) => readings.length > 1
    ? `From ${fmt(from)} on ${shortDate(first.time)} to ${fmt(to)}${unit} ${latest}.`
    : `${fmt(to)}${unit} ${latest}.`;
  const numbers = (caption, heading, key, shown) => table(caption, ['Reading (UTC)', heading],
    readings.toReversed().map(r => [label(r), fmt(r[key])]), shown);
  const missingSummary = missingCards === undefined
    ? `${change(first.missing, last.missing, ' cards')} Added up deck by deck, so a card in two decks counts twice.`
    : `${fmt(missingCards)} different ${missingCards === 1 ? 'card is' : 'cards are'} still missing. The graph adds them up deck by deck, ${fmt(last.missing)}, so a card in two decks counts twice.`;
  return {
    panels: [
      panel('chart-missing', `Cards still missing from the ${last.decks} target decks`, missingSummary, '',
        numbers('Cards still missing at each reading, added up deck by deck', 'Cards missing', 'missing', true)),
      panel('chart-finished', 'Commander decks finished',
        change(first.finished, last.finished, ` of ${last.decks} decks finished`), '',
        numbers('Decks finished at each reading', 'Decks finished', 'finished')),
    ],
    data: readings.map(r => ({ ...r, label: label(r) })),
  };
}

/**
 * The section and the data its graphs are drawn from, or {html: '', data: null} when there are no readings.
 * `catalog` is {readings, openOneOff}, `decks` the Commander readings; either can be missing.
 */
export function renderProgress({ catalog, decks, missingCards }) {
  const cards = catalog?.readings.length ? cardsPart(catalog.readings, catalog.openOneOff) : null;
  const commander = decks?.length ? deckPart(decks, missingCards) : null;
  if (!cards && !commander) return { html: '', data: null };
  const html = `<section id="progress" class="section" aria-labelledby="progress-title">
    <div class="section-heading">
      <div>
        <h2 id="progress-title">Progress over time</h2>
        <p class="section-copy">How far the card pool and the Commander decks have come. Times are UTC.</p>
      </div>
    </div>
    ${cards ? cards.stats + cards.panels.join('\n') : ''}
    ${commander ? `<div class="chart-pair">${commander.panels.join('\n')}</div>` : ''}
  </section>`;
  return { html, data: { cards: cards?.data ?? null, decks: commander?.data ?? null } };
}
