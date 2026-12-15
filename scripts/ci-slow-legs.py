#!/usr/bin/env python3
"""Which green legs of CI on main run over 70% of their time limit (#6111).

  ci-slow-legs.py report [--repo OWNER/NAME] [--runs N] [--issue] [--dry-run]
      reads the last N (5) green CI runs on main, finds each leg's slowest
      time against its limit (from .github/workflows/ci.yml) and prints a
      Markdown table. With --issue it keeps ONE rolling item: created or
      reopened and updated while a leg is over 70%, closed when none is.
      The report exits 1 when a leg is over 70%. --dry-run only prints the report.
  ci-slow-legs.py --self-test
      the limits read from ci.yml, the table and the item's life, on canned data.

A passing leg should stay under 70% of its timeout-minutes; a leg near its limit is
cancelled when runners are busy, with no test failed (#6111, #6058). Pull requests
are never failed by this: it runs from .github/workflows/ci-slow-legs.yml after a
green CI run on main, and on request.
"""
import datetime
import json
import pathlib
import re
import subprocess
import sys
from unittest.mock import patch

ROOT = pathlib.Path(__file__).resolve().parent.parent
THRESHOLD = 0.70
TITLE = "CI: legs over 70% of their time limit on main"
ISSUE_LABEL = "ci-slow-legs"


def leg_limits(ci_text):
    """{job id: limit in minutes, or {leg: limit}} for every job of ci.yml that has a limit."""
    limits = {}
    for job, body in re.findall(r"^  ([\w-]+):\n((?:    .*\n|\n)+)", ci_text, re.M):
        found = re.search(r"^    timeout-minutes: (.+)$", body, re.M)
        if not found:
            continue
        value = found.group(1).strip()
        if value.isdigit():
            limits[job] = int(value)
        elif "matrix.limit" in value:
            limits[job] = {leg: int(n) for leg, n in re.findall(r"- leg: ([\w-]+)\n\s+limit: (\d+)", body)}
    return limits


def limit_of(limits, job_name):
    """The time limit of a job as the API names it ("core-tests (engine)"), or None."""
    job, _, rest = job_name.partition(" (")
    value = limits.get(job)
    if isinstance(value, dict):
        return value.get(rest.rstrip(")"))
    return value


def seconds_between(started, completed):
    parse = lambda text: datetime.datetime.fromisoformat(text.replace("Z", "+00:00"))
    return (parse(completed) - parse(started)).total_seconds()


def slowest(runs, limits):
    """{job name: (limit minutes, seconds, run id)} of each leg's slowest green job.
    `runs` is [(run id, jobs)] with the jobs as the API gives them."""
    worst = {}
    for run_id, jobs in runs:
        for job in jobs:
            limit = limit_of(limits, job["name"])
            if job.get("conclusion") != "success" or not limit or not job.get("started_at") or not job.get("completed_at"):
                continue
            took = seconds_between(job["started_at"], job["completed_at"])
            if job["name"] not in worst or took > worst[job["name"]][1]:
                worst[job["name"]] = (limit, took, run_id)
    return worst


def clock(seconds):
    return f"{int(seconds // 60)}m{int(seconds % 60):02d}s"


def table(worst, repo, runs_read):
    """(Markdown, [the legs over the threshold])."""
    over = sorted(n for n, (limit, took, _) in worst.items() if took > THRESHOLD * limit * 60)
    lines = [f"Slowest green run of each leg among the last {runs_read} green CI runs on main, against its `timeout-minutes`.", "",
             "| Leg | Limit | Slowest | Share | Run |", "| --- | ---: | ---: | ---: | --- |"]
    for name in sorted(worst, key=lambda n: -worst[n][1] / (worst[n][0] * 60)):
        limit, took, run_id = worst[name]
        share = 100 * took / (limit * 60)
        flag = " **over 70%**" if name in over else ""
        lines.append(f"| {name} | {limit} min | {clock(took)} | {share:.0f}%{flag} | [{run_id}](https://github.com/{repo}/actions/runs/{run_id}) |")
    return "\n".join(lines), over


def issue_action(existing, over):
    """What to do with the rolling item: (action, number). `existing` is None or
    (number, state) of the item with the dedicated label, open or closed."""
    if over:
        if existing is None:
            return "create", None
        return ("reopen" if existing[1] == "closed" else "update"), existing[0]
    if existing is not None and existing[1] == "open":
        return "close", existing[0]
    return "none", None


def issue_body(markdown, over):
    if not over:
        return f"All reported CI legs on main are within 70% of their time limits.\n\n{markdown}"
    return (f"{len(over)} leg(s) of CI on main took more than 70% of their `timeout-minutes` on a green run: "
            "a leg that near its limit is cancelled when runners are busy, with no test failed, and drops a "
            "pull request from the merge queue (#6111). Split the leg in `scripts/ci-shards.json` "
            "(`scripts/ci-shard.py`) or speed it up, so its slowest run is under 70% of the limit.\n\n"
            f"{markdown}\n\n"
            "Kept by `.github/workflows/ci-slow-legs.yml`; this item is closed automatically when no leg is over 70%. "
            "Pull requests are not failed by it.")


def gh(*args):
    done = subprocess.run(["gh", *args], capture_output=True, text=True)
    if done.returncode:
        sys.exit(f"gh {' '.join(args[:2])} failed: {done.stderr.strip()[:300]}")
    return done.stdout


def sync_issue(repo, markdown, over, dry_run):
    path = f"repos/{repo}/issues"
    # The repository issue list can see a newly created issue immediately. The
    # search index can lag behind a write even when workflow jobs are serialized.
    found = json.loads(gh("api", f"{path}?state=all&labels={ISSUE_LABEL}&per_page=100"))
    existing = min((i for i in found if "pull_request" not in i), key=lambda i: i["number"], default=None)
    action, number = issue_action((existing["number"], existing["state"]) if existing else None, over)
    print(f"Rolling item: {action}{'' if number is None else f' #{number}'}{' (dry run: nothing written)' if dry_run else ''}.")
    if dry_run or action == "none":
        return

    body = issue_body(markdown, over)
    if action == "create":
        gh("label", "create", ISSUE_LABEL, "-R", repo, "--force", "--color", "ededed",
           "--description", "Tracks the CI slow-leg report")
        print(json.loads(gh("api", "--method", "POST", path, "-f", f"title={TITLE}", "-f", f"body={body}",
                            "-f", f"labels[]={ISSUE_LABEL}"))["html_url"])
    else:
        # Reopen or close with the corresponding report in the same write.
        state = "closed" if action == "close" else "open"
        gh("api", "--method", "PATCH", f"{path}/{number}", "-f", f"state={state}", "-f", f"body={body}")


def report(repo, runs_wanted, issue, dry_run):
    limits = leg_limits((ROOT / ".github" / "workflows" / "ci.yml").read_text(encoding="utf-8"))
    listing = json.loads(gh("api", f"repos/{repo}/actions/workflows/ci.yml/runs?branch=main&event=push&status=success&per_page={runs_wanted}"))
    runs = []
    for run in listing["workflow_runs"][:runs_wanted]:
        runs.append((run["id"], json.loads(gh("api", f"repos/{repo}/actions/runs/{run['id']}/jobs?per_page=100"))["jobs"]))
    if not runs:
        print("No green CI run on main to read.")
        return 0
    markdown, over = table(slowest(runs, limits), repo, len(runs))
    print(markdown)
    print()
    print(f"Legs over 70% of their limit: {', '.join(over) if over else 'none'}.")
    if issue:
        sync_issue(repo, markdown, over, dry_run)
    return int(bool(over) and not dry_run)


def self_test():
    errors = []
    ci = (ROOT / ".github" / "workflows" / "ci.yml").read_text(encoding="utf-8")
    limits = leg_limits(ci)
    for name, wanted in (("core-tests (engine)", None), ("api-tests (rest)", None), ("bot-server-gate (tests)", None),
                         ("bot-server-gate (guards-core)", None), ("build-test", None)):
        if not limit_of(limits, name):
            errors.append(f"no time limit read for {name}")
    if limit_of(limits, "bot-server-gate (no-such-leg)") is not None:
        errors.append("a leg that is not in ci.yml has a limit")
    if limit_of(limits, "core-tests (engine)") != limit_of(limits, "core-tests (card-data)"):
        errors.append("legs of one job differ in limit")

    canned = "jobs:\n  a:\n    timeout-minutes: 10\n    steps: []\n  b:\n    timeout-minutes: ${{ matrix.limit }}\n    matrix:\n      include:\n        - leg: x\n          limit: 5\n        - leg: y\n          limit: 20\n"
    small = leg_limits(canned)
    if (limit_of(small, "a (s)"), limit_of(small, "b (x)"), limit_of(small, "b (y)")) != (10, 5, 20):
        errors.append(f"canned limits read as {small}")

    def job(name, minutes, seconds, conclusion="success"):
        start = datetime.datetime(2026, 12, 15, 10, 0, 0, tzinfo=datetime.timezone.utc)
        end = start + datetime.timedelta(minutes=minutes, seconds=seconds)
        return {"name": name, "conclusion": conclusion, "started_at": start.isoformat(), "completed_at": end.isoformat()}

    runs = [(1, [job("a (s)", 6, 0), job("b (x)", 3, 20), job("b (y)", 19, 0, "cancelled")]),
            (2, [job("a (s)", 7, 1), job("b (x)", 3, 29), job("b (y)", 10, 0)])]
    worst = slowest(runs, small)
    if worst["a (s)"][1:] != (421.0, 2) or worst["b (x)"][1:] != (209.0, 2) or worst["b (y)"][1:] != (600.0, 2):
        errors.append(f"slowest read as {worst}")
    markdown, over = table(worst, "o/r", 2)
    if over != ["a (s)"]:  # 421 s of 600 is 70.2%; 209 s of 300 is 69.7%; 10 of 20 min is 50%
        errors.append(f"legs over 70%: {over}, wanted only a (s)")
    if "**over 70%**" not in markdown or markdown.count("over 70%") != 1:
        errors.append("the table does not flag exactly the one leg")
    if not table(slowest([(3, [job("a (s)", 7, 0)])], small), "o/r", 1)[1] == []:
        errors.append("exactly 70% is not over")

    for existing, flagged, wanted in ((None, ["a"], ("create", None)), ((7, "open"), ["a"], ("update", 7)),
                                      ((7, "closed"), ["a"], ("reopen", 7)), ((7, "open"), [], ("close", 7)),
                                      ((7, "closed"), [], ("none", None)), (None, [], ("none", None))):
        if issue_action(existing, flagged) != wanted:
            errors.append(f"issue_action({existing}, {flagged}) = {issue_action(existing, flagged)}, wanted {wanted}")
        found = [] if existing is None else [{"number": existing[0], "state": existing[1]}]
        with patch(__name__ + ".gh", side_effect=[json.dumps(found), "", '{"html_url":"https://example.com/7"}']) as mock_gh, patch("builtins.print"):
            sync_issue("o/r", markdown, flagged, dry_run=False)
            calls = [call.args for call in mock_gh.call_args_list[1:]]
        action, number = wanted
        if action == "none" and calls:
            errors.append(f"the report wrote an issue when action was {action}")
        if action == "create" and (len(calls) != 2 or calls[1][:4] != ("api", "--method", "POST", "repos/o/r/issues")
                                   or f"labels[]={ISSUE_LABEL}" not in calls[1]):
            errors.append("the report did not create a labeled issue")
        if action in ("update", "reopen", "close"):
            state = "closed" if action == "close" else "open"
            if len(calls) != 1 or calls[0][:6] != ("api", "--method", "PATCH", f"repos/o/r/issues/{number}", "-f", f"state={state}"):
                errors.append(f"the report did not {action} the existing issue")
    print("\n".join(errors) if errors else "ci-slow-legs: limits, table and rolling item ok")
    return 1 if errors else 0


if __name__ == "__main__":
    args = sys.argv[1:]
    if args == ["--self-test"]:
        sys.exit(self_test())
    if args and args[0] == "report":
        repo, runs_wanted, i = "Majik-Gaming/majik", 5, 1
        while i < len(args) and args[i] in ("--repo", "--runs"):
            if args[i] == "--repo":
                repo = args[i + 1]
            else:
                runs_wanted = int(args[i + 1])
            i += 2
        flags = set(args[i:])
        if not 1 <= runs_wanted <= 100 or flags - {"--issue", "--dry-run"}:
            print(__doc__)
            sys.exit(2)
        sys.exit(report(repo, runs_wanted, "--issue" in flags, "--dry-run" in flags))
    print(__doc__)
    sys.exit(2)
