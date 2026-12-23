export const priorityNames = ['Tramplesaurus Rex', 'Animated Army', 'Reign of Dragons', 'Temur Roar'];
export const targetGames = 18;
/** How many unfinished decks lead the page. */
export const nextCount = 4;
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
  requireFields(progress, ['priority', 'other'], 'Commander progress');
  const { priority, other } = progress;
  validateGroup(priority, ['revision', 'measured', 'decks', 'games'], priorityNames.length, 'priority');
  validateGroup(other, ['revision', 'measured', 'decks'], 36, 'other');
  const names = [...priority.decks, ...other.decks].map(deck => deck.name);
  if (priorityNames.some(name => !priority.decks.some(deck => deck.name === name)) ||
      new Set(names.map(name => name.toLowerCase())).size !== names.length) {
    throw new Error('Commander progress must contain the four priority decks and 36 different decks');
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
  return `{\n${group('priority', progress.priority)},\n${group('other', progress.other)}\n}\n`;
}

const number = new Intl.NumberFormat('en-US');
const byRefusals = (a, b) =>
  a.fourSeats.refusedCards - b.fourSeats.refusedCards || a.twoSeats.refusedCards - b.twoSeats.refusedCards ||
  a.name.localeCompare(b.name, 'en-US');

// CI cannot measure this section, so it has its own date and revision: an older one is not a stopped page.
const separately = 'Measured separately from the card catalog and published only when a count changes, so its date and revision can be older.';

function measurement({ measured, revision }, label) {
  return `<span class="revision">${label ? `${label}: measured` : 'Measured'} <time datetime="${measured}">${measured.replace('T', ' ').replace('Z', ' UTC')}</time> at engine <a href="https://github.com/Majik-Gaming/majik/commit/${revision}">${revision.slice(0, 9)}</a></span>`;
}

function seatIssues(deck) {
  const two = deck.twoSeats.deckProblems;
  const four = deck.fourSeats.deckProblems;
  if (!two && !four) return '';
  return two === four ? `${number.format(two)} other deck ${two === 1 ? 'issue' : 'issues'}`
    : `${number.format(two)} / ${number.format(four)} other issues (2 / 4 seats)`;
}

const groupLabels = { priority: 'First four decks', other: 'Other decks' };
const plural = (count, one, many) => `${number.format(count)} ${count === 1 ? one : many}`;
/** The distinct cards a deck still lacks, at the table size that refuses more. */
const cardsLeft = deck => Math.max(deck.twoSeats.refusedCards, deck.fourSeats.refusedCards);
const byName = (a, b) => a.name.localeCompare(b.name, 'en-US');

/**
 * All 40 decks as the page shows them: the finished ones (the first four ahead), then the unfinished ones by
 * cards left and name, of which the first lead the page. A deck of the first four that is unfinished has
 * fallen back: all four were finished before.
 */
function arrange(progress) {
  const decks = ['priority', 'other'].flatMap(group => progress[group].decks.map(deck =>
    ({ ...deck, group, left: cardsLeft(deck), fellBack: group === 'priority' && !ready(deck) })));
  const finished = decks.filter(ready)
    .sort((a, b) => Number(b.group === 'priority') - Number(a.group === 'priority') || byName(a, b));
  const unfinished = decks.filter(deck => !ready(deck)).sort((a, b) => a.left - b.left || byName(a, b));
  return { total: decks.length, finished, next: unfinished.slice(0, nextCount), rest: unfinished.slice(nextCount) };
}

/** The measurement line of each group these decks come from; of both when there are none. */
function measurements(progress, decks) {
  const groups = Object.keys(groupLabels).filter(group => !decks.length || decks.some(deck => deck.group === group));
  const lines = groups.map(group => measurement(progress[group], groups.length > 1 ? groupLabels[group] : ''));
  return `<div class="measurements">${lines.join('')}</div>`;
}

export function finishedSummary(progress) {
  validate(progress);
  const { finished, total } = arrange(progress);
  return `${finished.length} of ${total} selected Commander precons ${finished.length === 1 ? 'is' : 'are'} finished.`;
}

function nextDecks(progress, { next, rest }) {
  const unfinished = next.length + rest.length;
  const chosen = !unfinished ? 'Every selected deck is finished, so there is no next deck.'
    : `${unfinished < nextCount
      ? `${unfinished === 1 ? 'This is the only unfinished deck' : `These are the only ${unfinished} unfinished decks`}.`
      : 'These are the four unfinished decks with the fewest cards left.'
    } Work goes by abilities that many decks share, so all decks move forward together.`;
  const cards = next.map(deck => {
    const playable = deck.distinctCards - deck.left;
    const { twoSeats: two, fourSeats: four } = deck;
    const notes = [
      two.refusedCards === four.refusedCards ? ''
        : `${number.format(two.refusedCards)} left at 2 seats, ${number.format(four.refusedCards)} at 4 seats`,
      seatIssues(deck),
      deck.fellBack ? 'Finished before, back again' : '',
    ].filter(Boolean);
    return `<li class="panel next-deck">
      <h3>${escape(deck.name)}</h3>
      <p class="next-left"><strong>${number.format(deck.left)}</strong> ${deck.left === 1 ? 'card' : 'cards'} left</p>
      <p class="next-playable">${number.format(playable)} of ${number.format(deck.distinctCards)} distinct cards playable</p>
      <span class="chart-track" aria-hidden="true"><span style="width:${(100 * playable / deck.distinctCards).toFixed(1)}%"></span></span>
      ${notes.map(note => `<p class="deck-size">${note}</p>`).join('')}
    </li>`;
  }).join('\n');

  return `<section id="commander" class="section commander" aria-labelledby="next-precons-title">
    <div class="section-heading">
      <div>
        <h2 id="next-precons-title">Next decks</h2>
        <p class="section-copy">${chosen}</p>
      </div>
      ${measurements(progress, next)}
    </div>
    ${next.length ? `<ul class="next-grid">${cards}</ul>` : ''}
  </section>`;
}

function fallBackNotice(deck) {
  const reasons = [
    deck.left ? `${plural(deck.left, 'card is', 'cards are')} refused again` : '',
    seatIssues(deck) ? `its list has ${seatIssues(deck)}` : '',
  ].filter(Boolean).join(' and ');
  return `<p class="notice">${escape(deck.name)} is no longer finished: ${reasons}. It is back with the unfinished decks.</p>`;
}

function finishedDecks(progress, { finished, next, rest, total }) {
  const { games } = progress.priority;
  const state = {
    AdmissionBlocked: { heading: 'First four decks: waiting for deck validation', detail: 'All four must pass at both table sizes before their full games count.', deck: 'full games not yet checked' },
    AwaitingGames: { heading: 'First four decks: waiting for recorded games', detail: 'All four pass validation. The full games are still to be recorded.', deck: 'full games not yet checked' },
    GameplayFailed: { heading: 'First four decks: gameplay checks failed', detail: 'All games were recorded. The full-game gate did not pass.', deck: 'full games did not pass' },
    Verified: { heading: 'First four decks: gameplay verified', detail: 'All required games passed.', deck: 'full games verified' },
  }[games.outcome];
  const items = finished.map(deck => `<li>
      <strong>${escape(deck.name)}</strong>
      <span class="deck-size">All ${number.format(deck.distinctCards)} distinct cards playable, ${deck.group === 'priority' ? state.deck : 'full games not yet checked'}</span>
    </li>`).join('\n');
  const fallen = [...next, ...rest].filter(deck => deck.fellBack);
  // The game result below belongs to the first four, so their measurement shows even if none is finished.
  const shown = [{ group: 'priority' }, ...finished];

  return `<section id="finished" class="section" aria-labelledby="finished-title">
    <div class="section-heading">
      <div>
        <h2 id="finished-title">Finished decks</h2>
        <p class="section-copy">${finished.length} of ${total} decks are finished: every card is accepted and the list passes format checks at 2 and 4 seats. ${separately}</p>
      </div>
      ${measurements(progress, shown)}
    </div>
    ${fallen.map(fallBackNotice).join('')}
    <div class="panel finished-panel">
      ${finished.length ? `<ul class="finished-list">${items}</ul>` : '<p>No deck is finished right now.</p>'}
      <div class="gate-status" data-outcome="${games.outcome}">
        <strong>${state.heading}</strong>
        <p>${state.detail} ${games.observedGames} of ${targetGames} required games recorded.</p>
      </div>
      <details>
        <summary>What the ${targetGames} games cover</summary>
        <p>Two seeds for each of the first four decks at two and four seats, plus two games with all four decks together.</p>
      </details>
    </div>
  </section>`;
}

function explorer(progress, { rest }) {
  const heading = `<div class="section-heading">
      <div>
        <h2 id="other-precons-title">Other unfinished precons</h2>
        <p class="section-copy">${rest.length ? `${plural(rest.length, 'more deck has', 'more decks have')} cards left or deck issues. Includes Commander format checks.` : 'There are no other unfinished decks.'} ${separately}</p>
      </div>
      ${measurements(progress, rest)}
    </div>`;
  if (!rest.length) {
    return `<section id="other-precons" class="section" aria-labelledby="other-precons-title">
    ${heading}
  </section>`;
  }
  const decks = [...rest].sort(byRefusals);
  const same = decks.every(deck => deck.twoSeats.refusedCards === deck.fourSeats.refusedCards);
  const sharedIssues = decks.every(deck => deck.twoSeats.deckProblems === deck.fourSeats.deckProblems);
  const hasIssues = decks.some(deck => deck.twoSeats.deckProblems > 0 || deck.fourSeats.deckProblems > 0);
  const headings = same
    ? '<th scope="col" class="numeric">Cards refused<span>2 &amp; 4 seats</span></th>'
    : '<th scope="col" class="numeric">Cards refused<span>2 seats</span></th><th scope="col" class="numeric">Cards refused<span>4 seats</span></th>';
  const issueHeading = hasIssues
    ? `<th scope="col" class="numeric">Other deck issues${sharedIssues ? '' : '<span>2 / 4 seats</span>'}</th>` : '';
  const refusalCell = row => `<td class="numeric refusal">${number.format(row.refusedCards)}</td>`;
  const rows = decks.map(deck => `<tr data-deck data-at-two="${deck.twoSeats.refusedCards}" data-at-four="${deck.fourSeats.refusedCards}">
      <th scope="row">${escape(deck.name)}<span class="deck-size">${deck.distinctCards} distinct cards${deck.fellBack ? ' · finished before, back again' : ''}</span></th>
      ${refusalCell(deck.twoSeats)}${same ? '' : refusalCell(deck.fourSeats)}
      ${hasIssues ? `<td class="numeric">${number.format(deck.twoSeats.deckProblems)}${sharedIssues ? '' : ` / ${number.format(deck.fourSeats.deckProblems)}`}</td>` : ''}
    </tr>`).join('\n');

  return `<section id="other-precons" class="section" aria-labelledby="other-precons-title">
    ${heading}
    <div class="panel">
      <div class="filter-bar" id="deck-controls" hidden>
        <label class="search-field" for="deck-search"><span>Find a deck</span><input id="deck-search" type="search" placeholder="Search by deck name"></label>
        <label class="select-field" for="deck-sort"><span>Sort by</span><select id="deck-sort">
          <option value="four">Fewest cards refused${same ? '' : ' at 4 seats'}</option>
          ${same ? '' : '<option value="two">Fewest cards refused at 2 seats</option>'}
          <option value="name">Deck name</option>
        </select></label>
      </div>
      <div class="table-wrap" role="region" aria-label="Other precon admission" tabindex="0">
        <table id="decks" class="data-table">
          <caption class="sr-only">Admission results for the other unfinished Commander precons</caption>
          <thead><tr><th scope="col">Deck</th>${headings}${issueHeading}</tr></thead>
          <tbody>
            ${rows}
            <tr id="deck-empty" hidden><td colspan="${1 + (same ? 1 : 2) + Number(hasIssues)}">No matching decks here. Next and finished decks are listed above.</td></tr>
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
  </section>`;
}

export function renderCommanderProgress(progress) {
  validate(progress);
  const decks = arrange(progress);
  return `${nextDecks(progress, decks)}
  ${finishedDecks(progress, decks)}
  ${explorer(progress, decks)}`;
}
