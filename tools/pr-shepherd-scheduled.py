"""The scheduled workflows of main, for tools/pr-shepherd.sh (which makes the GitHub calls).

With "-" for the workflow dir the repository is not checked out here (the client): its
scheduled workflows are those that have a completed scheduled run in the listing, none
of them asks for each red run (one that stays red is said once), events name the repository before the workflow, and a read is due
half an hour after the last one.

plan <state> <now> <workflow dir>
    Prints the one read that is due, if any: "list schedule", "list workflow_dispatch" or
    "logs <run id> <workflow>", at most one in DUE (ELSEWHERE_DUE) seconds; or, beside those,
    "list after <workflow>", at most one in AFTER_DUE seconds for each such workflow.
apply <state> <new state> <workflow dir> <repo> <what> <answer file or -> [<workflow>]
    Takes the answer of that read ("-": it failed) and prints one event a line:
    "SCHEDULED-RED <workflow> <run url>[ (...)]" and "SCHEDULED-OK <workflow> <run url>".

A workflow is red when its latest completed scheduled run on main failed and no newer run
started by hand on main passed. Before a red is said, a listing of the runs started by hand
is read (so one already made good is not said), then the run's log (so a failure to read
GitHub is named as that). Each red is said once, also across restarts. A workflow with the
line "# pr-shepherd: say every red run" is said again for each newer red scheduled run: its
reds are findings that differ from run to run (the nightly bot games), so one that is still
red may hold something new. A workflow with the line "# pr-shepherd: say its runs after CI"
(the slow-leg report, which GitHub starts after each CI run on main) has those runs
(event workflow_run) read too: they count as its scheduled ones. Once said, its newest
log is read again, to name each newly slow job and its recovery, by a call of its own at
most once an hour, so that the other workflows keep their turns.
"""
import json
import re
import sys
import zipfile
from pathlib import Path

DUE = 900
ELSEWHERE = '-'
ELSEWHERE_DUE = 1800
AFTER_DUE = 1800
FAILED = ('failure', 'timed_out', 'startup_failure')
SLOW_REPORT = 'ci-slow-legs.yml'
SLOW_DUE = 3600

# The gate's own words for an allow-list item it could not read (GateAllowListPolicy), and
# what any entry it could read and failed on starts with.
UNREADABLE = "could not read the item's state from GitHub"
OTHER_FAULT = re.compile(r'\b(NEW|STALE) (?!\()')
# What git, gh and curl print when GitHub does not answer. Looked for only just before the
# step's error, so that an answer that was retried earlier does not count.
NO_ANSWER = re.compile(r'HTTP (?:429|50[0-4])|API rate limit exceeded|secondary rate limit|'
                       r'error connecting to api\.github\.com|'
                       r'Could not resolve host: (?:api\.)?github\.com|returned error: (?:429|50[0-4])')


def read_state(path):
    state = {'last_call': 0, 'last_list': '', 'dispatch_at': 0, 'fails': 0, 'after': {},
             'scheduled': {}, 'green': {}, 'new': {}, 'reported': {},
             'slow_jobs': [], 'slow_read': 0, 'slow_read_at': 0}
    try:
        with open(path, encoding='utf-8') as f:
            state.update(json.load(f))
    except FileNotFoundError:
        pass
    except (OSError, ValueError, TypeError):
        print('pr-shepherd: the record of the scheduled runs is unreadable; starting it again', file=sys.stderr)
    return state


def write_state(path, state):
    temp = Path(str(path) + '.tmp')
    temp.write_text(json.dumps(state), encoding='utf-8')
    temp.replace(path)


def scheduled_workflows(folder):
    """The file names of the workflows whose "on:" holds "schedule"."""
    found = set()
    for path in Path(folder).glob('*.y*ml'):
        if not re.fullmatch(r'[A-Za-z0-9._-]+', path.name):
            continue
        inside, indent = False, None
        for line in path.read_text(encoding='utf-8', errors='replace').splitlines():
            if not line.strip() or line.lstrip().startswith('#'):
                continue
            depth = len(line) - len(line.lstrip())
            if depth == 0:
                inside, indent = bool(re.match(r'["\']?on["\']?:\s*(#.*)?$', line)), None
            elif inside:
                indent = indent or depth
                if depth == indent and re.match(r'\s*schedule:', line):
                    found.add(path.name)
    return found


def marked(folder, mark):
    """The workflows with the line "# pr-shepherd: <mark>"; none elsewhere, with no file to ask in."""
    if folder == ELSEWHERE:
        return set()
    return {path.name for path in Path(folder).glob('*.y*ml')
            if re.fullmatch(r'[A-Za-z0-9._-]+', path.name)
            and re.search(r'^# pr-shepherd: %s\s*$' % mark, path.read_text(encoding='utf-8', errors='replace'), re.M)}


def after_ci(folder):
    """The workflows whose runs after a CI run of main are read too."""
    return marked(folder, 'say its runs after CI') & scheduled_workflows(folder) if folder != ELSEWHERE else set()


def watched(state, folder):
    """The scheduled workflows: those of the folder, or those seen to have run elsewhere."""
    return set(state['scheduled']) if folder == ELSEWHERE else scheduled_workflows(folder)


def latest(state, workflow):
    """The newest scheduled run, or a newer passing run made by hand; else None."""
    run = state['scheduled'].get(workflow)
    hand = state['green'].get(workflow)
    if run and hand and hand['created'] > run['created']:
        return hand
    return run


def is_red(state, workflow):
    run = latest(state, workflow)
    return bool(run) and run['conclusion'] in FAILED


def candidates(state, workflows, folder):
    """Red workflows that have not been said, or have a newer red run that is to be said: one
    said as unreadable, or of a workflow that asks for each."""
    repeat = marked(folder, 'say every red run')
    found = []
    for workflow in sorted(workflows):
        if not is_red(state, workflow):
            continue
        said = state['reported'].get(workflow)
        if said is None or ((said['cause'] == 'unreadable' or workflow in repeat) and said['id'] != latest(state, workflow)['id']):
            found.append(workflow)
    return found


def slow_again(state, folder, now):
    """The said slow-leg report's newest run, when its log is due to be read: new, and an hour
    since the last. It may name a newly slow job, or hold none (a recovery)."""
    if folder == ELSEWHERE or SLOW_REPORT not in state['reported']:
        return None
    run = latest(state, SLOW_REPORT)
    if (not run or run['id'] in (state['slow_read'], state['reported'][SLOW_REPORT]['id'])
            or 0 <= now - state['slow_read_at'] < SLOW_DUE):
        return None
    return run


def plan(state_path, now, folder):
    state = read_state(state_path)
    now = int(now)
    workflows = watched(state, folder)
    for workflow in sorted(after_ci(folder), key=lambda w: state['after'].get(w, 0)):
        if not 0 <= now - state['after'].get(workflow, 0) < AFTER_DUE:
            state['after'][workflow] = now
            write_state(state_path, state)
            print('list after %s' % workflow)
            return
    again = slow_again(state, folder, now) if SLOW_REPORT in workflows else None
    if again:   # like the listing after CI, no turn of the other reads
        state['slow_read_at'] = now
        write_state(state_path, state)
        print('logs %d %s' % (again['id'], SLOW_REPORT))
        return
    due = ELSEWHERE_DUE if folder == ELSEWHERE else DUE
    if not (workflows or folder == ELSEWHERE) or 0 <= now - state['last_call'] < due:
        return
    waiting = candidates(state, workflows, folder)
    confirmed = [w for w in waiting if w in state['new'] and state['dispatch_at'] > state['new'][w]['at']]
    if confirmed:
        run = state['scheduled'][confirmed[0]]
        what = 'logs %d %s' % (run['id'], confirmed[0])
    elif waiting or (state['last_list'] == 'schedule'
                     and any(is_red(state, w) for w in workflows if w in state['reported'])):
        what = 'list workflow_dispatch'
    else:
        what = 'list schedule'
    # Before the read: one that is refused or killed is not made again at once.
    state['last_call'] = now
    write_state(state_path, state)
    print(what)


def runs_of(answer, repo, event):
    """(workflow, run) of the completed runs of main in a listing, checked."""
    with open(answer, encoding='utf-8') as f:
        runs = json.load(f)['workflow_runs']
    url = re.compile(r'https://github\.com/%s/actions/runs/[0-9]+' % re.escape(repo))
    for run in runs:
        workflow = str(run.get('path', '')).split('@')[0].rpartition('/')[2]
        if (run.get('head_branch') != 'main' or run.get('event') != event or run.get('status') != 'completed'
                or not url.fullmatch(str(run.get('html_url')))):
            continue
        yield workflow, {'id': int(run['id']), 'created': str(run['created_at']),
                         'conclusion': str(run['conclusion']), 'url': run['html_url']}


def job_logs(answer):
    try:
        with zipfile.ZipFile(answer) as archive:
            # The root files are the whole log of each job.
            return [archive.read(n).decode('utf-8', 'replace') for n in archive.namelist() if '/' not in n]
    except Exception:  # A damaged log must not suppress the red event.
        return []

def unreadable(jobs):
    """True when every failure was caused by an unreadable GitHub answer."""
    failed = [j.splitlines() for j in jobs if '##[error]' in j]
    if not failed:
        return None
    for lines in failed:
        text = '\n'.join(lines)
        if UNREADABLE in text and not OTHER_FAULT.search(text):
            continue
        end = next(i for i, line in enumerate(lines) if '##[error]' in line)
        if not NO_ANSWER.search('\n'.join(lines[max(0, end - 10):end + 1])):
            return False
    return True


def slow_jobs(logs):
    """Read a finished report with both tables; an incomplete log cannot clear a job."""
    timestamp = re.compile(r'^\d{4}-\d\d-\d\dT\S+\s+')
    row = re.compile(r'\| (.+?) \| (\d+) min \| (\d+)m(\d\d)s \| ([^|]+) \| \[\d+\]\([^)]+\) \|')
    for log in logs:
        queue = branches = False
        found = {}
        for line in log.splitlines():
            line = timestamp.sub('', line).strip()
            if line.startswith('Slowest green run of each leg among the last '):
                queue = True
            elif line.startswith('Legs over 70% on ') and queue:
                branches = True
            elif line.startswith('Legs over 70% of their limit:') and branches:
                return found
            else:
                match = row.fullmatch(line) if queue else None
                if not match:
                    continue
                name, limit, minutes, seconds, value = match.groups()
                elapsed = 60 * int(minutes) + int(seconds)
                if int(limit) == 0 or (not branches and '**over 70%**' not in value):
                    continue
                share = 100 * elapsed / (60 * int(limit))
                # One event per name. Report whichever table saw the longer run.
                if name not in found or share > found[name][0]:
                    found[name] = (share, f'{minutes}m{seconds}s of {limit} min ({share:.0f}%)')
    return None


def apply(state_path, new_path, folder, repo, what, answer, workflow=None):
    state = read_state(state_path)
    now = state['last_call']
    listed = False
    if what == 'after':
        now = state['after'][workflow]
    if what in ('schedule', 'workflow_dispatch', 'after'):
        try:
            runs = list(runs_of(answer, repo, 'workflow_run' if what == 'after' else what))
            listed = True
        except (OSError, ValueError, KeyError, TypeError, AttributeError):
            state['fails'] += 1
    if listed:
        state['fails'] = 0
        if what != 'after':   # does not take a turn between the other two listings
            state['last_list'] = what
        if what == 'workflow_dispatch':
            state['dispatch_at'] = now
        for name, run in runs:
            if what != 'workflow_dispatch':
                # A run that was cancelled or skipped says nothing either way.
                if run['conclusion'] not in FAILED + ('success',):
                    continue
                table = state['scheduled']
            elif run['conclusion'] == 'success':
                table = state['green']
            else:
                continue
            kept = table.get(name)
            if kept is None or run['created'] >= kept['created']:
                table[name] = run
    workflows = watched(state, folder)
    for table in ('new', 'reported'):
        state[table] = {w: v for w, v in state[table].items() if w in workflows}
    named = repo + ' ' if folder == ELSEWHERE else ''
    slow_report = folder != ELSEWHERE and workflow == SLOW_REPORT
    if what == 'logs' and (workflow in candidates(state, workflows, folder)
                           or slow_report and workflow in state['reported'] and is_red(state, workflow)):
        run = latest(state, workflow)
        logs = job_logs(answer) if answer != '-' else []
        only = unreadable(logs)
        said = state['reported'].get(workflow)
        cause = 'unreadable' if only else 'failed'
        slow = slow_jobs(logs) if slow_report and not only else None
        if slow:
            for name in sorted(slow.keys() - set(state['slow_jobs'])):
                print('SCHEDULED-RED %s %s (%s over 70%%: %s)' % (workflow, run['url'], name, slow[name][1]))
        elif not (said and (only and said['cause'] == 'unreadable'
                            or slow_report and cause == said['cause'])):
            note = {True: ' (GitHub could not be read: re-run it, no item)', None: ' (log not read)', False: ''}[only]
            print('SCHEDULED-RED %s%s %s%s' % (named, workflow, run['url'], note))
        if slow is not None:
            state['slow_jobs'] = sorted(slow)
        state['reported'][workflow] = {'id': run['id'], 'cause': cause, 'url': run['url']}
    if what == 'logs' and slow_report and SLOW_REPORT in state['reported']:
        run = latest(state, SLOW_REPORT)
        state['slow_read'], state['slow_read_at'] = run['id'], max(now, state['slow_read_at'])
        # A preview can succeed even while the report still names slow jobs.
        # Confirm an empty report before allowing those jobs to wake again.
        if run['conclusion'] == 'success' and answer != '-' and slow_jobs(job_logs(answer)) == {}:
            print('SCHEDULED-OK %s %s' % (SLOW_REPORT, run['url']))
            del state['reported'][SLOW_REPORT]
            state['slow_jobs'] = []
    for name in sorted(state['reported']):
        if name == SLOW_REPORT and folder != ELSEWHERE:
            continue
        run = latest(state, name)
        if run and run['conclusion'] == 'success':
            print('SCHEDULED-OK %s%s %s' % (named, name, run['url']))
            del state['reported'][name]
    waiting = candidates(state, workflows, folder)
    state['new'] = {w: state['new'][w] if w in state['new'] and state['new'][w]['id'] == state['scheduled'][w]['id']
                    else {'id': state['scheduled'][w]['id'], 'at': now} for w in waiting}
    write_state(new_path, state)
    if state['fails'] >= 3:
        print('UNREAD')


if __name__ == '__main__':
    sys.stdout.reconfigure(newline='\n')
    {'plan': plan, 'apply': apply}[sys.argv[1]](*sys.argv[2:])
