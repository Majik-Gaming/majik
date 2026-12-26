import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { priorityNames } from './commander-progress.mjs';

const manifests = JSON.parse(readFileSync(new URL('commander-manifests.json', import.meta.url), 'utf8'));
export const manifestSetId = createHash('sha256').update(Object.keys(manifests).sort()
  .map(name => name + '\t' + manifests[name] + '\n').join('')).digest('hex').toUpperCase();

function* requiredGames(decks) {
  const stock = [...priorityNames].sort();
  for (const deck of decks) {
    for (const seats of [2, 4]) {
      const order = [deck, ...stock.filter(name => name !== deck).slice(0, seats - 1)];
      yield { deck, seed: 0, deckOrder: order };
      yield { deck, seed: 1, deckOrder: [order.at(-1), ...order.slice(0, -1)] };
    }
  }
  if (decks.length === 4) {
    yield { deck: null, seed: 0, deckOrder: decks };
    yield { deck: null, seed: 1, deckOrder: [decks.at(-1), ...decks.slice(0, -1)] };
  }
}

/** Compare the named run's sanitized receipts with the exact table matrix and a fresh admission measurement. */
export function validateNamed(report, rows) {
  const invalid = () => { throw new Error('The named acceptance report does not match the manifests, admission or required games.'); };
  const { identity, decks, games, admission, outcome } = report;
  const measured = new Map(rows.map(row => [row.name, row]));
  if (identity?.manifestSetId !== manifestSetId || !/^[0-9a-f]{32}$/.test(identity?.runId ?? '') ||
      /^0+$/.test(identity.runId) || !Array.isArray(decks) || !decks.length ||
      decks.some(deck => !Object.hasOwn(manifests, deck) || !measured.has(deck)) || new Set(decks).size !== decks.length ||
      !Array.isArray(admission) || !Array.isArray(games)) invalid();

  const expected = [...requiredGames(decks)];
  const names = new Set(expected.flatMap(game => game.deckOrder));
  if (admission.length !== names.size * 2) invalid();
  for (const name of names) {
    for (const [seats, key] of [[2, 'twoSeats'], [4, 'fourSeats']]) {
      const receipts = admission.filter(row => row?.deck === name && row.seats === seats);
      const counts = measured.get(name)?.[key];
      if (receipts.length !== 1 || !counts || receipts[0].problems !== counts.problems ||
          receipts[0].refusedCards !== counts.refusedCards || receipts[0].formatProblems !== counts.deckProblems) invalid();
    }
  }
  const blocked = admission.some(row => row.problems !== 0);
  if (blocked ? games.length !== 0 : games.length !== expected.length) invalid();

  for (const [index, game] of games.entries()) {
    const want = expected[index];
    const seats = 'ABCD'.slice(0, want.deckOrder.length).split('');
    if (game?.deck !== want.deck || game.seed !== want.seed ||
        !Array.isArray(game.deckOrder) || game.deckOrder.length !== want.deckOrder.length ||
        game.deckOrder.some((name, seat) => name !== want.deckOrder[seat]) || !Array.isArray(game.failures)) invalid();
    if (game.failures.length === 0) {
      if (!seats.includes(game.starter) || (!seats.includes(game.winner) && game.winner !== 'draw') ||
          !Number.isInteger(game.turns) || game.turns < 1 || game.turns > 200) invalid();
    } else if (game.winner !== null) invalid();
  }
  const expectedOutcome = blocked ? 'AdmissionBlocked'
    : games.some(game => game.failures.length) ? 'GameplayFailed' : 'Verified';
  if (outcome !== expectedOutcome || report.gamesVerified !== (outcome === 'Verified')) invalid();
}
