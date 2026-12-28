#!/usr/bin/env bash
set -euo pipefail

git diff --quiet HEAD && exit 0
prefix=automation/lower-ratchets/
open=$(gh api --paginate "repos/$GITHUB_REPOSITORY/pulls?state=open&base=main&per_page=100" \
    -q ".[] | select(.head.repo.full_name == .base.repo.full_name and (.head.ref | startswith(\"$prefix\"))) | .html_url")
if [[ -n $open ]]; then
    printf 'Ratchet maintenance is already open at %s\n' "$open"
    exit 0
fi

branch=$prefix$GITHUB_RUN_ID-$GITHUB_RUN_ATTEMPT
git -c user.name='github-actions[bot]' -c user.email='41898282+github-actions[bot]@users.noreply.github.com' \
    commit -sa -m 'Lower ratchet baselines from main'
gh auth setup-git
# The workflow ends a transfer that stands still (GIT_HTTP_LOW_SPEED_*): three tries.
git push origin "HEAD:refs/heads/$branch" || { sleep 5; git push origin "HEAD:refs/heads/$branch"; } ||
    { sleep 10; git push origin "HEAD:refs/heads/$branch"; }
gh pr create --repo "$GITHUB_REPOSITORY" --head "$branch" --base main --title 'Lower ratchet baselines from main' \
    --body 'Scheduled ratchet cleanup from main. Normal CI, review and the merge queue apply. Client impact: none.'
