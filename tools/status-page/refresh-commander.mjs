// Refreshes the Commander figures of the status page. CI cannot measure them: the deck lists are private local
// files. tools/pr-shepherd.sh starts it when main moves, and a timed task runs it as the fallback
// (docs/reference/proofs.md): a run with nothing to do is one git fetch. Changed figures go, after the strict
// check of commander-data.mjs, to the status-data branch, and status-page is dispatched; no pull request.
//
//   node tools/status-page/refresh-commander.mjs [--fixtures DIR] [--after-merge | --timed] [--force]
//                                                [--acceptance FILE] [--no-pr --out FILE]
//
//   --fixtures DIR     the folder holding the two private deck fixtures (or MAJIK_COMMANDER_FIXTURES)
//   --after-merge      started by the shepherd: main moved. While another run holds the lock it only asks that
//                      run to measure once more
//   --timed            the scheduled run: tools/pr-shepherd.sh reports it when it stops succeeding
//   --force            measure now, whatever merged
//   --acceptance FILE  the report of tools/commander-acceptance.ps1: full-game results are published with it by a
//                      draft pull request to main
//   --no-pr --out FILE measure and write the figures to FILE; nothing is pushed or recorded
//
// MAJIK_COMMANDER_STATE (default ~/.majik/commander-refresh) holds the lock, the log, the state and the build
// worktree, and the health file the watcher reads. Exit 0: done or nothing to do. Exit 2: refused or failed.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { dataBranch, dataFile, keepMissingCards, readFigures, strict } from './commander-data.mjs';
import { format, priorityNames, targetGames, validate, verificationRecords } from './commander-progress.mjs';
import { validateNamed } from './commander-acceptance.mjs';
import { retryRaced } from './fetch-retry.mjs';
import { readChecking, readPublishedWork, union, workFile } from './latest-work.mjs';
import { judgeOpen } from './card-verdicts.mjs';

export { format };

const repository = 'Majik-Gaming/majik';
const remote = `https://github.com/${repository}.git`;
const progressPath = 'tools/status-page/commander-progress.json';
const branchPrefix = 'chore/commander-progress-';
const projectItem = 'https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350806755';
const fixtureNames = { four: 'majik-four-precons-full-lists.json', selected: 'majik-selected-40-local-fixture.json' };
const day = 24 * 60 * 60 * 1000;

export class Refusal extends Error {}

export function parseArgs(args) {
  const options = { force: false, noPr: false, timed: false, afterMerge: false };
  const valued = { '--fixtures': 'fixtures', '--acceptance': 'acceptance', '--out': 'out' };
  for (let i = 0; i < args.length; i++) {
    const name = args[i];
    if (name === '--force') options.force = true;
    else if (name === '--no-pr') options.noPr = true;
    else if (name === '--timed') options.timed = true;
    else if (name === '--after-merge') options.afterMerge = true;
    else if (valued[name] && args[i + 1] && !args[i + 1].startsWith('--') && !options[valued[name]]) options[valued[name]] = args[++i];
    else throw new Refusal(`Unknown, repeated or incomplete option ${name}.`);
  }
  if (options.noPr !== Boolean(options.out)) throw new Refusal('--no-pr and --out go together.');
  return options;
}

function findFixtures(directory) {
  if (!directory) throw new Refusal('No fixture folder. Pass --fixtures or set MAJIK_COMMANDER_FIXTURES.');
  const found = Object.fromEntries(Object.entries(fixtureNames).map(([key, name]) => [key, path.resolve(directory, name)]));
  const missing = Object.entries(found).filter(([, file]) => !fs.existsSync(file)).map(([key]) => fixtureNames[key]);
  if (missing.length) throw new Refusal(`The private deck fixtures are missing: ${missing.join(' and ')}.`);
  return found;
}

/**
 * Builds the published figures from the measured rows, refusing anything that does not add up. A null
 * acceptance means all four priority decks are admitted and no games were reported. A published group that
 * says so (with or without a recorded result) is kept, with its own revision and date; one that still shows
 * refusals is replaced by what was measured, with the games still to be recorded.
 */
export function assemble({ rows, missingCards, acceptance, current, revision, measured, isAncestor = () => true }) {
  if (acceptance !== null && acceptance?.identity?.sourceRevision !== revision)
    throw new Refusal('The acceptance report is for another revision.');
  const expected = [...current.priority.decks, ...current.other.decks].map(deck => deck.name);
  const names = rows.map(row => row.name);
  const missing = expected.filter(name => !names.includes(name));
  const extra = names.filter(name => !expected.includes(name));
  if (missing.length || extra.length || new Set(names).size !== names.length || names.length !== expected.length)
    throw new Refusal(`The measured decks are not the 40 published decks (missing: ${missing.join(', ') || 'none'}; ` +
      `unexpected: ${extra.join(', ') || 'none'}).`);

  const named = acceptance?.schemaVersion === 2;
  if (named) {
    try { validateNamed(acceptance, rows); }
    catch (error) { throw new Refusal(error.message); }
  }
  for (const name of named ? [] : priorityNames) {
    const row = rows.find(r => r.name === name);
    if (acceptance === null) {
      if (['twoSeats', 'fourSeats'].some(key => row[key].problems))
        throw new Refusal(`The measurement disagrees with the stock admission audit for ${name}.`);
      continue;
    }
    for (const [seats, key] of [[2, 'twoSeats'], [4, 'fourSeats']]) {
      const stock = acceptance.admission?.find(a => a.deck === name && a.seats === seats);
      if (!stock || stock.refusedCards !== row[key].refusedCards || stock.formatProblems !== row[key].deckProblems ||
          stock.problems !== row[key].problems)
        throw new Refusal(`The measurement disagrees with the stock acceptance report for ${name} at ${seats} seats.`);
    }
  }

  const publish = row => ({
    name: row.name, distinctCards: row.distinctCards,
    twoSeats: { refusedCards: row.twoSeats.refusedCards, deckProblems: row.twoSeats.deckProblems },
    fourSeats: { refusedCards: row.fourSeats.refusedCards, deckProblems: row.fourSeats.deckProblems },
  });
  const priorityDecks = priorityNames.map(name => publish(rows.find(r => r.name === name)));
  const priorityFigures = { revision, measured, decks: priorityDecks };
  const next = {
    priority: named || (acceptance === null && current.priority.games.outcome !== 'AdmissionBlocked') ? current.priority : {
      ...priorityFigures,
      games: acceptance === null ? { outcome: 'AwaitingGames', observedGames: 0 }
        : { outcome: acceptance.outcome, observedGames: acceptance.observedGames },
    },
    other: {
      revision, measured,
      decks: rows.filter(r => !priorityNames.includes(r.name)).map(publish).sort((a, b) =>
        a.fourSeats.refusedCards - b.fourSeats.refusedCards || a.twoSeats.refusedCards - b.twoSeats.refusedCards ||
        a.name.localeCompare(b.name, 'en-US')),
    },
  };
  const verified = new Map(verificationRecords(current)
    .filter(({ deck, revision: proof }) => {
      if (next.priority.games.outcome === 'Verified' && priorityNames.includes(deck) &&
          (next.priority.revision === proof || (!named && acceptance?.outcome === 'Verified' && isAncestor(proof, revision))))
        return false;
      const row = rows.find(row => row.name === deck);
      return !isAncestor(proof, revision) || (!row.twoSeats.problems && !row.fourSeats.problems);
    })
    .map(entry => [entry.deck, entry.revision]));
  if (named) {
    for (const deck of acceptance.decks) {
      if (verified.has(deck) && !isAncestor(verified.get(deck), revision)) continue;
      if (acceptance.outcome === 'Verified') verified.set(deck, revision);
      else if (acceptance.admission.some(row => row.deck === deck && row.problems) ||
          acceptance.games.some(game => (game.deck === deck || (game.deck === null && game.deckOrder.includes(deck))) &&
            game.failures.length)) verified.delete(deck);
    }
  }
  if (verified.size) next.verifiedDecks = [...verified].sort(([a], [b]) => a < b ? -1 : a > b ? 1 : 0)
    .map(([deck, revision]) => ({ deck, revision }));
  keepMissingCards(next, {
    priority: next.priority.decks === priorityDecks ? next.priority : priorityFigures, other: next.other, missingCards,
  });
  try {
    validate(next);
  } catch (error) {
    throw new Refusal(`The figures do not make a valid page (${error.message}). ` +
      `The full-game gate needs ${targetGames} recorded games.`);
  }
  return next;
}

/** What differs in the counts; the revision and the date alone are not a change. */
export function changes(current, next) {
  const figures = deck => [deck.distinctCards, deck.twoSeats.refusedCards, deck.twoSeats.deckProblems,
    deck.fourSeats.refusedCards, deck.fourSeats.deckProblems];
  const moved = group => next[group].decks.flatMap(deck => {
    const old = current[group].decks.find(d => d.name === deck.name);
    return old && figures(old).join() === figures(deck).join() ? [] : [
      `${deck.name}: ${old?.twoSeats.refusedCards ?? '?'} / ${old?.fourSeats.refusedCards ?? '?'} to ` +
      `${deck.twoSeats.refusedCards} / ${deck.fourSeats.refusedCards} cards refused (2 / 4 seats)`,
    ];
  });
  const priority = moved('priority');
  const games = ['outcome', 'observedGames'].some(key => current.priority.games[key] !== next.priority.games[key]);
  if (games) priority.push(`Full-game milestone: ${next.priority.games.outcome}, ${next.priority.games.observedGames} games`);
  const other = moved('other');
  if (current.missingCards !== next.missingCards)
    other.push(`Different missing cards: ${current.missingCards ?? 'unmeasured'} to ${next.missingCards ?? 'unavailable'}`);
  for (const { deck, revision } of next.verifiedDecks ?? []) {
    if (!current.verifiedDecks?.some(entry => entry.deck === deck && entry.revision === revision))
      other.push(`${deck}: full games verified at ${revision.slice(0, 9)}`);
  }
  for (const { deck } of current.verifiedDecks ?? []) {
    if (!next.verifiedDecks?.some(entry => entry.deck === deck)) other.push(`${deck}: full-game verification cleared`);
  }
  const oldWork = current.beingChecked;
  const work = next.beingChecked;
  if (oldWork?.names.join('\n') !== work?.names.join('\n'))
    other.push(work ? `Built, being checked: ${work.count} cards` : 'Work being checked is unavailable');
  return { priority, other };
}

function alive(pid) {
  try {
    process.kill(pid, 0);
    return true;
  } catch (error) {
    return error.code === 'EPERM';
  }
}

function lock(stateDir, now) {
  const file = path.join(stateDir, 'lock');
  for (let attempt = 0; ; attempt++) {
    try {
      fs.writeFileSync(file, String(process.pid), { flag: 'wx' });
      return () => fs.rmSync(file, { force: true });
    } catch (error) {
      if (error.code !== 'EEXIST') throw error;
      // A dead holder, or one older than any run can be, left the file behind.
      const stale = !alive(Number(fs.readFileSync(file, 'utf8'))) || now - fs.statSync(file).mtimeMs > day / 4;
      if (attempt || !stale) throw new Refusal('Another refresh is running.');
      fs.rmSync(file, { force: true });
    }
  }
}

function readState(file) {
  try {
    return JSON.parse(fs.readFileSync(file, 'utf8'));
  } catch {
    return {};
  }
}

/**
 * What tools/pr-shepherd.sh reads to report a refresh: when a run last succeeded (seconds), whether it needs a
 * person, and whether the last run failed. --timed arms the file, and so does a failed --after-merge run, so a
 * run by hand on a machine with no timer reports nothing.
 */
function health(stateDir, now, { person, failed = false, create = false } = {}) {
  const file = path.join(stateDir, 'health');
  const exists = fs.existsSync(file);
  if (!exists && !create) return;
  const old = exists ? fs.readFileSync(file, 'utf8') : '';
  const succeeded = (failed && old.match(/^succeeded (\d+)$/m)?.[1]) || Math.floor(now / 1000);
  person ??= /^person 1$/m.test(old);
  fs.writeFileSync(file, `succeeded ${succeeded}\nperson ${Number(person)}\n${failed ? 'failed 1\n' : ''}`);
}

/** Runs a command; build and engine output goes to the log, never to the console (it names local paths). */
export function runner(command, args, { cwd, log, input, env, encoding = 'utf8' } = {}) {
  const run = spawnSync(command, args, { cwd, input, env: env && { ...process.env, ...env }, encoding,
    maxBuffer: 64 * 1024 * 1024, timeout: 45 * 60 * 1000 });
  if (log) fs.appendFileSync(log, `$ ${command} ${args[0]} ${args[1] ?? ''}\n${run.stdout ?? ''}${run.stderr ?? ''}`);
  return { status: run.status ?? -1, stdout: run.stdout ?? '', stderr: run.stderr ?? String(run.error ?? '') };
}

export function refresh({ args, env = process.env, run = runner, now: fixedNow, repoRoot, say = console.log, pause,
  platform = process.platform }) {
  let now = fixedNow ?? Date.now();
  const stateDir = env.MAJIK_COMMANDER_STATE || path.join(os.homedir(), '.majik', 'commander-refresh');
  const log = path.join(stateDir, 'refresh.log');
  const wanted = path.join(stateDir, 'wanted');
  fs.mkdirSync(stateDir, { recursive: true });
  if (fs.existsSync(log) && fs.statSync(log).size > 4 * 1024 * 1024) fs.rmSync(log);
  const report = message => {
    say(message);
    fs.appendFileSync(log, `${new Date(now).toISOString()} ${message}\n`);
  };
  const failed = error => {
    report(error instanceof Refusal ? `Refused: ${error.message}`
      : `Failed: ${error.code || error.name}. See refresh.log in the state folder.`);
    if (!(error instanceof Refusal)) fs.appendFileSync(log, `${error.stack}\n`);
    return 2;
  };

  let options;
  let fixtures;
  try {
    // Before anything can fail: a timed run that never succeeds must be reported too.
    const armed = path.join(stateDir, 'health');
    if (args.includes('--timed') && !(fs.existsSync(armed) && /^succeeded \d+$/m.test(fs.readFileSync(armed, 'utf8'))))
      fs.writeFileSync(armed, `succeeded ${Math.floor(now / 1000)}\nperson 0\n`);
    options = parseArgs(args);
    fixtures = findFixtures(options.fixtures || env.MAJIK_COMMANDER_FIXTURES);
    // Written before the lock is tried: the holder looks again after it lets go, so no merge is lost.
    if (options.afterMerge) fs.writeFileSync(wanted, '');
  } catch (error) {
    // The shepherd discards this run's output: the health file is how it hears of a run that never started.
    if (args.includes('--after-merge')) health(stateDir, now, { failed: true, create: true });
    return failed(error);
  }

  for (let first = true; ; first = false) {
    // Each turn has its own time: it is published as when the figures were measured.
    now = fixedNow ?? Date.now();
    let unlock;
    try {
      unlock = lock(stateDir, now);
    } catch (error) {
      if (!options.afterMerge || !(error instanceof Refusal)) return first ? failed(error) : 0;
      report('Another refresh is running; it will measure the newest revision next.');
      return 0;
    }
    let code = 0;
    try {
      // A measure-only run publishes nothing, so it does not answer the request.
      if (!options.noPr) fs.rmSync(wanted, { force: true });
      // What arrived during a recorded result's run is an ordinary refresh.
      const turn = first ? options : { ...options, force: false, acceptance: undefined };
      measureAndPublish({ options: turn, fixtures, env, stateDir, log, run, now, repoRoot, report, pause,
        platform });
    } catch (error) {
      code = failed(error);
      if (!options.noPr) health(stateDir, now, { failed: true, create: options.afterMerge });
    } finally {
      unlock();
    }
    if (options.noPr || !fs.existsSync(wanted)) return code;
  }
}

function measureAndPublish({ options, fixtures, env, stateDir, log, run, now, repoRoot, report, pause, platform }) {
  const must = (what, command, args, { ok = [0], retry = attempt => attempt(), ...more } = {}) => {
    const result = retry(() => run(command, args, more));
    if (!ok.includes(result.status)) {
      if (more.log !== log) fs.appendFileSync(log, `${what}: ${result.stderr}\n`);
      throw new Refusal(`${what} failed (exit ${result.status}). See refresh.log in the state folder.`);
    }
    return result;
  };
  const git = (what, ...args) => must(what, 'git', ['-C', repoRoot, ...args]).stdout.trim();
  // Other scripts fetch this clone too: a refused ref lock is tried again.
  const fetch = (what, ...args) => must(what, 'git', ['-C', repoRoot, 'fetch', '--quiet', ...args],
    { retry: attempt => retryRaced(attempt, pause) });
  const isAncestor = (a, b) => run('git', ['-C', repoRoot, 'merge-base', '--is-ancestor', a, b]).status === 0;
  const stateFile = path.join(stateDir, 'state.json');
  const state = readState(stateFile);
  const measured = `${new Date(now).toISOString().slice(0, 16)}Z`;
  const save = more => {
    if (!options.noPr) fs.writeFileSync(stateFile, JSON.stringify(Object.assign(state, more), null, 2));
  };
  const dispatch = () => {
    must('Starting the page build', 'gh', ['workflow', 'run', 'status-page.yml', '--repo', repository, '--ref', 'main']);
    save({ dispatch: false });
  };
  // Figures already pushed whose page build could not be started.
  if (state.dispatch && !options.noPr) dispatch();

  fetch('Fetching main', remote, '+refs/heads/main:refs/remotes/origin/main');
  const tip = git('Reading main', 'rev-parse', 'refs/remotes/origin/main');
  let revision = tip;
  const checkedIn = JSON.parse(git('Reading the checked-in figures', 'show', `${tip}:${progressPath}`));
  const dataRef = `refs/remotes/origin/${dataBranch}`;
  const branch = must('Reading the data branch', 'git',
    ['-C', repoRoot, 'ls-remote', '--exit-code', remote, `refs/heads/${dataBranch}`], { ok: [0, 2] }).status === 0;
  let dataTip;
  if (branch) {
    fetch('Fetching the data branch', remote, `+refs/heads/${dataBranch}:${dataRef}`);
    dataTip = git('Reading the data branch', 'rev-parse', dataRef);
  }
  const published = branch
    ? readFigures({ git: (...args) => run('git', ['-C', repoRoot, ...args]), ref: dataRef, checkedIn, mainRef: tip, now })
    : { progress: checkedIn, bad: false };
  const current = published.progress;
  if (published.bad) report('The newest file on the data branch failed the strict check; it will be replaced.');

  // A recorded result answers the question; only a page still waiting for one can need a person.
  const unrecorded = ['AdmissionBlocked', 'AwaitingGames'].includes(current.priority.games.outcome);
  // A run that had nothing to do succeeded; whether it needs a person is as the last measurement left it.
  const idle = message => {
    if (!options.noPr) health(stateDir, now, { person: unrecorded ? undefined : false });
    report(message);
  };

  let acceptance;
  if (options.acceptance) {
    // The games took hours: measure at the revision they were played at, which must be merged.
    acceptance = JSON.parse(fs.readFileSync(options.acceptance, 'utf8'));
    const played = acceptance.identity?.sourceRevision;
    if (!/^[0-9a-f]{40}$/.test(played ?? '') || !isAncestor(played, revision))
      throw new Refusal('The acceptance report is not for a merged revision.');
    revision = played;
    // A recorded result is reviewed: it goes to main by a pull request, one at a time.
    const open = options.noPr ? undefined : JSON.parse(must('Listing pull requests', 'gh',
      ['pr', 'list', '--repo', repository, '--state', 'open', '--limit', '300', '--json',
        'number,headRefName,isCrossRepository']).stdout)
      // A fork's branch name is anyone's choice: it must not stop the refresh.
      .find(pr => !pr.isCrossRepository && pr.headRefName.startsWith(branchPrefix));
    if (open) return idle(`Refresh pull request #${open.number} is still open; nothing to do.`);
  } else if (!options.force && !options.timed && !options.noPr && !published.bad && state.revision === revision) {
    return idle(`Already measured ${revision.slice(0, 9)}.`);
  }

  // A killed run leaves its scratch folder; this run holds the lock, so none of them is in use.
  for (const name of fs.readdirSync(stateDir).filter(n => n.startsWith('run-')))
    fs.rmSync(path.join(stateDir, name), { recursive: true, force: true });
  const tree = path.join(stateDir, 'worktree');
  const scratch = fs.mkdtempSync(path.join(stateDir, 'run-'));
  const removeTree = () => {
    // Twice: a run killed during the checkout leaves the worktree locked, which would stop every later run.
    run('git', ['-C', repoRoot, 'worktree', 'remove', '--force', '--force', tree]);
    fs.rmSync(tree, { recursive: true, force: true, maxRetries: 5, retryDelay: 1000 });
    run('git', ['-C', repoRoot, 'worktree', 'prune']);
  };
  try {
    removeTree(); // left by a run that was killed
    git('Checking out the revision', '-c', `core.hooksPath=${scratch}`, 'worktree', 'add', '--quiet', '--detach', tree, revision);
    report(`Measuring the Commander decks at ${revision.slice(0, 9)}.`);
    const inTree = { cwd: tree, log };
    // On a Windows PC the build takes a build slot (tools/test-slot.ps1).
    const build = ['build', 'Majik.Console/Majik.Console.csproj', '-c', 'Release', '-m:2', '--nologo',
      '-nodeReuse:false', '-p:UseSharedCompilation=false', '-p:MajikStampCommit=true'];
    if (platform === 'win32' && !env.GITHUB_ACTIONS)
      must('The Release build', 'pwsh', ['-NoProfile', '-File', fileURLToPath(new URL('../test-slot.ps1', import.meta.url)), '--', 'dotnet', ...build], inTree);
    else must('The Release build', 'dotnet', build, inTree);

    const bin = path.join(tree, 'Majik.Console', 'bin', 'Release', 'net10.0');
    const console_ = path.join(bin, 'Majik.Console.dll');
    const admission = path.join(scratch, 'admission.json');
    const audit = must('The stock admission audit', 'dotnet', [console_, 'commander-audit', '--fixture', fixtures.four,
      '--expect-revision', revision, '--out', admission], { ...inTree, ok: [0, 1] });
    const admitted = !acceptance && audit.status === 0;
    const person = admitted && unrecorded;
    if (admitted) {
      acceptance = null;
      if (person)
        report(`All four priority decks are admitted at ${revision}, so their figures wait for the ${targetGames} ` +
          `recorded games. Run: pwsh -File tools/commander-acceptance.ps1 -ExpectedRevision ${revision} ` +
          `-Fixture <the four-deck fixture> -Out <report>, then this command with --acceptance <report>.`);
    } else if (!acceptance) {
      const out = path.join(scratch, 'acceptance.json');
      must('The stock acceptance report', 'dotnet', [console_, 'commander-acceptance-evidence', '--fixture', fixtures.four,
        '--expect-revision', revision, '--run-id', crypto.randomUUID().replaceAll('-', ''), '--admission', admission,
        '--out', out], { ...inTree, ok: [0, 1] });
      acceptance = JSON.parse(fs.readFileSync(out, 'utf8'));
    }

    let work;
    let pool;
    if (!options.acceptance) {
      try {
        const gitData = (...args) => {
          const settings = typeof args.at(-1) === 'object' ? args.pop() : undefined;
          return run('git', ['-C', repoRoot, ...args], settings);
        };
        const headings = JSON.parse(fs.readFileSync(new URL('work-summaries.json', import.meta.url), 'utf8'));
        const entries = readChecking({ run, headings,
          fetch: (...heads) => fetch('Fetching the open pull requests', '--no-tags', remote, ...heads),
          judge: heads => {
            const result = judgeOpen({ git: gitData, run, main: revision, bin }, heads);
            pool = result.pool;
            return result;
          },
        });
        work = { revision, measured, entries };
      } catch (error) {
        report(`Work being checked is unavailable. ${error.message}`);
      }
    }
    const measuredFile = path.join(scratch, 'rows.json');
    must('The 40-deck measurement', 'pwsh', ['-NoProfile', '-File',
      path.join(repoRoot, 'tools', 'status-page', 'commander-measure.ps1'), '-Bin', bin, '-Revision', revision,
      '-Four', fixtures.four, '-Selected', fixtures.selected, '-Out', measuredFile,
      ...(acceptance?.schemaVersion === 2 ? ['-AcceptanceDecks', Array.isArray(acceptance.decks) ? acceptance.decks.join(',') : ''] : [])],
    { log });
    const { rows, missingCards } = JSON.parse(fs.readFileSync(measuredFile, 'utf8'));
    const next = assemble({ rows, missingCards, acceptance, current, revision, measured, isAncestor });
    // Other runs publish while the recorded games are played: never put older figures over theirs.
    if (options.acceptance && !isAncestor(current.other.revision, revision)) {
      next.other = current.other;
      delete next.missingCards;
      keepMissingCards(next, current);
    }
    if (work) {
      const names = union(work.entries);
      next.beingChecked = { revision, measured, count: names.length, names, currentDeckCount: 0 };
    }
    validate(next);
    const comparison = options.acceptance ? { ...current, beingChecked: undefined } : current;
    const moved = changes(comparison, next);
    const lines = [...moved.priority, ...moved.other];
    if (work?.entries.length || current.beingChecked?.count) {
      const old = dataTip && run('git', ['-C', repoRoot, 'show', `${dataTip}:${workFile}`]);
      let oldEntries;
      try { oldEntries = JSON.parse(old?.stdout).entries; } catch { /* Older publications have only the union. */ }
      if (JSON.stringify(oldEntries ?? []) !== JSON.stringify(work?.entries ?? []))
        lines.push('Open card changes updated');
    }
    if (current.focus && !next.focus && !options.acceptance) lines.push('Commander deck figures updated');

    if (options.noPr) {
      fs.writeFileSync(options.out, format(next));
      report(lines.length ? `Changed counts:\n${lines.join('\n')}` : 'No count changed.');
      return;
    }
    // Recorded only once it is dealt with, so a failed push or pull request is tried again.
    const done = () => {
      save({ revision });
      health(stateDir, now, { person });
    };
    if (options.acceptance) {
      if (!lines.length) {
        done();
        return report('No count changed; no pull request.');
      }
      publish({ must, tree, tip, next, lines, revision, scratch, report, measured, waiting: person });
      return done();
    }
    // A missing branch and a bad file are written whatever changed.
    if (!lines.length && branch && !published.bad) {
      done();
      return report('No count changed; nothing to publish.');
    }
    for (const group of ['priority', 'other'])
      if (!isAncestor(current[group].revision, next[group].revision))
        throw new Refusal('The published figures are newer than this measurement; nothing published.');
    // Before the push: a run killed right after it leaves the page build to the next run.
    save({ dispatch: true });
    try {
      pushFigures({ must, repoRoot, scratch, next, checkedIn, dataTip, revision, pool, work, isMerged: r => isAncestor(r, tip), now });
    } catch (error) {
      save({ dispatch: false });
      throw error;
    }
    save({ revision });
    report(lines.length ? `Published:\n${lines.join('\n')}` : 'Published.');
    dispatch();
    done();
  } finally {
    removeTree();
    fs.rmSync(scratch, { recursive: true, force: true });
  }
}

/**
 * One commit on the data branch holding both readings, made without a checkout. The push is not forced:
 * it is refused when the branch moved since it was read, and the next run reads it again.
 */
function pushFigures({ must, repoRoot, scratch, next, checkedIn, dataTip, revision, pool, work, isMerged, now }) {
  const text = format(next);
  try {
    strict(text, { checkedIn, isMerged, pool, now });
  } catch (error) {
    throw new Refusal(`${error.message} Nothing was published.`);
  }
  const file = path.join(scratch, dataFile);
  fs.writeFileSync(file, text);
  const git = (what, args, more) => must(what, 'git', ['-C', repoRoot, ...args], more).stdout.trim();
  const blob = git('Storing the figures', ['hash-object', '-w', '--no-filters', file]);
  const files = [`100644 blob ${blob}\t${dataFile}\n`];
  if (work?.entries.length) {
    const text = JSON.stringify(work) + '\n';
    readPublishedWork({ git: () => ({ status: 0, stdout: text }), ref: revision,
      legacy: next.beingChecked, pool: pool ?? new Set(), playable: new Set() });
    const detail = path.join(scratch, workFile);
    fs.writeFileSync(detail, text);
    const object = git('Storing the open card changes', ['hash-object', '-w', '--no-filters', detail]);
    files.push(`100644 blob ${object}\t${workFile}\n`);
  }
  const tree = git('Storing the figures', ['mktree'], { input: files.join('') });
  // A fixed identity, and the time in UTC: nothing about this machine or its owner goes to the branch.
  const identity = { GIT_AUTHOR_NAME: 'Majik status refresh', GIT_AUTHOR_EMAIL: 'status-refresh@majik.invalid' };
  identity.GIT_COMMITTER_NAME = identity.GIT_AUTHOR_NAME;
  identity.GIT_COMMITTER_EMAIL = identity.GIT_AUTHOR_EMAIL;
  identity.GIT_AUTHOR_DATE = identity.GIT_COMMITTER_DATE = `@${Math.floor(now / 1000)} +0000`;
  const commit = git('Committing the figures', ['commit-tree', tree, ...dataTip ? ['-p', dataTip] : [],
    '-m', `Commander deck counts at ${revision.slice(0, 9)}`], { env: identity });
  git('Pushing the figures', ['-c', `core.hooksPath=${scratch}`, 'push', '--quiet', remote,
    `${commit}:refs/heads/${dataBranch}`]);
}

function publish({ must, tree, tip, next, lines, revision, scratch, report, measured, waiting }) {
  const short = revision.slice(0, 9);
  const branch = branchPrefix + short;
  const title = `Refresh the Commander precon figures at ${short}`;
  const inTree = (what, ...args) => must(what, 'git', ['-C', tree, ...args]);
  // On main as fetched, which with --acceptance is newer than the measured revision. No local branch is made.
  inTree('Checking out main', '-c', `core.hooksPath=${scratch}`, 'switch', '--quiet', '--detach', tip);
  fs.writeFileSync(path.join(tree, progressPath), format(next));
  inTree('Staging the figures', 'add', '--', progressPath);
  inTree('Committing the figures', '-c', `core.hooksPath=${scratch}`, 'commit', '--quiet', '-s', '-m', title);
  // The branch is this command's own: a push left by a failed run is replaced.
  inTree('Pushing the branch', 'push', '--quiet', '--force', remote, `HEAD:refs/heads/${branch}`);
  const body = path.join(scratch, 'body.md');
  fs.writeFileSync(body, `Measured by \`tools/status-page/refresh-commander.mjs\` at engine \`${revision}\` on ` +
    `${measured}. Counts only.\n\n${lines.map(line => `- ${line}`).join('\n')}\n\n` +
    (waiting ? 'The four priority decks pass admission; their full games are still to be recorded.\n\n' : '') +
    `Project item: ${projectItem}\n\nBuilt by: Claude\n\nClient impact: none\n`);
  const url = must('Opening the pull request', 'gh', ['pr', 'create', '--repo', repository, '--draft', '--base', 'main',
    '--head', branch, '--title', title, '--body-file', body]).stdout.trim();
  report(`Opened ${url}`);
}

if (process.argv[1] && import.meta.url === pathToFileURL(fs.realpathSync(process.argv[1])).href) {
  const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
  // The PC is often busy; on Windows the build and the engine inherit this.
  os.setPriority(os.constants.priority.PRIORITY_BELOW_NORMAL);
  process.exit(refresh({ args: process.argv.slice(2), repoRoot }));
}
