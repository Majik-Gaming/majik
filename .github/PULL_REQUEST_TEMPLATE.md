<!-- Thanks for contributing to majik.core! -->

## Summary

<!-- What does this PR do? 1–3 bullets. -->

## Rule citations

<!-- For gameplay changes, cite the Comprehensive Rules sections this PR implements/fixes (e.g. Rule 702.20 Trample). For non-gameplay PRs, write "n/a". -->

## Coverage impact

<!-- Card PRs: run tools/catalog.sh on the base and head builds. Record both full SHAs and the before/after
     cards playable, rows, lines and relevant ranked units (id, rank and unlocks). List the changed families
     (git diff BASE HEAD -- Majik.Core/CardData/Catalog/Facts: one file per whole-line family) and the changed card
     records. Row, node and owner changes come from tools/catalog.sh on both revisions. Use the same revisions in review. -->

<!-- If this changes Majik.Core/CardData/Catalog/pins.tsv (a pool refresh or a change to how a printed line is cut: a keyword
     in OracleLines, LineText, RowNormaliser, NodeSplitter, AbilityCatalog.KindOf), say what changed in the cut: the rows and
     nodes that appeared, went or changed, from tools/catalog.sh on both revisions. Otherwise write "pins unchanged". -->

<!-- If this implements a card or mechanic, did you update `MODERN_COVERAGE.md`? -->

- [ ] Updated `MODERN_COVERAGE.md` (or n/a)
- [ ] Added/updated unit tests
- [ ] Touched the import pipeline / regenerated `modern-cards.json.gz` (or n/a)

## Test plan

<!-- How to verify. Paste failing-then-passing test output if useful. -->

## DCO

By submitting this PR, I certify that my commits include a `Signed-off-by:` trailer matching my real identity, per the [Developer Certificate of Origin](https://developercertificate.org/) and `CONTRIBUTING.md`.
