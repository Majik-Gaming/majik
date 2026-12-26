// Pull request bodies and files are untrusted. Only exact, unplayable pool names from new release files count.
export const RELEASE_DIRECTORY = 'Majik.Core.Api.Tests/Definitions/released-cards/';
const repository = 'Majik-Gaming/majik';
const maxPullRequests = 300;

export function readBeingChecked({ run, pool, playable }) {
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
    '--limit', String(maxPullRequests), '--json', 'number,author,isCrossRepository,changedFiles']);
  if (prs.length === maxPullRequests || new Set(prs.map(pr => pr.number)).size !== prs.length) throw new Error('The open pull request reading may be incomplete.');
  const own = prs.filter(pr => pr.isCrossRepository === false && typeof pr.author?.login === 'string');
  if (!own.length) return [];

  const collaborators = read('repository write access',
    ['api', `repos/${repository}/collaborators?per_page=100`, '--paginate', '--slurp']);
  const writers = new Set(collaborators.flat().filter(user => user.permissions?.push === true)
    .map(user => user.login.toLowerCase()));

  const names = new Set();
  for (const { number, author, changedFiles } of own) {
    if (!writers.has(author.login.toLowerCase())) continue;
    if (!Number.isSafeInteger(number) || number < 1 || !Number.isSafeInteger(changedFiles) || changedFiles < 0)
      throw new Error('An open pull request has an incomplete file reading.');
    if (!changedFiles) continue;
    // The diff representation includes the whole PR in one request, even above 100 files.
    const result = run('gh', ['api', '-H', 'Accept: application/vnd.github.diff', `repos/${repository}/pulls/${number}`]);
    if (result.status !== 0) throw new Error('GitHub could not read the files of an open pull request.');
    const files = result.stdout.split(/^diff --git /m);
    if (files.shift() !== '' || files.length !== changedFiles)
      throw new Error('An open pull request has an incomplete file reading.');
    for (const file of files) {
      const [, ...lines] = file.split(/\r?\n/);
      if (!lines[0]?.startsWith('new file mode ')) continue;
      const prefix = `b/${RELEASE_DIRECTORY}`;
      const marker = lines.findIndex(line => line.startsWith(`+++ ${prefix}`));
      const headerPath = file.slice(0, file.indexOf('\n'));
      const relative = marker >= 0 ? lines[marker].slice(4 + prefix.length).replace(/\t$/, '') :
        headerPath.includes(` ${prefix}`) ? headerPath.split(` ${prefix}`).at(-1) : '';
      if (!/^[^/]+\.txt$/.test(relative)) continue;
      if (marker < 0) {
        if (lines.some(line => /^index 0+\.\.e69de29/.test(line))) continue; // empty blob
        throw new Error('An open pull request has an incomplete release file.');
      }
      const header = /^@@ -0,0 \+1(?:,(\d+))? @@$/.exec(lines[marker + 1]);
      const body = lines.slice(marker + 2);
      const added = body.filter(line => line.startsWith('+'));
      if (!header || added.length !== Number(header[1] ?? 1) ||
          body.some(line => !line.startsWith('+') && line !== '\\ No newline at end of file' && line !== ''))
        throw new Error('An open pull request has an incomplete release file.');
      for (const line of added) {
        const name = line.slice(1);
        if (name && !/[\u0000-\u001f\u007f]/.test(name) && (!pool || (pool.has(name) && !playable.has(name))))
          names.add(name);
      }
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

/** Every gained name corresponds to one additional playable card. A day with losses cannot express both figures. */
export function newestPlayable(git, revision, baseline, playable, before) {
  const gained = [...playable].filter(name => !before.has(name));
  if (gained.length !== playable.size - before.size)
    throw new Error('The last day both gained and lost playable cards.');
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
