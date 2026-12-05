#!/usr/bin/env bash
# Says when a checkout's rule files are behind origin/main, or when no fetch of origin/main is
# recorded for a day or more and so it could not show. Silent when neither is true.
#
#   scripts/checkout-currency-hint.sh [--hook | --remind | --files] [DIR]
#
#   (no option)  the finding on one line, and what a session does about it on the next
#   --hook       both as the JSON Claude Code reads: the finding is shown to the user, and the
#                finding with what to do goes into the session's context
#   --remind     that JSON for the session's context alone, shown to nobody
#   --files      the rule files that are behind, one on a line
#
# Claude Code runs it (.claude/settings.json, SessionStart) with --hook when a session starts,
# resumes or is cleared in the repo, and with --remind after a compaction, whose summary may
# have dropped what the session was told. A session works from the rules of the checkout it
# starts in, and a checkout left on a merged branch keeps old ones without saying so.
#
# It only reads: no fetch (a session starts without waiting for the network), and nothing in
# the checkout or its git folder changes. It always exits 0, because a warning that fails must
# not stop a session. SSTUDIO_SKIP_CHECKOUT_HINT=1 turns it off, for a runner that keeps its own
# checkouts current.
#
# What it does not reach:
# - A checkout from before this script has neither it nor the hook, and says nothing until it
#   has been brought up to date once.
# - Git keeps no lasting record of a fetch that found main unchanged: a later fetch of one
#   other branch erases it. The days are then counted from the record before, and the session
#   is told so.
set -u

# The files a session takes its rules from. The same list, and the same kinds below, as
# rules_changed in scripts/admin-feedback-check.sh; scripts/tests/test_checkout_currency_hint.py
# compares them.
RULE_FILES=(':(glob,icase)**/AGENTS.md' ':(glob,icase)**/CLAUDE.md' ':(glob,icase)**/CLAUDE.local.md'
            ':(glob,icase)**/.claude/**' ':(glob,icase)**/.mcp.json' ':(glob,icase).squad/skills/**')
STALE_FETCH_SECONDS=86400

mode=line
case "${1:-}" in --hook|--remind|--files) mode="${1#--}"; shift ;; esac
dir="${1:-.}"

# GNU stat first: BSD stat rejects -c and prints nothing, while GNU stat reads -f as "file system".
mtime() { stat -c %Y "$1" 2>/dev/null || stat -f %m "$1" 2>/dev/null; }

# $1 a count, $2 the singular: "1 day", "3 days".
counted() { if [ "$1" -eq 1 ]; then printf '%s %s' "$1" "$2"; else printf '%s %ss' "$1" "$2"; fi; }

# The rule files whose copy in the working tree, which is what a session reads, is not
# origin/main's. diff-index and not diff: git diff rewrites the index when a file's date changed
# and its content did not. The price is that such a file counts as different.
differing() { git -C "$dir" diff-index --name-only origin/main -- "${RULE_FILES[@]}" 2>/dev/null; }

# The rule files origin/main changed after this checkout left it and that still differ here.
# A branch's own rule changes are not behind, and neither are ones main has since taken from it
# with the same content (a squash merge).
behind() {
  local theirs differs
  theirs="$(git -C "$dir" diff --name-only HEAD...origin/main -- "${RULE_FILES[@]}" 2>/dev/null)" || return 0
  [ -n "$theirs" ] || return 0
  differs="$(differing)"
  [ -n "$differs" ] || return 0
  printf '%s\n' "$theirs" | grep -Fxf <(printf '%s\n' "$differs")
}

# Whether this checkout holds work that is not on origin/main: a commit main does not have, or a
# change to a tracked file that is not committed. When git cannot say, it does.
has_work() {
  local changes
  git -C "$dir" merge-base --is-ancestor HEAD origin/main 2>/dev/null || return 0
  changes="$(GIT_OPTIONAL_LOCKS=0 git -C "$dir" status --porcelain --untracked-files=no 2>/dev/null)" || return 0
  [ -n "$changes" ]
}

# The kinds of rule file in $1, from a fixed list: the line goes into JSON unescaped, so it
# never carries a file's own name.
kinds() {
  local out=""
  printf '%s\n' "$1" | grep -qiE '(^|/)AGENTS\.md"?$' && out="$out, AGENTS.md"
  printf '%s\n' "$1" | grep -qiE '(^|/)CLAUDE(\.local)?\.md"?$' && out="$out, CLAUDE.md"
  printf '%s\n' "$1" | grep -qiE '(^"?|/)\.claude/' && out="$out, .claude/"
  printf '%s\n' "$1" | grep -qiE '(^|/)\.mcp\.json"?$' && out="$out, .mcp.json"
  printf '%s\n' "$1" | grep -qiE '^"?\.squad/skills/' && out="$out, .squad/skills/"
  [ -n "$out" ] || out=", of another kind"
  printf '%s' "${out#, }"
}

# A remote's address the way git writes it in FETCH_HEAD: without a user or password, a trailing
# "/" or ".git". Both sides of the comparison go through it.
address() {
  local a="$1" scheme='^([A-Za-z][A-Za-z0-9+.-]*://)[^/@]*@(.*)$' scp='^[^/:@]*@(.*:.*)$'
  if [[ "$a" =~ $scheme ]]; then
    a="${BASH_REMATCH[1]}${BASH_REMATCH[2]}"
  elif [[ "$a" != *://* && "$a" =~ $scp ]]; then
    a="${BASH_REMATCH[1]}"
  fi
  while [ "${a%/}" != "$a" ]; do a="${a%/}"; done
  a="${a%.git}"
  while [ "${a%/}" != "$a" ]; do a="${a%/}"; done
  printf '%s' "$a"
}

# Whether the FETCH_HEAD $1 records main fetched from origin, whose address is $2. A fetch of
# another remote that has a main writes the same words with its own address.
from_origin() {
  local line mark="branch 'main' of "
  while IFS= read -r line; do
    [ "$(address "${line#*"$mark"}")" = "$2" ] && return 0
  done < <(grep -F $'\t'"$mark" "$1" 2>/dev/null)
  return 1
}

# Whole days since origin/main was last known to be fetched, when that is a day or more. No one
# place records it, so the newest of these counts:
# - a FETCH_HEAD that names main from origin. Git keeps one for each worktree, and a fetch in
#   any of them moves the origin/main they share. A fetch of another branch alone rewrites the
#   file without reading main, so a FETCH_HEAD that does not name main says nothing.
# - the newest entry in the logs of origin/main and origin/HEAD, written when main moves and
#   when the clone was made. The entry's own time: git rewrites the log files when it tidies up.
days_since_fetch() {
  local common own origin newest=0 file name at now
  common="$(git -C "$dir" rev-parse --path-format=absolute --git-common-dir 2>/dev/null)" || return 0
  own="$(git -C "$dir" rev-parse --absolute-git-dir 2>/dev/null)" || return 0
  origin="$(address "$(git -C "$dir" remote get-url origin 2>/dev/null)")"
  for file in "$common/FETCH_HEAD" "$own/FETCH_HEAD" "$common"/worktrees/*/FETCH_HEAD; do
    [ -n "$origin" ] && [ -f "$file" ] && from_origin "$file" "$origin" || continue
    at="$(mtime "$file")"
    case "$at" in ""|*[!0-9]*) continue ;; esac
    [ "$at" -gt "$newest" ] && newest="$at"
  done
  for name in refs/remotes/origin/main refs/remotes/origin/HEAD; do
    at="$(git -C "$dir" log -g -1 --date=unix --format=%gd "$name" 2>/dev/null)"   # origin/main@{1796443317}
    at="${at##*@\{}"; at="${at%\}}"
    case "$at" in ""|*[!0-9]*) continue ;; esac
    [ "$at" -gt "$newest" ] && newest="$at"
  done
  [ "$newest" -gt 0 ] || return 0
  now="$(date +%s)"
  [ $(( now - newest )) -ge "$STALE_FETCH_SECONDS" ] && printf '%s' $(( (now - newest) / 86400 ))
  return 0
}

hint() {
  local files="" count days related=1 line="" tell="" next="" holds=""
  [ "${SSTUDIO_SKIP_CHECKOUT_HINT:-}" = "1" ] && return 0
  # From the top of the checkout wherever DIR points in it: git reads the patterns above from
  # the folder it runs in.
  dir="$(git -C "$dir" rev-parse --show-toplevel 2>/dev/null)" || return 0
  [ -n "$dir" ] || return 0
  git -C "$dir" rev-parse --verify -q 'origin/main^{commit}' >/dev/null 2>&1 || return 0

  # Without history in common with main (a shallow clone, a branch started from nothing), which
  # side changed a file cannot be told, so every rule file that differs is named.
  git -C "$dir" merge-base HEAD origin/main >/dev/null 2>&1
  case $? in
    0) files="$(behind)" ;;
    1) related=0; files="$(differing)" ;;
    *) return 0 ;;
  esac
  if [ "$mode" = files ]; then
    [ -z "$files" ] || printf '%s\n' "$files"
    return 0
  fi

  # The words below go into JSON unescaped: no double quote and no backslash in them.
  if [ -n "$files" ]; then
    count=$(( $(printf '%s\n' "$files" | wc -l) ))
    if [ "$related" -eq 1 ]; then
      line="This checkout's rules are behind main: $(counted "$count" "rule file") changed on origin/main since it was updated ($(kinds "$files"))."
      holds="This checkout holds work that is not on main"
    else
      line="This checkout shares no history with origin/main, so which of its rules are behind cannot be told. Rule files that differ from origin/main: $count ($(kinds "$files"))."
      holds="What this checkout holds that main does not cannot be told either"
    fi
    if [ "$related" -eq 1 ] && ! has_work; then
      next="Nothing in this checkout is waiting to merge, and AGENTS.md (Git) has such a checkout brought to origin/main before work starts: on main, git merge --ff-only origin/main; on a merged branch, git switch --detach origin/main or a new branch from origin/main. Do that first, unless the Captain's request is about this older commit, and tell him which you did. This session loaded the old copies of the rule files: list them before the move (scripts/checkout-currency-hint.sh --files) and read them again after it, or as they are on origin/main if the checkout stays."
    else
      tell="Tell the Captain when you next report. "
      next="This session loaded the old copies: read those files as they are on origin/main (scripts/checkout-currency-hint.sh --files lists them, git show origin/main:AGENTS.md prints one) and follow them. $holds, so do not switch or merge it unless the Captain asks."
    fi
  fi
  # The Captain was shown the finding when the session started; a reminder is for the session.
  [ "$mode" = remind ] && tell=""
  days="$(days_since_fetch)"
  if [ -n "$days" ]; then
    line="${line:+$line }No fetch of origin/main is recorded here for $(counted "$days" "day"), so a checkout behind main may not show."
    next="Run git fetch origin, then scripts/checkout-currency-hint.sh again, and do what it says then. A fetch of one other branch erases git's record of an earlier fetch of main, so this can show soon after one.${next:+ If the fetch cannot run: $tell$next}"
    tell=""
  fi
  [ -n "$line" ] || return 0

  case "$mode" in
    hook)
      printf '{"systemMessage": "%s", "hookSpecificOutput": {"hookEventName": "SessionStart", "additionalContext": "%s %s%s"}}\n' \
        "$line" "$line" "$tell" "$next" ;;
    remind)
      printf '{"hookSpecificOutput": {"hookEventName": "SessionStart", "additionalContext": "%s %s"}}\n' "$line" "$next" ;;
    *)
      printf '%s\nFor a session: %s%s\n' "$line" "$tell" "$next" ;;
  esac
}

hint
exit 0
