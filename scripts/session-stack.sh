#!/bin/bash
# A web stack of your own for one check: the API, the web app and the workers with their own
# database, cache and storage, on ports of their own, beside whatever else runs on this Mac and
# never touching it. Made for a fix session of the feedback check (docs/admin-feedback-fix.md),
# which runs as a macOS user with its own Docker; it works for anyone with a Docker that is up.
#
#   scripts/session-stack.sh up [--no-build]   builds the AppHost, starts the stack, waits for
#                                              the API and the web app, prints their addresses
#   scripts/session-stack.sh seed              gives e2e@test.local sample data (after up): a
#                                              skill, a resource of ten Korean words, quiz answers
#   scripts/session-stack.sh urls              prints API=<address> and WEBAPP=<address>
#   scripts/session-stack.sh down              stops it and removes its containers and volumes
#
# Everything it needs that is a secret on the Captain's stack is made up here: the database
# login, the token and feedback keys, and placeholders for the ElevenLabs key and the GitHub
# token. So sign-in, plans, activities and sync work; voice does not. There is no Azure sign-in,
# so the AI is a stand-in (AI__StandIn): Sam and every other AI feature answer at once with a
# fixed text that starts "Stand-in reply", or with a filled-in instance of the type they asked
# for. It shows the screens around an answer, never the quality of one. The local test accounts
# are seeded (docs/local-dev-test-accounts.md); e2e@test.local is its admin and starts empty
# until `seed`.
#
# It never runs `aspire stop --all` and never removes a container or a volume it did not make:
# its two named volumes, and the containers that mount them. The stack's other containers end
# with it and leave volumes without a name. On a Docker of this user's own (Colima under its
# home, as a fix session has) the unused ones made since `up` are removed too; on any other
# Docker they are left, because nothing says whose they are.
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
APPHOST="$ROOT/src/SentenceStudio.AppHost/SentenceStudio.AppHost.csproj"
# Outside the worktree, so the worktree stays as git has it.
STATE="${TMPDIR:-/tmp}/sstudio-session-stack-$(printf '%s' "$ROOT" | shasum | cut -c1-12)"
WAIT=300

say() { printf '%s\n' "$*" >&2; }
stop() { say "STOP: $*"; exit 1; }

# Ends a command that runs over its time, with what it started. (A watch by the clock: aspire
# and docker do not end on an alarm.) $1 seconds, rest: the command.
within() {
  local limit=$1 waited=0; shift
  "$@" & local running=$!
  while kill -0 "$running" 2>/dev/null; do
    if [ "$waited" -ge "$limit" ]; then kill -TERM "$running" 2>/dev/null; wait "$running" 2>/dev/null; return 124; fi
    sleep 1; waited=$((waited + 1))
  done
  wait "$running"
}

addresses() {
  aspire describe --apphost "$APPHOST" --format Json 2>/dev/null | python3 -c '
import json, sys
try:
    found = json.load(sys.stdin)
except ValueError:
    sys.exit(1)
resources = found.get("resources", []) if isinstance(found, dict) else found
wanted = {"api": "API", "webapp": "WEBAPP"}
said = 0
for resource in resources:
    name = (resource.get("displayName") or resource.get("name") or "").split("-")[0]
    urls = [u.get("url") for u in resource.get("urls") or [] if str(u.get("url", "")).startswith("http://")]
    if name in wanted and urls:
        print(f"{wanted.pop(name)}={urls[0]}")
        said += 1
sys.exit(0 if said == 2 else 1)'
}

up() {
  local build=yes
  [ "${1:-}" = --no-build ] && build=no
  command -v aspire >/dev/null || stop "there is no aspire command on PATH."
  # A fix session's Docker is started as the session starts and takes about half a minute.
  local tries=0
  until within 10 docker info >/dev/null 2>&1; do
    tries=$((tries + 1))
    [ "$tries" -lt 9 ] || stop "Docker is not up (docker info did not answer in 90 s)."
    [ "$tries" -gt 1 ] || say "waiting for Docker"
    sleep 5
  done
  [ -e "$STATE/name" ] && stop "a stack of this worktree is already recorded in $STATE: run $0 down first."
  mkdir -p "$STATE/data" || stop "$STATE could not be made."
  local name="sstack-$(date +%Y%m%d%H%M%S)-$$"
  printf '%s\n' "$name" > "$STATE/name"

  if [ "$build" = yes ]; then
    say "building the AppHost (half a minute, or two to three from nothing)"
    dotnet build "$APPHOST" -p:IncludeMobileTargets=false -p:ValidateXcodeVersion=false -nologo -v:q \
        > "$STATE/build.log" 2>&1 \
      || { grep -E ' error ' "$STATE/build.log" | sort -u | head -10 >&2; stop "the AppHost did not build (log: $STATE/build.log)."; }
  fi

  export ASPIRE_ALLOW_UNSECURED_TRANSPORT=true
  export LocalDb__DataVolume="$name-db" LocalAzurite__DataVolume="$name-storage"
  export WebApp__AppDataRoot="$STATE/data/web" SENTENCESTUDIO_APPDATA_ROOT="$STATE/data/app"
  export Parameters__dbUser=stack Parameters__dbPassword="$(openssl rand -hex 16)"
  export Parameters__jwtkey="$(openssl rand -hex 32)" Parameters__feedbackhmackey="$(openssl rand -hex 32)"
  # Placeholders: nothing real is behind them, so voice and filing to GitHub do not work here.
  export Parameters__elevenlabskey=not-set-on-a-session-stack Parameters__githubpat=not-set-on-a-session-stack
  export Admin__Emails__0=e2e@test.local
  # The stand-in AI and the sample-data route. The AppHost forwards both in a local run only,
  # and the API, web app and workers refuse them outside Development.
  export AI__StandIn=true DevSampleData__Enabled=true
  # Sam for every account of this stack: the Development-only sentinel, set here because user
  # secrets of the AppHost (the Captain's account has some) would otherwise name other profiles.
  export Coach__AllowedUserProfileIds__0=__dev_all__

  within 20 docker volume ls -q 2>/dev/null | sort > "$STATE/volumes-before"
  say "starting the stack"
  within 120 aspire start --apphost "$APPHOST" --isolated -lp http --no-build --non-interactive --format Json \
      > "$STATE/start.json" 2> "$STATE/start.err" \
    || { tail -5 "$STATE/start.err" >&2; stop "aspire start failed; run $0 down to clear what it left."; }
  local resource
  for resource in api webapp; do
    say "waiting for $resource"
    within "$WAIT" aspire wait "$resource" --apphost "$APPHOST" > "$STATE/wait-$resource.log" 2>&1 \
      || { tail -3 "$STATE/wait-$resource.log" >&2; stop "$resource was not ready in $WAIT s; run $0 down to clear what was started."; }
  done
  addresses > "$STATE/addresses" || stop "the stack is up but its addresses could not be read (aspire describe)."
  cat "$STATE/addresses"
}

# Sample data for e2e@test.local, through the API of this stack and nothing else: the address
# must be the one `up` recorded and still be what this worktree's AppHost serves, on this Mac.
seed() {
  local name="" recorded current api token result
  [ -e "$STATE/name" ] && name="$(cat "$STATE/name")"
  case "$name" in sstack-*) ;; *) stop "no stack of this worktree, started by $0, is up: run $0 up first." ;; esac
  recorded="$(sed -n 's/^API=//p' "$STATE/addresses" 2>/dev/null)"
  current="$(addresses | sed -n 's/^API=//p')"
  [ -n "$recorded" ] || stop "up recorded no API address in $STATE; run $0 down, then up."
  [ "$recorded" = "$current" ] || stop "the API this worktree serves ($current) is not the one up started ($recorded)."
  api="$recorded"
  case "$api" in
    http://localhost:5081|http://localhost:5081/*|http://127.0.0.1:5081|http://127.0.0.1:5081/*) stop "$api is the Captain's stack." ;;
    http://localhost:*|http://127.0.0.1:*) ;;
    *) stop "$api is not an address on this Mac." ;;
  esac
  api="${api%/}"

  token="$(curl -sS --max-time 30 -H 'Content-Type: application/json' \
      -d '{"email":"e2e@test.local","password":"E2E1234!"}' "$api/api/auth/login" \
    | python3 -c 'import json,sys; print(json.load(sys.stdin)["token"])' 2>/dev/null)" \
    || stop "e2e@test.local could not sign in at $api."
  [ -n "$token" ] || stop "e2e@test.local could not sign in at $api."

  result="$(curl -sS --max-time 60 -X POST -H "Authorization: Bearer $token" \
      -w '\n%{http_code}' "$api/api/v1/dev/sample-data")" || stop "the sample-data request to $api failed."
  case "$(printf '%s' "$result" | tail -1)" in
    200) ;;
    404) stop "$api has no sample-data route: the stack was started without DevSampleData__Enabled (run down, then up)." ;;
    *) printf '%s\n' "$result" | sed '$d' >&2; stop "the sample-data request answered $(printf '%s' "$result" | tail -1)." ;;
  esac
  printf '%s' "$result" | sed '$d' | python3 -c '
import json, sys
r = json.load(sys.stdin)
if r["alreadyPresent"]:
    print("e2e@test.local already has the sample data (resource %s, %s); nothing added." % (r["resourceTitle"], r["resourceId"]))
    sys.exit(0)
print("Added to e2e@test.local:")
print("  skill     %s (%s)" % (r["skillTitle"], r["skillId"]))
print("  resource  %s (%s), a vocabulary list with a short dialogue" % (r["resourceTitle"], r["resourceId"]))
print("  words     %d: %s" % (len(r["words"]), ", ".join(r["words"])))
print("  answers   %d quiz answers on the first six words, two of them wrong" % r["answers"])'
}

down() {
  local name="" left
  [ -e "$STATE/name" ] && name="$(cat "$STATE/name")"
  # Only a stack this script started: an AppHost of this worktree that someone started another
  # way is not this script's to stop.
  case "$name" in sstack-*) ;; *) rm -rf "$STATE"; say "no stack of this worktree was started by $0; nothing was stopped."; return 0 ;; esac
  if command -v aspire >/dev/null; then
    within 90 aspire stop --apphost "$APPHOST" --force >/dev/null 2>&1
  fi
  case "$name" in
    sstack-*)
      # Only what mounts this stack's own volumes, then the volumes.
      left="$(within 20 docker ps -aq --filter "volume=$name-db" --filter "volume=$name-storage" 2>/dev/null)"
      [ -z "$left" ] || within 60 docker rm -f $left >/dev/null 2>&1
      within 30 docker volume rm "$name-db" "$name-storage" >/dev/null 2>&1
      case "${DOCKER_HOST:-}" in
        "unix://$HOME/.colima/"*)
          if [ -f "$STATE/volumes-before" ]; then
            # The stack's other containers take a moment to go; their volumes are unused after.
            sleep 5
            left="$(within 20 docker volume ls -q --filter dangling=true 2>/dev/null | sort \
                      | comm -13 "$STATE/volumes-before" - | grep -E '^[0-9a-f]{64}$')"
            [ -z "$left" ] || within 30 docker volume rm $left >/dev/null 2>&1
          fi ;;
      esac ;;
  esac
  rm -rf "$STATE"
  say "stopped"
}

case "${1:-}" in
  up) shift; up "$@" ;;
  seed) seed ;;
  urls) [ -e "$STATE/name" ] && addresses || stop "no stack of this worktree, started by $0, is up." ;;
  down) down ;;
  *) sed -n '2,/^set -uo pipefail/p' "$0" | sed -e '$d' -e 's/^# \{0,1\}//' >&2; exit 2 ;;
esac
