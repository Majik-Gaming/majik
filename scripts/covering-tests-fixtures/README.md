# Fixtures of `scripts/covering-tests.py`

`python3 scripts/covering-tests.py --self-test` replays the original `fixtures.json` history and the individual fixtures in this directory (Majik-Gaming/majik#6171). Save new regressions as `<name>.json` with one fixture object per file. The filename must match its `name` and names must be unique across all fixtures.

- **A red head** (`logged`: the failures of the plan on #6171; `candidate`: a head whose next commit repaired a test): the
  diff of the head against its merge base, with the failing class and how the selection reaches it (`via`):
  `always` (an `@always` row), `path` (a path row), `none` (no row: the test is out of reach of a path and CI is the net,
  with the reason in `note`). The self-test fails when the selection stops reaching what the fixture says it reaches, and
  as a negative control it removes one class's path rows and expects the replay to fail.
- **A cost diff** (`budget`): a merged family, mechanism or tooling change. The seconds the table records for what it
  selects must stay under the budget (240 s).
- `paths` is `git diff --no-renames --name-only -z <base> <head> --`, sorted; `digest` is the SHA-256 of the sorted paths
  joined by NUL; `touched` is the classes of the changed test files at `<head>`. When the commits are in the clone the self-test
  recomputes all three from git and compares; when they are not (a shallow clone) it says so and replays the stored
  lists, so a test run never skips a fixture silently.

## A new miss

A head that went red in CI on a test the selection did not name:

1. `git fetch origin refs/pull/<N>/head`, then
   `python3 scripts/covering-tests-selftest.py --new-fixture <name> <N> <merge base> <failing head>`
   prints the entry. Save that entry as `scripts/covering-tests-fixtures/<name>.json`, then fill in `expect` (project, class, failing methods, `via`) and the CI run's number in `run`. Run the self-test to reproduce the missing selection row.
2. Add the narrowest reusable row to your branch's file in `tools/covering-tests/` (a path glob, the class, its seconds, the pull request as
   evidence), set `via` to `path`, and run the self-test again.
3. A test no path reaches stays `none` with the reason in `note`; do not add an unrelated test to `@always`.
