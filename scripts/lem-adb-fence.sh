#!/bin/bash
# Keeps the fix sessions' macOS user off the Captain's adb server (Captain, 2026-12-13: Lem may
# use the Android phones, through scripts/phone-relay.py only). An adb client may do anything
# to any phone the server holds, and the server listens on this Mac's port 5037 for every
# local user. A packet-filter rule refuses that user's connections to the port; the relay, run
# as the Captain, is not affected.
#
#   sudo scripts/lem-adb-fence.sh install   the rule now and at every start of the Mac
#   sudo scripts/lem-adb-fence.sh apply     the rule now (what the start-up job runs)
#   scripts/lem-adb-fence.sh check          whether the session user is kept off (no sudo)
#   sudo scripts/lem-adb-fence.sh remove    takes the rule and the start-up job away
#
# The rule goes in an anchor under com.apple/, which macOS's own /etc/pf.conf already loads,
# so that file is not changed. The session user's own adb server (its emulator, on another
# port) is not affected.
set -uo pipefail

SESSION_USER="${FEEDBACK_SESSION_USER:-lemuel}"
ANCHOR="com.apple/250.SentenceStudioLemAdb"
RULES="/etc/pf.anchors/sentencestudio.lem-adb"
JOB="/Library/LaunchDaemons/com.sentencestudio.lem-adb-fence.plist"
INSTALLED="/usr/local/libexec/sentencestudio-lem-adb-fence.sh"
PORT=5037

need_root() { [ "$(id -u)" = 0 ] || { echo "Run it with sudo." >&2; exit 2; }; }

apply() {
  need_root
  id -u "$SESSION_USER" >/dev/null 2>&1 || { echo "There is no user $SESSION_USER." >&2; exit 1; }
  printf 'block return out quick proto tcp from any to any port %s user %s\n' "$PORT" "$SESSION_USER" > "$RULES"
  chmod 644 "$RULES"
  /sbin/pfctl -q -a "$ANCHOR" -f "$RULES" || { echo "The rule could not be loaded." >&2; exit 1; }
  # Turned on with a reference of its own, so another tool turning pf off does not drop it.
  /sbin/pfctl -q -E 2>/dev/null || true
  echo "The rule is loaded: $SESSION_USER cannot reach port $PORT."
}

check() {
  local out
  out="$(sudo -n -u "$SESSION_USER" /usr/bin/nc -z -G 3 127.0.0.1 "$PORT" 2>&1)"
  if [ $? -eq 0 ]; then
    echo "NOT FENCED: $SESSION_USER reaches the adb server on port $PORT."; return 1
  fi
  # A refusal could also mean no adb server is running: say which.
  if /usr/bin/nc -z -G 3 127.0.0.1 "$PORT" 2>/dev/null; then
    echo "Fenced: the adb server answers this user and refuses $SESSION_USER."
  else
    echo "No adb server is running, so this proves nothing; start one (adb devices) and check again."; return 1
  fi
}

case "${1:-}" in
  apply) apply ;;
  install)
    need_root
    mkdir -p "$(dirname "$INSTALLED")"
    cp "$0" "$INSTALLED" && chown root:wheel "$INSTALLED" && chmod 755 "$INSTALLED"
    cat > "$JOB" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>Label</key><string>com.sentencestudio.lem-adb-fence</string>
  <key>ProgramArguments</key><array><string>$INSTALLED</string><string>apply</string></array>
  <key>RunAtLoad</key><true/>
</dict></plist>
EOF
    chown root:wheel "$JOB" && chmod 644 "$JOB"
    launchctl bootout system "$JOB" 2>/dev/null
    launchctl bootstrap system "$JOB" || { echo "The start-up job could not be loaded." >&2; exit 1; }
    apply
    ;;
  remove)
    need_root
    launchctl bootout system "$JOB" 2>/dev/null
    rm -f "$JOB" "$INSTALLED" "$RULES"
    /sbin/pfctl -q -a "$ANCHOR" -F rules 2>/dev/null
    echo "The rule and the start-up job are gone."
    ;;
  check) check ;;
  *) sed -n '2,16p' "$0"; exit 2 ;;
esac
