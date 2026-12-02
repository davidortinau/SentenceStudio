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
#   1. A checkout of its own (FEEDBACK_RELEASE_TREE, a detached worktree) is brought to
#      origin/main, with a fresh copy of the azd environment. Nothing is built in the
#      runner's checkout or the Captain's. A tracked file an earlier build left changed is
#      put back; a log line an earlier release could not push is pushed first.
#   2. The checks have to be green: on main's newest commit, or on an earlier one that
#      differs from it only in documents (a release pushes its own log lines to main, and
#      their checks take half an hour; what is built is the same either way, so red on a
#      documents-only commit over a green one does not stop it). Red otherwise: nothing is
#      released. Still running: exit 3, and the runner asks again at its next pass, for as
#      long as the request lasts. Not reported yet, or GitHub or git not answering: the
#      same, for a quarter of an hour, and then the request is answered.
#   3. azure: when production already runs everything on main but documents, nothing.
#      Otherwise the database backup (scripts/prod-db-access.sh backup; every time, because
#      nothing here can judge whether a deploy changes data), then scripts/prod-deploy.sh
#      deploy, which checks, deploys, validates and writes the deploy log's line. A backup
#      that fails stops the release before anything is deployed, and access to the database
#      is closed again if the backup left it open.
#   4. phone: first whether the phone answers; then scripts/ios-phone.sh builds the Release
#      app; the app, if it is running there, is ended (the Captain, 2026-11-14: end it and
#      install, do not ask him to close it), by force when a suspended one does not end;
#      then it is installed over the one there, keeping its data, and the install log's
#      line is written. Only the native app's process is ended; the MAUI app is not touched.
#      A phone that cannot be reached fails this step and no other. When both were asked for
#      and production was not deployed, the phone is left as it is.
#   5. The log lines are committed and pushed to main, so a reader finds what runs where.
#
# It prints one line for each thing it did or could not do, beginning "RELEASE:". Those
# lines are posted on a public issue, so a folder of this Mac in one (a tool's own message
# can carry one) is cut to "~": each step's full output is in the check's folder under
# release/, named by the run's stamp. Once past the checks it writes state/releasing, which
# the status issue reads; the runner removes it. Exit 0 when
# everything asked for was done, 1 when a step failed, 2 for a wrong call, 3 when the checks
# are still running and nothing was started.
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
# Where scripts/prod-db-access.sh keeps the firewall rule it opened.
DB_ACCESS="${FEEDBACK_DB_ACCESS:-$HOME/.sstudio-prod-db-access}"
DEPLOY_LOG=docs/deploy-log.md
INSTALL_LOG=docs/app-install-log.md
# A generated file that azd's parallel publishes cut short when the checkout left it older
# than its source (2026-11-20): touched after every checkout.
DESIGNER=src/SentenceStudio.Shared/Resources/Strings/AppResources.Designer.cs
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
say() { echo "RELEASE: $*" | sed -E 's#/(Users|private|var|tmp)/[^ ,;:)]*#~#g'; }
# The runner's mark that his request waits (scripts/admin-feedback-check.sh), with the time
# it began to. Something that only has to pass (main's checks not reported yet, GitHub or
# git not answering) is waited for this long and then answered; checks that are running are
# waited for as long as the request lasts.
WAITING="$OUT/state/release-waiting"
WAIT_MINUTES=15
# $1 what is in the way. Exit 3 to be asked again, or 1 when it has lasted too long.
wait_for() {
  if [ -n "$(find "$WAITING" -mmin +"$WAIT_MINUTES" 2>/dev/null)" ]; then
    say "nothing was released: $1, and that has lasted more than $WAIT_MINUTES minutes. Comment \`/release\` again when it is put right."
    exit 1
  fi
  say "waiting: $1. The release starts when the checks on main's newest commit are green, and not at all if they end red."
  exit 3
}
kept_as() { echo "release/$STAMP-$1.log in the check's folder on Lilliput"; }
his_time() { TZ="$FEEDBACK_TZ" date '+%Y-%m-%d %-I:%M %p %Z'; }
# Runs a step in a process group of its own and ends the whole group when its time is up:
# a deploy that hangs must not go on behind the steps that follow. Exit 142 at the limit.
limited() {
  perl -e 'my $limit = shift; my $pid = fork(); die "fork: $!" unless defined $pid;
           if (!$pid) { setpgrp(0, 0); exec @ARGV or exit 127 }
           local $SIG{ALRM} = sub { kill "TERM", -$pid; sleep 5; kill "KILL", -$pid; exit 142 };
           alarm $limit; waitpid($pid, 0);
           exit(($? & 127) ? 128 + ($? & 127) : $? >> 8)' "$@"
}
why_of() { grep -E "^(${2:-FAIL|STOP})" "$LOGS/$STAMP-$1.log" 2>/dev/null | tail -1 | cut -c1-200; }

# ---------------------------------------------------------------- 1. the checkout

if [ ! -e "$TREE/.git" ]; then
  git -C "$ROOT" worktree add -q --detach "$TREE" origin/main 2> "$LOGS/$STAMP-tree.log" \
    || { say "nothing was released: the release checkout could not be made ($(tail -1 "$LOGS/$STAMP-tree.log" | cut -c1-160))."; exit 1; }
fi
cd "$TREE" || { say "nothing was released: the release checkout is not there."; exit 1; }
if [ "$(git rev-parse --abbrev-ref HEAD 2>/dev/null)" != HEAD ]; then
  say "nothing was released: the release checkout is on a branch. It is the check's own and has to be a detached one."; exit 1
fi
# The package configuration here is the mirror's copy (below), hidden from git: the tracked
# one comes back first, so that a change to it on main can be checked out. So does every
# other tracked file a build left changed: this checkout is nobody's to work in. The two
# logs are kept as they are: a line there is a release that was made.
git update-index --no-skip-worktree src/NuGet.config 2>/dev/null
git checkout -q -- . ":(exclude)$DEPLOY_LOG" ":(exclude)$INSTALL_LOG" 2>/dev/null
if [ -n "$(git status --porcelain -- "$DEPLOY_LOG" "$INSTALL_LOG" 2>/dev/null)" ]; then
  git add "$DEPLOY_LOG" "$INSTALL_LOG" && git commit -q -m "docs(release): log lines an earlier release left uncommitted" 2> "$LOGS/$STAMP-push.log" \
    || { say "nothing was released: the release checkout holds log lines of an earlier release that could not be committed."; exit 1; }
fi
git fetch -q origin main 2>/dev/null || wait_for "origin/main could not be fetched"
if ! git merge-base --is-ancestor HEAD origin/main 2>/dev/null; then
  # A log line an earlier release committed here and could not push: it goes to main first,
  # or it would be left behind by the checkout below.
  { git rebase -q origin/main && git push -q origin HEAD:main && git fetch -q origin main; } >> "$LOGS/$STAMP-push.log" 2>&1 \
    || { git rebase --abort 2>/dev/null; say "nothing was released: the release checkout holds a commit that is not on main (an earlier release's log line) and it could not be pushed ($(tail -1 "$LOGS/$STAMP-push.log" | cut -c1-160))."; exit 1; }
fi
git checkout -q --detach origin/main 2>/dev/null \
  || { say "nothing was released: origin/main could not be checked out."; exit 1; }
COMMIT="$(git rev-parse HEAD)"
SHORT="${COMMIT:0:8}"
[ -f "$DESIGNER" ] && touch "$DESIGNER"
if [ -f "$MIRROR_CONFIG" ]; then
  # Lilliput reaches packages only through its mirror.
  cp "$MIRROR_CONFIG" src/NuGet.config && git update-index --skip-worktree src/NuGet.config
fi
# Whether an earlier commit holds everything of this one but documents: the log lines a
# release pushes are themselves a commit on main, and they are no reason to release again
# or to wait for checks again.
same_but_docs() { [ -n "$1" ] && git cat-file -e "$1^{commit}" 2>/dev/null && [ -z "$(git diff --name-only "$1" "$COMMIT" -- . ':(exclude)docs' 2>/dev/null | head -1)" ]; }

# ---------------------------------------------------------------- 2. the checks

ci_at() { python3 -I "$ROOT/scripts/admin-feedback-pr.py" main-ci --at "$1" 2>/dev/null; }
CI="$(ci_at "$COMMIT")"
GREEN=""
case "$CI" in "MAIN CI: green at $SHORT"*) GREEN="$COMMIT" ;; esac
if [ -z "$GREEN" ]; then
  # The newest earlier commit that differs from this one only in documents and is green.
  for earlier in $(git rev-list --first-parent --max-count=8 --skip=1 "$COMMIT" 2>/dev/null); do
    same_but_docs "$earlier" || break
    case "$(ci_at "$earlier")" in "MAIN CI: green at "*) GREEN="$earlier"; break ;; esac
  done
fi
if [ -z "$GREEN" ]; then
  case "$CI" in
    "MAIN CI: red at $SHORT"*)
      say "nothing was released: main's own checks are not green (${CI#MAIN CI: }). Comment \`/release\` again when they are."
      exit 1 ;;
    "MAIN CI: running at $SHORT"*)
      say "waiting: the checks on main's newest commit ($SHORT) are still running. The release starts when they are green, and not at all if they end red."
      exit 3 ;;
    *)
      # Not reported yet in the seconds after a push, or GitHub not answering.
      wait_for "the checks on main's newest commit ($SHORT) cannot be read (${CI#MAIN CI: })" ;;
  esac
fi
if [ "$DRY" = no ]; then
  # From here a step may start: the request no longer waits, so a pass that dies during the
  # release does not have it asked for again, and the status issue says a release runs.
  rm -f "$WAITING"
  echo "$WHAT" > "$OUT/state/releasing" 2>/dev/null
fi

LAST_DEPLOY="$(grep -oE '`[0-9a-f]{40}`' "$DEPLOY_LOG" 2>/dev/null | tail -1 | tr -d '`')"
LAST_INSTALL="$(grep -F "(phone \`$PHONE\`" "$INSTALL_LOG" 2>/dev/null | grep -oE '`[0-9a-f]{40}`' | tail -1 | tr -d '`')"
ahead() { [ -n "$1" ] && git rev-list --count "$1..$COMMIT" 2>/dev/null || echo "?"; }
phone_answers() { xcrun devicectl device info details --device "$DEVICE" >/dev/null 2>&1; }

if [ "$DRY" = yes ]; then
  say "dry run at $SHORT ($(git log -1 --format=%s | cut -c1-80)); the checks are green$([ "$GREEN" = "$COMMIT" ] || echo " at ${GREEN:0:8}, which differs only in documents")."
  [ "$WHAT" = phone ] || { same_but_docs "$LAST_DEPLOY" && say "azure: production already runs everything on main but documents (${LAST_DEPLOY:0:8}), so nothing would be deployed." \
    || say "azure: would back the database up and deploy $SHORT ($(ahead "$LAST_DEPLOY") commits after ${LAST_DEPLOY:0:8}, of which $(git diff --name-only "${LAST_DEPLOY:-$COMMIT}..$COMMIT" -- '*Migrations*' 2>/dev/null | wc -l | tr -d ' ') migration files)."; }
  [ "$WHAT" = azure ] || { same_but_docs "$LAST_INSTALL" && say "phone: $PHONE already runs everything on main but documents (${LAST_INSTALL:0:8}), so nothing would be installed." \
    || say "phone: would build $SHORT and install it on $PHONE ($(ahead "$LAST_INSTALL") commits after ${LAST_INSTALL:0:8}); $(phone_answers && echo 'the phone answers now' || echo 'the phone does not answer now')."; }
  exit 0
fi

# A fresh copy every time: a value set in the environment since the last release has to
# reach this one. azd refuses a symlinked environment folder (scripts/prod-deploy.sh check).
if [ "$WHAT" != phone ]; then
  rm -rf .azure
  cp -Rp "$AZD_ENV" .azure 2>/dev/null || { say "nothing was released: the azd environment could not be copied into the release checkout."; exit 1; }
fi

# ---------------------------------------------------------------- 3. azure

DEPLOYED=no
if [ "$WHAT" != phone ]; then
  if same_but_docs "$LAST_DEPLOY"; then
    say "production already runs everything on main but documents (${LAST_DEPLOY:0:8}, $DEPLOY_LOG), so nothing was deployed."
  else
    # Run directly, never from a trap: its close step restores the server's lock (its header).
    limited "$BACKUP_LIMIT" /bin/bash scripts/prod-db-access.sh backup > "$LOGS/$STAMP-backup.log" 2>&1; code=$?
    if [ "$code" != 0 ]; then
      closed=""
      if [ -e "$DB_ACCESS/rule" ]; then
        # The backup ended with access still open: the firewall rule and the password file.
        limited 300 /bin/bash scripts/prod-db-access.sh close >> "$LOGS/$STAMP-backup.log" 2>&1 \
          && closed=" Access to the database, which it had left open, was closed again." \
          || closed=" ACCESS TO THE DATABASE IS STILL OPEN: run scripts/prod-db-access.sh close."
      fi
      say "production was not deployed: the database backup failed ($([ "$code" = 142 ] && echo "stopped at $BACKUP_LIMIT seconds" || why_of backup)).$closed Its output is in $(kept_as backup)."
      FAILED=yes
    else
      limited "$DEPLOY_LIMIT" /bin/bash scripts/prod-deploy.sh deploy > "$LOGS/$STAMP-deploy.log" 2>&1; code=$?
      backup="$(sed -n 's/^backup: [^ ]* //p' "$LOGS/$STAMP-backup.log" | tail -1)"
      if [ "$code" != 0 ]; then
        say "the production deploy of $SHORT did not pass ($([ "$code" = 142 ] && echo "stopped at $DEPLOY_LIMIT seconds" || why_of deploy)). Its output is in $(kept_as deploy); a backup was taken first${backup:+ $backup}. Production may be running the new revision: scripts/prod-deploy.sh after says."
        FAILED=yes
      elif ! grep -qF "\`$COMMIT\`" "$DEPLOY_LOG" || [ -z "$(git status --porcelain -- "$DEPLOY_LOG")" ]; then
        # The deploy script ends well, too, when azd made no new revision.
        say "the deploy of $SHORT ended without a new line in $DEPLOY_LOG, so production is not known to run it. Its output is in $(kept_as deploy)."
        FAILED=yes
      else
        DEPLOYED=yes
        say "production runs $SHORT since $(his_time) ($(grep -oE 'API revision `[^`]*`' "$DEPLOY_LOG" | tail -1 | tr -d '`'); $(ahead "$LAST_DEPLOY") commits after ${LAST_DEPLOY:0:8}). A backup was taken first${backup:+ $backup}."
      fi
    fi
  fi
fi

# ---------------------------------------------------------------- 4. the phone

INSTALLED=no
app_pids() { xcrun devicectl device info processes --device "$DEVICE" 2>/dev/null | grep 'SentenceStudio.Native.iOS' | awk '{print $1}' | grep -E '^[0-9]+$'; }
end_the_app() {
  local pid
  for pid in $(app_pids); do
    xcrun devicectl device process terminate --device "$DEVICE" --pid "$pid" >/dev/null 2>&1
  done
  sleep 3
  # A suspended app does not end when asked (2026-11-10): what is left is ended by force.
  for pid in $(app_pids); do
    xcrun devicectl device process signal --device "$DEVICE" --pid "$pid" --signal SIGKILL >/dev/null 2>&1
  done
  sleep 2
}
if [ "$WHAT" = all ] && [ "$FAILED" = yes ]; then
  # The app is built to talk to what production runs.
  say "$PHONE was left as it is, because production was not deployed. \`/release phone\` installs on the phone alone."
elif [ "$WHAT" != azure ]; then
  if same_but_docs "$LAST_INSTALL"; then
    say "$PHONE already runs everything on main but documents (${LAST_INSTALL:0:8}, $INSTALL_LOG), so nothing was installed."
  elif ! phone_answers; then
    # Before the build, which takes half an hour.
    say "$PHONE was not updated: it does not answer. Wake and unlock it, then comment \`/release phone\`."
    FAILED=yes
  else
    limited "$BUILD_LIMIT" /bin/bash scripts/ios-phone.sh "$PHONE" > "$LOGS/$STAMP-phone.log" 2>&1; code=$?
    if [ "$code" = 1 ] && grep -q "is running on $PHONE" "$LOGS/$STAMP-phone.log"; then
      end_the_app
      limited "$INSTALL_LIMIT" /bin/bash scripts/ios-phone.sh "$PHONE" --no-build >> "$LOGS/$STAMP-phone.log" 2>&1; code=$?
    fi
    if [ "$code" != 2 ]; then
      say "$PHONE was not updated: $([ "$code" = 142 ] && echo "the build was stopped at $BUILD_LIMIT seconds" || why_of phone). The output is in $(kept_as phone). Comment \`/release phone\` to try the phone alone."
      FAILED=yes
    else
      limited "$INSTALL_LIMIT" /bin/bash scripts/ios-phone.sh "$PHONE" --yes --no-build >> "$LOGS/$STAMP-phone.log" 2>&1; code=$?
      if grep -qF "\`$COMMIT\`" "$INSTALL_LOG" && [ -n "$(git status --porcelain -- "$INSTALL_LOG")" ]; then
        # The line is written once the app is on the phone, before the launch.
        INSTALLED=yes
        say "$PHONE runs $SHORT since $(his_time)$([ "$code" = 0 ] && ! grep -q '^WARN' "$LOGS/$STAMP-phone.log" || echo ' (installed; it was not seen running after, which a locked phone does: open the app)')."
      else
        say "$PHONE was not updated, or was and is not recorded: $(why_of phone 'FAIL|STOP|WARN'). The output is in $(kept_as phone)."
        FAILED=yes
      fi
    fi
  fi
fi

# ---------------------------------------------------------------- 5. the logs, on main

changed="$(git status --porcelain -- "$DEPLOY_LOG" "$INSTALL_LOG" 2>/dev/null)"
if [ -n "$changed" ]; then
  case "$changed" in
    *"$DEPLOY_LOG"*"$INSTALL_LOG"*|*"$INSTALL_LOG"*"$DEPLOY_LOG"*) what="production and $PHONE run" ;;
    *"$DEPLOY_LOG"*) what="production runs" ;;
    *) what="$PHONE runs" ;;
  esac
  if git add "$DEPLOY_LOG" "$INSTALL_LOG" \
     && git commit -q -m "docs(release): $what $SHORT, $(his_time)" 2> "$LOGS/$STAMP-push.log" \
     && git fetch -q origin main 2>> "$LOGS/$STAMP-push.log" \
     && { git merge-base --is-ancestor origin/main HEAD 2>/dev/null || git rebase -q origin/main 2>> "$LOGS/$STAMP-push.log"; } \
     && git push -q origin HEAD:main 2>> "$LOGS/$STAMP-push.log"; then
    say "the log lines are on main ($(git rev-parse --short HEAD))."
  else
    git rebase --abort 2>/dev/null
    say "the log lines could not be committed and pushed to main ($(tail -1 "$LOGS/$STAMP-push.log" | cut -c1-160)); they are kept in the release checkout, and the next \`/release\` pushes them first."
    FAILED=yes
  fi
fi

# Keep the last 60 step logs.
ls -1t "$LOGS"/*.log 2>/dev/null | tail -n +61 | while read -r old; do rm -f "$old"; done
[ "$FAILED" = yes ] && exit 1
exit 0
