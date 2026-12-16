#!/bin/bash
# Prints the git tree id of src/ in the current worktree exactly as it is on disk: committed,
# staged, changed and untracked files alike (ignored ones left out). A fix session's run record
# (session-runs.jsonl in the worktree's git folder) and its self-review carry this id, and the
# runner compares it with `git rev-parse <pull request head>:src` (scripts/admin-feedback-runs.py):
# a run or a review counts only when it was of exactly the code that was pushed.
#
#   scripts/session-src-tree.sh
#
# The real index is never touched: a copy of it takes the files, so what the session has staged
# stays as it was. A file git is told to leave alone (skip-worktree: the package mirror's
# src/NuGet.config in a fix worktree) keeps what the index has, as it does in a commit.
set -euo pipefail

top="$(git rev-parse --show-toplevel)"
cd "$top"
index="$(git rev-parse --absolute-git-dir)/index"
copy="$(mktemp "${TMPDIR:-/tmp}/session-src-tree.XXXXXXXX")"
trap 'rm -f "$copy"' EXIT
# A worktree with no index yet (nothing ever added) starts from an empty one.
if [ -f "$index" ]; then cp "$index" "$copy"; else rm -f "$copy"; fi
if [ ! -d src ]; then
  echo "There is no src/ folder in $top." >&2
  exit 1
fi
GIT_INDEX_FILE="$copy" git add -A -- src
GIT_INDEX_FILE="$copy" git write-tree --prefix=src/
