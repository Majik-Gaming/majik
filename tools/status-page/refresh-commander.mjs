// Refreshes commander-progress.json, the Commander section of the status page. CI cannot measure it: the deck
// lists are private local files. Run it on a timer (docs/reference/proofs.md): a run with nothing to do is one
// git fetch.
//
//   node tools/status-page/refresh-commander.mjs [--fixtures DIR] [--timed] [--force] [--acceptance FILE]
//                                                [--no-pr --out FILE]
//
//   --fixtures DIR     the folder holding the two private deck fixtures (or MAJIK_COMMANDER_FIXTURES)
//   --timed            the scheduled run: tools/pr-shepherd.sh reports it when it stops succeeding
//   --force            measure now, whatever merged and however recently the last run was
//   --acceptance FILE  the report of tools/commander-acceptance.ps1: once the four decks are admitted, their
//                      full-game result is published only with it
//   --no-pr --out FILE measure and write the figures to FILE; no branch, no pull request, no state
//
// MAJIK_COMMANDER_STATE (default ~/.majik/commander-refresh) holds the lock, the log, the state and the build
// worktree, and the health file the watcher reads. Exit 0: done or nothing to do. Exit 2: refused or failed,
// nothing written.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { priorityNames, targetGames, validate } from './commander-progress.mjs';

const repository = 'Majik-Gaming/majik';
const remote = `https://github.com/${repository}.git`;
const progressPath = 'tools/status-page/commander-progress.json';
const branchPrefix = 'chore/commander-progress-';
const projectItem = 'https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350806755';
const fixtureNames = { four: 'majik-four-precons-full-lists.json', selected: 'majik-selected-40-local-fixture.json' };
/** Merged paths that can change what the deck check says: the projects the Console is built from. */
const inputs = /^(Majik\.(Core|Core\.Api|Bot|Bot\.Probes|Console)\/|Directory\.|global\.json$)/;
const minimumInterval = 60 * 60 * 1000;
const day = 24 * 60 * 60 * 1000;

export class Refusal extends Error {}

export function parseArgs(args) {
  const options = { force: false, noPr: false, timed: false };
  const valued = { '--fixtures': 'fixtures', '--acceptance': 'acceptance', '--out': 'out' };
  for (let i = 0; i < args.length; i++) {
    const name = args[i];
    if (name === '--force') options.force = true;
    else if (name === '--no-pr') options.noPr = true;
    else if (name === '--timed') options.timed = true;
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
export function assemble({ rows, acceptance, current, revision, measured }) {
  if (acceptance !== null && acceptance?.identity?.sourceRevision !== revision)
    throw new Refusal('The acceptance report is for another revision.');
  const expected = [...current.priority.decks, ...current.other.decks].map(deck => deck.name);
  const names = rows.map(row => row.name);
  const missing = expected.filter(name => !names.includes(name));
  const extra = names.filter(name => !expected.includes(name));
  if (missing.length || extra.length || new Set(names).size !== names.length || names.length !== expected.length)
    throw new Refusal(`The measured decks are not the 40 published decks (missing: ${missing.join(', ') || 'none'}; ` +
      `unexpected: ${extra.join(', ') || 'none'}).`);

  for (const name of priorityNames) {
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
  const next = {
    priority: acceptance === null && current.priority.games.outcome !== 'AdmissionBlocked' ? current.priority : {
      revision, measured,
      decks: priorityNames.map(name => publish(rows.find(r => r.name === name))),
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
  try {
    validate(next);
  } catch (error) {
    throw new Refusal(`The figures do not make a valid page (${error.message}). ` +
      `The full-game gate needs ${targetGames} recorded games.`);
  }
  return next;
}

/** The published file: one line for each deck, so a pull request shows which decks moved. */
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
  return { priority, other: moved('other') };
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
 * What tools/pr-shepherd.sh reads to report the timed run: when a run last succeeded (seconds) and whether it
 * needs a person. Only --timed creates the file, so a run by hand on a machine with no timer reports nothing.
 * A failed run writes nothing, and so grows old.
 */
function health(stateDir, now, person) {
  const file = path.join(stateDir, 'health');
  if (!fs.existsSync(file)) return;
  person ??= /^person 1$/m.test(fs.readFileSync(file, 'utf8'));
  fs.writeFileSync(file, `succeeded ${Math.floor(now / 1000)}\nperson ${Number(person)}\n`);
}

/** Runs a command; build and engine output goes to the log, never to the console (it names local paths). */
export function runner(command, args, { cwd, log } = {}) {
  const run = spawnSync(command, args, { cwd, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024, timeout: 45 * 60 * 1000 });
  if (log) fs.appendFileSync(log, `$ ${command} ${args[0]} ${args[1] ?? ''}\n${run.stdout ?? ''}${run.stderr ?? ''}`);
  return { status: run.status ?? -1, stdout: run.stdout ?? '', stderr: run.stderr ?? String(run.error ?? '') };
}

export function refresh({ args, env = process.env, run = runner, now = Date.now(), repoRoot, say = console.log }) {
  const stateDir = env.MAJIK_COMMANDER_STATE || path.join(os.homedir(), '.majik', 'commander-refresh');
  const log = path.join(stateDir, 'refresh.log');
  fs.mkdirSync(stateDir, { recursive: true });
  if (fs.existsSync(log) && fs.statSync(log).size > 4 * 1024 * 1024) fs.rmSync(log);
  const report = message => {
    say(message);
    fs.appendFileSync(log, `${new Date(now).toISOString()} ${message}\n`);
  };

  try {
    // Before anything can fail: a timed run that never succeeds must be reported too.
    const armed = path.join(stateDir, 'health');
    if (args.includes('--timed') && !(fs.existsSync(armed) && /^succeeded \d+$/m.test(fs.readFileSync(armed, 'utf8'))))
      fs.writeFileSync(armed, `succeeded ${Math.floor(now / 1000)}\nperson 0\n`);
    const options = parseArgs(args);
    const fixtures = findFixtures(options.fixtures || env.MAJIK_COMMANDER_FIXTURES);
    const unlock = lock(stateDir, now);
    try {
      measureAndPublish({ options, fixtures, stateDir, log, run, now, repoRoot, report });
      return 0;
    } finally {
      unlock();
    }
  } catch (error) {
    report(error instanceof Refusal ? `Refused: ${error.message}`
      : `Failed: ${error.code || error.name}. See refresh.log in the state folder.`);
    if (!(error instanceof Refusal)) fs.appendFileSync(log, `${error.stack}\n`);
    return 2;
  }
}

function measureAndPublish({ options, fixtures, stateDir, log, run, now, repoRoot, report }) {
  const must = (what, command, args, { ok = [0], ...more } = {}) => {
    const result = run(command, args, more);
    if (!ok.includes(result.status)) {
      if (more.log !== log) fs.appendFileSync(log, `${what}: ${result.stderr}\n`);
      throw new Refusal(`${what} failed (exit ${result.status}). See refresh.log in the state folder.`);
    }
    return result;
  };
  const git = (what, ...args) => must(what, 'git', ['-C', repoRoot, ...args]).stdout.trim();
  const stateFile = path.join(stateDir, 'state.json');
  const state = readState(stateFile);
  const today = new Date(now).toISOString().slice(0, 10);
  const save = more => {
    if (!options.noPr) fs.writeFileSync(stateFile, JSON.stringify(Object.assign(state, more), null, 2));
  };

  git('Fetching main', 'fetch', '--quiet', remote, '+refs/heads/main:refs/remotes/origin/main');
  const tip = git('Reading main', 'rev-parse', 'refs/remotes/origin/main');
  let revision = tip;
  const current = JSON.parse(git('Reading the published figures', 'show', `${tip}:${progressPath}`));

  // A recorded result answers the question; only a page still waiting for one can need a person.
  const unrecorded = ['AdmissionBlocked', 'AwaitingGames'].includes(current.priority.games.outcome);
  // A run that had nothing to do succeeded; whether it needs a person is as the last measurement left it.
  const idle = message => {
    if (!options.noPr) health(stateDir, now, unrecorded ? undefined : false);
    report(message);
  };

  let acceptance;
  if (options.acceptance) {
    // The games took hours: measure at the revision they were played at, which must be merged.
    acceptance = JSON.parse(fs.readFileSync(options.acceptance, 'utf8'));
    const played = acceptance.identity?.sourceRevision;
    if (!/^[0-9a-f]{40}$/.test(played ?? '') ||
        run('git', ['-C', repoRoot, 'merge-base', '--is-ancestor', played, revision]).status !== 0)
      throw new Refusal('The acceptance report is not for a merged revision.');
    revision = played;
  } else if (!options.force && !options.noPr) {
    // Not a success: the last measurement, under an hour ago, may have failed.
    if (now - state.at < minimumInterval) return report('Measured less than an hour ago; nothing to do.');
    const since = state.revision ?? current.priority.revision;
    const diff = run('git', ['-C', repoRoot, 'diff', '--name-only', since, revision]);
    const merged = diff.status !== 0 || diff.stdout.split('\n').some(file => inputs.test(file));
    // A change in the other 36 decks waits for the next day.
    if (!merged && !(state.deferred && state.date !== today))
      return idle(`Nothing that can change a count merged since ${since.slice(0, 9)}.`);
  }

  if (!options.noPr) {
    const open = JSON.parse(must('Listing pull requests', 'gh',
      ['pr', 'list', '--repo', repository, '--state', 'open', '--limit', '300', '--json',
        'number,headRefName,isCrossRepository']).stdout)
      // A fork's branch name is anyone's choice: it must not stop the refresh.
      .find(pr => !pr.isCrossRepository && pr.headRefName.startsWith(branchPrefix));
    if (open) return idle(`Refresh pull request #${open.number} is still open; nothing to do.`);
  }

  save({ at: now });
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
    must('The Release build', 'dotnet', ['build', 'Majik.Console/Majik.Console.csproj', '-c', 'Release', '-m:2', '--nologo',
      '-nodeReuse:false', '-p:UseSharedCompilation=false'], inTree);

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

    const measuredFile = path.join(scratch, 'rows.json');
    must('The 40-deck measurement', 'pwsh', ['-NoProfile', '-File',
      path.join(repoRoot, 'tools', 'status-page', 'commander-measure.ps1'), '-Bin', bin, '-Revision', revision,
      '-Four', fixtures.four, '-Selected', fixtures.selected, '-Out', measuredFile], { log });
    const next = assemble({
      rows: JSON.parse(fs.readFileSync(measuredFile, 'utf8')), acceptance, current, revision, measured: today,
    });
    // Timed runs publish the other decks while the recorded games are played: never put older figures over them.
    if (options.acceptance &&
        run('git', ['-C', repoRoot, 'merge-base', '--is-ancestor', current.other.revision, revision]).status !== 0)
      next.other = current.other;
    const moved = changes(current, next);
    const lines = [...moved.priority, ...moved.other];

    if (options.noPr) {
      fs.writeFileSync(options.out, format(next));
      report(lines.length ? `Changed counts:\n${lines.join('\n')}` : 'No count changed.');
      return;
    }
    // Recorded only once it is dealt with, so a failed push or pull request is tried again.
    const done = deferred => {
      save({ revision, date: today, deferred });
      health(stateDir, now, person);
    };
    if (!lines.length) {
      done(false);
      return report('No count changed; no pull request.');
    }
    if (!moved.priority.length && current.other.measured === today) {
      done(true);
      return report('Only other decks changed and they were published today; waiting for tomorrow.');
    }
    publish({ must, tree, tip, next, lines, revision, scratch, report, measured: today, waiting: person });
    done(false);
  } finally {
    removeTree();
    fs.rmSync(scratch, { recursive: true, force: true });
  }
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
  process.exit(refresh({ args: process.argv.slice(2), repoRoot }));
}
