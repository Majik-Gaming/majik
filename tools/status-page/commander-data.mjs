// The published Commander figures outside main. refresh-commander.mjs pushes one file, without review, to the
// status-data branch; the page build reads it back. The strict check here is what stands in for the review, so
// both sides run it: nothing but the known fields, the published deck names, whole numbers, commits of main,
// dates and outcome words. Its messages are fixed text: a bad file's content never reaches a log.
import { format, validate, verificationRecords } from './commander-progress.mjs';

export const dataBranch = 'status-data';
export const dataFile = 'commander-progress.json';
const maximumSize = 1024 * 1024;
/** How far the measuring PC's clock may be ahead of this one. */
const clockSkew = 60 * 60 * 1000;
/** How far back the branch is searched for figures that pass. */
const history = 100;
const groups = ['priority', 'other'];
const recorded = ['Verified', 'GameplayFailed'];
const noMissing = group => group.decks.every(deck => !deck.twoSeats.refusedCards && !deck.fourSeats.refusedCards);

/** Keep a count only with its measured deck rows. A group with zero missing cards contributes nothing. */
export function keepMissingCards(result, ...sources) {
  const source = sources.find(figures => figures.missingCards !== undefined && groups.every(group =>
    result[group] === figures[group] || (noMissing(result[group]) && noMissing(figures[group]))));
  if (source) result.missingCards = source.missingCards;
}

/**
 * The figures a published file holds, or a refusal. The text must be exactly what format() writes, so a
 * repeated key or anything else JSON.parse would drop is refused too. The deck names must be checkedIn's.
 */
export function strict(text, { checkedIn, isMerged, pool, now = Date.now() }) {
  const refuse = why => { throw new Error(`The figures ${why}.`); };
  if (text.length > maximumSize) refuse('file is too large');
  let progress;
  try {
    progress = JSON.parse(text);
    validate(progress);
  } catch {
    refuse('have unknown fields, counts, dates or words');
  }
  if (text !== format(progress)) refuse('file is not in the published form');
  for (const group of groups) {
    const names = figures => figures[group].decks.map(deck => deck.name).sort().join('\n');
    if (names(progress) !== names(checkedIn)) refuse('name decks other than the published ones');
    if (Date.parse(progress[group].measured) > now + clockSkew) refuse('are dated in the future');
    if (!isMerged(progress[group].revision)) refuse('name a commit that is not on main');
  }
  for (const { revision } of progress.verifiedDecks ?? [])
    if (!isMerged(revision)) refuse('name a game revision that is not on main');
  for (const entry of [progress.focus?.current, progress.focus?.override])
    if (entry && Date.parse(entry.started) > now + clockSkew) refuse('start a deck in the future');
  const checked = progress.beingChecked;
  if (checked) {
    if (!isMerged(checked.revision) || Date.parse(checked.measured) > now + clockSkew)
      refuse('have work checked at an invalid date or revision');
    if (pool && checked.names.some(name => !pool.has(name))) refuse('name a card outside the embedded pool');
  }
  return progress;
}

/**
 * What the page shows: for each group the newer of main's checked-in copy and the data branch's figures
 * (data, newest first). A recorded full-game result, which reaches main by a reviewed pull request, stays
 * while newer figures only wait for the games, unless a deck was refused again since it was played. older
 * are publications from before the window data was read from: they only void the proof of a deck.
 */
export function effective(checkedIn, data, isAncestor, older = []) {
  const [latest] = data;
  if (!latest) return checkedIn;
  const result = Object.fromEntries(groups.map(group =>
    [group, isAncestor(checkedIn[group].revision, latest[group].revision) ? latest[group] : checkedIn[group]]));
  const played = checkedIn.priority;
  if (recorded.includes(played.games.outcome) && result.priority.games.outcome === 'AwaitingGames' &&
      ![...data, ...older].some(d => d.priority.games.outcome === 'AdmissionBlocked' && isAncestor(played.revision, d.priority.revision)))
    result.priority = played;
  // Only reviewed evidence on main can finish a deck. A subsequent refusal invalidates that proof.
  const verified = verificationRecords(checkedIn).filter(({ deck, revision }) =>
    !(result.priority.games.outcome === 'Verified' && result.priority.revision === revision &&
      checkedIn.priority.decks.some(row => row.name === deck)) &&
    ![...data, ...older].some(figures => groups.some(group => isAncestor(revision, figures[group].revision) &&
      figures[group].decks.some(row => row.name === deck && [row.twoSeats, row.fourSeats]
        .some(seats => seats.refusedCards || seats.deckProblems)))));
  if (verified.length) result.verifiedDecks = verified;
  keepMissingCards(result, latest, checkedIn);
  if (latest.focus) result.focus = latest.focus;
  // The work belongs to the reading of the other decks; the first four may show their recorded games instead.
  if (latest.beingChecked && result.other === latest.other && (result.priority === latest.priority ||
      (noMissing(result.priority) && noMissing(latest.priority))))
    result.beingChecked = latest.beingChecked;
  return result;
}

/**
 * The effective figures, reading only the one data file from ref's history. bad says the newest commit's
 * file failed the check; the last one that passed is used instead. A missing ref leaves checkedIn. A file that
 * is there but cannot be read (a failed download in a partial clone) throws: older figures must not replace the
 * page that is up.
 */
export function readFigures({ git, ref, checkedIn, mainRef, now, pool, window = history }) {
  const ancestry = new Map();
  const isAncestor = (a, b) => {
    const pair = `${a} ${b}`;
    if (!ancestry.has(pair)) ancestry.set(pair, git('merge-base', '--is-ancestor', a, b).status === 0);
    return ancestry.get(pair);
  };
  const list = (...filter) => {
    const log = git('log', ...filter, '--format=%H', ref, '--');
    return log.status === 0 ? log.stdout.split('\n').filter(Boolean) : [];
  };
  /** The figures of one publication, or null when they fail the check. */
  const figures = commit => {
    const show = git('show', `${commit}:${dataFile}`);
    if (show.status > 0 && / blob /.test(git('ls-tree', '--full-tree', commit, dataFile).stdout))
      throw new Error('The published figures could not be read.');
    try {
      if (show.status !== 0) return null;
      return strict(show.stdout, { checkedIn, isMerged: r => isAncestor(r, mainRef), now });
    } catch {
      return null;
    }
  };
  const commits = list(`-${window}`);
  const good = [];
  let bad = false;
  for (const [index, commit] of commits.entries()) {
    const read = figures(commit);
    if (read) good.push(read);
    else bad ||= index === 0;
  }
  // A refusal voids a proof however long ago it was published. Read older changes to refused rows of proved
  // decks, and changes to named game records so a cleared record can still identify a deck that fell back.
  const proved = verificationRecords(checkedIn).map(record => record.deck.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'));
  const refusal = proved.length ? `|"name":"(${proved.join('|')})",.*(refusedCards|deckProblems)":[1-9]` : '';
  const older = commits.length === window
    ? list(`-G"deck":${refusal}`).filter(commit => !commits.includes(commit)).map(figures).filter(Boolean) : [];
  const progress = effective(checkedIn, good, isAncestor, older);
  const previouslyVerified = new Set([checkedIn, ...good, ...older]
    .flatMap(figures => verificationRecords(figures).map(record => record.deck)));
  // A card may leave the pool after an older measurement. Keep its deck counts and omit that work reading.
  if (pool && progress.beingChecked?.names.some(name => !pool.has(name))) {
    const { beingChecked, ...safe } = progress;
    return { progress: safe, bad, previouslyVerified, workUnavailable: true };
  }
  return { progress, bad, previouslyVerified };
}
