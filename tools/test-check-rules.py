"""Offline fixtures for the block-start edition check."""
import importlib.util
import unittest
from pathlib import Path
from unittest.mock import Mock

spec = importlib.util.spec_from_file_location("check", Path(__file__).with_name("check-rules.py"))
check = importlib.util.module_from_spec(spec)
spec.loader.exec_module(check)


class RulesPageTests(unittest.TestCase):
    def test_current_and_older(self):
        for date in ("20261106", "20251114"):
            self.assertEqual(check.compare("2026-11-06", f'<a href="MagicCompRules {date}.txt">')[0], 0)

    def test_newest_rules_file_wins_over_copyright_and_page_dates(self):
        page = "2099-12-31 MagicCompRules%2020261106.txt MagicCompRules%2020270110.pdf"
        code, message = check.compare("2026-11-06", page)
        self.assertEqual(code, 1)
        self.assertIn("2027-01-10", message)
        self.assertIn("2026-11-06", message)

    def test_format_change_or_bad_date_is_not_current(self):
        for page in ("copyright 2028", "MagicCompRules 20262255.txt"):
            self.assertEqual(check.compare("2026-11-06", page)[0], 2)

    def test_one_request_even_on_failure(self):
        fetch = Mock(side_effect=TimeoutError("timed out"))
        code, message = check.check(fetch)
        self.assertEqual(code, 2)
        self.assertIn("timed out", message)
        fetch.assert_called_once()


if __name__ == "__main__":
    unittest.main()
