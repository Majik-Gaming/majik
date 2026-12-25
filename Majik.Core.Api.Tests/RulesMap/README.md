# Comprehensive Rules map (#5370)

The rules map says, for each rule of the [canonical Comprehensive Rules](../../RULES_REFERENCE.md) that governs play, which engine
types cite it, whether a real-game test cites it too, and which board item owns the gap. It exists so that a
mechanism gap is visible before many cards are proved on top of it. The rules text is not redistributed:
this folder holds rule numbers only.

| File | Written by | Says |
| --- | --- | --- |
| `rule-numbers.txt` | `extract-rule-numbers.py` (once per edition of the rules) | the rules of the map: sections 1 to 9, rules and lettered subrules, as numbers |
| `rule-owners.tsv` | by hand | rule (or section, or range) and the board item that owns the gap |
| `artifacts/rules-map/rules-map.tsv` | `tools/rules-map.sh` | one row per rule with its status, mechanisms and owner |
| `artifacts/rules-map/changes.tsv` | `tools/rules-map.sh` | changed rows with their previous and current values |

## Level

One row for every number of `rule-numbers.txt`: each rule (`704.5`) and each lettered subrule (`704.5j`), including
two-letter suffixes like `704.5aa`. The code cites at the letter (most rules that engine types cite are lettered), so the row is the lettered rule; the parent row is the rule's own text. A citation of `704.5` does
not credit `704.5j`, and the reverse. A section head (`704.`) is no rule and has no row.

## Status, derived from the code

A citation is `CR 704.5j`, `Rule 704.5j`, `rule 704.5j`, `SBA 704.5j` or `§704.5j` in any comment, string or doc
comment, a list after one marker (`CR 704.5, 704.6`, `CR 603.6a and 603.6b`), `a/b` and `a-c` for letters, and
a test name such as `Rule613_8a_...`. Files scanned: `Majik.Core`, `Majik.Core.Api`, `Majik.Bot` and the three
test projects `Majik.Core.Tests`, `Majik.Core.Api.Tests`, `Majik.Bot.Tests`.

| Status | Means |
| --- | --- |
| `proved in a game` | an engine type cites it and a real-game test cites it |
| `implemented` | an engine type cites it; no real-game test does |
| `tested only` | a real-game test cites it; no engine type does |
| `cited elsewhere` | only card definitions, the bot or a test that plays no game cite it |
| `not started` | nothing cites it |

* An **engine type** is the outermost type of a file of `Majik.Core` or `Majik.Core.Api`, except a card's own
  factory (`Majik.Core/CardData/Factories`, which is a card definition: it makes a rule `cited elsewhere`, not
  `implemented`). The binders, templates and keyword types are engine types.
* A **real-game test** is a test file (it holds a `[Fact]` or `[Theory]`) of `Majik.Core.Api.Tests` (real games
  through the facade) or of another test project that builds a game with `TestGame`, `GameBuilder` or
  `GameFacade`.
* `mechanism` names the (at most three) engine types with the most lines citing the rule, then `...` when
  more cite it. It is the types that cite, in order of weight, not a judgement of which one implements.
* `owner` is the board item of `rule-owners.tsv`, shown only while the rule is not `proved in a game`.

## What "cited" does and does not prove

A citation is a claim made in a comment, by whoever wrote the code or the test. It does not prove that the type
implements the rule, nor all of it (a type that cites `704.5` may do one case), nor that the test checks the rule
(a test file cites a rule in a comment and the game it plays may exercise it in passing). It does not see a rule that
is implemented and never cited. A valid number may still refer to the wrong subject. The guard checks
that every section or rule cited exists, including the endpoints of ranges. An implicit range skips
the unused letters l and o. A section citation gives no credit to its children. The map shows where nobody has even claimed to look: `not started`
in a rule that governs play is the first sign of a gap, `implemented` is a mechanism with no game that cites its
rule, `proved in a game` is the best this method can see. It is the table to read before building on a rule,
and a reason to open an item, not a verdict.

## Low churn

Rows are by rule, not by file or line, and carry no count and no line number. A pull request changes a row only
when its status, its (top three) mechanism types or its owner changes: citing an already-cited rule from a type
that is cited already changes nothing, and a new citation of a not started rule changes that one row.

## Commands

```bash
tools/rules-map.sh                          # write the map, print the totals by section
tools/rules-map.sh --changes                # also print the changed rules
tools/rules-map.sh --inventory FILE         # also write who cites what, and the numbers that are no rule
python Majik.Core.Api.Tests/RulesMap/extract-rule-numbers.py <path to the rules text> [--check]
```

`RulesMapGuardTests` builds the map from source and checks the hand-kept inputs. It fails on an invalid citation
or `rule-owners.tsv` entry. The map is generated on demand and stored outside version control.

Set `MAJIK_RULES_MAP_EVIDENCE` to write both TSVs to a chosen directory. The comparison uses the merge base
with `origin/main` locally and `HEAD^1` in CI. Each side uses its own rule list and owners. Set
`MAJIK_RATCHET_BASE=none` to build from a source archive and skip the comparison.

An API guard leg of CI publishes changed rows in its summary and in one **Rules map** annotation. A status
drop or a rule removed from the list appears first as `LOST` and makes the annotation a warning.
Reviewers account for each loss in the verdict. The warning leaves the test result unchanged.

Adding an owner: a row `rules<TAB>#item<TAB>note`. `704.5` names that rule and all its lettered subrules, `612`
the whole of section 612, `704.5a-704.5c` a range of the list.
