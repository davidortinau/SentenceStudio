#!/bin/bash
# Puts screenshots on the repository's `evidence` branch and prints Markdown that shows them, for
# a pull request's "## Evidence" section (docs/quality-gates.md, evidence on UI pull requests).
#
#   scripts/pr-evidence.sh add <issue-number> <image>...
#
# Each image is scaled to at most 1400 pixels on its long side and saved as JPEG (sips, on a Mac;
# copied as it is elsewhere), as issue-<n>/<time>-<name>.jpg on `evidence`, a branch that shares
# no history with main, so main stays small. The links name the commit, so they never change.
#
# The repository is public and nothing pushed there can be taken back: only screenshots of a
# session stack or a simulator with test accounts, never the Captain's phone or production.
set -euo pipefail

[ "${1:-}" = add ] && [ $# -ge 3 ] || { echo "usage: $0 add <issue-number> <image>..." >&2; exit 64; }
ISSUE="$2"; shift 2
case "$ISSUE" in ''|*[!0-9]*) echo "STOP: the issue number must be digits." >&2; exit 64 ;; esac
for image in "$@"; do [ -f "$image" ] || { echo "STOP: no file $image" >&2; exit 66; }; done

ROOT="$(git rev-parse --show-toplevel)"
URL="$(git -C "$ROOT" config --get remote.origin.url)"
SLUG="$(printf '%s' "$URL" | sed -E 's#^(https://([^@/]+@)?github\.com/|git@github\.com:)##; s#\.git$##')"
BRANCH="${PR_EVIDENCE_BRANCH:-evidence}"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/pr-evidence.XXXXXX")"
TREE="$WORK/tree"
cleanup() { git -C "$ROOT" worktree remove --force "$TREE" >/dev/null 2>&1 || true; rm -rf "$WORK"; }
trap cleanup EXIT

stamp="$(date -u +%Y%m%dT%H%M%SZ)"
names=()
n=0
for image in "$@"; do
  n=$((n + 1))
  base="$(basename "$image")"; base="${base%.*}"
  names+=("issue-$ISSUE/$stamp-$n-$(printf '%s' "$base" | tr -c 'A-Za-z0-9._-' '-').jpg")
done

# Every step must work; a failure ends the attempt (it runs as an `if` condition, where `set -e`
# does not apply). Git's own messages go to stderr, never into the Markdown printed on stdout.
attempt() {
  git -C "$ROOT" worktree remove --force "$TREE" >/dev/null 2>&1 || true
  if git -C "$ROOT" fetch -q origin "$BRANCH" >&2 2>/dev/null; then
    git -C "$ROOT" worktree add -q --detach "$TREE" FETCH_HEAD >&2 || return 1
  else
    git -C "$ROOT" worktree add -q --detach "$TREE" HEAD >&2 || return 1
    git -C "$TREE" checkout -q --orphan "evidence-new-$$" >&2 || return 1
    git -C "$TREE" rm -rfq --ignore-unmatch . >&2 || return 1
  fi
  local i=0
  for image in "$@"; do
    local target="$TREE/${names[$i]}"
    mkdir -p "$(dirname "$target")" || return 1
    if command -v sips >/dev/null 2>&1; then
      sips -Z 1400 -s format jpeg -s formatOptions 70 "$image" --out "$target" >&2 || return 1
    else
      cp "$image" "$target" || return 1
    fi
    [ -s "$target" ] || { echo "no image made from $image" >&2; return 1; }
    i=$((i + 1))
  done
  git -C "$TREE" add -A >&2 || return 1
  git -C "$TREE" commit -q -m "Evidence for issue $ISSUE" >&2 || return 1
  git -C "$TREE" push -q origin "HEAD:refs/heads/$BRANCH" >&2 || return 1
}

pushed=no
for try in 1 2 3; do
  if attempt "$@" 2>"$WORK/err"; then pushed=yes; break; fi
done
[ $pushed = yes ] || { cat "$WORK/err" >&2; echo "STOP: could not push to $BRANCH" >&2; exit 1; }

sha="$(git -C "$TREE" rev-parse HEAD)"
for name in "${names[@]}"; do
  label="$(basename "$name" .jpg | sed -E 's/^[0-9TZ]+-[0-9]+-//')"
  echo "![$label](https://raw.githubusercontent.com/$SLUG/$sha/$name)"
done
