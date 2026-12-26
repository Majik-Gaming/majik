export const priorityNames = ['Tramplesaurus Rex', 'Animated Army', 'Reign of Dragons', 'Temur Roar'];
export const targetGames = 18;
/** How many decks a group holds, and how many lead the page without one. */
export const groupSize = 4;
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
  requireFields(progress, ['priority', 'other', ...['verifiedDecks', 'missingCards']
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
  return `{\n${group('priority', progress.priority)},\n${group('other', progress.other)}${verified}${missing}\n}\n`;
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
const cardsLeft = deck => Math.max(deck.twoSeats.refusedCards, deck.fourSeats.refusedCards);
const byName = (a, b) => a.name.localeCompare(b.name, 'en-US');

const unfinishedFirst = (a, b) => a.left - b.left || byName(a, b);

/**
 * The group of decks the work goes to (focus-decks.json), or null when there is no file or it is empty. It is
 * decided by hand and changed by a pull request, so a name the figures do not publish fails the build.
 */
export function parseFocus(text, progress) {
  if (!text?.trim()) return null;
  const focus = JSON.parse(text);
  requireFields(focus, ['started', 'decks'], 'focus decks');
  const { started, decks } = focus;
  if (Array.isArray(decks) && !decks.length) return null;
  if (!isMeasured(started)) throw new Error('Invalid focus start date');
  if (!Array.isArray(decks) || decks.length !== groupSize) throw new Error(`Expected ${groupSize} focus decks`);
  const names = new Set([...progress.priority.decks, ...progress.other.decks].map(deck => deck.name));
  const unknown = decks.find(name => !names.has(name));
  if (unknown !== undefined) throw new Error(`Unknown focus deck: ${unknown}`);
  if (new Set(decks).size !== decks.length) throw new Error('A focus deck is named twice');
  return focus;
}

/** Deck membership and status shared by the page and every reading of the graph. */
export function arrange(progress, focus = null, previouslyVerified = new Set()) {
  const verified = new Map(progress.verifiedDecks?.map(({ deck, revision }) => [deck, revision]));
  if (progress.priority.games.outcome === 'Verified')
    for (const name of priorityNames) verified.set(name, progress.priority.revision);

  const decks = ['priority', 'other'].flatMap(group => progress[group].decks.map(deck => {
    const revision = verified.get(deck.name) ?? null;
    const finished = ready(deck) && revision !== null;
    const fellBack = !finished && (previouslyVerified.has(deck.name) ||
      (!ready(deck) && (group === 'priority' || revision !== null)));
    return { ...deck, left: cardsLeft(deck), finished, fellBack, revision };
  }));
  const byDeck = new Map(decks.map(deck => [deck.name, deck]));
  const current = focus?.decks.map(name => byDeck.get(name)) ?? [];
  const currentNames = new Set(current.map(deck => deck.name));
  const unfinished = decks.filter(deck => !deck.finished);
  const others = unfinished.filter(deck => !currentNames.has(deck.name)).sort(unfinishedFirst);
  const finished = decks.filter(deck => deck.finished);
  const inProgress = current.filter(deck => !deck.finished);
  return {
    total: decks.length,
    finished,
    inProgress,
    lead: focus ? current : others.slice(0, groupSize),
    likely: focus ? others.slice(0, groupSize) : [],
    table: [...inProgress.toSorted(unfinishedFirst), ...others, ...finished.toSorted(byName)],
  };
}

/** What the decks at the top are called: without a group nobody has chosen any to work on. */
export const leadTitle = focus => focus ? 'Working on now' : 'Closest to finished';

export function finishedSummary(progress) {
  validate(progress);
  const { finished, total } = arrange(progress);
  return `${finished.length} of ${total} Commander decks finished`;
}

const states = { finished: 'Finished', working: 'In progress', upcoming: 'To come' };

function renderDeckMeter({ total, finished, inProgress }) {
  const categories = [
    ['finished', finished.length], ['working', inProgress.length], ['upcoming', total - finished.length - inProgress.length],
  ];
  const label = categories.map(([state, count]) => `${count} ${states[state].toLowerCase()}`).join(', ');
  return `<div class="deck-meter" role="img" aria-label="${label}">
      ${categories.map(([state, count]) => `<span class="meter-block ${state}"></span>`.repeat(count)).join('')}
    </div>
    <ul class="deck-legend" aria-hidden="true">${categories.map(([state, count]) =>
    `<li class="deck-state ${state}">${count} ${states[state].toLowerCase()}</li>`).join('')}</ul>`;
}

function leadCard(deck) {
  const playable = deck.distinctCards - deck.left;
  const { twoSeats: two, fourSeats: four, finished } = deck;
  const notes = [
    two.refusedCards === four.refusedCards ? ''
      : `${number.format(two.refusedCards)} left at 2 seats, ${number.format(four.refusedCards)} at 4 seats`,
    seatIssues(deck),
    !finished && ready(deck) ? 'Awaiting full-game verification' : '',
    deck.fellBack ? 'Finished before, back again' : '',
  ].filter(Boolean);
  return `<li class="panel next-deck${finished ? ' next-done' : ''}">
      <h3>${escape(deck.name)}</h3>
      <p class="next-left">${finished ? '<strong aria-hidden="true">✓</strong>' : `<strong>${number.format(deck.left)}</strong>`}
        <span>${finished ? 'Finished' : deck.left === 1 ? 'card left' : 'cards left'}</span></p>
      <span class="chart-track" aria-hidden="true"><span style="width:${(100 * playable / deck.distinctCards).toFixed(1)}%"></span></span>
      <p class="next-playable">${number.format(playable)} of ${number.format(deck.distinctCards)} work</p>
      ${notes.map(note => `<p class="deck-size">${note}</p>`).join('')}
    </li>`;
}

function leadSection(focus, { lead, likely, inProgress }) {
  const note = focus ? `${lead.length - inProgress.length} of ${lead.length} finished` : '';
  const copy = focus
    ? (!inProgress.length ? `All ${lead.length} decks of this group are finished. The next group is being chosen.` : '')
    : (!lead.length ? 'Every selected deck is finished.' : lead.length === groupSize
      ? 'These are the four unfinished decks with the fewest cards left.'
      : lead.length === 1 ? 'This is the only unfinished deck.' : `These are the only ${lead.length} unfinished decks.`);
  return `<section id="commander" class="section commander" aria-labelledby="next-precons-title">
    <div class="section-heading">
      <h2 id="next-precons-title">${leadTitle(focus)}</h2>
      ${note ? `<span class="revision">${note}</span>` : ''}
    </div>
    ${lead.length ? `<ul class="next-grid">${lead.map(leadCard).join('\n')}</ul>` : ''}
    ${copy ? `<p class="section-copy commander-note">${copy}</p>` : ''}
    ${likely.length ? `<div class="closest-decks">
      <h3 id="likely-title">Closest after these</h3>
      <ul class="likely-list" aria-labelledby="likely-title">${likely.map(deck =>
    `<li><strong>${escape(deck.name)}</strong> <span>· ${number.format(deck.left)} left</span></li>`).join('\n')}</ul>
    </div>` : ''}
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
  const warning = gameWarnings[games.outcome];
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

function explorer({ table: decks, total, inProgress }, progress) {
  const working = new Set(inProgress.map(deck => deck.name));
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
    const state = deck.finished ? 'finished' : working.has(deck.name) ? 'working' : 'upcoming';
    return `<tr data-deck="${state}">
      <th scope="row">${escape(deck.name)}${deck.fellBack ? '<span class="deck-size">Finished before, back again</span>' : ''}</th>
      <td><span class="deck-state ${state}">${states[state]}</span></td>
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

export function renderCommanderProgress(progress, focus = null, graphs = '', { dates = new Map(), previouslyVerified } = {}) {
  validate(progress);
  const decks = arrange(progress, focus, previouslyVerified);
  return `${renderDeckMeter(decks)}
  ${leadSection(focus, decks)}
  ${finishedDecks(progress.priority, decks, dates)}
  ${graphs}
  ${explorer(decks, progress)}`;
}
