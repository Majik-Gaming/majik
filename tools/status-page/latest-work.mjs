
const repository = 'Majik-Gaming/majik';
const maxPullRequests = 300;
export const workFile = 'card-work.json';
const states = ['being built', 'being checked', 'checked, about to land'];
const green = new Set(['SUCCESS', 'NEUTRAL', 'SKIPPED']);
const plain = /^[^\u0000-\u001f\u007f]{1,180}$/;
const date = /^\d{4}-\d{2}-\d{2}T\d\d:\d\d(?::\d\d)?Z$/;

export function plainSubject(subject) {
  return String(subject ?? '')
    .replace(/\s*\([^()]*\)/g, '')
    .replace(/^\s*U\d+[^—]{0,20}—\s*/, '')
    .replace(/^\s*(?:feat|fix|ci|docs|test|perf|chore|refactor|build|tools)(?:\([^)]*\))?!?:\s+/i, '')
    .replace(/\s+/g, ' ').trim().slice(0, 180);
}

const startMarker = '<!-- review:start -->';
const reviewQuery = `query($owner: String!, $name: String!, $endCursor: String) {
  repository(owner: $owner, name: $name) {
    pullRequests(states: OPEN, first: 50, after: $endCursor) {
      pageInfo { hasNextPage endCursor }
      nodes { number mergeQueueEntry { state }
        comments(last: 100) { nodes { body createdAt updatedAt lastEditedAt isMinimized author { login } } } }
    }
  }
}`;

/**
 * The head the watcher would take as approved (tools/pr-shepherd.sh, approval_of), or null: the newest record by an
 * account with write access, unedited, after that account's own review start, with no later start. The author of the
 * pull request counts: builders and reviewers share one account.
 */
function approvedHead(comments, writers) {
  let start = null;
  let approved = null;
  for (const comment of comments) {
    const login = comment.author?.login?.toLowerCase();
    if (!writers.has(login)) continue;
    const body = comment.body ?? '';
    const original = comment.lastEditedAt === null && !comment.isMinimized && comment.createdAt === comment.updatedAt;
    if (original && body.startsWith(startMarker)) {
      start = { login, at: comment.createdAt };
      approved = null;
    }
    const match = /^<!-- review:approved ([0-9a-f]{40}) -->(?=\r?\n|$)/i.exec(body);
    if (match) approved = original && body.split('<!-- review:approved').length === 2 &&
      start?.login === login && start.at < comment.createdAt ? match[1].toLowerCase() : null;
  }
  return approved;
}

function stateOf(pr, review, writers) {
  if (review?.mergeQueueEntry) return states[2];
  if (pr.isDraft) return states[0];
  const checks = pr.statusCheckRollup ?? [];
  const passed = checks.some(check => (check.conclusion || check.state) === 'SUCCESS') &&
    checks.every(check => green.has(check.conclusion || check.state));
  const approved = pr.reviewDecision === 'APPROVED' || Boolean(pr.autoMergeRequest) ||
    approvedHead(review?.comments?.nodes ?? [], writers) === pr.headRefOid;
  return passed && pr.mergeStateStatus !== 'DIRTY' && approved ? states[2] : states[1];
}

/** Only same-repository heads whose authors have write access are fetched, and only as Git objects. */
export function readChecking({ run, fetch, judge, headings = {} }) {
  const read = (description, args) => {
    try {
      const result = run('gh', args);
      if (result.status !== 0) throw new Error();
      const value = JSON.parse(result.stdout);
      if (!Array.isArray(value)) throw new Error();
      return value;
    } catch {
      throw new Error('GitHub could not read ' + description + '.');
    }
  };
  const prs = read('the open pull requests', ['pr', 'list', '--repo', repository, '--state', 'open',
    '--limit', String(maxPullRequests), '--json',
    'number,author,isCrossRepository,headRefOid,title,isDraft,reviewDecision,mergeStateStatus,statusCheckRollup,autoMergeRequest']);
  if (prs.length === maxPullRequests || new Set(prs.map(pr => pr.number)).size !== prs.length)
    throw new Error('The open pull request reading may be incomplete.');
  const own = prs.filter(pr => pr.isCrossRepository === false && typeof pr.author?.login === 'string');
  if (!own.length) return [];

  const collaborators = read('repository write access',
    ['api', 'repos/' + repository + '/collaborators?per_page=100', '--paginate', '--slurp']);
  const writers = new Set(collaborators.flat().filter(user => user.permissions?.push === true)
    .map(user => user.login.toLowerCase()));
  const trusted = own.filter(pr => writers.has(pr.author.login.toLowerCase()));
  if (!trusted.length) return [];
  const heads = trusted.map(pr => pr.headRefOid);
  if (heads.some(head => !/^[0-9a-f]{40}$/.test(head))) throw new Error('An open change has no head commit.');
  fetch(...new Set(heads));
  const { edges, playable, pool } = judge(heads);
  if (edges.length !== heads.length) throw new Error('The open changes did not match the requested reading.');
  let pages;
  try {
    const [owner, name] = repository.split('/');
    const result = run('gh', ['api', 'graphql', '--paginate', '--slurp', '-f', 'query=' + reviewQuery,
      '-f', 'owner=' + owner, '-f', 'name=' + name]);
    if (result.status !== 0) throw new Error();
    pages = JSON.parse(result.stdout).flatMap(page => page.data.repository.pullRequests.nodes);
  } catch {
    throw new Error('GitHub could not read the reviews and the merge queue.');
  }
  const reviews = new Map(pages.map(review => [review.number, review]));
  return trusted.flatMap((pr, index) => {
    const { before, after, heading } = edges[index];
    const previous = new Set(before);
    const names = [...new Set(after)].filter(name => pool.has(name) && !playable.has(name) && !previous.has(name)).sort();
    return names.length ? [{ number: pr.number, heading: headings[pr.number] || heading ||
      plainSubject(pr.title) || 'Cards with newly proved abilities', state: stateOf(pr, reviews.get(pr.number), writers), names }] : [];
  }).sort((a, b) => states.indexOf(b.state) - states.indexOf(a.state) || b.number - a.number);
}

export const union = entries => [...new Set(entries.flatMap(entry => entry.names))].sort();

/** Read the detailed companion to the legacy name union. Older readers need only the legacy file. */
export function readPublishedWork({ git, ref, legacy, pool, playable }) {
  if (!legacy) return null;
  const remaining = names => names.filter(name => pool.has(name) && !playable.has(name));
  const fallback = { measured: legacy.measured, names: remaining(legacy.names), entries: null };
  if (!ref) return fallback;
  const file = git('show', ref + ':' + workFile);
  if (file.status !== 0) {
    const tree = git('ls-tree', ref, '--', workFile);
    if (tree.status === 0 && !tree.stdout.trim()) return fallback;
    throw new Error('The published reading of open changes could not be read.');
  }
  try {
    const { revision, measured, entries } = JSON.parse(file.stdout);
    if (file.stdout.length > 1024 * 1024 || revision !== legacy.revision || measured !== legacy.measured ||
        !date.test(measured) || !Array.isArray(entries) || entries.length > maxPullRequests) throw new Error();
    const numbers = new Set();
    for (const entry of entries) {
      if (!Number.isSafeInteger(entry.number) || entry.number <= 0 || numbers.has(entry.number) ||
          typeof entry.heading !== 'string' || !plain.test(entry.heading) || !states.includes(entry.state) ||
          !Array.isArray(entry.names) || !entry.names.length || new Set(entry.names).size !== entry.names.length ||
          entry.names.some(name => typeof name !== 'string' || !pool.has(name))) throw new Error();
      numbers.add(entry.number);
    }
    if (union(entries).join('\n') !== legacy.names.join('\n')) throw new Error();
    return { ...fallback, entries: entries.map(entry => ({ ...entry, names: remaining(entry.names) }))
      .filter(entry => entry.names.length) };
  } catch {
    throw new Error('The published reading of open changes failed its checks.');
  }
}
