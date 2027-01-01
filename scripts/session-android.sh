#!/bin/bash
# The native Android app on an emulator of your own or on one of the Captain's dev phones,
# against a stack of your own, with the Ailoha agent in it. Made for a fix session of the
# feedback check (docs/admin-feedback-fix.md, "Running the app", "On Android"); the tools are the
# shared ones in /Users/Shared/sstudio-tools (an Android SDK, the JDK of this Mac).
#
#   scripts/session-android.sh build emulator|phone
#       Builds the Debug app as com.simplyprofound.sentencestudio.compose.session (never the
#       developer's own Debug id) against this worktree's session stack, and prints APK=<file>.
#   scripts/session-android.sh emulator up      boots "SessionPhone" afresh (data wiped), prints ANDROID_SERIAL
#   scripts/session-android.sh emulator start   installs the last build, starts it, prints AILOHA_AGENT_PORT
#   scripts/session-android.sh emulator signin  signs in as e2e@test.local (remembered), prints AILOHA_AGENT_PORT
#   scripts/session-android.sh emulator locale ko|en
#       Shows the app in Korean (or English). Signed in, the Android app shows the profile's
#       Display language (issue 855; an unset one shows English, as on iOS and the web), so
#       this sets the profile (scripts/session-stack.sh display-language, so iOS and the web
#       follow too), sets the app's own locale for system text (cmd locale set-app-locales),
#       starts the app again (still signed in) and prints AILOHA_AGENT_PORT again.
#       `emulator up` starts the app's own locale in English.
#   scripts/session-android.sh emulator screenshot <file>
#                                               a PNG, recorded as a run (scripts/session-runs.sh)
#                                               of the code the last build was made from
#   scripts/session-android.sh emulator down
#   scripts/session-android.sh phone list       the phones, and whether one is free
#   scripts/session-android.sh phone take <pixel8>
#   scripts/session-android.sh phone start      installs the last build, starts and pins it,
#                                               carries the stack's API port to the phone, prints AILOHA_AGENT_PORT
#   scripts/session-android.sh phone tap <x> <y> | swipe <x1> <y1> <x2> <y2> | text "<ascii>" | key <BACK|ENTER|...>
#   scripts/session-android.sh phone screenshot <file> | logs   (a screenshot is recorded as a run)
#   scripts/session-android.sh phone give       gives the phone back (your app is removed from it)
#
# The phones are reached only through the relay (scripts/phone-relay.py), which does these
# things and nothing else, to your app only, while it is pinned in front. There is no adb to
# the phones for you, and nothing here goes around that. Phone coordinates are the screen's
# pixels, as a screenshot shows them. The native app needs Android 16 (API 36): of the phones
# only the Pixel 8 runs it.
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
TOOLS="${SESSION_ANDROID_TOOLS:-/Users/Shared/sstudio-tools}"
export ANDROID_HOME="$TOOLS/android-sdk"
export JAVA_HOME="${JAVA_HOME:-$(/usr/libexec/java_home 2>/dev/null)}"
export ANDROID_USER_HOME="$HOME/Library/Android/user"
export ANDROID_AVD_HOME="$HOME/Library/Android/avd"
# An adb server of this user's own: another port, no USB, and no looking for emulators by
# port (it would find the Captain's); the emulator is connected by its address.
export ANDROID_ADB_SERVER_PORT=5137 ADB_USB=0 ADB_LOCAL_TRANSPORT_MAX_PORT=5554
ADB="$ANDROID_HOME/platform-tools/adb"
EMULATOR="$ANDROID_HOME/emulator/emulator"
AVD=SessionPhone
EMU_PORT=5680
EMU_SERIAL="127.0.0.1:$((EMU_PORT + 1))"
PACKAGE=com.simplyprofound.sentencestudio.compose.session
PROJECT="$ROOT/src/SentenceStudio.Native.Android/SentenceStudio.Native.Android.csproj"
STATE="${TMPDIR:-/tmp}/sstudio-session-android"
RELAY="${PHONE_RELAY_DIR:-/Users/Shared/sstudio-phone-relay}"
AILOHA="${SESSION_AILOHA:-/Users/Shared/sstudio-feedback/ailoha/bin/ailoha}"
# Ailoha's ports on this Mac for your app: the emulator's, and the phone's (a forwarder of
# this user's own, so the ailoha command a session has accepts it).
EMU_AILOHA=9351
PHONE_AILOHA=9361
mkdir -p "$STATE"

say() { printf '%s\n' "$*" >&2; }
stop() { say "STOP: $*"; exit 1; }

api_port() {
  local api
  api="$("$ROOT/scripts/session-stack.sh" urls 2>/dev/null | sed -n 's/^API=//p')"
  [ -n "$api" ] || stop "no session stack: scripts/session-stack.sh up first."
  api="${api%/}"; printf '%s\n' "${api##*:}"
}

build() {
  local target="${1:-}" port host config
  case "$target" in emulator) host=10.0.2.2 ;; phone) host=127.0.0.1 ;; *) stop "build emulator|phone" ;; esac
  port="$(api_port)"
  [ -d "$ANDROID_HOME" ] || stop "the shared Android SDK is not in $ANDROID_HOME."
  # A fix worktree's src/NuGet.config is the mirror's (the runner puts it there); elsewhere,
  # RestoreConfigFile in the environment names the mirror's.
  config="${RestoreConfigFile:-$ROOT/src/NuGet.config}"
  local tree
  rm -f "$STATE/apk-src-tree"
  tree="$("$ROOT/scripts/session-src-tree.sh")" || stop "the source tree could not be read (scripts/session-src-tree.sh)."
  dotnet build "$PROJECT" -f net11.0-android -c Debug -t:SignAndroidPackage \
    -p:ApplicationId="$PACKAGE" -p:NativeAndroidApiUrl="http://$host:$port/" \
    -p:AndroidSdkDirectory="$ANDROID_HOME" -p:JavaSdkDirectory="$JAVA_HOME" \
    -p:AilohaArtifactsDir="$TOOLS/ailoha-android-compose" \
    -p:RestoreConfigFile="$config" -p:NuGetAudit=false -nologo -v:q >&2 || stop "the build failed (above)."
  local apk="$ROOT/src/SentenceStudio.Native.Android/bin/Debug/net11.0-android/$PACKAGE-Signed.apk"
  [ -f "$apk" ] || stop "the build left no $apk."
  printf '%s\n' "$apk" > "$STATE/apk"; printf '%s\n' "$target" > "$STATE/apk-target"
  printf '%s\n' "$tree" > "$STATE/apk-src-tree"
  echo "APK=$apk"
}

last_apk() {
  local apk target
  apk="$(cat "$STATE/apk" 2>/dev/null)"; target="$(cat "$STATE/apk-target" 2>/dev/null)"
  [ -f "$apk" ] || stop "nothing built yet: scripts/session-android.sh build $1."
  [ "$target" = "$1" ] || stop "the last build was for the $target; build $1 first (the API address differs)."
  printf '%s\n' "$apk"
}

emulator() {
  case "${1:-}" in
    up)
      [ -d "$ANDROID_AVD_HOME/$AVD.avd" ] || stop "there is no emulator named $AVD for this user."
      "$ADB" start-server >/dev/null 2>&1
      if ! "$ADB" -s "$EMU_SERIAL" get-state >/dev/null 2>&1; then
        "$EMULATOR" -avd "$AVD" -port "$EMU_PORT" -no-window -no-audio -no-boot-anim -no-snapshot \
          -wipe-data -gpu swiftshader_indirect < /dev/null > "$STATE/emulator.log" 2>&1 &
        disown
      fi
      local waited=0 booted=""
      while [ "$waited" -lt 300 ]; do
        "$ADB" connect "$EMU_SERIAL" >/dev/null 2>&1
        booted="$("$ADB" -s "$EMU_SERIAL" shell getprop sys.boot_completed 2>/dev/null | tr -d '\r')"
        [ "$booted" = 1 ] && break
        sleep 5; waited=$((waited + 5))
      done
      [ "$booted" = 1 ] || stop "the emulator did not start in five minutes ($STATE/emulator.log)."
      echo "ANDROID_SERIAL=$EMU_SERIAL"
      ;;
    start)
      local apk; apk="$(last_apk emulator)"
      "$ADB" -s "$EMU_SERIAL" install -r -t "$apk" >&2 || stop "the install failed."
      "$ADB" -s "$EMU_SERIAL" reverse --remove-all >/dev/null 2>&1
      launch_emulator_app
      ;;
    signin) emulator_signin ;;
    locale)
      local tag
      case "${2:-}" in ko) tag=ko-KR ;; en) tag=en-US ;; *) stop "emulator locale ko|en" ;; esac
      "$ADB" -s "$EMU_SERIAL" shell pm path "$PACKAGE" >/dev/null 2>&1 || stop "the app is not installed: emulator start first."
      "$ROOT/scripts/session-stack.sh" display-language "$2" \
        || stop "the profile's display language could not be set (is the stack up?)."
      "$ADB" -s "$EMU_SERIAL" shell cmd locale set-app-locales "$PACKAGE" --locales "$tag" >&2 \
        || stop "the app's locale could not be set."
      "$ADB" -s "$EMU_SERIAL" shell am force-stop "$PACKAGE" >/dev/null 2>&1
      launch_emulator_app
      say "the app's locale is $tag: check the screen before you rely on it"
      ;;
    screenshot)
      [ -n "${2:-}" ] || stop "screenshot <file>"
      "$ADB" -s "$EMU_SERIAL" exec-out screencap -p > "$2" || stop "no screenshot: is the emulator up?"
      echo "$2"
      record_run "$2" "$(profile_locale)"
      ;;
    down)
      # "adb emu kill" needs an emulator-<port> serial, which this adb never makes (it does not
      # look for emulators by port), so the emulator is ended as this user's process.
      pkill -u "$(id -u)" -f "qemu-system.* -avd $AVD " >/dev/null 2>&1
      local waited=0
      while pgrep -u "$(id -u)" -f "qemu-system.* -avd $AVD " >/dev/null 2>&1 && [ "$waited" -lt 20 ]; do sleep 1; waited=$((waited + 1)); done
      pkill -KILL -u "$(id -u)" -f "qemu-system.* -avd $AVD " >/dev/null 2>&1
      "$ADB" kill-server >/dev/null 2>&1
      echo "The emulator is down."
      ;;
    *) stop "emulator up|start|signin|locale ko|en|screenshot <file>|down" ;;
  esac
}

# Records a screenshot as an Android run of the last build's code. $1 the file, $2 the locale.
# Signed in, the app shows the profile's display language (issue 855), so that is the one a
# screenshot records: the one session-stack.sh display-language last set.
profile_locale() {
  case "$("$ROOT/scripts/session-stack.sh" display-language 2>/dev/null)" in ko) echo ko ;; *) echo en ;; esac
}

record_run() {
  local tree
  tree="$(cat "$STATE/apk-src-tree" 2>/dev/null)"
  [ -n "$tree" ] || { say "the last build's source is not recorded, so the run is recorded with source \"unknown\"."; tree=unknown; }
  "$ROOT/scripts/session-runs.sh" record android "$2" "$tree" "$1"
}

# Starts the installed app (again) and forwards the Ailoha port; prints AILOHA_AGENT_PORT.
launch_emulator_app() {
  local activity
  activity="$("$ADB" -s "$EMU_SERIAL" shell cmd package resolve-activity --brief "$PACKAGE" | tail -1 | tr -d '\r')"
  "$ADB" -s "$EMU_SERIAL" shell am start -W -n "$activity" >/dev/null || stop "the app did not start."
  "$ADB" -s "$EMU_SERIAL" forward "tcp:$EMU_AILOHA" tcp:9234 >/dev/null || stop "the Ailoha port could not be forwarded."
  echo "AILOHA_AGENT_PORT=$EMU_AILOHA"
}

# What the app on the emulator shows, by control id; nothing when the agent does not answer.
emulator_screen() { AILOHA_AGENT_PORT="$EMU_AILOHA" "$AILOHA" -p android ui tree --no-json 2>/dev/null || true; }
emulator_signed_in() { case "$1" in *native.auth.submit*) return 1 ;; *native.dashboard.*|*native.tab.*) return 0 ;; esac; return 1; }

emulator_signin() {
  local password waited=0 shown
  [ -x "$AILOHA" ] || stop "there is no ailoha command at $AILOHA."
  password="$(sed -n 's/.*`e2e@test.local` | `\([^`]*\)`.*/\1/p' "$ROOT/docs/local-dev-test-accounts.md" | head -1)"
  [ -n "$password" ] || stop "the test account is not in docs/local-dev-test-accounts.md."
  until shown="$(emulator_screen)"; case "$shown" in *native.auth.submit*) true ;; *) false ;; esac; do
    emulator_signed_in "$shown" && { say "already signed in"; echo "AILOHA_AGENT_PORT=$EMU_AILOHA"; return 0; }
    # The sign-in is behind the first screen, and "Create Account" can be the form that is open.
    case "$shown" in
      *native.auth.register.back*) AILOHA_AGENT_PORT="$EMU_AILOHA" "$AILOHA" -p android ui tap tid:native.auth.register.back >/dev/null 2>&1 ;;
      *native.start.begin*) AILOHA_AGENT_PORT="$EMU_AILOHA" "$AILOHA" -p android ui tap tid:native.start.account >/dev/null 2>&1 ;;
    esac
    waited=$((waited + 1))
    [ "$waited" -lt 30 ] || stop "the app is not on its sign-in screen (emulator start first)."
    sleep 1
  done
  export AILOHA_AGENT_PORT="$EMU_AILOHA"
  "$AILOHA" -p android ui fill tid:native.auth.email e2e@test.local >/dev/null 2>&1 \
    && "$AILOHA" -p android ui fill tid:native.auth.password "$password" >/dev/null 2>&1 \
    || stop "the sign-in form could not be filled."
  # Remembered, so the app stays signed in when it starts again (emulator locale).
  case "$(emulator_screen)" in
    *'automationId="native.auth.remember"'*'[checked]'*) ;;
    *) "$AILOHA" -p android ui tap tid:native.auth.remember >/dev/null 2>&1 ;;
  esac
  "$AILOHA" -p android ui tap tid:native.auth.submit >/dev/null 2>&1 || stop "Sign In could not be tapped."
  waited=0
  until shown="$(emulator_screen)"; emulator_signed_in "$shown"; do
    waited=$((waited + 1))
    [ "$waited" -lt 30 ] || stop "no signed-in screen after 30 s: the stack refused the sign-in, the stack is not up, or the app stopped."
    sleep 1
  done
  say "signed in as e2e@test.local"
  echo "AILOHA_AGENT_PORT=$EMU_AILOHA"
}

# One request to the relay; prints its reply's fields, or stops with its error.
relay() {
  python3 -I - "$RELAY/relay.sock" "$1" <<'EOF'
import json, socket, sys
conn = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
try:
    conn.connect(sys.argv[1])
except OSError as e:
    print("STOP: the phone relay is not running (" + str(e) + "); the phones cannot be used now.", file=sys.stderr); sys.exit(1)
conn.sendall(sys.argv[2].encode() + b"\n")
data = b""
while True:
    chunk = conn.recv(1 << 20)
    if not chunk: break
    data += chunk
reply = json.loads(data)
if not reply.get("ok"):
    print("STOP: " + reply.get("error", "the relay said no"), file=sys.stderr); sys.exit(1)
print(json.dumps(reply))
EOF
}

field() { python3 -I -c 'import json,sys; v=json.loads(sys.stdin.read()).get(sys.argv[1]); print("" if v is None else v)' "$1"; }

# A request with your lease: $1 the operation, then name=value pairs (whole numbers stay
# numbers, except text).
# (Built in Python, not by quoting JSON in bash: macOS's bash 3.2 brace-expands a quoted
# "{...,...}" inside "$(...)".)
lease_request() {
  local phone lease
  phone="$(cat "$STATE/phone" 2>/dev/null)"; lease="$(cat "$STATE/lease" 2>/dev/null)"
  [ -n "$phone" ] && [ -n "$lease" ] || stop "you hold no phone: scripts/session-android.sh phone take <name>."
  python3 -I -c 'import json, sys
r = {"op": sys.argv[3], "phone": sys.argv[1], "lease": sys.argv[2]}
for pair in sys.argv[4:]:
    name, _, value = pair.partition("=")
    r[name] = int(value) if name != "text" and value.lstrip("-").isdigit() else value
print(json.dumps(r))' "$phone" "$lease" "$@"
}

forwarder() {
  # This user's own listener for the phone's Ailoha port, so the session's ailoha accepts it.
  pkill -u "$(id -u)" -f "sstudio-ailoha-forwarder" 2>/dev/null
  python3 -I - "$PHONE_AILOHA" "$1" sstudio-ailoha-forwarder <<'EOF' > /dev/null 2>&1 &
import socket, sys, threading
listen, target = int(sys.argv[1]), int(sys.argv[2])
def pipe(a, b):
    try:
        while (data := a.recv(65536)):
            b.sendall(data)
    except OSError:
        pass
    finally:
        a.close(); b.close()
server = socket.socket(); server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
server.bind(("127.0.0.1", listen)); server.listen(8)
while True:
    client, _ = server.accept()
    upstream = socket.create_connection(("127.0.0.1", target))
    threading.Thread(target=pipe, args=(client, upstream), daemon=True).start()
    threading.Thread(target=pipe, args=(upstream, client), daemon=True).start()
EOF
  disown
}

phone() {
  local reply
  case "${1:-}" in
    list) relay '{"op":"phones"}' | python3 -I -c 'import json,sys
for p in json.load(sys.stdin)["phones"]:
    print(p["phone"] + ": " + ("connected" if p["connected"] else "not connected") + (", held by the Captain" if p["held_by_captain"] else "") + (", taken" if p["taken"] else ", free"))' ;;
    take)
      [ -n "${2:-}" ] || stop "phone take <name> (phone list names them)"
      reply="$(relay "$(python3 -I -c 'import json, sys; print(json.dumps({"op": "take", "phone": sys.argv[1]}))' "$2")")" || exit 1
      printf '%s\n' "$2" > "$STATE/phone"; printf '%s\n' "$reply" | field lease > "$STATE/lease"
      echo "You hold $2. Give it back with: scripts/session-android.sh phone give"
      ;;
    start)
      local apk name port
      apk="$(last_apk phone)"
      name="$(id -un)-$(date +%s).apk"
      cp "$apk" "$RELAY/drop/$name" || stop "the APK could not be put in $RELAY/drop."
      relay "$(lease_request install "apk=$name")" > /dev/null || { rm -f "$RELAY/drop/$name"; exit 1; }
      rm -f "$RELAY/drop/$name"
      port="$(api_port)"
      relay "$(lease_request reverse "port=$port")" > /dev/null || exit 1
      relay "$(lease_request start)" > /dev/null || exit 1
      reply="$(relay "$(lease_request forward-ailoha)")" || exit 1
      forwarder "$(printf '%s\n' "$reply" | field port)"
      echo "AILOHA_AGENT_PORT=$PHONE_AILOHA"
      ;;
    tap) relay "$(lease_request tap "x=${2:?x}" "y=${3:?y}")" > /dev/null && echo tapped ;;
    swipe) relay "$(lease_request swipe "x1=${2:?x1}" "y1=${3:?y1}" "x2=${4:?x2}" "y2=${5:?y2}")" > /dev/null && echo swiped ;;
    text) relay "$(lease_request text "text=${2:?text}")" > /dev/null && echo typed ;;
    key) relay "$(lease_request key "key=${2:?key}")" > /dev/null && echo pressed ;;
    screenshot)
      [ -n "${2:-}" ] || stop "phone screenshot <file>"
      relay "$(lease_request screenshot)" | python3 -I -c 'import base64,json,sys; open(sys.argv[1],"wb").write(base64.b64decode(json.load(sys.stdin)["png"]))' "$2" \
        || exit 1
      echo "$2"
      # The app follows the phone's own language, which is the Captain's (English).
      record_run "$2" "$(profile_locale)"
      ;;
    logs) relay "$(lease_request logs)" | field log ;;
    give)
      pkill -u "$(id -u)" -f "sstudio-ailoha-forwarder" 2>/dev/null
      relay "$(lease_request give)" > /dev/null; rm -f "$STATE/phone" "$STATE/lease"
      echo "The phone is given back."
      ;;
    *) stop "phone list|take|start|tap|swipe|text|key|screenshot|logs|give" ;;
  esac
}

case "${1:-}" in
  build) build "${2:-}" ;;
  emulator) shift; emulator "$@" ;;
  phone) shift; phone "$@" ;;
  *) sed -n '2,/^set -uo pipefail/p' "$0" | sed -e '$d' -e 's/^# \{0,1\}//' >&2; exit 2 ;;
esac
