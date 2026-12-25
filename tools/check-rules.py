#!/usr/bin/env python3
"""One page request. Exit 0 if current, 1 for an update, 2 if unknown."""
import re
import sys
from datetime import date
from http.client import HTTPException
from pathlib import Path
from urllib.error import HTTPError
from urllib.parse import unquote
from urllib.request import HTTPRedirectHandler, Request, build_opener

URL = "https://magic.wizards.com/en/rules"


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise HTTPError(req.full_url, code, "unexpected redirect", headers, fp)


def fetch_page():
    request = Request(URL, headers={"User-Agent": "RulesChecker/1.0"})
    with build_opener(NoRedirect).open(request, timeout=20) as response:
        return response.read().decode("utf-8")


def compare(canon, page):
    # Read dates from the rules downloads, not page metadata or the copyright.
    stamps = re.findall(r"MagicCompRules[\s_-]*(\d{8})\.(?:txt|pdf|docx?)\b", unquote(page), re.I)
    try:
        latest = max(date(int(stamp[:4]), int(stamp[4:6]), int(stamp[6:])) for stamp in stamps)
        current = date.fromisoformat(canon)
    except ValueError:
        return 2, f"Cannot identify the rules edition at {URL}. Check the download links and RULES_REFERENCE.md."
    if latest > current:
        return 1, f"New Comprehensive Rules published {latest}. Majik uses {current}. Review {URL}."
    return 0, f"No newer rules found. Published {latest}, Majik {current}."


def check(fetch=fetch_page):
    try:
        reference = Path(__file__).resolve().parents[1] / "RULES_REFERENCE.md"
        match = re.search(r"Comprehensive Rules \(\*\*(\d{4}-\d\d-\d\d)\*\*\)", reference.read_text(encoding="utf-8"))
        if not match:
            return 2, "Cannot read the canonical date in RULES_REFERENCE.md."
        return compare(match[1], fetch())
    except (OSError, UnicodeError, HTTPException) as error:
        return 2, f"Cannot check {URL} against RULES_REFERENCE.md ({error})."


if __name__ == "__main__":
    status, message = check()
    print(message, file=sys.stderr if status == 2 else sys.stdout)
    sys.exit(status)
