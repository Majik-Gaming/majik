#!/usr/bin/env python3
"""Which jobs of .github/workflows/ci.yml this run needs (the `plan` job).

  ci-plan.py plan        write `suite`, `windows` and `queue_run` to GITHUB_OUTPUT
  ci-plan.py --self-test the two decisions on canned answers, the list of files
                         against what the Windows suite names, the cache keys,
                         and build-test's verdict (where bash and jq are present)

suite    "covered" for a push to main whose exact commit a merge_group run of ci.yml
         already passed: the suite is not repeated. "run" in every other case, also
         when GitHub cannot be read (an admin push or a revert outside the queue has
         no such run).
windows  whether the Windows test-slot legs run. Always in the merge queue and on a
         push that runs the suite; on a pull request only when a file the suite uses,
         or a job that defines or decides the legs, differs from the base.

Environment: GITHUB_EVENT_NAME, GITHUB_REF, GITHUB_SHA, GITHUB_REPOSITORY, GH_TOKEN,
and CI_PLAN_BASE (what a pull request's files are compared with; HEAD^1, main's tip
under its merge commit; a full commit id is fetched when the checkout lacks it).
"""
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys
import time

ROOT = pathlib.Path(__file__).resolve().parent.parent
CI = ".github/workflows/ci.yml"

# What `tools/test-slot.tests.ps1` runs or reads in this repository. --self-test fails
# when one of these scripts names a repository file that is not listed.
WINDOWS_FILES = (
    "tools/test-slot.tests.ps1",
    "tools/test-slot.ps1",
    "tools/test-slot.sh",
    "tools/test-slot-times.ps1",
    "tools/test-slot-compiler.ps1",
    "scripts/merge-rows.py",            # the suite runs its self-test, as --guards does,
    "scripts/generated-tables.tsv",     # which reads these
    "scripts/card_records.py",          # and, for its --worse case, this one
    ".gitattributes",
    "scripts/ci-shard.py",              # test-slot.sh --shard
    "scripts/ci-shards.json",
    "scripts/ci-plan.py",               # this decision
    "global.json",                      # the SDK the suite builds its stand-in with
)
# The blocks of ci.yml that define the legs and decide whether they run.
WINDOWS_JOBS = ("plan", "windows-slots")
SCANNED = WINDOWS_FILES[:5]
# Named by the wrapper or its suite in the text of a command, reason or message, never run by it.
NAMED_ONLY = (
    "tools/card-guards.sh",
    "tools/covering-tests.sh",
    "tools/focus-build.sh",
    "tools/full-check.sh",
    "tools/pr-refresh.tests.sh",
    "tools/pr-shepherd.tests.sh",
    "tools/release-cohort.sh",
)

# Waits for a queue run that has not finished: the queue merges when build-test
# passes, seconds before GitHub marks the run itself completed.
WAITS = 9
WAIT_SECONDS = 20
READ_SECONDS = 20     # one read of GitHub; a slower one counts as unreadable


def gh_api(path):
    done = subprocess.run(["gh", "api", path], capture_output=True, text=True, encoding="utf-8", check=True,
                          timeout=READ_SECONDS)
    return json.loads(done.stdout)


def queue_run(repo, sha, read=gh_api, sleep=time.sleep):
    """(url of the successful merge_group run of ci.yml for this commit or None, why)."""
    path = f"repos/{repo}/actions/workflows/ci.yml/runs?head_sha={sha}&event=merge_group&per_page=100"
    for attempt in range(WAITS + 1):
        try:
            runs = [r for r in read(path)["workflow_runs"]
                    if r["head_sha"] == sha and r["event"] == "merge_group"
                    and r["head_branch"].startswith("gh-readonly-queue/main/")]
            for run in runs:
                if run["status"] == "completed" and run["conclusion"] == "success":
                    return run["html_url"], "the merge queue passed this commit"
            unfinished = any(run["status"] != "completed" for run in runs)
        except (OSError, subprocess.SubprocessError, ValueError, KeyError, TypeError, AttributeError) as error:
            return None, f"the merge queue's runs could not be read ({type(error).__name__})"
        if not unfinished or attempt == WAITS:
            break
        sleep(WAIT_SECONDS)
    return None, "no successful merge_group run of ci.yml has this commit"


def job_blocks(ci_text):
    """{job id: its block} of a workflow."""
    jobs = ci_text.replace("\r\n", "\n").partition("\njobs:\n")[2]
    return dict(re.findall(r"^  ([\w-]+):\n((?:    .*\n|\n)+)", jobs, re.M))


def windows_reason(changed, base_ci, head_ci):
    """Why the Windows legs run for this change, or None."""
    listed = sorted(set(changed) & set(WINDOWS_FILES))
    if listed:
        return "changed: " + ", ".join(listed)
    before, after = job_blocks(base_ci), job_blocks(head_ci)
    moved = [j for j in WINDOWS_JOBS if j not in after or before.get(j) != after[j]]
    if moved:
        return f"the {', '.join(moved)} job of ci.yml changed"
    return None


def git(*args):
    return subprocess.run(["git", "-C", str(ROOT), *args], capture_output=True, text=True,
                          encoding="utf-8", check=True).stdout


def pull_request_windows(base):
    """(whether the Windows legs run, why); run when the change cannot be read."""
    try:
        if re.fullmatch(r"[0-9a-f]{40}", base) and subprocess.run(
                ["git", "-C", str(ROOT), "cat-file", "-e", base + "^{commit}"], capture_output=True).returncode:
            git("fetch", "--quiet", "--no-tags", "--depth=1", "origin", base)  # beyond the checkout's depth
        # --no-renames: a renamed file is named at its old path too.
        changed = git("diff", "--name-only", "--no-renames", base, "HEAD").splitlines()
        reason = windows_reason(changed, git("show", f"{base}:{CI}"), git("show", f"HEAD:{CI}"))
    except (OSError, subprocess.CalledProcessError) as error:
        return True, f"the change could not be read ({type(error).__name__})"
    return (True, reason) if reason else (False, "nothing the suite uses changed")


def plan(env, read=gh_api, sleep=time.sleep, windows=pull_request_windows):
    """{suite, windows, queue_run} and the reasons, in words."""
    event = env.get("GITHUB_EVENT_NAME", "")
    url = None
    notes = []
    if event == "push" and env.get("GITHUB_REF") == "refs/heads/main":
        url, why = queue_run(env["GITHUB_REPOSITORY"], env["GITHUB_SHA"], read, sleep)
        notes.append(f"Suite {'not repeated' if url else 'runs in full'}: {why}" + (f", {url}." if url else "."))
    if url:
        return {"suite": "covered", "windows": "false", "queue_run": url}, notes
    run = True
    if event == "pull_request":
        run, why = windows(env.get("CI_PLAN_BASE") or "HEAD^1")
        notes.append(f"Windows test-slot legs {'run' if run else 'skipped'}: {why}.")
    return {"suite": "run", "windows": "true" if run else "false", "queue_run": ""}, notes


def main_plan():
    outputs, notes = plan(os.environ)
    text = "".join(f"{key}={value}\n" for key, value in outputs.items())
    print(text + "\n".join(notes))
    if os.environ.get("GITHUB_OUTPUT"):
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as f:
            f.write(text)
    if os.environ.get("GITHUB_STEP_SUMMARY") and notes:
        with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as f:
            f.write("\n\n".join(notes) + "\n")


# ---- self-test --------------------------------------------------------------

def code_of(text):
    """A PowerShell or shell script without its comments."""
    text = re.sub(r"<#.*?#>", "", text, flags=re.S)
    return "\n".join(re.sub(r"(^|\s)#.*", "", line) for line in text.splitlines())


def named_files(text):
    """The repository files a script names: in its folder's neighbours or at the root."""
    found = set()
    for name in re.findall(r"[\w.-]*\.(?:ps1|psm1|sh|py|json|tsv|props|gitattributes)\b", code_of(text)):
        for folder in ("tools/", "scripts/", ""):
            if (ROOT / (folder + name)).is_file():
                found.add(folder + name)
                break
    return found


def unlisted(scripts):
    """Errors for {path: text}: a named repository file that is not in WINDOWS_FILES."""
    return [f"{path} names {name}, which is not in WINDOWS_FILES of scripts/ci-plan.py"
            for path, text in scripts.items() for name in sorted(named_files(text) - set(WINDOWS_FILES) - set(NAMED_ONLY))]


def cache_errors(ci_text):
    """main-caches saves, on a push that skips the suite, the keys the skipped jobs would."""
    jobs = job_blocks(ci_text)
    saved = {job for job, body in jobs.items() if "key: nuget-${{ github.job }}-" in body
             and re.search(r"uses: actions/cache@v\d+", body)}
    kept = set(re.findall(r"^          - cache: ([\w-]+)$", jobs.get("main-caches", ""), re.M))
    saved.discard("main-caches")
    return [] if saved and saved == kept else [
        f"ci.yml: main-caches keeps {sorted(kept)}, but the jobs save the caches of {sorted(saved)}"]


RESULTS = ("SCRIPT_RESULTS", "WINDOWS_RESULTS", "CORE_RESULTS", "API_RESULTS", "BOT_SERVER_RESULTS")


def verdict_errors(ci_text):
    """build-test's script, run on every way a job result can be wrong."""
    body = job_blocks(ci_text)["build-test"]
    step = re.search(r"^      - name: Every needed job passed\n(?:        .*\n)*?        run: \|\n((?:          .*\n|\n)+)",
                     body, re.M)
    if not step:
        return ["ci.yml: build-test has no 'Every needed job passed' script"]
    script = "\n".join(line[10:] for line in step.group(1).splitlines())

    # As many results as the script asks for: `ci-shard.py --self-test` checks
    # that number against the job matrix, so a new leg changes nothing here.
    asked = {name: int(count) for name, count in re.findall(r'all_passed "\$(\w+)" (\d+)', script)}

    def legs(count):
        return json.dumps({f"leg{n}": "success" for n in range(count)})

    good = {
        "PLAN": "success", "GATE": "success", "MAIN_CACHES": "skipped",
        "SCRIPTS": "success", "CORE": "success", "API": "success", "BOT": "success", "WINDOWS_SLOTS": "success",
        "SUITE": "run", "WINDOWS": "true", "EVENT": "pull_request", "REF": "refs/pull/1/merge",
        **{name: legs(asked.get(name, 0)) for name in RESULTS},
    }
    no_windows = {"WINDOWS": "false", "WINDOWS_SLOTS": "skipped", "WINDOWS_RESULTS": "{}"}
    covered = dict(no_windows, SUITE="covered", EVENT="push", REF="refs/heads/main", MAIN_CACHES="success",
                   SCRIPTS="skipped", CORE="skipped", API="skipped", BOT="skipped")
    accepted = [{}, {"EVENT": "merge_group"}, no_windows, covered]
    refused = [
        {"PLAN": "failure"}, {"SUITE": ""}, {"GATE": "skipped"}, {"GATE": "failure"},
        {"CORE": "skipped"}, {"API": "failure"}, {"BOT": "cancelled"}, {"SCRIPTS": "skipped"},
        {"WINDOWS_SLOTS": "skipped"}, {"WINDOWS_SLOTS": "failure"}, {"MAIN_CACHES": "failure"},
        *({name: legs(asked.get(name, 0) + more)} for name in RESULTS for more in (-1, 1)),
        dict(no_windows, EVENT="merge_group"), dict(no_windows, EVENT="push"),
        dict(no_windows, WINDOWS_SLOTS="failure"), dict(no_windows, CORE="skipped"),
        dict(covered, EVENT="pull_request"), dict(covered, EVENT="merge_group"),
        dict(covered, REF="refs/heads/other"), dict(covered, GATE="failure"),
        dict(covered, MAIN_CACHES="failure"), dict(covered, CORE="failure"),
    ]
    errors = []
    for cases, passes in ((accepted, True), (refused, False)):
        for case in cases:
            done = subprocess.run(["bash", "-eo", "pipefail", "-c", script], env={**os.environ, **good, **case},
                                  capture_output=True)
            if (done.returncode == 0) != passes:
                errors.append(f"build-test {'refused' if passes else 'accepted'} {case or 'a full green run'}")
    return errors


def self_test():
    errors = []

    def run(**fields):
        return dict({"head_sha": "s", "event": "merge_group", "head_branch": "gh-readonly-queue/main/pr-1-x",
                     "status": "completed", "conclusion": "success", "html_url": "u"}, **fields)

    def answers(*pages):
        pages = list(pages)

        def read(path):
            page = pages.pop(0) if len(pages) > 1 else pages[0]
            if isinstance(page, Exception):
                raise page
            return {"workflow_runs": page}
        return read

    push = {"GITHUB_EVENT_NAME": "push", "GITHUB_REF": "refs/heads/main", "GITHUB_SHA": "s",
            "GITHUB_REPOSITORY": "o/r"}
    failed = subprocess.CalledProcessError(1, "gh")
    for name, pages, suite in (
            ("a queue commit", [[run()]], "covered"),
            ("a queue run still finishing", [[run(status="in_progress", conclusion=None)], [run()]], "covered"),
            ("a queue run that never finishes", [[run(status="in_progress", conclusion=None)]], "run"),
            ("a commit that was not queued", [[]], "run"),
            ("a failed queue run", [[run(conclusion="failure")]], "run"),
            ("another commit's run", [[run(head_sha="t")]], "run"),
            ("another branch's queue", [[run(head_branch="gh-readonly-queue/other/pr-1-x")]], "run"),
            ("a pull request run", [[run(event="pull_request")]], "run"),
            ("an API failure", [failed], "run"),
            ("a read that takes too long", [subprocess.TimeoutExpired("gh", READ_SECONDS)], "run"),
            ("an answer without runs", [None], "run")):
        outputs, _ = plan(push, answers(*pages), lambda s: None)
        if outputs["suite"] != suite or (suite == "run") != (outputs["windows"] == "true"):
            errors.append(f"plan, {name}: {outputs}")

    def no_read(path):
        raise AssertionError("only a push to main reads the queue's runs")

    for event, ref, windows, expected in (
            ("merge_group", "refs/heads/gh-readonly-queue/main/pr-1-x", False, "true"),
            ("pull_request", "refs/pull/1/merge", False, "false"),
            ("pull_request", "refs/pull/1/merge", True, "true")):
        outputs, _ = plan({"GITHUB_EVENT_NAME": event, "GITHUB_REF": ref}, no_read,
                          windows=lambda base: (windows, "why"))
        if outputs != {"suite": "run", "windows": expected, "queue_run": ""}:
            errors.append(f"plan, {event} with windows {windows}: {outputs}")

    ci = (ROOT / CI).read_text(encoding="utf-8")
    other = ci.replace("\n  core-tests:\n    name:", "\n  core-tests:\n    # x\n    name:")
    legs = ci.replace("\n  windows-slots:\n", "\n  windows-slots:\n    # x\n")
    for name, changed, head, runs in (("no listed file", ["Majik.Core/A.cs", CI], other, False),
                                      ("a listed file", ["tools/test-slot.sh"], ci, True),
                                      ("the legs' job", [CI], legs, True)):
        if bool(windows_reason(changed, ci, head)) != runs:
            errors.append(f"windows, {name}: expected {runs}")
    generated = "Majik.Core/CardData/Defined/Generated/Card"
    if windows_reason([generated + ".cs"], ci, ci) != windows_reason([generated + ".def.json"], ci, ci):
        errors.append("windows: generated C# and packed definition changes must select the same legs")
    if other == ci or legs == ci:
        errors.append("the self-test's edits of ci.yml change nothing")
    if not pull_request_windows("no-such-commit")[0]:
        errors.append("windows: an unreadable change must run the legs")

    scripts = {path: (ROOT / path).read_text(encoding="utf-8") for path in SCANNED}
    errors += unlisted(scripts)
    if not unlisted({"tools/test-slot.sh": '. "$dir/catalog.sh"'}):
        errors.append("the check of the file list does not see a sourced file that is not listed")
    errors += [f"WINDOWS_FILES: {path} does not exist" for path in WINDOWS_FILES if not (ROOT / path).is_file()]
    errors += cache_errors(ci)
    # Windows' bash has no jq; the Linux script-suites leg has both.
    if os.name != "nt" and shutil.which("jq"):
        errors += verdict_errors(ci)
    else:
        print("ci-plan: build-test's verdict not run here (needs a Linux bash and jq)")
        if os.environ.get("GITHUB_ACTIONS") == "true" and os.name != "nt":
            errors.append("jq is missing on the runner")
    for error in errors:
        print(f"ci-plan: {error}", file=sys.stderr)
    if not errors:
        print("ci-plan: self-test passed")
    return 1 if errors else 0


if __name__ == "__main__":
    if sys.argv[1:] == ["plan"]:
        main_plan()
    elif sys.argv[1:] == ["--self-test"]:
        sys.exit(self_test())
    else:
        sys.exit(__doc__)
