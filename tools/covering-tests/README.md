# Rows of `tools/covering-tests.sh`

One new file for each branch, named for it: lower case, `[a-z0-9._-]`, ending `.tsv` (for example
`tooling-covering-rows-folder.tsv`). The columns and rules are those in the header of
[`../covering-tests.tsv`](../covering-tests.tsv), which takes no new rows. Two branches never add to the same
file, so a merge to `main` puts no other pull request in conflict. The files are read in any order; a row that
two files hold counts once.

Rows you added to the old table move here with `tools/covering-tests.sh --move-rows`.
