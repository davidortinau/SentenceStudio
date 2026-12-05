#!/usr/bin/env bash
# Says when a checkout's rule files are behind origin/main, or when no fetch of origin/main is
# recorded for a day or more and so it could not show. Silent when neither is true.
#
#   scripts/checkout-currency-hint.sh [--hook | --remind | --files] [DIR]
#
#   (no option)  the finding on one line, and what applies to a session on the next
#   --hook       both as the JSON Claude Code reads: the finding is shown to the user, and the
#                finding with what applies goes into the session's context
#   --remind     that JSON for the session's context alone, shown to nobody
#   --files      the rule files that are behind, one on a line
#
# Claude Code runs it (.claude/settings.json, SessionStart) with --hook when a session starts,
# resumes, is cleared or is forked in the repo, and with --remind after a compaction, whose
# summary may have dropped what the session was told. A session works from the rules of the
# checkout it starts in, and a checkout left on a merged branch keeps old ones without saying
# so. Run as a hook it compares the checkout the session is working in: DIR, or the folder the
# hook runs in when the session has moved into another worktree of the repository.
#
# It warns and moves nothing. What a checkout holds that is not on main (a commit, a new file,
# a branch that another Mac pushed further) is not for a script to judge. What a session does
# about a checkout that is behind is in AGENTS.md (Git); the text it is given here states what
# was found and what that rule says, as facts, which is how Claude Code asks for hook text.
#
# It only reads: no fetch (a session starts without waiting for the network), and nothing in
# the checkout or its git folder changes. Where there is nothing to compare (no repository, no
# origin/main, no commit yet) it is silent, and it exits 0 whatever it found. The hook's command
# hides nothing: a script that cannot run shows as a failed hook, which does not stop a session.
# SSTUDIO_SKIP_CHECKOUT_HINT=1 turns it off, for a runner that keeps its own checkouts current.
#
# What it does not reach:
# - A checkout from before this script has neither it nor the hook, and says nothing until it
#   has been brought up to date once.
# - A session started in a folder inside the checkout: Claude Code reads the project's settings,
#   and with them the hook, from the folder a session starts in.
# - Anything but the rule files. The documents and scripts AGENTS.md sends a session to
#   (docs/deploy-runbook.md, docs/quality-gates.md, scripts/) are as old as the checkout too.
# - Git keeps no lasting record of a fetch that found main unchanged: a later fetch of one
#   other branch, or one that failed, erases it. The days are then counted from the record
#   before, and the session is told so.
set -u

# The files a session takes its rules from. The same list, and the same kinds below, as
# rules_changed in scripts/admin-feedback-check.sh; scripts/tests/test_checkout_currency_hint.py
# compares them.
RULE_FILES=(':(glob,icase)**/AGENTS.md' ':(glob,icase)**/CLAUDE.md' ':(glob,icase)**/CLAUDE.local.md'
            ':(glob,icase)**/.claude/**' ':(glob,icase)**/.mcp.json' ':(glob,icase).squad/skills/**')
# By its full name: a local branch or tag someone named origin/main would be read first.
MAIN=refs/remotes/origin/main
STALE_FETCH_SECONDS=86400
TAB=$'\t'

mode=line
case "${1:-}" in --hook|--remind|--files) mode="${1#--}"; shift ;; esac
dir="${1:-.}"

# GNU stat first: BSD stat rejects -c and prints nothing, while GNU stat reads -f as "file system".
mtime() { stat -c %Y "$1" 2>/dev/null || stat -f %m "$1" 2>/dev/null; }

# $1 a count, $2 the singular: "1 day", "3 days".
counted() { if [ "$1" -eq 1 ]; then printf '%s %s' "$1" "$2"; else printf '%s %ss' "$1" "$2"; fi; }

# The git folder the checkout $1 shares with the other worktrees of its repository, in full.
common_dir() {
  local folder
  folder="$(git -C "$1" rev-parse --git-common-dir 2>/dev/null)" || return 1
  [ -n "$folder" ] || return 1
  (cd "$1" 2>/dev/null && cd "$folder" 2>/dev/null && pwd -P)
}

# The id git would give the content of the working copy of $1. For a link that is where it
# points, as git stores it, not the content of the file it points at.
content_id() {
  if [ -L "$dir/$1" ]; then
    printf '%s' "$(readlink "$dir/$1")" | git -C "$dir" hash-object --stdin 2>/dev/null
  else
    git -C "$dir" hash-object -- "$1" 2>/dev/null
  fi
}

# The rule files whose copy in the working tree, which is what a session reads, is not
# origin/main's. Returns 1 when git could not say.
# git diff-index, because git diff rewrites the index when a file's date changed and its content
# did not. For a file git has not read since it changed, or does not track here, diff-index
# gives no content id for the copy here (all zeros), so that file is read and compared with
# main's.
differing() {
  local lines line file theirs ours
  lines="$(git -C "$dir" -c core.quotePath=false diff-index "$MAIN" -- "${RULE_FILES[@]}" 2>/dev/null)" || return 1
  while IFS= read -r line; do
    [ -n "$line" ] || continue
    file="${line#*"$TAB"}"
    read -r _ _ theirs ours _ <<< "${line%%"$TAB"*}"
    case "$ours" in
      *[!0]*) ;;
      *) [ "$(content_id "$file")" = "$theirs" ] && continue ;;
    esac
    printf '%s\n' "$file"
  done <<< "$lines"
  return 0
}

# The rule files origin/main changed after this checkout left it and that still differ here.
# A branch's own rule changes are not behind, and neither are ones main has since taken from it
# with the same content (a squash merge). A file main renamed counts under both names: the copy
# here still has the old one. Returns 1 when git could not say.
behind() {
  local theirs differs
  theirs="$(git -C "$dir" -c core.quotePath=false diff --no-renames --name-only "HEAD...$MAIN" -- "${RULE_FILES[@]}" 2>/dev/null)" || return 1
  [ -n "$theirs" ] || return 0
  differs="$(differing)" || return 1
  [ -n "$differs" ] || return 0
  printf '%s\n' "$theirs" | grep -Fxf <(printf '%s\n' "$differs")
  return 0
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

# Whether the FETCH_HEAD $1 records the fetch that origin/main came from: main, from origin's
# address $2, at origin/main's commit $3. A fetch of another remote that has a main writes the
# same words with its own address, and a fetch by address leaves origin/main where it was.
from_origin() {
  local line mark="branch 'main' of "
  while IFS= read -r line; do
    [ "${line%%"$TAB"*}" = "$3" ] && [ "$(address "${line#*"$mark"}")" = "$2" ] && return 0
  done < <(grep -F "$TAB$mark" "$1" 2>/dev/null)
  return 1
}

# The time in the first of the log entries on stdin, which git prints as origin/main@{1796443317}.
entry_time() {
  local entry open='@{' close='}'
  IFS= read -r entry || return 0
  entry="${entry%%"$close"*}"
  printf '%s' "${entry##*"$open"}"
}

# How long ago origin/main was last known to be fetched: whole days when that is a day or more,
# "unknown" when nothing records a fetch, nothing when it is under a day. No one place records
# it, so the newest of these counts:
# - a FETCH_HEAD that names main from origin. Git keeps one for each worktree, and a fetch in
#   any of them moves the origin/main they share. A fetch of another branch alone rewrites the
#   file without reading main, so a FETCH_HEAD that does not name main says nothing.
# - the newest entry in the log of origin/main, written when a fetch or a push moves it.
# - the entry the clone wrote in the log of origin/HEAD. Not the others there: git remote
#   set-head writes one without fetching anything.
# A log entry's own time, not the log file's date: git rewrites the files when it tidies up.
days_since_fetch() {
  local common own origin main newest=0 file at now
  common="$(common_dir "$dir")" || return 0
  own="$(git -C "$dir" rev-parse --absolute-git-dir 2>/dev/null)" || return 0
  origin="$(address "$(git -C "$dir" remote get-url origin 2>/dev/null)")"
  main="$(git -C "$dir" rev-parse --verify -q "$MAIN^{commit}" 2>/dev/null)"
  for file in "$common/FETCH_HEAD" "$own/FETCH_HEAD" "$common"/worktrees/*/FETCH_HEAD; do
    [ -n "$origin" ] && [ -f "$file" ] && from_origin "$file" "$origin" "$main" || continue
    at="$(mtime "$file")"
    case "$at" in ""|*[!0-9]*) continue ;; esac
    [ "$at" -gt "$newest" ] && newest="$at"
  done
  for at in "$(git -C "$dir" log -g -1 --date=unix --format=%gd "$MAIN" 2>/dev/null | entry_time)" \
            "$(git -C "$dir" log -g --date=unix --format='%gd %gs' refs/remotes/origin/HEAD 2>/dev/null | grep '} clone: ' | entry_time)"; do
    case "$at" in ""|*[!0-9]*) continue ;; esac
    [ "$at" -gt "$newest" ] && newest="$at"
  done
  if [ "$newest" -eq 0 ]; then printf 'unknown'; return 0; fi
  now="$(date +%s)"
  [ $(( now - newest )) -ge "$STALE_FETCH_SECONDS" ] && printf '%s' $(( (now - newest) / 86400 ))
  return 0
}

hint() {
  local files="" count days since top related=1 compared=1 line="" next=""
  local lists="scripts/checkout-currency-hint.sh --files lists the files, and git show origin/main:<file> prints main's copy of one."
  [ "${SSTUDIO_SKIP_CHECKOUT_HINT:-}" = "1" ] && return 0
  # From the top of the checkout wherever DIR points in it: git reads the patterns above from
  # the folder it runs in.
  dir="$(git -C "$dir" rev-parse --show-toplevel 2>/dev/null)" || return 0
  [ -n "$dir" ] || return 0
  # Claude Code runs a hook in the folder the session is working in. Once the session has moved
  # into another worktree of this repository, that is the checkout it reads.
  if [ "$mode" = hook ] || [ "$mode" = remind ]; then
    top="$(git rev-parse --show-toplevel 2>/dev/null)"
    if [ -n "$top" ] && [ "$top" != "$dir" ] && [ "$(common_dir "$top")" = "$(common_dir "$dir" || echo none)" ]; then
      dir="$top"
    fi
  fi
  git -C "$dir" rev-parse --verify -q "$MAIN^{commit}" >/dev/null 2>&1 || return 0
  # A checkout with no commit yet has no rule files to be behind on.
  git -C "$dir" rev-parse --verify -q 'HEAD^{commit}' >/dev/null 2>&1 || return 0

  # Without history in common with main (a shallow clone, a branch started from nothing), which
  # side changed a file cannot be told, so every rule file that differs is named.
  git -C "$dir" merge-base HEAD "$MAIN" >/dev/null 2>&1
  case $? in
    0) files="$(behind)" || compared=0 ;;
    1) related=0; files="$(differing)" || compared=0 ;;
    *) compared=0 ;;
  esac
  if [ "$mode" = files ]; then
    [ -z "$files" ] || printf '%s\n' "$files"
    return 0
  fi

  # The words below go into JSON unescaped: no double quote and no backslash in them. They state
  # what was found and what AGENTS.md says of it; they do not give the session orders.
  if [ "$compared" -eq 0 ]; then
    line="This checkout's rules could not be compared with origin/main: a git command failed."
    next="Whether they are behind is therefore not known, which the Captain needs to hear. git show origin/main:AGENTS.md prints main's copy of the guide."
  elif [ -n "$files" ] && [ "$related" -eq 1 ]; then
    count=$(( $(printf '%s\n' "$files" | wc -l) ))
    line="This checkout's rules are behind main: $(counted "$count" "rule file") changed on origin/main since it was updated ($(kinds "$files"))."
    next="This session loaded the old copies. AGENTS.md (Git) covers this: the Captain is told, the rules are followed as they are on origin/main, and the checkout is moved or merged only when he asks, since it may hold work that is not on main. $lists"
  elif [ -n "$files" ]; then
    count=$(( $(printf '%s\n' "$files" | wc -l) ))
    line="This checkout shares no history with origin/main, so which of its rules are behind cannot be told. Rule files that differ from origin/main: $count ($(kinds "$files"))."
    next="Which copies are the newer ones is a question for the Captain before those files are relied on. As AGENTS.md (Git) says of a checkout that is behind, this one is moved or merged only when he asks. $lists"
  fi
  days="$(days_since_fetch)"
  if [ -n "$days" ]; then
    since="here"
    [ "$days" = unknown ] || since="here for $(counted "$days" "day")"
    line="${line:+$line }No fetch of origin/main is recorded $since, so a checkout behind main may not show."
    next="git fetch origin, then scripts/checkout-currency-hint.sh, shows whether it is. A fetch of one other branch, or a fetch that failed, erases git's record of an earlier fetch of main, so this can show soon after one.${next:+ What is known before a fetch: $next}"
  fi
  [ -n "$line" ] || return 0

  case "$mode" in
    hook)
      printf '{"systemMessage": "%s", "hookSpecificOutput": {"hookEventName": "SessionStart", "additionalContext": "%s %s"}}\n' \
        "$line" "$line" "$next" ;;
    remind)
      printf '{"hookSpecificOutput": {"hookEventName": "SessionStart", "additionalContext": "%s %s"}}\n' "$line" "$next" ;;
    *)
      printf '%s\nFor a session: %s\n' "$line" "$next" ;;
  esac
}

hint
exit 0
