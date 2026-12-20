const priorityNames = ['Tramplesaurus Rex', 'Animated Army', 'Reign of Dragons', 'Temur Roar'];
const targetGames = 18;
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

function validateGroup(group, fields, count, label) {
  requireFields(group, fields, label);
  if (typeof group.revision !== 'string' || !/^[0-9a-f]{40}$/.test(group.revision)) {
    throw new Error(`Invalid ${label} revision`);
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
      requireCount(row.deckProblems, 0, Number.MAX_SAFE_INTEGER, `${deck.name} ${seats} other deck issues`);
    }
  }
}

function validate(progress) {
  requireFields(progress, ['priority', 'other'], 'Commander progress');
  const { priority, other } = progress;
  validateGroup(priority, ['revision', 'decks', 'games'], priorityNames.length, 'priority');
  validateGroup(other, ['revision', 'decks'], 36, 'other');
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
    : allReady && (outcome === 'GameplayFailed' || (outcome === 'Verified' && observedGames === targetGames));
  if (!valid) throw new Error('Priority game gate disagrees with admission or recorded games');
}

function revisionLink(revision, catalogRevision) {
  const relation = revision === catalogRevision ? '' : ' · catalog below uses a different revision';
  return `<p class="measurement">Measured on engine <a href="https://github.com/Majik-Gaming/majik/commit/${revision}">${revision.slice(0, 9)}</a>${relation}.</p>`;
}

function refusalCell(row, total) {
  const percent = 100 * row.refusedCards / total;
  return `<td class="refusal"><strong>${row.refusedCards}</strong> of ${total}
    <div class="bar" aria-hidden="true"><span class="remaining" style="width:${percent}%"></span></div></td>`;
}

function deckTable(decks, label) {
  const sharedRefusals = decks.every(deck => deck.twoSeats.refusedCards === deck.fourSeats.refusedCards);
  const sharedIssues = decks.every(deck => deck.twoSeats.deckProblems === deck.fourSeats.deckProblems);
  const hasIssues = decks.some(deck => deck.twoSeats.deckProblems > 0 || deck.fourSeats.deckProblems > 0);
  const headings = sharedRefusals
    ? '<th scope="col">Cards refused at 2 and 4 seats</th>'
    : '<th scope="col">Cards refused at 2 seats</th><th scope="col">Cards refused at 4 seats</th>';
  const issueHeading = hasIssues
    ? `<th scope="col">Other deck issues${sharedIssues ? '' : '<br>(2 seats / 4 seats)'}</th>` : '';
  const rows = decks.map(deck => {
    const twoSeats = refusalCell(deck.twoSeats, deck.distinctCards);
    const fourSeats = sharedRefusals ? '' : refusalCell(deck.fourSeats, deck.distinctCards);
    const issues = hasIssues ? `<td>${deck.twoSeats.deckProblems}${sharedIssues ? '' : ` / ${deck.fourSeats.deckProblems}`}</td>` : '';
    return `<tr><th scope="row">${escape(deck.name)}</th>${twoSeats}${fourSeats}${issues}</tr>`;
  }).join('\n');
  return `<div class="scroll deck-table" role="region" aria-label="${label}" tabindex="0">
    <table aria-label="${label}"><thead><tr><th scope="col">Deck</th>${headings}${issueHeading}</tr></thead>
    <tbody>${rows}</tbody></table>
  </div>`;
}

export function renderCommanderProgress(progress, catalogRevision) {
  validate(progress);
  const { priority, other } = progress;
  const priorityDecks = priorityNames.map(name => priority.decks.find(deck => deck.name === name));
  const otherDecks = [...other.decks].sort((a, b) =>
    a.fourSeats.refusedCards - b.fourSeats.refusedCards || a.twoSeats.refusedCards - b.twoSeats.refusedCards ||
    a.name.localeCompare(b.name, 'en-US'));
  const games = priority.games;
  const gameLabel = {
    AdmissionBlocked: 'Waiting for all four decks to pass deck validation.',
    GameplayFailed: 'The full-game gate did not pass.',
    Verified: 'All required games passed.',
  }[games.outcome];

  return `<section id="commander" aria-labelledby="priority-precons">
    <h2 id="priority-precons">Four priority Commander precons</h2>
    ${revisionLink(priority.revision, catalogRevision)}
    <div class="milestones">
      <p><strong>${priorityDecks.filter(ready).length} of ${priorityDecks.length}</strong> decks pass validation at both table sizes</p>
      <p><strong>${games.observedGames} of ${targetGames}</strong> required games recorded<br>${gameLabel}</p>
    </div>
    <p>Counts are distinct cards the engine refuses. Each bar shows the share of a deck’s distinct cards still refused. A deck must also pass Commander format checks.</p>
    ${deckTable(priorityDecks, 'Priority precon admission')}
  </section>
  <section id="other-precons" aria-labelledby="other-precons-title">
    <h2 id="other-precons-title">Other selected Commander precons</h2>
    ${revisionLink(other.revision, catalogRevision)}
    <p><strong>${otherDecks.filter(ready).length} of ${otherDecks.length}</strong> pass validation at both table sizes. Sorted by the fewest cards refused at four seats. This audit covers deck validation. The 18-game gate above covers the four priority decks.</p>
    ${deckTable(otherDecks, 'Other precon admission')}
    <p class="measurement">Deck data from <a href="https://mtgjson.com/downloads/all-decks/">MTGJSON</a>.</p>
  </section>`;
}
