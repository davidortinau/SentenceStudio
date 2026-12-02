#!/bin/bash
# A release at the Captain's word: main to production on Azure, and the native app built from
# the same commit onto his phone (docs/admin-feedback-check.md, "A release at his word";
# Captain, 2026-12-02). Until then each release was a session he had to start and wait on:
# "pull main, deploy, install on Duotopia", nine times in two weeks.
#
#   scripts/admin-feedback-release.sh all|azure|phone [--dry-run]
#
# The feedback check runs this, as the Captain's own user, when he comments `/release`,
# `/release azure` or `/release phone` on the check's status issue
# (scripts/admin-feedback-pr.py release-request: his own comment, as he wrote it, not older
# than twelve hours, answered once). That comment is his go for these steps and for nothing
# else. No fix session can run this or reach what it uses: the sessions have a macOS user
# of their own with no Azure sign-in and no phone.
#
# What it does, each step with the script that already does it by hand:
#   1. main's own checks have to be green on the commit released. Running or red: nothing is
#      released, and the reply says so.
#   2. A checkout of its own (FEEDBACK_RELEASE_TREE, a detached worktree) is brought to
#      origin/main. Nothing is built in the runner's checkout or the Captain's.
#   3. azure: when production already runs this commit, nothing. Otherwise the database
#      backup (scripts/prod-db-access.sh backup; every time, because nothing here can judge
#      whether a deploy changes data), then scripts/prod-deploy.sh deploy, which checks,
#      deploys, validates and writes the deploy log's line. A backup that fails stops the
#      release before anything is deployed.
#   4. phone: scripts/ios-phone.sh builds the Release app and checks the phone; the app, if
#      it is running there, is ended (the Captain, 2026-11-14: end it and install, do not ask
#      him to close it); then it is installed over the one there, keeping its data, and the
#      install log's line is written. Only the native app's process is ended; the MAUI app
#      is not touched. A phone that cannot be reached fails this step and no other. When
#      both were asked for and production was not deployed, the phone is left as it is.
#   5. The log lines are committed and pushed to main, so a reader finds what runs where.
#
# It prints one line for each thing it did or could not do, beginning "RELEASE:", and keeps
# each step's full output in the check's folder under release/. Exit 0 when everything asked
# for was done, 1 when a step failed, 2 for a wrong call.
#
# --dry-run brings the checkout to main and says what a release would do. It runs no Azure
# command, builds nothing and installs nothing.
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${FEEDBACK_CHECK_DIR:-$HOME/sstudio-feedback-check}"
TREE="${FEEDBACK_RELEASE_TREE:-$HOME/work/copilot-worktrees/SentenceStudio/release}"
AZD_ENV="${FEEDBACK_AZD_ENV:-$HOME/work/SentenceStudio/.azure}"
MIRROR_CONFIG="${FEEDBACK_NUGET_CONFIG:-$OUT/NuGet.config}"
PHONE="${FEEDBACK_RELEASE_PHONE:-Duotopia}"
DEVICE="${FEEDBACK_RELEASE_DEVICE:-00008160-001A2D2A0C60000A}"
export FEEDBACK_TZ="${FEEDBACK_TZ:-America/Chicago}"
# FEEDBACK_RELEASE_PATH is for the tests, which put stand-ins for az, gh and xcrun in front.
export PATH="${FEEDBACK_RELEASE_PATH:+$FEEDBACK_RELEASE_PATH:}/opt/homebrew/bin:/usr/local/share/dotnet:/usr/local/bin:$HOME/.docker/bin:$HOME/.dotnet/tools:/usr/bin:/bin:/usr/sbin:/sbin:$PATH"
# The longest each step may take, in seconds.
BACKUP_LIMIT=900
DEPLOY_LIMIT=2700
BUILD_LIMIT=2400
INSTALL_LIMIT=600

WHAT="${1:-}"
DRY=no
[ "${2:-}" = --dry-run ] && DRY=yes
case "$WHAT" in all|azure|phone) ;; *) sed -n '2,/^set -uo pipefail/p' "$0" | sed -e '$d' -e 's/^# \{0,1\}//' >&2; exit 2 ;; esac

STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
LOGS="$OUT/release"
mkdir -p "$LOGS"
FAILED=no
say() { echo "RELEASE: $*"; }
his_time() { TZ="$FEEDBACK_TZ" date '+%Y-%m-%d %-I:%M %p %Z'; }
limited() { local limit=$1; shift; perl -e 'alarm shift; exec @ARGV or exit 127' "$limit" "$@"; }

# ---------------------------------------------------------------- 1. main's checks

CI="$(python3 -I "$ROOT/scripts/admin-feedback-pr.py" main-ci 2>/dev/null)"
case "$CI" in
  "MAIN CI: green at "*) GREEN_AT="$(printf '%s' "$CI" | sed -n 's/^MAIN CI: green at \([0-9a-f]\{8\}\).*/\1/p')" ;;
  *) say "nothing was released: main's own checks are not green (${CI#MAIN CI: }). Comment \`/release\` again when they are."; exit 1 ;;
esac

# ---------------------------------------------------------------- 2. the checkout

if [ ! -e "$TREE/.git" ]; then
  git -C "$ROOT" worktree add -q --detach "$TREE" origin/main 2> "$LOGS/$STAMP-tree.log" \
    || { say "nothing was released: the release checkout $TREE could not be made ($(tail -1 "$LOGS/$STAMP-tree.log" | cut -c1-160))."; exit 1; }
fi
cd "$TREE" || { say "nothing was released: $TREE is not there."; exit 1; }
# The package configuration here is the mirror's copy (below), hidden from git: put the
# tracked one back first, so that a change to it on main can be checked out.
git update-index --no-skip-worktree src/NuGet.config 2>/dev/null
git checkout -q -- src/NuGet.config 2>/dev/null
if [ "$(git rev-parse --abbrev-ref HEAD 2>/dev/null)" != HEAD ] || [ -n "$(git status --porcelain --untracked-files=no 2>/dev/null)" ]; then
  say "nothing was released: the release checkout $TREE is on a branch or holds changes nobody committed (a log line an earlier release could not push?). Look at it, then comment \`/release\` again."
  exit 1
fi
git fetch -q origin main 2>/dev/null \
  || { say "nothing was released: origin/main could not be fetched in $TREE."; exit 1; }
if ! git merge-base --is-ancestor HEAD origin/main 2>/dev/null; then
  # A log line an earlier release committed here and could not push: it goes to main first,
  # or it would be left behind by the checkout below.
  { git rebase -q origin/main && git push -q origin HEAD:main && git fetch -q origin main; } > "$LOGS/$STAMP-push.log" 2>&1 \
    || { say "nothing was released: $TREE holds a commit that is not on main (an earlier release's log line) and it could not be pushed ($(tail -1 "$LOGS/$STAMP-push.log" | cut -c1-160))."; exit 1; }
fi
git checkout -q --detach origin/main 2>/dev/null \
  || { say "nothing was released: origin/main could not be checked out in $TREE."; exit 1; }
COMMIT="$(git rev-parse HEAD)"
SHORT="${COMMIT:0:8}"
case "$COMMIT" in "$GREEN_AT"*) ;; *)
  say "nothing was released: main moved to $SHORT while its checks were read (they were green at $GREEN_AT). Comment \`/release\` again when the checks on $SHORT are green."; exit 1 ;;
esac
if [ -f "$MIRROR_CONFIG" ]; then
  # Lilliput reaches packages only through its mirror.
  cp "$MIRROR_CONFIG" src/NuGet.config && git update-index --skip-worktree src/NuGet.config
fi
if [ ! -e .azure ]; then
  # azd refuses a symlinked environment folder (scripts/prod-deploy.sh check).
  cp -Rp "$AZD_ENV" .azure 2>/dev/null || { say "nothing was released: the azd environment $AZD_ENV could not be copied into $TREE."; exit 1; }
fi

LAST_DEPLOY="$(grep -oE '`[0-9a-f]{40}`' docs/deploy-log.md 2>/dev/null | tail -1 | tr -d '`')"
LAST_INSTALL="$(grep -F "(phone \`$PHONE\`" docs/app-install-log.md 2>/dev/null | grep -oE '`[0-9a-f]{40}`' | tail -1 | tr -d '`')"
ahead() { [ -n "$1" ] && git rev-list --count "$1..$COMMIT" 2>/dev/null || echo "?"; }
# Whether a commit already released holds everything of this one but documents: the log lines
# a release pushes are themselves a commit on main, and they are no reason to release again.
same_but_docs() { [ -n "$1" ] && git cat-file -e "$1^{commit}" 2>/dev/null && [ -z "$(git diff --name-only "$1" "$COMMIT" -- . ':(exclude)docs' 2>/dev/null | head -1)" ]; }

if [ "$DRY" = yes ]; then
  say "dry run at $SHORT ($(git log -1 --format=%s | cut -c1-80)); main's checks are green."
  [ "$WHAT" = phone ] || { same_but_docs "$LAST_DEPLOY" && say "azure: production already runs everything on main but documents (${LAST_DEPLOY:0:8}), so nothing would be deployed." \
    || say "azure: would back the database up and deploy $SHORT ($(ahead "$LAST_DEPLOY") commits after ${LAST_DEPLOY:0:8}, of which $(git diff --name-only "${LAST_DEPLOY:-$COMMIT}..$COMMIT" -- '*Migrations*' 2>/dev/null | wc -l | tr -d ' ') migration files)."; }
  [ "$WHAT" = azure ] || { same_but_docs "$LAST_INSTALL" && say "phone: $PHONE already runs everything on main but documents (${LAST_INSTALL:0:8}), so nothing would be installed." \
    || say "phone: would build $SHORT and install it on $PHONE ($(ahead "$LAST_INSTALL") commits after ${LAST_INSTALL:0:8}); $(xcrun devicectl device info details --device "$DEVICE" >/dev/null 2>&1 && echo 'the phone answers now' || echo 'the phone does not answer now')."; }
  exit 0
fi

# ---------------------------------------------------------------- 3. azure

DEPLOYED=no
if [ "$WHAT" != phone ]; then
  if same_but_docs "$LAST_DEPLOY"; then
    say "production already runs everything on main but documents (${LAST_DEPLOY:0:8}, docs/deploy-log.md), so nothing was deployed."
  else
    # Run directly, never from a trap: its close step restores the server's lock (its header).
    if ! limited "$BACKUP_LIMIT" /bin/bash scripts/prod-db-access.sh backup > "$LOGS/$STAMP-backup.log" 2>&1; then
      say "production was not deployed: the database backup failed ($(grep -E '^(FAIL|STOP)' "$LOGS/$STAMP-backup.log" | tail -1 | cut -c1-200)). Its output is in $LOGS/$STAMP-backup.log. Check scripts/prod-db-access.sh status: the firewall rule and the lock."
      FAILED=yes
    elif ! limited "$DEPLOY_LIMIT" /bin/bash scripts/prod-deploy.sh deploy > "$LOGS/$STAMP-deploy.log" 2>&1; then
      say "the production deploy of $SHORT did not pass ($(grep -E '^(FAIL|STOP)' "$LOGS/$STAMP-deploy.log" | tail -1 | cut -c1-200)). Its output is in $LOGS/$STAMP-deploy.log; the backup is $(sed -n 's/^backup: \([^ ]*\).*/\1/p' "$LOGS/$STAMP-backup.log" | tail -1). Production may be running the new revision: read scripts/prod-deploy.sh after."
      FAILED=yes
    else
      DEPLOYED=yes
      say "production runs $SHORT since $(his_time) ($(grep -oE 'API revision `[^`]*`' docs/deploy-log.md | tail -1 | tr -d '`'); $(ahead "$LAST_DEPLOY") commits after ${LAST_DEPLOY:0:8}). Backup: $(sed -n 's/^backup: //p' "$LOGS/$STAMP-backup.log" | tail -1)."
    fi
  fi
fi

# ---------------------------------------------------------------- 4. the phone

INSTALLED=no
end_the_app() {
  local pids pid
  pids="$(xcrun devicectl device info processes --device "$DEVICE" 2>/dev/null | grep 'SentenceStudio.Native.iOS' | awk '{print $1}')"
  for pid in $pids; do
    case "$pid" in *[!0-9]*|"") continue ;; esac
    xcrun devicectl device process terminate --device "$DEVICE" --pid "$pid" >/dev/null 2>&1
  done
  sleep 3
}
if [ "$WHAT" = all ] && [ "$FAILED" = yes ]; then
  # The app is built to talk to what production runs.
  say "$PHONE was left as it is, because production was not deployed. \`/release phone\` installs on the phone alone."
elif [ "$WHAT" != azure ]; then
  if same_but_docs "$LAST_INSTALL"; then
    say "$PHONE already runs everything on main but documents (${LAST_INSTALL:0:8}, docs/app-install-log.md), so nothing was installed."
  else
    limited "$BUILD_LIMIT" /bin/bash scripts/ios-phone.sh "$PHONE" > "$LOGS/$STAMP-phone.log" 2>&1; code=$?
    if [ "$code" = 1 ] && grep -q "is running on $PHONE" "$LOGS/$STAMP-phone.log"; then
      end_the_app
      limited "$INSTALL_LIMIT" /bin/bash scripts/ios-phone.sh "$PHONE" --no-build >> "$LOGS/$STAMP-phone.log" 2>&1; code=$?
    fi
    if [ "$code" != 2 ]; then
      say "$PHONE was not updated: $(grep -E '^(FAIL|STOP)' "$LOGS/$STAMP-phone.log" | tail -1 | cut -c1-200). The build's output is in $LOGS/$STAMP-phone.log. Comment \`/release phone\` to try the phone alone."
      FAILED=yes
    elif ! limited "$INSTALL_LIMIT" /bin/bash scripts/ios-phone.sh "$PHONE" --yes --no-build >> "$LOGS/$STAMP-phone.log" 2>&1; then
      say "$PHONE was not updated, or was and is not recorded: $(grep -E '^(FAIL|STOP|WARN)' "$LOGS/$STAMP-phone.log" | tail -1 | cut -c1-200). The output is in $LOGS/$STAMP-phone.log."
      FAILED=yes
    else
      INSTALLED=yes
      say "$PHONE runs $SHORT since $(his_time)$(grep -q '^WARN' "$LOGS/$STAMP-phone.log" && echo ' (installed; it could not be opened, which a locked phone does: open the app)')."
    fi
  fi
fi

# ---------------------------------------------------------------- 5. the logs, on main

if [ -n "$(git status --porcelain -- docs/deploy-log.md docs/app-install-log.md 2>/dev/null)" ]; then
  what="production runs"
  [ "$DEPLOYED" = yes ] && [ "$INSTALLED" = yes ] && what="production and $PHONE run"
  [ "$DEPLOYED" = no ] && what="$PHONE runs"
  if git add docs/deploy-log.md docs/app-install-log.md \
     && git commit -q -m "docs(release): $what $SHORT, $(his_time)" 2> "$LOGS/$STAMP-push.log" \
     && git fetch -q origin main 2>> "$LOGS/$STAMP-push.log" \
     && { git merge-base --is-ancestor origin/main HEAD 2>/dev/null || git rebase -q origin/main 2>> "$LOGS/$STAMP-push.log"; } \
     && git push -q origin HEAD:main 2>> "$LOGS/$STAMP-push.log"; then
    say "the log lines are on main ($(git rev-parse --short HEAD))."
  else
    say "the log lines could not be committed and pushed to main ($(tail -1 "$LOGS/$STAMP-push.log" | cut -c1-160)); they are in $TREE. Until they are pushed the next \`/release\` stops at that checkout."
    FAILED=yes
  fi
fi

# Keep the last 60 step logs.
ls -1t "$LOGS"/*.log 2>/dev/null | tail -n +61 | while read -r old; do rm -f "$old"; done
[ "$FAILED" = yes ] && exit 1
exit 0
