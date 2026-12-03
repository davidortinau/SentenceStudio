#!/bin/bash
# Tests scripts/pr-evidence.sh against a local bare repository standing in for GitHub.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
T="$(mktemp -d "${TMPDIR:-/tmp}/pr-evidence-test.XXXXXX")"
trap 'rm -rf "$T"' EXIT
git init -q --bare "$T/origin.git"
git clone -q "$T/origin.git" "$T/clone" 2>/dev/null
cd "$T/clone"
git -c user.email=t@t -c user.name=t commit -q --allow-empty -m main
git push -q origin HEAD:refs/heads/main
git remote set-url origin "https://github.com/owner/repo.git"
git config url."$T/origin.git".insteadOf "https://github.com/owner/repo.git"
git config user.email t@t; git config user.name t
cp "$HERE/../src/SentenceStudio.Native.iOS/Resources/Assets.xcassets/AppIcon.appiconset/"*.png "$T/shot.png" 2>/dev/null \
  || printf '\x89PNG\r\n\x1a\n' > "$T/shot.png"

out="$("$HERE/pr-evidence.sh" add 42 "$T/shot.png")"
echo "$out" | grep -qE '^!\[shot\]\(https://raw.githubusercontent.com/owner/repo/[0-9a-f]{40}/issue-42/[0-9TZ]+-shot\.jpg\)$' \
  || { echo "FAIL: link: $out"; exit 1; }
git -C "$T/origin.git" log --oneline evidence | grep -q "Evidence for issue 42" || { echo "FAIL: no evidence commit"; exit 1; }
[ "$(git -C "$T/origin.git" rev-list --count evidence)" = 1 ] || { echo "FAIL: evidence shares history"; exit 1; }
git -C "$T/origin.git" merge-base main evidence >/dev/null 2>&1 && { echo "FAIL: evidence has main's history"; exit 1; }

"$HERE/pr-evidence.sh" add 43 "$T/shot.png" >/dev/null
[ "$(git -C "$T/origin.git" rev-list --count evidence)" = 2 ] || { echo "FAIL: second add did not append"; exit 1; }
[ "$(git -C "$T/clone" worktree list | wc -l | tr -d " ")" = 1 ] || { echo "FAIL: worktree left"; exit 1; }

"$HERE/pr-evidence.sh" add x "$T/shot.png" >/dev/null 2>&1 && { echo "FAIL: accepted a bad issue number"; exit 1; }
echo "ok: pr-evidence"
