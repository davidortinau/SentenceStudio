#!/bin/bash
# The record of a session's runs of the app: one JSON line per screenshot the session scripts
# took, and one per client the session chose not to run, in session-runs.jsonl in this
# worktree's git folder (never in the worktree itself, so it is never committed). The runner
# reads it against the pull request's head (docs/admin-feedback-fix.md, "Running the app").
#
#   scripts/session-runs.sh skip <ios|android|web> "<reason>"
#       Records that the session did not run that client, and why, for the code as it is now.
#   scripts/session-runs.sh show
#       Prints the records, one a line, and says which match the code as it is now.
#   scripts/session-runs.sh record <client> <en|ko> <src_tree> <file>
#       Used by the screenshot commands of session-sim.sh, session-android.sh and
#       session-stack.sh; not for calling by hand.
#
# A run record is {"kind":"run","client","locale","at","src_tree","file","sha256"}: src_tree is
# the git tree of src/ as the app that was screenshotted was built (scripts/session-src-tree.sh,
# taken by the build), so a run counts only for exactly that code. A skip record is
# {"kind":"skip","client","at","src_tree","reason"}, src_tree being the code as it is now.
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"

say() { printf '%s\n' "$*" >&2; }
stop() { say "STOP: $*"; exit 1; }

runs_file() {
  local dir
  dir="$(git -C "$ROOT" rev-parse --absolute-git-dir 2>/dev/null)" || stop "$ROOT is not a git worktree."
  printf '%s/session-runs.jsonl\n' "$dir"
}

client_ok() { case "$1" in ios|android|web) return 0 ;; esac; return 1; }

# $1 kind, then name=value pairs; appends one JSON line with "at" in UTC.
append() {
  local file; file="$(runs_file)" || exit 1
  python3 -I - "$file" "$@" <<'EOF' || stop "nothing was recorded in $file."
import datetime, hashlib, json, sys
path, kind, pairs = sys.argv[1], sys.argv[2], sys.argv[3:]
record = {"kind": kind}
fields = dict(pair.split("=", 1) for pair in pairs)
for name in ("client", "locale"):
    if name in fields:
        record[name] = fields.pop(name)
record["at"] = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
record["src_tree"] = fields.pop("src_tree")
if "file" in fields:
    with open(fields["file"], "rb") as png:
        data = png.read()
    if not data.startswith(b"\x89PNG\r\n\x1a\n"):
        sys.exit("not a PNG: " + fields["file"])
    record["file"] = fields.pop("file")
    record["sha256"] = hashlib.sha256(data).hexdigest()
record.update(fields)
with open(path, "a", encoding="utf-8") as out:
    out.write(json.dumps(record, ensure_ascii=False, separators=(",", ":")) + "\n")
print(json.dumps(record, ensure_ascii=False, separators=(",", ":")))
EOF
}

record() {
  local client="${1:-}" locale="${2:-}" tree="${3:-}" file="${4:-}"
  client_ok "$client" || stop "record <ios|android|web> <en|ko> <src_tree> <file>"
  case "$locale" in en|ko) ;; *) stop "the locale is en or ko, not \"$locale\"." ;; esac
  case "$tree" in [0-9a-f][0-9a-f][0-9a-f][0-9a-f]*) ;; unknown) ;; *) stop "no source tree id for the build (\"$tree\")." ;; esac
  [ -f "$file" ] || stop "there is no file $file."
  file="$(cd "$(dirname "$file")" && pwd)/$(basename "$file")"
  append run "client=$client" "locale=$locale" "src_tree=$tree" "file=$file" >/dev/null || exit 1
  say "recorded: $client run ($locale), source $tree, $file"
}

skip() {
  local client="${1:-}" reason="${2:-}" tree
  client_ok "$client" || stop "skip <ios|android|web> \"<reason>\""
  [ -n "$(printf '%s' "$reason" | tr -d '[:space:]')" ] || stop "say why the $client app is not run."
  tree="$("$ROOT/scripts/session-src-tree.sh")" || stop "the source tree could not be read."
  append skip "client=$client" "src_tree=$tree" "reason=$reason"
}

show() {
  local file tree
  file="$(runs_file)" || exit 1
  [ -s "$file" ] || { say "no runs recorded in $file"; return 0; }
  tree="$("$ROOT/scripts/session-src-tree.sh" 2>/dev/null || echo unknown)"
  python3 -I - "$file" "$tree" <<'EOF'
import json, sys
path, now = sys.argv[1], sys.argv[2]
print("source now: " + now)
for line in open(path, encoding="utf-8"):
    line = line.strip()
    if not line:
        continue
    try:
        r = json.loads(line)
    except ValueError:
        print("? unreadable line: " + line[:80]); continue
    same = "current" if r.get("src_tree") == now else "older code"
    if r.get("kind") == "run":
        print("%s  run   %-7s %s  %s  (%s)" % (r.get("at"), r.get("client"), r.get("locale"), r.get("file"), same))
    else:
        print("%s  skip  %-7s     %s  (%s)" % (r.get("at"), r.get("client"), r.get("reason"), same))
EOF
}

case "${1:-}" in
  record) shift; record "$@" ;;
  skip) shift; skip "$@" ;;
  show) show ;;
  *) sed -n '2,/^set -uo pipefail/p' "$0" | sed -e '$d' -e 's/^# \{0,1\}//' >&2; exit 2 ;;
esac
