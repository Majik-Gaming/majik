#!/usr/bin/env python3
"""Keep checkout fetches bounded in every workflow."""
import pathlib
import re
import sys


def checkout_timeout_errors(name, text):
    # Workflows in this repository use block mappings with two-space indents.
    if not re.search(r'''^[ \t]+(?:-[ \t]+)?uses:[ \t]+['"]?actions/checkout@''', text, re.M | re.I):
        return []
    env = re.search(r"^env:[ \t]*(?:#[^\n]*)?\n((?:[ \t#].*\n|\n)*)", text + "\n", re.M)
    settings = {"GIT_HTTP_LOW_SPEED_LIMIT": "1", "GIT_HTTP_LOW_SPEED_TIME": "60"}
    return [f"{name}: add {key}: '{value}' to workflow-level env"
            for key, value in settings.items()
            if not env or not re.search(
                rf'''^  {key}:[ \t]+(?:'{value}'|"{value}")[ \t]*(?:#.*)?$''', env[1], re.M)]

workflows = pathlib.Path(__file__).resolve().parents[1] / ".github" / "workflows"
errors = []
for path in sorted(workflows.glob("*.y*ml")):
    errors.extend(checkout_timeout_errors(path.name, path.read_text(encoding="utf-8")))
if errors:
    sys.exit("\n".join(errors))
