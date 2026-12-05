#!/usr/bin/env bash
# Says in one line when a checkout's rule files are behind origin/main, or when origin/main has
# not been fetched for over a day and so could not show it. Silent when neither is true.
#
#   scripts/checkout-currency-hint.sh [--hook] [DIR]
#
# Claude Code runs it with --hook when a session starts, resumes or is cleared in the repo
# (.claude/settings.json, SessionStart): the line is then wrapped in the JSON that shows it to
# the user and adds it to the session's context. A session works from the rules of the checkout
# it starts in, and a checkout left on a merged branch keeps old ones without saying so.
#
# It only reads: no fetch (a session starts without waiting for the network) and no change to
# the checkout. It always exits 0, because a warning that fails must not stop a session.
# SSTUDIO_SKIP_CHECKOUT_HINT=1 turns it off, for a runner that keeps its own checkouts current.
#
# A checkout from before this script has neither it nor the hook, and says nothing until it has
# been brought up to date once.
set -u

# The files a session takes its rules from. The same list as RULE_FILES in
# scripts/admin-feedback-check.sh; scripts/tests/test_checkout_currency_hint.py compares them.
RULE_FILES=(':(glob,icase)**/AGENTS.md' ':(glob,icase)**/CLAUDE.md' ':(glob,icase)**/CLAUDE.local.md'
            ':(glob,icase)**/.claude/**' ':(glob,icase)**/.mcp.json' ':(glob,icase).squad/skills/**')
STALE_FETCH_SECONDS=86400

hook=0
if [ "${1:-}" = "--hook" ]; then hook=1; shift; fi
dir="${1:-.}"

# GNU stat first: BSD stat rejects -c and prints nothing, while GNU stat reads -f as "file system".
mtime() { stat -c %Y "$1" 2>/dev/null || stat -f %m "$1" 2>/dev/null; }

# $1 a count, $2 the singular: "1 day", "3 days".
counted() { if [ "$1" -eq 1 ]; then printf '%s %s' "$1" "$2"; else printf '%s %ss' "$1" "$2"; fi; }

# The rule files origin/main changed after this checkout left it and that still differ here.
# A branch's own rule changes are not behind, and neither are ones main has since taken from it
# with the same content (a squash merge).
behind() {
  local theirs differs
  theirs="$(git -C "$dir" diff --name-only HEAD...origin/main -- "${RULE_FILES[@]}" 2>/dev/null)" || return 0
  [ -n "$theirs" ] || return 0
  differs="$(git -C "$dir" diff --name-only HEAD origin/main -- "${RULE_FILES[@]}" 2>/dev/null)" || return 0
  [ -n "$differs" ] || return 0
  printf '%s\n' "$theirs" | grep -Fxf <(printf '%s\n' "$differs")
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
  printf '%s' "${out#, }"
}

# Whole days since origin/main was last known to be fetched, when that is a day or more. No one
# file records it, so the newest of these counts:
# - a FETCH_HEAD that names main. Git keeps one for each worktree, and a fetch in any of them
#   moves the origin/main they share. A fetch of another branch alone rewrites the file without
#   reading main, so a FETCH_HEAD that does not name main says nothing.
# - the logs of origin/main and origin/HEAD, written when main moves and when the clone was made.
days_since_fetch() {
  local common own newest=0 file at now
  common="$(git -C "$dir" rev-parse --path-format=absolute --git-common-dir 2>/dev/null)" || return 0
  own="$(git -C "$dir" rev-parse --absolute-git-dir 2>/dev/null)" || return 0
  for file in "$common/FETCH_HEAD" "$own/FETCH_HEAD" "$common"/worktrees/*/FETCH_HEAD \
              "$common/logs/refs/remotes/origin/main" "$common/logs/refs/remotes/origin/HEAD"; do
    [ -f "$file" ] || continue
    case "$file" in */FETCH_HEAD) grep -q "branch 'main' of " "$file" 2>/dev/null || continue ;; esac
    at="$(mtime "$file")"
    case "$at" in ""|*[!0-9]*) continue ;; esac
    [ "$at" -gt "$newest" ] && newest="$at"
  done
  [ "$newest" -gt 0 ] || return 0
  now="$(date +%s)"
  [ $(( now - newest )) -ge "$STALE_FETCH_SECONDS" ] && printf '%s' $(( (now - newest) / 86400 ))
  return 0
}

hint() {
  local files count days line="" next=""
  [ "${SSTUDIO_SKIP_CHECKOUT_HINT:-}" = "1" ] && return 0
  git -C "$dir" rev-parse --verify -q 'origin/main^{commit}' >/dev/null 2>&1 || return 0

  files="$(behind)"
  if [ -n "$files" ]; then
    count=$(( $(printf '%s\n' "$files" | wc -l) ))
    line="This checkout's rules are behind main: $(counted "$count" "rule file") changed on origin/main since it was updated ($(kinds "$files"))."
    next="Tell the Captain when you next report. This session loaded the old copies: read those files as they are on origin/main (git diff --stat HEAD...origin/main lists them, git show origin/main:AGENTS.md prints one) and follow them. Do not switch or merge this checkout unless the Captain asks."
  fi
  days="$(days_since_fetch)"
  if [ -n "$days" ]; then
    line="${line:+$line }No fetch of origin/main is recorded here for $(counted "$days" "day"), so a checkout behind main may not show."
    next="${next:+$next }Run git fetch origin, then scripts/checkout-currency-hint.sh again."
  fi
  [ -n "$line" ] || return 0

  if [ "$hook" -eq 1 ]; then
    printf '{"systemMessage": "%s", "hookSpecificOutput": {"hookEventName": "SessionStart", "additionalContext": "%s %s"}}\n' \
      "$line" "$line" "$next"
  else
    printf '%s\n' "$line"
  fi
}

hint
exit 0
