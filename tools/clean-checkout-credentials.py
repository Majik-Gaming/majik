#!/usr/bin/env python3
"""Remove checkout credentials that an interrupted fetch left in runner temp."""
import os
from pathlib import Path
import subprocess
import sys


def remove_unused_credentials(repositories):
    if not repositories:
        sys.exit("Pass each checked-out repository to preserve its active credentials.")
    used = set()
    for repo in repositories:
        # Read include paths without loading or printing the credentials.
        config = Path(repo) / ".git" / "config"
        if not config.is_file():
            sys.exit(f"Cannot read checkout config: {config}")
        result = subprocess.run(
            ["git", "config", "--file", str(config), "--get-regexp", r"^includeif\.gitdir:.*\.path$"],
            stdout=subprocess.PIPE, text=True, encoding="utf-8",
        )
        if result.returncode != 1:  # git config returns 1 when no keys matched.
            result.check_returncode()
        used.update(Path(line.split(" ", 1)[1]).name for line in result.stdout.splitlines())

    for path in Path(os.environ["RUNNER_TEMP"]).glob("git-credentials-*.config"):
        if path.name not in used:
            path.unlink(missing_ok=True)


if __name__ == "__main__":
    remove_unused_credentials(sys.argv[1:])
