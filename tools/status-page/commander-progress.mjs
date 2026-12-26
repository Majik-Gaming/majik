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
  requireFields(progress, evidence === undefined ? ['priority', 'other'] : ['priority', 'other', 'verifiedDecks'], 'Commander progress');
  const { priority, other } = progress;
  validateGroup(priority, ['revision', 'measured', 'decks', 'games'], priorityNames.length, 'priority');
  validateGroup(other, ['revision', 'measured', 'decks'], 36, 'other');
  const names = [...priority.decks, ...other.decks].map(deck => deck.name);
  if (priorityNames.some(name => !priority.decks.some(deck => deck.name === name)) ||
      new Set(names.map(name => name.toLowerCase())).size !== names.length) {
    throw new Error('Commander progress must contain the four priority decks and 36 different decks');
  }

  if (evidence !== undefined) {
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
  return `{\n${group('priority', progress.priority)},\n${group('other', progress.other)}${verified}\n}\n`;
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

export const leadTitle = focus => focus ? 'Current group' : 'Closest to playable';

/**
 * All 40 decks as the page shows them: the lead (the current group, finished or not; without one, the closest
 * unfinished decks), the decks likely to follow a group, the other finished ones (the first four ahead) and the
 * rest. A deck of the first four that is unfinished has fallen back: all four were finished before.
 */
function arrange(progress, focus) {
  const verified = new Set(progress.verifiedDecks?.map(record => record.deck));
  if (progress.priority.games.outcome === 'Verified')
    for (const name of priorityNames) verified.add(name);
  const decks = ['priority', 'other'].flatMap(group => progress[group].decks.map(deck =>
    ({ ...deck, group, left: cardsLeft(deck), finished: ready(deck) && verified.has(deck.name),
      fellBack: (group === 'priority' || verified.has(deck.name)) && !ready(deck) })));
  const inFocus = deck => Boolean(focus?.decks.includes(deck.name));
  const current = focus ? focus.decks.map(name => decks.find(deck => deck.name === name)).sort(unfinishedFirst) : [];
  const others = decks.filter(deck => !deck.finished && !inFocus(deck)).sort(unfinishedFirst);
  const closest = others.slice(0, groupSize);
  const finished = decks.filter(deck => deck.finished)
    .sort((a, b) => Number(b.group === 'priority') - Number(a.group === 'priority') || byName(a, b));
  return {
    total: decks.length,
    finished,
    listed: finished.filter(deck => !inFocus(deck)),
    lead: focus ? current : closest,
    likely: focus ? closest : [],
    rest: others.slice(groupSize),
  };
}

/** The measurement line of each group these decks come from; of both when there are none. */
function measurements(progress, decks) {
  const groups = Object.keys(groupLabels).filter(group => !decks.length || decks.some(deck => deck.group === group));
  const lines = groups.map(group => measurement(progress[group], groups.length > 1 ? groupLabels[group] : ''));
  return `<div class="measurements">${lines.join('')}</div>`;
}

export function finishedSummary(progress) {
  validate(progress);
  const { finished, total } = arrange(progress, null);
  return `${finished.length} of ${total} selected Commander precons ${finished.length === 1 ? 'is' : 'are'} finished.`;
}

/** What the recorded games say about one deck. */
const fullGames = (progress, deck) => {
  const outcome = deck.group === 'priority' ? progress.priority.games.outcome : null;
  return deck.finished ? 'full games verified'
    : outcome === 'GameplayFailed' ? 'full games did not pass' : 'full games not yet checked';
};

function leadCard(progress, deck) {
  const playable = deck.distinctCards - deck.left;
  const { twoSeats: two, fourSeats: four } = deck;
  const done = deck.finished;
  const notes = done ? [`All cards playable, ${fullGames(progress, deck)}`] : [
    two.refusedCards === four.refusedCards ? ''
      : `${number.format(two.refusedCards)} left at 2 seats, ${number.format(four.refusedCards)} at 4 seats`,
    seatIssues(deck),
    ready(deck) ? fullGames(progress, deck) : '',
    deck.fellBack ? 'Finished before, back again' : '',
  ].filter(Boolean);
  return `<li class="panel next-deck${done ? ' next-done' : ''}">
      <h3>${escape(deck.name)}</h3>
      <p class="next-left">${done ? '<strong>Finished</strong>'
        : ready(deck) ? '<strong>Awaiting full-game verification</strong>' : `<strong>${number.format(deck.left)}</strong> ${deck.left === 1 ? 'card' : 'cards'} left`}</p>
      <p class="next-playable">${number.format(playable)} of ${number.format(deck.distinctCards)} distinct cards playable</p>
      <span class="chart-track" aria-hidden="true"><span style="width:${(100 * playable / deck.distinctCards).toFixed(1)}%"></span></span>
      ${notes.map(note => `<p class="deck-size">${note}</p>`).join('')}
    </li>`;
}

function leadSentence(focus, { lead, rest }) {
  if (focus) {
    const started = `Started <time datetime="${focus.started}">${focus.started}</time>.`;
    return lead.every(deck => deck.finished)
      ? `${started} All ${lead.length} decks of this group are finished. The next group is being chosen.`
      : `${started} Work goes to these four decks first, and one group is finished before the next. The abilities they share with other decks move those forward too.`;
  }
  const unfinished = lead.length + rest.length;
  if (!unfinished) return 'Every selected deck is finished.';
  const chosen = unfinished < groupSize
    ? `${unfinished === 1 ? 'This is the only unfinished deck' : `These are the only ${unfinished} unfinished decks`}.`
    : 'These are the four unfinished decks with the fewest cards left.';
  return `${chosen} Work goes by abilities that many decks share, so all decks move forward together.`;
}

function likelyNext({ likely }) {
  if (!likely.length) return '';
  const items = likely.map(deck =>
    `<li><strong>${escape(deck.name)}</strong> <span>${plural(deck.left, 'card', 'cards')} left${seatIssues(deck) ? ` · ${seatIssues(deck)}` : ''}</span></li>`).join('\n');
  return `<h3 id="likely-title" class="likely-title">Likely next</h3>
    <ul class="likely-list" aria-labelledby="likely-title">${items}</ul>`;
}

function leadSection(progress, focus, decks) {
  const { lead, likely } = decks;
  return `<section id="commander" class="section commander" aria-labelledby="next-precons-title">
    <div class="section-heading">
      <div>
        <h2 id="next-precons-title">${leadTitle(focus)}</h2>
        <p class="section-copy">${leadSentence(focus, decks)}</p>
      </div>
      ${measurements(progress, [...lead, ...likely])}
    </div>
    ${lead.length ? `<ul class="next-grid">${lead.map(deck => leadCard(progress, deck)).join('\n')}</ul>` : ''}
    ${likelyNext(decks)}
  </section>`;
}

function fallBackNotice(deck) {
  const reasons = [
    deck.left ? `it has ${plural(deck.left, 'card', 'cards')} left again` : '',
    seatIssues(deck) ? `its list has ${seatIssues(deck)}` : '',
  ].filter(Boolean).join(' and ');
  return `<p class="notice">${escape(deck.name)} is no longer finished: ${reasons}. It is back with the unfinished decks.</p>`;
}

function finishedDecks(progress, { finished, listed, lead, likely, rest, total }) {
  const { games } = progress.priority;
  const state = {
    AdmissionBlocked: { heading: 'waiting for deck validation', detail: 'All four must pass at both table sizes before their full games count.' },
    AwaitingGames: { heading: 'waiting for recorded games', detail: 'All four pass validation. The full games are still to be recorded.' },
    GameplayFailed: { heading: 'gameplay checks failed', detail: 'All games were recorded. The full-game gate did not pass.' },
    Verified: { heading: 'gameplay verified', detail: 'All required games passed.' },
  }[games.outcome];
  const items = listed.map(deck => `<li>
      <strong>${escape(deck.name)}</strong>
      <span class="deck-size">All ${number.format(deck.distinctCards)} distinct cards playable, ${fullGames(progress, deck)}</span>
    </li>`).join('\n');
  const fallen = [...lead, ...likely, ...rest].filter(deck => deck.fellBack);
  // The game result below belongs to the first four, so their measurement shows even if none is listed.
  const shown = [{ group: 'priority' }, ...listed];
  const above = finished.length > listed.length ? ' Those of the current group are shown above.' : '';

  return `<section id="finished" class="section" aria-labelledby="finished-title">
    <div class="section-heading">
      <div>
        <h2 id="finished-title">Finished decks</h2>
        <p class="section-copy">${finished.length} of ${total} decks are finished: every card is accepted and the list passes admission and full-game checks at 2 and 4 seats.${above} ${separately}</p>
      </div>
      ${measurements(progress, shown)}
    </div>
    ${fallen.map(fallBackNotice).join('')}
    <div class="panel finished-panel">
      ${listed.length ? `<ul class="finished-list">${items}</ul>` : finished.length ? '' : '<p>No deck is finished right now.</p>'}
      <div class="gate-status" data-outcome="${games.outcome}">
        <strong>First four decks: ${state.heading}</strong>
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
        <p class="section-copy">${rest.length ? `${plural(rest.length, 'more deck has', 'more decks have')} cards, admission checks or full-game verification pending.` : 'There are no other unfinished decks.'} ${separately}</p>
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
    ? '<th scope="col" class="numeric">Cards left<span>2 &amp; 4 seats</span></th>'
    : '<th scope="col" class="numeric">Cards left<span>2 seats</span></th><th scope="col" class="numeric">Cards left<span>4 seats</span></th>';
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
          <option value="four">Fewest cards left${same ? '' : ' at 4 seats'}</option>
          ${same ? '' : '<option value="two">Fewest cards left at 2 seats</option>'}
          <option value="name">Deck name</option>
        </select></label>
      </div>
      <div class="table-wrap" role="region" aria-label="Other precon admission" tabindex="0">
        <table id="decks" class="data-table">
          <caption class="sr-only">Admission results for the other unfinished Commander precons</caption>
          <thead><tr><th scope="col">Deck</th>${headings}${issueHeading}</tr></thead>
          <tbody>
            ${rows}
            <tr id="deck-empty" hidden><td colspan="${1 + (same ? 1 : 2) + Number(hasIssues)}">No matching decks here. Other decks are listed above.</td></tr>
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

/** `afterLead` is put between the lead section and the finished decks. */
export function renderCommanderProgress(progress, focus = null, afterLead = '') {
  validate(progress);
  const decks = arrange(progress, focus);
  return `${leadSection(progress, focus, decks)}${afterLead && `
  ${afterLead}`}
  ${finishedDecks(progress, decks)}
  ${explorer(progress, decks)}`;
}
