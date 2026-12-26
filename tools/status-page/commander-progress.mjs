export const priorityNames = ['Tramplesaurus Rex', 'Animated Army', 'Reign of Dragons', 'Temur Roar'];
export const targetGames = 18;
const admitted = ({ refusedCards, deckProblems }) => refusedCards === 0 && deckProblems === 0;
const ready = deck => admitted(deck.twoSeats) && admitted(deck.fourSeats);
const escape = value => value.replace(/[&<>"']/g, char => ({
  '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;',
})[char]);

function requireFields(value, fields, label) {
  if (!value || typeof value !== 'object' || Array.isArray(value) ||
      Object.keys(value).length !== fields.length || fields.some(field => !Object.hasOwn(value, field))) {
    throw new Error(`Unexpected fields in ${label}`);
  }
}

function requireCount(value, min, max, label) {
  if (!Number.isSafeInteger(value) || value < min || value > max) throw new Error(`Invalid count for ${label}`);
}

/** A day, or since the figures are published after each merge a minute in UTC. */
function isMeasured(value) {
  if (typeof value !== 'string' || !/^\d{4}-\d{2}-\d{2}(T\d{2}:\d{2}Z)?$/.test(value)) return false;
  const time = Date.parse(value);
  // Date.parse rolls 31 February over: the value must come back as written.
  return !Number.isNaN(time) && new Date(time).toISOString().startsWith(value.replace('Z', ''));
}

function validateGroup(group, fields, count, label) {
  requireFields(group, fields, label);
  if (typeof group.revision !== 'string' || !/^[0-9a-f]{40}$/.test(group.revision)) {
    throw new Error(`Invalid ${label} revision`);
  }
  if (!isMeasured(group.measured)) {
    throw new Error(`Invalid ${label} measurement date`);
  }
  if (!Array.isArray(group.decks) || group.decks.length !== count) throw new Error(`Expected ${count} ${label} decks`);
  for (const deck of group.decks) {
    requireFields(deck, ['name', 'distinctCards', 'twoSeats', 'fourSeats'], `${label} deck`);
    if (typeof deck.name !== 'string' || !deck.name.trim() || deck.name !== deck.name.trim()) {
      throw new Error(`Invalid ${label} deck name`);
    }
    requireCount(deck.distinctCards, 1, 100, `${deck.name} distinct cards`);
    for (const seats of ['twoSeats', 'fourSeats']) {
      const row = deck[seats];
      requireFields(row, ['refusedCards', 'deckProblems'], `${deck.name} ${seats}`);
      requireCount(row.refusedCards, 0, deck.distinctCards, `${deck.name} ${seats} refused cards`);
      requireCount(row.deckProblems, 0, 1000, `${deck.name} ${seats} other deck issues`);
    }
  }
}

export function validate(progress) {
  const evidence = progress?.verifiedDecks;
  requireFields(progress, ['priority', 'other', ...['verifiedDecks', 'missingCards', 'focus', 'beingChecked']
    .filter(field => progress && Object.hasOwn(progress, field))], 'Commander progress');
  const { priority, other } = progress;
  validateGroup(priority, ['revision', 'measured', 'decks', 'games'], priorityNames.length, 'priority');
  validateGroup(other, ['revision', 'measured', 'decks'], 36, 'other');
  const names = [...priority.decks, ...other.decks].map(deck => deck.name);
  if (priorityNames.some(name => !priority.decks.some(deck => deck.name === name)) ||
      new Set(names.map(name => name.toLowerCase())).size !== names.length) {
    throw new Error('Commander progress must contain the four priority decks and 36 different decks');
  }

  if (Object.hasOwn(progress, 'missingCards')) {
    const left = [...priority.decks, ...other.decks].map(cardsLeft);
    requireCount(progress.missingCards, Math.max(...left), left.reduce((sum, count) => sum + count, 0),
      'different missing cards');
  }

  if (Object.hasOwn(progress, 'verifiedDecks')) {
    if (!Array.isArray(evidence) || !evidence.length) throw new Error('Invalid verified decks');
    let previous = '';
    for (const record of evidence) {
      requireFields(record, ['deck', 'revision'], 'verified deck');
      if (!names.includes(record.deck) || record.deck <= previous || !/^[0-9a-f]{40}$/.test(record.revision))
        throw new Error('Invalid verified deck');
      previous = record.deck;
    }
  }

  if (Object.hasOwn(progress, 'focus')) {
    const { current, override } = progress.focus ?? {};
    requireFields(progress.focus, ['current', 'override'], 'deck focus');
    for (const entry of [current, override]) if (entry !== null) validateFocus(entry, names);
  }

  if (Object.hasOwn(progress, 'beingChecked')) {
    const work = progress.beingChecked;
    requireFields(work, ['revision', 'measured', 'count', 'names', 'currentDeckCount'], 'work being checked');
    if (!/^[0-9a-f]{40}$/.test(work.revision) || !isMeasured(work.measured) ||
        !Array.isArray(work.names) || work.names.some((name, i) =>
          typeof name !== 'string' || !name || name !== name.trim() || (i > 0 && name <= work.names[i - 1])))
      throw new Error('Invalid work being checked');
    requireCount(work.count, work.names.length, work.names.length, 'work being checked');
    if (work.revision !== other.revision || work.measured !== other.measured)
      throw new Error('Work being checked was measured with different deck figures');
    const deck = [...priority.decks, ...other.decks].find(row => row.name === progress.focus?.current?.deck);
    requireCount(work.currentDeckCount, 0, Math.min(work.count, deck ? cardsLeft(deck) : 0), 'deck work being checked');
  }

  requireFields(priority.games, ['outcome', 'observedGames'], 'priority game gate');
  const { outcome, observedGames } = priority.games;
  requireCount(observedGames, 0, targetGames, 'recorded priority games');
  const allReady = priority.decks.every(ready);
  const valid = outcome === 'AdmissionBlocked' ? !allReady && observedGames === 0
    : outcome === 'AwaitingGames' ? allReady && observedGames === 0
    : allReady && observedGames === targetGames && (outcome === 'GameplayFailed' || outcome === 'Verified');
  if (!valid) throw new Error('Priority game gate disagrees with admission or recorded games');
}

/** The published file: one line for each deck, so a change shows which decks moved. */
export function format(progress) {
  const counts = c => `{"refusedCards":${c.refusedCards},"deckProblems":${c.deckProblems}}`;
  const deck = d => `      {"name":${JSON.stringify(d.name)},"distinctCards":${d.distinctCards},` +
    `"twoSeats":${counts(d.twoSeats)},"fourSeats":${counts(d.fourSeats)}}`;
  const group = (name, g) => [
    `  "${name}": {`,
    `    "revision": "${g.revision}",`,
    `    "measured": "${g.measured}",`,
    '    "decks": [',
    g.decks.map(deck).join(',\n'),
    g.games ? '    ],' : '    ]',
    ...g.games ? ['    "games": {', `      "outcome": "${g.games.outcome}",`,
      `      "observedGames": ${g.games.observedGames}`, '    }'] : [],
    '  }',
  ].join('\n');
  const evidence = progress.verifiedDecks;
  const verified = evidence ? `,\n  "verifiedDecks": [\n${evidence.map(record =>
    `    ${JSON.stringify({ deck: record.deck, revision: record.revision })}`).join(',\n')}\n  ]` : '';
  const missing = progress.missingCards === undefined ? '' : `,\n  "missingCards": ${progress.missingCards}`;
  const focusEntry = entry => entry && { deck: entry.deck, started: entry.started };
  const focus = progress.focus ? `,\n  "focus": ${JSON.stringify({
    current: focusEntry(progress.focus.current), override: focusEntry(progress.focus.override),
  })}` : '';
  const checked = progress.beingChecked;
  const work = checked ? `,\n  "beingChecked": ${JSON.stringify({
    revision: checked.revision, measured: checked.measured, count: checked.count, names: checked.names,
    currentDeckCount: checked.currentDeckCount,
  })}` : '';
  return `{\n${group('priority', progress.priority)},\n${group('other', progress.other)}${verified}${missing}${focus}${work}\n}\n`;
}

const number = new Intl.NumberFormat('en-US');
function measurement({ priority, other }) {
  const { measured, revision } = Date.parse(priority.measured) > Date.parse(other.measured) ? priority : other;
  return `<p class="revision commander-measured">Measured <time datetime="${measured}">${measured.replace('T', ' ').replace('Z', ' UTC')}</time> at engine <a href="https://github.com/Majik-Gaming/majik/commit/${revision}">${revision.slice(0, 9)}</a>. Figures are measured after every merge and published when a count changes.</p>`;
}

function seatIssues(deck) {
  const two = deck.twoSeats.deckProblems;
  const four = deck.fourSeats.deckProblems;
  if (!two && !four) return '';
  return two === four ? `${number.format(two)} other deck ${two === 1 ? 'issue' : 'issues'}`
    : `${number.format(two)} / ${number.format(four)} other issues (2 / 4 seats)`;
}

const plural = (count, one, many) => `${number.format(count)} ${count === 1 ? one : many}`;
/** The distinct cards a deck still lacks, at the table size that refuses more. */
export const cardsLeft = deck => Math.max(deck.twoSeats.refusedCards, deck.fourSeats.refusedCards);
const byName = (a, b) => a.name.localeCompare(b.name, 'en-US');

const unfinishedFirst = (a, b) => a.left - b.left || byName(a, b);

function validateFocus(entry, names) {
  requireFields(entry, ['deck', 'started'], 'focus deck');
  if (!names.includes(entry.deck)) throw new Error('Unknown focus deck');
  if (!isMeasured(entry.started)) throw new Error('Invalid focus start date');
}

/** A checked-in seed or a new override, applied once so a completed deck cannot take over again. */
export function parseFocus(text, progress) {
  if (!text?.trim()) return null;
  const focus = JSON.parse(text);
  validateFocus(focus, [...progress.priority.decks, ...progress.other.decks].map(deck => deck.name));
  return focus;
}

const matchesFocus = (a, b) => a?.deck === b?.deck && a?.started === b?.started;
const latestMeasurement = ({ priority, other }) =>
  Date.parse(priority.measured) > Date.parse(other.measured) ? priority : other;

export function verificationRecords(progress) {
  const verified = new Map(progress.verifiedDecks?.map(({ deck, revision }) => [deck, revision]));
  if (progress.priority.games.outcome === 'Verified')
    for (const name of priorityNames) if (!verified.has(name)) verified.set(name, progress.priority.revision);
  return [...verified].sort(([a], [b]) => a < b ? -1 : a > b ? 1 : 0)
    .map(([deck, revision]) => ({ deck, revision }));
}

/** Deck membership and status shared by the page, the refresh and every reading of the graph. */
export function arrange(progress, override = null, previouslyVerified = new Set(), measured = latestMeasurement(progress).measured) {
  const verified = new Map(verificationRecords(progress).map(({ deck, revision }) => [deck, revision]));

  const decks = ['priority', 'other'].flatMap(group => progress[group].decks.map(deck => {
    const revision = verified.get(deck.name) ?? null;
    const finished = ready(deck) && revision !== null;
    const fellBack = !finished && (previouslyVerified.has(deck.name) ||
      (!ready(deck) && revision !== null));
    return { ...deck, left: cardsLeft(deck), finished, fellBack, revision, measured: progress[group].measured };
  }));
  const unfinished = decks.filter(deck => !deck.finished).sort(unfinishedFirst);
  const find = entry => unfinished.find(deck => deck.name === entry?.deck);
  const saved = progress.focus?.current ?? null;
  const newOverride = override && !matchesFocus(override, progress.focus?.override) ? override : null;
  const selected = find(newOverride) ? newOverride : find(saved) ? saved : null;
  const current = find(selected) ?? unfinished[0] ?? null;
  const others = unfinished.filter(deck => deck !== current);
  const finished = decks.filter(deck => deck.finished);
  return {
    total: decks.length,
    finished,
    current,
    upcoming: others.slice(0, 3),
    focus: {
      current: current ? { deck: current.name, started: selected?.started ?? measured } : null,
      override,
    },
    table: [...current ? [current] : [], ...others, ...finished.toSorted(byName)],
  };
}

export function finishedSummary(progress) {
  validate(progress);
  const { finished, total } = arrange(progress);
  return `${finished.length} of ${total} Commander decks finished`;
}

const states = { finished: 'Finished', working: 'Working on now', upcoming: 'To come' };

function renderDeckMeter({ total, finished, current }) {
  const working = Number(Boolean(current));
  const categories = [
    ['finished', finished.length], ['working', working], ['upcoming', total - finished.length - working],
  ];
  const label = categories.map(([state, count]) => `${count} ${state === 'working' ? 'being worked on' : states[state].toLowerCase()}`).join(', ');
  return `<div class="deck-meter" role="img" aria-label="${label}">
      ${categories.map(([state, count]) => `<span class="meter-block ${state}"></span>`.repeat(count)).join('')}
    </div>
    <ul class="deck-legend" aria-hidden="true">${categories.map(([state, count]) =>
    `<li class="deck-state ${state}">${count} ${state === 'working' ? 'being worked on' : states[state].toLowerCase()}</li>`).join('')}</ul>`;
}

const measurementDate = new Intl.DateTimeFormat('en-GB', { timeZone: 'UTC', day: 'numeric', month: 'short' });
function checkedTime(measured) {
  const date = measurementDate.format(new Date(measured));
  const clock = measured.includes('T') ? `, ${measured.slice(11, 16)} UTC` : '';
  return `<time datetime="${measured}">${date}${clock}</time>`;
}

function leftOf(deck) {
  return `${plural(deck.left, 'card', 'cards')} left of ${deck.distinctCards}`;
}

function deckNotes(deck) {
  const { twoSeats: two, fourSeats: four } = deck;
  return [
    two.refusedCards === four.refusedCards ? '' : `${two.refusedCards} left at 2 seats, ${four.refusedCards} at 4 seats`,
    seatIssues(deck),
    deck.fellBack ? 'Finished before, back again' : '',
  ].filter(Boolean).map(note => `<p class="deck-size">${note}</p>`).join('');
}

function deckBar(deck, checking) {
  const work = deck.distinctCards - deck.left;
  const categories = [['finished', work, 'work'], ...checking === undefined
    ? [['upcoming', deck.left, 'left']]
    : [['working', checking, 'built, being checked'], ['upcoming', deck.left - checking, 'still to build']]];
  const label = categories.map(([, count, word]) => `${count} ${word}`).join('; ');
  return `<div class="card-meter" style="--cards:${deck.distinctCards}" role="img" aria-label="${label}">
    ${categories.map(([state, count]) => `<span class="meter-block ${state}"></span>`.repeat(count)).join('')}
  </div>
  <ul class="deck-legend" aria-hidden="true">${categories.map(([state, count, word]) =>
    `<li class="deck-state ${state}">${count} ${word}</li>`).join('')}</ul>`;
}

function leadSection({ current, upcoming }, { checking, daily, chart = '' }) {
  return `<section id="commander" class="section commander" aria-labelledby="next-precons-title">
    <div class="section-heading">
      <h2 id="next-precons-title">Working on now</h2>
      ${current ? `<span class="revision">Checked ${checkedTime(current.measured)}</span>` : ''}
    </div>
    ${current ? `<article class="panel current-deck">
      <div class="current-deck-top">
        <div><h3>${escape(current.name)}</h3>
          ${daily === undefined ? '' : `<p>${daily < 0 ? `${plural(-daily, 'card', 'cards')} reopened` :
            `${plural(daily, 'card', 'cards')} finished`} in the last day</p>`}</div>
        <p class="current-left"><strong>${current.left}</strong> ${current.left === 1 ? 'card' : 'cards'} left of ${current.distinctCards}</p>
      </div>
      ${deckBar(current, checking)}
      ${ready(current) ? '<p class="section-copy">All cards work. The full games are still to be played.</p>' : ''}
      ${deckNotes(current)}
      ${chart}
    </article>` : '<p class="section-copy">Every selected deck is finished.</p>'}
  </section>
  ${upcoming.length ? `<section id="up-next" class="section" aria-labelledby="up-next-title">
    <div class="section-heading">
      <h2 id="up-next-title">Up next</h2>
      <span class="revision">The deck with the fewest cards left goes first</span>
    </div>
    <ol class="next-grid" role="list">${upcoming.map((deck, index) => `<li class="panel next-deck">
      <h3><span aria-hidden="true">${index + 1}. </span>${escape(deck.name)}</h3>
      <span class="chart-track" aria-hidden="true"><span style="width:${(100 * (deck.distinctCards - deck.left) / deck.distinctCards).toFixed(2)}%"></span></span>
      <p class="next-playable">${leftOf(deck)}</p>
      ${ready(deck) ? '<p class="deck-size">Full games still to run</p>' : ''}
      ${deckNotes(deck)}
    </li>`).join('')}</ol>
  </section>` : ''}`;
}

function workList(title, note, names) {
  const list = cards => `<ul class="work-cards" role="list">${cards.map(name => `<li>${escape(name)}</li>`).join('')}</ul>`;
  return `<article class="panel work-list">
    <h3>${title}</h3><p>${note}</p>
    ${names.length ? list(names.slice(0, 8)) : ''}
    ${names.length > 8 ? `<details><summary>Show all ${number.format(names.length)}</summary>${list(names.slice(8))}</details>` : ''}
  </article>`;
}

function latestWork(checked, newest, reopened) {
  if (checked === undefined && newest === undefined) return '';
  return `<section id="latest-work" class="section" aria-labelledby="latest-work-title">
    <div class="section-heading"><h2 id="latest-work-title">Latest work</h2>
      <span class="revision">Across the card pool</span></div>
    <div class="work-grid">
      ${checked === undefined ? '' : workList(`Built, being checked: ${plural(checked.names.length, 'card', 'cards')}`,
        `They count once every check has passed. <span class="revision">Checked ${checkedTime(checked.measured)}</span>`,
        checked.names)}
      ${newest === undefined ? '' : workList(`Newest playable cards: ${number.format(newest.length)} in the last day`,
        `Newest first.${reopened ? ` ${plural(reopened, 'card', 'cards')} stopped being playable.` : ''}`, newest)}
    </div>
  </section>`;
}

function fallBackNotice(deck) {
  const reasons = [
    deck.left ? `it has ${plural(deck.left, 'card', 'cards')} left again` : '',
    seatIssues(deck) ? `its list has ${seatIssues(deck)}` : '',
  ].filter(Boolean).join(' and ') || 'its full games need to be verified again';
  return `<p class="notice">${escape(deck.name)} is no longer finished: ${reasons}. It is back with the unfinished decks.</p>`;
}

const gameWarnings = {
  AdmissionBlocked: ['waiting for deck validation', 'All four must pass at both table sizes before their full games count.'],
  AwaitingGames: ['waiting for recorded games', 'All four pass validation. The full games are still to be recorded.'],
  GameplayFailed: ['gameplay checks failed', 'All games were recorded. The full-game gate did not pass.'],
};
const finishDate = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC',
});

function finishedDecks({ games }, { finished, table }, dates) {
  const warning = finished.some(deck => priorityNames.includes(deck.name)) ? null : gameWarnings[games.outcome];
  const newest = deck => dates.get(deck.revision) ?? '';
  const sorted = finished.toSorted((a, b) => newest(b).localeCompare(newest(a)) || byName(a, b));
  const items = sorted.map(deck => {
    const day = newest(deck);
    return `<li data-finished-deck>
      <span class="finished-tick" aria-hidden="true">✓</span><strong>${escape(deck.name)}</strong>
      ${day ? `<time datetime="${day}">${finishDate.format(new Date(day))}</time>` : ''}
    </li>`;
  }).join('\n');
  const fallen = table.filter(deck => deck.fellBack);
  return `<section id="finished" class="section" aria-labelledby="finished-title">
    <div class="section-heading">
      <h2 id="finished-title">Finished decks (${finished.length})</h2>
      ${finished.length ? '<span class="revision">Newest first</span>' : ''}
    </div>
    ${items ? `<ul class="finished-list" id="finished-list">${items}</ul>` : '<p>No deck is finished right now.</p>'}
    ${finished.length > 8 ? `<button type="button" id="finished-more" aria-expanded="false" aria-controls="finished-list" hidden>Show all ${finished.length}</button>` : ''}
    <p class="section-copy commander-note">Finished means every card works, and the deck has played full games with two and four players.</p>
    ${fallen.map(fallBackNotice).join('')}
    ${warning ? `<div class="gate-status">
      <strong>First four decks: ${warning[0]}</strong>
      <p>${warning[1]} ${games.observedGames} of ${targetGames} required games recorded.</p>
    </div>` : ''}
  </section>`;
}

function explorer({ table: decks, total, current }, progress) {
  const same = decks.every(deck => deck.twoSeats.refusedCards === deck.fourSeats.refusedCards);
  const sharedIssues = decks.every(deck => deck.twoSeats.deckProblems === deck.fourSeats.deckProblems);
  const hasIssues = decks.some(deck => deck.twoSeats.deckProblems > 0 || deck.fourSeats.deckProblems > 0);
  const headings = same
    ? '<th scope="col" class="numeric cards-left">Cards left<span>2 &amp; 4 seats</span></th>'
    : '<th scope="col" class="numeric">Cards left<span>2 seats</span></th><th scope="col" class="numeric">Cards left<span>4 seats</span></th>';
  const issueHeading = hasIssues
    ? `<th scope="col" class="numeric">Other deck issues${sharedIssues ? '' : '<span>2 / 4 seats</span>'}</th>` : '';
  const refusalCell = (seats, distinct) => `<td class="numeric refusal">${number.format(seats.refusedCards)} of ${distinct}</td>`;
  const rows = decks.map(deck => {
    const state = deck.finished ? 'finished' : deck === current ? 'working' : 'upcoming';
    return `<tr data-deck="${state}">
      <th scope="row">${escape(deck.name)}${deck.fellBack ? '<span class="deck-size">Finished before, back again</span>' : ''}</th>
      <td><span class="deck-state ${state}">${state === 'upcoming' && ready(deck) ? 'Full games still to run' : states[state]}</span>
        ${state === 'working' && ready(deck) ? '<span class="deck-size">Full games still to run</span>' : ''}</td>
      ${refusalCell(deck.twoSeats, deck.distinctCards)}${same ? '' : refusalCell(deck.fourSeats, deck.distinctCards)}
      ${hasIssues ? `<td class="numeric">${number.format(deck.twoSeats.deckProblems)}${sharedIssues ? '' : ` / ${number.format(deck.fourSeats.deckProblems)}`}</td>` : ''}
    </tr>`;
  }).join('\n');

  return `<section id="other-precons" class="section" aria-labelledby="other-precons-title">
    <div class="section-heading"><h2 id="other-precons-title">All ${total} decks</h2></div>
    <div class="panel">
      <div class="filter-bar" id="deck-controls" hidden>
        <label class="search-field" for="deck-search"><span class="sr-only">Find a deck</span><input id="deck-search" type="search" placeholder="Find a deck"></label>
        <div class="segmented" role="group" aria-label="Deck status">
          <button type="button" data-deck-filter="all" aria-pressed="true">All</button>
          <button type="button" data-deck-filter="unfinished" aria-pressed="false">Unfinished</button>
          <button type="button" data-deck-filter="finished" aria-pressed="false">Finished</button>
        </div>
      </div>
      <div class="table-wrap" role="region" aria-label="All ${total} Commander decks" tabindex="0">
        <table id="decks" class="data-table">
          <caption class="sr-only">Status and admission results for all ${total} Commander decks</caption>
          <thead><tr><th scope="col">Deck</th><th scope="col">Status</th>${headings}${issueHeading}</tr></thead>
          <tbody>
            ${rows}
            <tr id="deck-empty" hidden><td colspan="${2 + (same ? 1 : 2) + Number(hasIssues)}">No matching decks.</td></tr>
          </tbody>
        </table>
      </div>
      <div class="pagination" id="deck-pages" hidden>
        <span class="results" id="deck-count" role="status" aria-atomic="true"></span>
        <button type="button" id="deck-prev">Previous</button>
        <button type="button" id="deck-next">Next</button>
      </div>
      <p class="panel-source">Deck lists from <a href="https://mtgjson.com/downloads/all-decks/">MTGJSON</a>.</p>
    </div>
    ${measurement(progress)}
  </section>`;
}

export function renderCommanderProgress(progress, focus = null, graphs = '', { dates = new Map(), previouslyVerified, checking, daily, chart, checked, newest, reopened } = {}) {
  validate(progress);
  const decks = arrange(progress, focus, previouslyVerified);
  return `${renderDeckMeter(decks)}
  ${leadSection(decks, { checking, daily, chart })}
  ${latestWork(checked, newest, reopened)}
  ${finishedDecks(progress.priority, decks, dates)}
  ${graphs}
  ${explorer(decks, progress)}`;
}
