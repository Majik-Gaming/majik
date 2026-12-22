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

function measurement({ measured, revision }) {
  return `<span class="revision">Measured <time datetime="${measured}">${measured.replace('T', ' ').replace('Z', ' UTC')}</time> at engine <a href="https://github.com/Majik-Gaming/majik/commit/${revision}">${revision.slice(0, 9)}</a></span>`;
}

function seatIssues(deck) {
  const two = deck.twoSeats.deckProblems;
  const four = deck.fourSeats.deckProblems;
  if (!two && !four) return '';
  return two === four ? `${number.format(two)} other deck ${two === 1 ? 'issue' : 'issues'}`
    : `${number.format(two)} / ${number.format(four)} other issues (2 / 4 seats)`;
}

function priorityChart(decks) {
  const same = decks.every(deck => deck.twoSeats.refusedCards === deck.fourSeats.refusedCards);
  const max = Math.max(...decks.flatMap(deck => [deck.twoSeats.refusedCards, deck.fourSeats.refusedCards]));
  const scale = Math.max(10, Math.ceil(max / 10) * 10);
  const bar = (count, seats) => `
    <div class="deck-bar${seats ? ' deck-bar-split' : ''}">
      ${seats ? `<span class="seat-label">${seats} seats</span>` : ''}
      <span class="chart-track" aria-hidden="true"><span style="width:${100 * count / scale}%"></span></span>
      <strong>${count}</strong>
    </div>`;
  const rows = decks.map(deck => {
    const issues = seatIssues(deck);
    return `<tr>
      <th scope="row">${escape(deck.name)}<span class="deck-size">${deck.distinctCards} distinct cards${issues ? ` · ${issues}` : ''}</span></th>
      <td>${same ? bar(deck.fourSeats.refusedCards) : bar(deck.twoSeats.refusedCards, 2) + bar(deck.fourSeats.refusedCards, 4)}</td>
    </tr>`;
  }).join('\n');

  return `<table class="priority-chart${same ? '' : ' split-chart'}">
    <thead><tr>
      <th scope="col">Deck</th>
      <th scope="col">
        Cards refused ${same ? 'at 2 and 4 seats' : 'by table size'}
        <span class="chart-axis" aria-hidden="true"><span>0</span><span>${scale / 2}</span><span>${scale}</span></span>
      </th>
    </tr></thead>
    <tbody>${rows}</tbody>
  </table>`;
}

function gameMilestones(priority) {
  const games = priority.games;
  const decksReady = priority.decks.filter(ready).length;
  const state = {
    AdmissionBlocked: { heading: 'Waiting for deck validation', detail: 'All four decks must pass at both table sizes.' },
    AwaitingGames: { heading: 'Waiting for recorded games', detail: 'All four decks pass validation. The full games are still to be recorded.' },
    GameplayFailed: { heading: 'Gameplay checks failed', detail: 'All games were recorded. The full-game gate did not pass.' },
    Verified: { heading: 'Gameplay verified', detail: 'All required games passed.' },
  }[games.outcome];
  return `<aside class="game-panel" aria-labelledby="game-gate-title">
    <h3 id="game-gate-title">Full-game milestone</h3>
    <dl class="gate-numbers">
      <div><dt>Decks passing validation</dt><dd><strong>${decksReady}</strong> <span>of ${priority.decks.length}</span></dd></div>
      <div><dt>Required games recorded</dt><dd><strong>${games.observedGames}</strong> <span>of ${targetGames}</span></dd></div>
    </dl>
    <div class="gate-status" data-outcome="${games.outcome}">
      <strong>${state.heading}</strong>
      <p>${state.detail}</p>
    </div>
    <details class="game-matrix">
      <summary>What the 18 games cover</summary>
      <p>Two seeds for each deck at two and four seats, plus two games with all four decks together.</p>
    </details>
  </aside>`;
}

function explorer(group) {
  const decks = [...group.decks].sort(byRefusals);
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
      <th scope="row">${escape(deck.name)}<span class="deck-size">${deck.distinctCards} distinct cards</span></th>
      ${refusalCell(deck.twoSeats)}${same ? '' : refusalCell(deck.fourSeats)}
      ${hasIssues ? `<td class="numeric">${number.format(deck.twoSeats.deckProblems)}${sharedIssues ? '' : ` / ${number.format(deck.fourSeats.deckProblems)}`}</td>` : ''}
    </tr>`).join('\n');

  return `<section id="other-precons" class="section" aria-labelledby="other-precons-title">
    <div class="section-heading">
      <div>
        <h2 id="other-precons-title">Other selected precons</h2>
        <p class="section-copy">${decks.filter(ready).length} of ${decks.length} pass at both table sizes. Includes Commander format checks. ${separately}</p>
      </div>
      ${measurement(group)}
    </div>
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
          <caption class="sr-only">Admission results for the other 36 selected Commander precons</caption>
          <thead><tr><th scope="col">Deck</th>${headings}${issueHeading}</tr></thead>
          <tbody>
            ${rows}
            <tr id="deck-empty" hidden><td colspan="${1 + (same ? 1 : 2) + Number(hasIssues)}">No matching decks.</td></tr>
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
  const { priority, other } = progress;
  return `<section id="commander" class="section commander" aria-labelledby="priority-precons">
    <div class="section-heading">
      <div>
        <h2 id="priority-precons">Four priority precons</h2>
        <p class="section-copy">A deck clears admission when every card is accepted and its list passes format checks. ${separately}</p>
      </div>
      ${measurement(priority)}
    </div>
    <div class="priority-grid">
      <div class="panel priority-panel">${priorityChart([...priority.decks].sort(byRefusals))}</div>
      ${gameMilestones(priority)}
    </div>
  </section>
  ${explorer(other)}`;
}
