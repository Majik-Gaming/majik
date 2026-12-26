// Pull request bodies and files are untrusted. Only exact, unplayable pool names from new release files count.
export const RELEASE_DIRECTORY = 'Majik.Core.Api.Tests/Definitions/released-cards/';
const repository = 'Majik-Gaming/majik';
const maxFiles = 100;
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
  if (prs.length === maxPullRequests) throw new Error('The open pull request reading may be incomplete.');
  const own = prs.filter(pr => pr.isCrossRepository === false && typeof pr.author?.login === 'string');
  if (!own.length) return [];

  const collaborators = read('repository write access',
    ['api', `repos/${repository}/collaborators?per_page=100`, '--paginate', '--slurp']);
  const writers = new Set(collaborators.flat().filter(user => user.permissions?.push === true)
    .map(user => user.login.toLowerCase()));

  const names = new Set();
  for (const { number, author, changedFiles } of own) {
    if (!writers.has(author.login.toLowerCase())) continue;
    if (!Number.isSafeInteger(number) || number < 1 || !Number.isSafeInteger(changedFiles) ||
        changedFiles < 0 || changedFiles > maxFiles)
      throw new Error('An open pull request has an incomplete file reading.');
    if (!changedFiles) continue;
    const files = read('the files of an open pull request',
      ['api', `repos/${repository}/pulls/${number}/files?per_page=${maxFiles}`]);
    if (files.length !== changedFiles) throw new Error('An open pull request has an incomplete file reading.');
    for (const file of files) {
      if (file.status !== 'added' || !file.filename.startsWith(RELEASE_DIRECTORY) ||
          !/^[^/]+\.txt$/.test(file.filename.slice(RELEASE_DIRECTORY.length))) continue;
      if (file.additions === 0 && file.deletions === 0) continue;
      const [header, ...lines] = (file.patch ?? '').split(/\r?\n/);
      const added = lines.filter(line => line.startsWith('+'));
      if (!/^@@ -0,0 \+1(?:,\d+)? @@$/.test(header) || file.deletions !== 0 ||
          added.length !== file.additions || lines.some(line =>
            !line.startsWith('+') && line !== '\\ No newline at end of file' && line !== '')) {
        throw new Error('An open pull request has an incomplete release file.');
      }
      for (const line of added) {
        const name = line.slice(1);
        if (pool.has(name) && !playable.has(name)) names.add(name);
      }
    }
  }
  return [...names].sort();
}
