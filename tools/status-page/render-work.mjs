
import { dayTotals, groupDays, listedTotal } from './completed-days.mjs';
import { plainSubject } from './latest-work.mjs';

export const escape = value => String(value).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
const fmt = n => n.toLocaleString('en-US');
const countCards = n => fmt(n) + ' ' + (Math.abs(n) === 1 ? 'card' : 'cards');
const day = 86400000;

function namesList(names) {
  const chips = names => '<ul class="work-names">' + names.map(name => '<li>' + escape(name) + '</li>').join('') + '</ul>';
  const limit = 6;
  return chips(names.slice(0, limit)) + (names.length > limit
    ? '<details class="more-names"><summary>Show all ' + fmt(names.length) + '</summary>' + chips(names.slice(limit)) + '</details>' : '');
}

function markupEntry(entry, headings) {
  const number = Number(entry.subject.match(/\(#(\d+)\)$/)?.[1]);
  const text = headings[number] || entry.heading || plainSubject(entry.subject) || 'Card pool update';
  const title = number ? '<a href="https://github.com/Majik-Gaming/majik/pull/' + number + '">' + escape(text) + '</a>' : escape(text);
  const iso = new Date(entry.time).toISOString();
  const count = [
    entry.gains.length ? '+' + countCards(entry.gains.length) : '',
    entry.losses.length ? '−' + countCards(entry.losses.length) : '',
  ].filter(Boolean).join(' · ');
  const links = '<div class="change-line"><time data-local-time datetime="' + iso + '">' +
    iso.slice(11, 16) + '</time><span>' + title + '</span>' +
    (count ? '<strong>' + count + '</strong>' : '') + '</div>';
  return '<li data-change="' + entry.time + '" data-gained="' + entry.gains.length + '" data-reopened="' + entry.losses.length + '">' +
    links + (entry.gains.length ? namesList(entry.gains) : '') +
    (entry.losses.length ? '<div class="losses"><p>Cards that stopped working</p>' + namesList(entry.losses) + '</div>' : '') + '</li>';
}

export function renderCompleted(entries, now, headings) {
  const days = groupDays(entries, now, 'UTC');
  const first = days.at(-1).date;
  const earlier = entries.filter(entry => new Date(entry.time).toISOString().slice(0, 10) < first);
  const list = entries => entries.map(entry => markupEntry(entry, headings)).join('');
  return '<section id="completed" class="section" aria-labelledby="completed-title">' +
    '<div class="section-heading"><h2 id="completed-title">Completed</h2><span class="revision" id="completed-zone">Times in UTC</span></div>' +
    '<div id="completed-days" data-as-of="' + now + '">' + days.map((day, i) =>
      '<details class="panel completed-day"' + (!i ? ' open' : '') + '><summary><span>' + day.label + '</span><span>' + dayTotals(day) + '</span></summary>' +
      '<ul class="day-changes">' + list(day.changes) + '</ul>' +
      '<div class="other-changes"' + (!day.other.length ? ' hidden' : '') + '><h3>Repairs, speed and tools</h3><ul>' + list(day.other) + '</ul></div></details>'
    ).join('') + '</div><template id="earlier-changes">' + list(earlier) + '</template></section>';
}

export function renderChecking(checked) {
  const reading = checked ? '<span class="revision">As of <time data-local-time="date" datetime="' + checked.measured + '">' +
    checked.measured.replace('T', ' ').replace(/Z$/, ' UTC') + '</time></span>' : '';
  const heading = checked ? 'Being built and checked · ' + countCards(checked.names.length) : 'Being built and checked';
  let content = '<p class="section-copy">No reading available yet.</p>';
  if (checked?.entries?.length) {
    content = '<ul class="panel checking-list">' + checked.entries.map(entry =>
      '<li><div class="change-line"><a href="https://github.com/Majik-Gaming/majik/pull/' + entry.number + '">' +
      escape(entry.heading) + '</a><strong>' + countCards(entry.names.length) + '</strong></div>' +
      '<p class="check-state">' + escape(entry.state) + '</p>' + namesList(entry.names) + '</li>').join('') + '</ul>';
  } else if (checked?.names.length) {
    content = '<div class="panel checking-list">' + namesList(checked.names) + '</div>';
  } else if (checked) {
    content = '<p class="section-copy">No additional cards in open changes.</p>';
  }
  return '<section class="section" id="checking" aria-labelledby="checking-title"><div class="section-heading">' +
    '<h2 id="checking-title">' + heading + '</h2>' + reading + '</div>' + content + '</section>';
}

export function workMeter(playable, total, entries, time, estimate) {
  const lastDay = entries && entries.filter(entry => entry.time > time - day)
    .reduce((count, entry) => count + entry.gains.length - entry.losses.length, 0);
  const week = entries && listedTotal(groupDays(entries, time, 'UTC'));
  const tile = (label, value, id) => '<li><strong' + (id ? ' id="' + id + '"' : '') + '>' + value + '</strong><span>' +
    label + '</span></li>';
  return '<h1>' + fmt(playable) + ' of ' + fmt(total) + ' cards work <span>(' +
    (total ? (100 * playable / total).toFixed(1) : '0.0') + '%)</span></h1>' +
    '<progress class="pool-meter" aria-label="Whole card pool" value="' + playable + '" max="' + (total || 1) + '"></progress>' +
    '<ul class="pool-stats">' +
    tile('Net cards added in the last 24 hours', entries ? fmt(lastDay) : '—') +
    tile('Net cards added in the 7 days listed below', entries ? fmt(week) : '—', 'week-total') +
    tile('Rough estimate for the whole pool', escape(estimate || '—')) + '</ul>';
}

export function renderNext(rows) {
  return '<section class="section" id="next" aria-labelledby="next-title"><div class="section-heading">' +
    '<div><h2 id="next-title">Next</h2><p class="section-copy">Card abilities the game can\'t play yet, in the order to add them. ' +
    'Each is shown by one line of card text that uses it. The number is the most cards it could make playable, ' +
    'once the ones above it are done.</p></div>' +
    '<a href="catalog/parts.tsv">Full order</a></div>' +
    '<ol class="panel next-work">' + rows.map(row => '<li><span>' + escape(row.text) +
      '</span><strong>' + (row.finishes ? 'Up to ' + countCards(row.finishes) : 'Counted with a later one') +
      '</strong></li>').join('') + '</ol></section>';
}
