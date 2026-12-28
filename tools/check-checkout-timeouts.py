#!/usr/bin/env python3
"""Keep checkout fetches bounded in every workflow."""
import pathlib
import re
import sys


CHECKOUT = re.compile(r"""['"]?actions/checkout@[^\s'"]+['"]?""", re.I)
RETRY_WORKFLOWS = {"ci.yml", "client-contract.yml"}


def checkout_retry_errors(name, text):
    if name not in RETRY_WORKFLOWS:
        return
    jobs = re.split(r"^  ([\w-]+):[ \t]*$", text.partition("\njobs:\n")[2], flags=re.M)
    for job, body in zip(jobs[1::2], jobs[2::2]):
        if name == "ci.yml" and job == "build-test":
            # This job checks out the summary scripts only after a failure.
            continue
        steps = [
            dict(re.findall(r"^(?:        )?([\w-]+):[ \t]*([^\n]*)", step, re.M))
            for step in re.split(r"^      - ", body, flags=re.M)[1:]
        ]
        index = 0
        while index < len(steps):
            first = steps[index]
            index += 1
            action = first.get("uses", "")
            if not CHECKOUT.fullmatch(action):
                continue
            step_id = first.get("id", "")
            retry = steps[index] if index < len(steps) else {}
            condition = f"${{{{ !cancelled() && steps.{step_id}.outcome == 'failure' }}}}"
            inputs = re.fullmatch(r"&([\w-]+)", first.get("with", ""))
            if (re.fullmatch(r"[\w-]+", step_id) and first.get("timeout-minutes") == "1"
                    and first.get("continue-on-error") == "true" and inputs
                    and retry.get("uses") == action and retry.get("if") == condition
                    and retry.get("with") == "*" + inputs[1] and "continue-on-error" not in retry):
                index += 1
            else:
                yield f"{name}: {job}/{step_id or 'checkout'} needs a one-minute first checkout and an immediate retry with the same inputs"


def checkout_timeout_errors(name, text):
    # Workflows in this repository use block mappings with two-space indents.
    if not re.search(r'''^[ \t]+(?:-[ \t]+)?uses:[ \t]+['"]?actions/checkout@''', text, re.M | re.I):
        return []
    env = re.search(r"^env:[ \t]*(?:#[^\n]*)?\n((?:[ \t#].*\n|\n)*)", text + "\n", re.M)
    settings = {"GIT_HTTP_LOW_SPEED_LIMIT": "1", "GIT_HTTP_LOW_SPEED_TIME": "60"}
    return [f"{name}: add {key}: '{value}' to workflow-level env"
            for key, value in settings.items()
            if not env or not re.search(
                rf'''^  {key}:[ \t]+(?:'{value}'|"{value}")[ \t]*(?:#.*)?$''', env[1], re.M)
            ] + list(checkout_retry_errors(name, text))

workflows = pathlib.Path(__file__).resolve().parents[1] / ".github" / "workflows"
errors = []
for path in sorted(workflows.glob("*.y*ml")):
    errors.extend(checkout_timeout_errors(path.name, path.read_text(encoding="utf-8")))
if errors:
    sys.exit("\n".join(errors))
