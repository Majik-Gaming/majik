// Pull request files are untrusted. Only exact, unplayable pool names from new release files count.
export const RELEASE_DIRECTORY = 'Majik.Core.Api.Tests/Definitions/released-cards/';
const repository = 'Majik-Gaming/majik';
const maxPullRequests = 300;

/**
 * The names in the release files that open pull requests add to `main`. The files are read as git objects, never
 * checked out or run: GitHub refuses the diff of a pull request of more than 300 files or 20,000 lines, and one of
 * those must not hide the others. `fetch` gets the head commits.
 */
export function readBeingChecked({ run, git, fetch, main, pool, playable }) {
  const read = (description, args) => {
    try {
      const result = run('gh', args);
      if (result.status !== 0) throw new Error();
      const value = JSON.parse(result.stdout);
      if (!Array.isArray(value)) throw new Error();
      return value;
    } catch {
      throw new Error(`GitHub could not read ${description}.`);
    }
  };
  const prs = read('the open pull requests', ['pr', 'list', '--repo', repository, '--state', 'open',
    '--limit', String(maxPullRequests), '--json', 'number,author,isCrossRepository,headRefOid']);
  if (prs.length === maxPullRequests || new Set(prs.map(pr => pr.number)).size !== prs.length) throw new Error('The open pull request reading may be incomplete.');
  const own = prs.filter(pr => pr.isCrossRepository === false && typeof pr.author?.login === 'string');
  if (!own.length) return [];

  const collaborators = read('repository write access',
    ['api', `repos/${repository}/collaborators?per_page=100`, '--paginate', '--slurp']);
  const writers = new Set(collaborators.flat().filter(user => user.permissions?.push === true)
    .map(user => user.login.toLowerCase()));
  const heads = own.filter(pr => writers.has(pr.author.login.toLowerCase())).map(pr => pr.headRefOid);
  if (!heads.length) return [];
  if (heads.some(head => !/^[0-9a-f]{40}$/.test(head))) throw new Error('An open pull request has no head commit.');
  fetch(...heads);

  const names = new Set();
  for (const head of heads) {
    const added = git('diff', '--name-only', '-z', '--find-renames', '--diff-filter=A', `${main}...${head}`, '--', RELEASE_DIRECTORY);
    if (added.status !== 0) throw new Error('The files of an open pull request could not be read.');
    for (const file of added.stdout.split('\0')) {
      if (!/^[^/]+\.txt$/.test(file.slice(RELEASE_DIRECTORY.length))) continue;
      const text = git('show', `${head}:${file}`);
      if (text.status !== 0) throw new Error('A release file of an open pull request could not be read.');
      for (const name of text.stdout.split(/\r?\n/))
        if (name && !/[\u0000-\u001f\u007f]/.test(name) && (!pool || (pool.has(name) && !playable.has(name))))
          names.add(name);
    }
  }
  return [...names].sort();
}

const recordsDirectory = 'Majik.Core/CardData/Records';
const poolFile = 'Majik.Core/CardData/Embedded/modern-cards.json.gz';

/** The newest first-parent revision at or before the cutoff, from the history of main. */
export function dayBefore(git, revision, time) {
  const cutoff = new Date(time - 24 * 60 * 60 * 1000).toISOString();
  const result = git('rev-list', '--first-parent', '-1', `--before=${cutoff}`, revision);
  if (result.status !== 0 || !/^[0-9a-f]{40}$/.test(result.stdout.trim()))
    throw new Error('The previous day of main could not be read.');
  return result.stdout.trim();
}

export function archiveBaseline(git, revision, baseline, archive) {
  const diff = git('diff', '--quiet', baseline, revision, '--', poolFile);
  if (![0, 1].includes(diff.status) ||
      git('archive', '--format=tar', '-o', archive, baseline, '--', recordsDirectory,
        ...(diff.status === 1 ? [poolFile] : [])).status !== 0)
    throw new Error('The previous day’s card records could not be read.');
}

/** The names playable now and not at the baseline, newest first. */
export function newestPlayable(git, revision, baseline, playable, before) {
  const gained = [...playable].filter(name => !before.has(name));
  if (!gained.length) return [];
  const log = git('log', '--first-parent', '--diff-merges=first-parent', '--format=%ct', '--name-only',
    `${baseline}..${revision}`, '--', recordsDirectory, poolFile);
  if (log.status !== 0) throw new Error('The order of the new card records could not be read.');
  const times = new Map();
  let poolTime = 0;
  let time = 0;
  for (const line of log.stdout.split(/\r?\n/)) {
    if (/^\d+$/.test(line)) time = Number(line);
    else if (line === poolFile) poolTime ||= time;
    else if (line.startsWith(recordsDirectory + '/')) {
      const slug = line.slice(recordsDirectory.length + 1, -4);
      if (!times.has(slug)) times.set(slug, time);
    }
  }
  // Match CardRecords.FileName, the repository convention for done records.
  const date = name => times.get(name.normalize('NFD').replace(/\p{Mn}/gu, '').replace(/[A-Z]/g, c => c.toLowerCase())
    .replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '')) ?? poolTime;
  return gained.sort((a, b) => date(b) - date(a) || a.localeCompare(b, 'en-US'));
}
