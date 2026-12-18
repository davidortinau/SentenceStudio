#!/bin/bash
# The native iOS app on a simulator of your own, against a stack of your own, with the Ailoha
# agent in it so it can be driven by control id. Made for a fix session of the feedback check
# (docs/admin-feedback-fix.md, "Running the app"); it works for anyone whose simulators and
# Ailoha files are where it looks.
#
#   scripts/session-sim.sh up [--api URL]
#       Boots the simulator (making it the first time, with accessibility on) at the default
#       text size, builds the app with the Ailoha agent against the API, installs and
#       launches it, and prints
#       UDID=<simulator> and AILOHA_AGENT_PORT=<the app's agent>. The API is this worktree's
#       session stack (scripts/session-stack.sh up) unless --api names another. The app starts
#       signed out and empty every time: an earlier run's app and the simulator's keychain are
#       removed first, because a sign-in kept from another stack is refused by this one (401)
#       and the app then shows a signed-in screen that cannot load anything.
#   scripts/session-sim.sh signin
#       Signs in as e2e@test.local (docs/local-dev-test-accounts.md) and starts the app again,
#       which drops the system's "Save Password?" sheet. Prints the agent's port again: it can
#       change when the app starts again.
#   scripts/session-sim.sh locale ko|en
#       Shows the app in Korean (or English) and keeps it signed in. The iOS app takes its
#       language from the profile's display language, not from the simulator: this sets that
#       (scripts/session-stack.sh display-language, so the web app follows too), sets the app's
#       own AppleLanguages and AppleLocale (system controls, dates), starts the app again and
#       waits until its tabs are in that language. Prints the agent's port again.
#   scripts/session-sim.sh port                 prints AILOHA_AGENT_PORT=<port> of the running app
#   scripts/session-sim.sh screenshot <file>    a PNG of the simulator's screen, recorded as a run
#                                               (scripts/session-runs.sh) of the code `up` built
#   scripts/session-sim.sh down                 shuts the simulator down
#
# Drive the app with `AILOHA_AGENT_PORT=<port> ailoha ios ui tree|tap|fill ...`. ALWAYS give the
# port this script printed: other apps on this Mac have agents on the neighbouring ports, they
# are not yours, and a command without the port can land on one of them. (The ailoha a fix
# session has refuses to run without a port of that user's own: scripts/session-ailoha.sh.)
#
# It never uses the API on port 5081, which is the Captain's own stack. The only simulator it
# makes, resets or shuts down is the one named SESSION_SIM_NAME ("Session iPad").
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
AILOHA_HOME="${SESSION_AILOHA_HOME:-/Users/Shared/sstudio-feedback/ailoha}"
AGENT="$AILOHA_HOME/AilohaAgent.xcframework"
AILOHA="$AILOHA_HOME/bin/ailoha"
NAME="${SESSION_SIM_NAME:-Session iPad}"
TYPE="${SESSION_SIM_TYPE:-iPad Pro 11-inch (M5)}"
BUNDLE=com.simplyprofound.sentencestudio.native.debug
HEAD_DIR="$ROOT/src/SentenceStudio.Native.iOS"
SHIM="$HEAD_DIR/obj/ailoha-debug/AilohaDebugShim.xcframework"
# Outside the worktree: the source tree the installed app was built from.
STATE="${TMPDIR:-/tmp}/sstudio-session-sim-$(printf '%s' "$ROOT" | shasum | cut -c1-12)"
STACK="$ROOT/scripts/session-stack.sh"

say() { printf '%s\n' "$*" >&2; }
stop() { say "STOP: $*"; exit 1; }

# The simulator's UDID, or nothing when it has not been made.
udid() {
  xcrun simctl list devices -j 2>/dev/null | python3 -c '
import json, sys
name = sys.argv[1]
for devices in json.load(sys.stdin).get("devices", {}).values():
    for device in devices:
        if device.get("name") == name and device.get("isAvailable", True):
            print(device["udid"])
            sys.exit(0)' "$NAME"
}

# Makes the simulator. simctl says which runtime it took on standard error; the UDID is its
# only standard output.
make() {
  local made
  made="$(xcrun simctl create "$NAME" "$TYPE" 2>/dev/null | tail -1)"
  case "$made" in ????????-????-????-????-????????????) ;; *) stop "the simulator \"$NAME\" ($TYPE) could not be made." ;; esac
  say "made the simulator \"$NAME\"; its first boot takes about two minutes"
  printf '%s\n' "$made"
}

# Boots the simulator with accessibility on. SwiftUI builds its accessibility elements only
# when it is, and without them Ailoha sees text fields and nothing else. The setting is read
# at boot, so a simulator that does not have it yet (a new one, or one whose first run was cut
# short) gets it and is booted again.
boot() {
  xcrun simctl boot "$UDID" >/dev/null 2>&1
  xcrun simctl bootstatus "$UDID" -b >/dev/null 2>&1 || stop "the simulator \"$NAME\" did not boot."
  [ "$(xcrun simctl spawn "$UDID" defaults read com.apple.Accessibility ApplicationAccessibilityEnabled 2>/dev/null)" = 1 ] && return 0
  xcrun simctl spawn "$UDID" defaults write com.apple.Accessibility AccessibilityEnabled -bool true \
    && xcrun simctl spawn "$UDID" defaults write com.apple.Accessibility ApplicationAccessibilityEnabled -bool true \
    || stop "accessibility could not be turned on in \"$NAME\"."
  xcrun simctl shutdown "$UDID" >/dev/null 2>&1
  xcrun simctl boot "$UDID" >/dev/null 2>&1
  xcrun simctl bootstatus "$UDID" -b >/dev/null 2>&1 || stop "the simulator \"$NAME\" did not boot again."
}

need_device() {
  UDID="$(udid)"
  [ -n "$UDID" ] || stop "there is no simulator \"$NAME\": run $0 up first."
}

# The port the running app's agent listens on. It is read from the app's own process, so it is
# never another app's, and it counts only when it answers as the agent of this app: the
# process may listen on other ports too. Waits up to $1 seconds for it.
agent_port() {
  local waited=0 pid port
  while [ "$waited" -lt "${1:-30}" ]; do
    pid="$(xcrun simctl spawn "$UDID" launchctl list 2>/dev/null | awk -v b="UIKitApplication:$BUNDLE" 'index($3, b) == 1 {print $1}' | head -1)"
    case "$pid" in ""|*[!0-9]*) ;; *)
      for port in $(lsof -nP -a -p "$pid" -iTCP -sTCP:LISTEN 2>/dev/null | awk 'NR > 1 {sub(/.*:/, "", $9); print $9}' | sort -u); do
        case "$port" in ""|*[!0-9]*) continue ;; esac
        case "$(AILOHA_AGENT_PORT="$port" "$AILOHA" ios device app --json 2>/dev/null)" in
          *"\"$BUNDLE\""*) printf '%s\n' "$port"; return 0 ;;
        esac
      done ;;
    esac
    sleep 1; waited=$((waited + 1))
  done
  return 1
}

# What the app shows, by control id; nothing when the agent does not answer. Read whole before
# it is searched: under pipefail, a grep that stops at its first match fails the pipeline.
screen() { AILOHA_AGENT_PORT="$1" "$AILOHA" ios ui tree --no-json 2>/dev/null || true; }
on_sign_in() { case "$1" in *native.auth.submit*) return 0 ;; esac; return 1; }
signed_in() { case "$1" in *native.auth.submit*) return 1 ;; *native.dashboard.*|*native.tab.*) return 0 ;; esac; return 1; }

report() {
  local port
  port="$(agent_port 30)" || stop "the app is not running with an Ailoha agent on \"$NAME\"."
  printf 'UDID=%s\nAILOHA_AGENT_PORT=%s\n' "$UDID" "$port"
}

up() {
  local api=""
  while [ $# -gt 0 ]; do
    case "$1" in
      --api) [ $# -ge 2 ] || stop "--api needs an address."; api="$2"; shift 2 ;;
      *) stop "unknown option: $1" ;;
    esac
  done
  [ -n "$api" ] || api="$("$ROOT/scripts/session-stack.sh" urls 2>/dev/null | sed -n 's/^API=//p')"
  [ -n "$api" ] || stop "no API: start a stack with scripts/session-stack.sh up, or pass --api."
  case "$api" in *:5081|*:5081/*) stop "$api is the Captain's stack; this never uses it." ;; esac
  [ -f "$AGENT/Info.plist" ] && [ -x "$AILOHA" ] || stop "the Ailoha agent and command are not in $AILOHA_HOME."

  UDID="$(udid)"
  [ -n "$UDID" ] || UDID="$(make)" || exit 1
  boot
  # The text size the simulator came with can be any (the session image's was the largest
  # accessibility size): start at the iOS default, so screenshots show the app as it normally
  # looks. `xcrun simctl ui "$UDID" content_size <size>` sets another for a check that needs it.
  xcrun simctl ui "$UDID" content_size large >/dev/null 2>&1 \
    || stop "the text size of \"$NAME\" could not be set to the default."

  # The shim is made again each time: one linked against an older agent than the published
  # one starts an app that spins without ever drawing.
  rm -rf "$HEAD_DIR/obj/ailoha-debug"
  bash "$HEAD_DIR/scripts/build-ailoha-debug.sh" "$AGENT" > "${TMPDIR:-/tmp}/sstudio-session-shim.log" 2>&1 \
    || { tail -5 "${TMPDIR:-/tmp}/sstudio-session-shim.log" >&2; stop "the Debug Ailoha shim did not build."; }
  # Nothing of an earlier run: its app, its data and the tokens it kept in the keychain.
  xcrun simctl terminate "$UDID" "$BUNDLE" >/dev/null 2>&1
  xcrun simctl uninstall "$UDID" "$BUNDLE" >/dev/null 2>&1
  xcrun simctl keychain "$UDID" reset >/dev/null 2>&1
  mkdir -p "$STATE" || stop "$STATE could not be made."
  rm -f "$STATE/src-tree"
  local tree
  tree="$("$ROOT/scripts/session-src-tree.sh")" || stop "the source tree could not be read (scripts/session-src-tree.sh)."
  "$ROOT/scripts/ios-sim.sh" "$UDID" --api "$api" -- \
      "-p:AilohaAgentXCFramework=$AGENT" "-p:AilohaDebugShimXCFramework=$SHIM" >&2 \
    || stop "the app did not build or start (scripts/ios-sim.sh)."
  printf '%s\n' "$tree" > "$STATE/src-tree"
  # A new install has no AppleLanguages of its own: give it the profile's language again.
  if [ "$(current_locale)" = ko ]; then
    apple_languages ko && xcrun simctl terminate "$UDID" "$BUNDLE" >/dev/null 2>&1
    xcrun simctl launch "$UDID" "$BUNDLE" >/dev/null 2>&1 || stop "the app did not start again."
  fi
  report
}

# The display language of this worktree's stack (en when there is none).
current_locale() {
  local locale
  locale="$("$STACK" display-language 2>/dev/null)"
  case "$locale" in ko) echo ko ;; *) echo en ;; esac
}

# The app's own language preferences, in its container (it must be installed).
apple_languages() {
  local data prefs language locale
  case "$1" in ko) language=ko; locale=ko_KR ;; *) language=en; locale=en_US ;; esac
  data="$(xcrun simctl get_app_container "$UDID" "$BUNDLE" data 2>/dev/null)"
  [ -d "$data" ] || stop "the app is not installed on \"$NAME\": run $0 up first."
  prefs="$data/Library/Preferences/$BUNDLE"
  xcrun simctl spawn "$UDID" defaults write "$prefs" AppleLanguages -array "$language" >/dev/null 2>&1 \
    && xcrun simctl spawn "$UDID" defaults write "$prefs" AppleLocale -string "$locale" >/dev/null 2>&1 \
    || stop "the app's language preferences could not be written."
}

# True when the tab bar in the tree $1 is in $2 (ko or en): Study, Library and Settings
# in English, or labels in Hangul and none of those.
tabs_in() {
  printf '%s' "$1" | python3 -I -c '
import re, sys
labels = re.findall(r"automationId=\"native\.tab\.[a-z]+\" text=\"([^\"]*)\"", sys.stdin.read())
english = [l for l in labels if l in ("Study", "Library", "Settings")]
korean = [l for l in labels if re.search("[\uac00-\ud7a3]", l)]
sys.exit(0 if (korean and not english if sys.argv[1] == "ko" else english and not korean) else 1)' "$2"
}

locale_cmd() {
  local locale="${1:-}" port waited=0 shown
  case "$locale" in ko|en) ;; *) stop "locale ko|en" ;; esac
  need_device
  "$STACK" display-language "$locale" || stop "the profile's display language could not be set (is the stack up?)."
  xcrun simctl terminate "$UDID" "$BUNDLE" >/dev/null 2>&1
  apple_languages "$locale"
  xcrun simctl launch "$UDID" "$BUNDLE" >/dev/null 2>&1 || stop "the app did not start again."
  port="$(agent_port 30)" || stop "the app did not come back with an Ailoha agent."
  # The app reads the new display language when it has synced the profile.
  until shown="$(screen "$port")"; signed_in "$shown" && tabs_in "$shown" "$locale"; do
    waited=$((waited + 1))
    if [ "$waited" -ge 60 ]; then
      signed_in "$shown" || stop "the app does not show a signed-in screen: run $0 signin."
      stop "the app is signed in but its tabs are not in $locale after 60 s."
    fi
    sleep 1
  done
  say "the app shows $locale"
  printf 'UDID=%s\nAILOHA_AGENT_PORT=%s\n' "$UDID" "$port"
}

screenshot() {
  local file="${1:-}" tree
  [ -n "$file" ] || stop "name the file for the screenshot."
  need_device
  xcrun simctl io "$UDID" screenshot "$file" >/dev/null 2>&1 || stop "no screenshot: is the simulator booted?"
  say "wrote $file"
  tree="$(cat "$STATE/src-tree" 2>/dev/null)"
  [ -n "$tree" ] || { say "the app was not built by $0 up, so the run is recorded with source \"unknown\"."; tree=unknown; }
  "$ROOT/scripts/session-runs.sh" record ios "$(current_locale)" "$tree" "$file"
}

signin() {
  need_device
  local port password waited=0 shown
  port="$(agent_port 30)" || stop "the app is not running with an Ailoha agent on \"$NAME\"; run $0 up first."
  password="$(sed -n 's/.*`e2e@test.local` | `\([^`]*\)`.*/\1/p' "$ROOT/docs/local-dev-test-accounts.md" | head -1)"
  [ -n "$password" ] || stop "the test account is not in docs/local-dev-test-accounts.md."
  # The form takes a moment to appear after the app starts.
  until shown="$(screen "$port")"; on_sign_in "$shown"; do
    waited=$((waited + 1))
    [ "$waited" -lt 15 ] || stop "the app is not on its sign-in screen. If it shows a signed-in screen, that sign-in is from an earlier run: run $0 up again, which starts the app signed out."
    sleep 1
  done
  export AILOHA_AGENT_PORT="$port"
  "$AILOHA" ios ui fill tid:native.auth.email e2e@test.local >/dev/null 2>&1 \
    && "$AILOHA" ios ui fill tid:native.auth.password "$password" >/dev/null 2>&1 \
    && "$AILOHA" ios ui tap tid:native.auth.submit >/dev/null 2>&1 \
    || stop "the sign-in form could not be filled."
  # Signed in when the app shows a screen behind the sign-in, not merely when the form is
  # gone: an agent that stopped answering shows nothing at all.
  waited=0
  until shown="$(screen "$port")"; signed_in "$shown"; do
    waited=$((waited + 1))
    [ "$waited" -lt 30 ] || stop "no signed-in screen after 30 s: the stack refused the sign-in, the stack is not up, or the app stopped."
    sleep 1
  done
  # The system asks to save the password in a sheet Ailoha cannot reach; a fresh start has none.
  xcrun simctl terminate "$UDID" "$BUNDLE" >/dev/null 2>&1
  xcrun simctl launch "$UDID" "$BUNDLE" >/dev/null 2>&1 || stop "the app did not start again."
  port="$(agent_port 30)" || stop "the app did not come back with an Ailoha agent after the sign-in."
  waited=0
  until shown="$(screen "$port")"; signed_in "$shown"; do
    waited=$((waited + 1))
    [ "$waited" -lt 20 ] || stop "the app started again but does not show a signed-in screen."
    sleep 1
  done
  say "signed in as e2e@test.local"
  printf 'UDID=%s\nAILOHA_AGENT_PORT=%s\n' "$UDID" "$port"
}

case "${1:-}" in
  up) shift; up "$@" ;;
  signin) signin ;;
  locale) locale_cmd "${2:-}" ;;
  port) need_device; report ;;
  screenshot) screenshot "${2:-}" ;;
  down) need_device; xcrun simctl shutdown "$UDID" >/dev/null 2>&1; say "shut down" ;;
  *) sed -n '2,/^set -uo pipefail/p' "$0" | sed -e '$d' -e 's/^# \{0,1\}//' >&2; exit 2 ;;
esac
