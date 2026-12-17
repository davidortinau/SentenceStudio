#!/bin/bash
# A web stack of your own for one check: the API, the web app and the workers with their own
# database, cache and storage, on ports of their own, beside whatever else runs on this Mac and
# never touching it. Made for a fix session of the feedback check (docs/admin-feedback-fix.md),
# which runs as a macOS user with its own Docker; it works for anyone with a container runtime
# that is up (Podman or Docker: the one Aspire uses, ASPIRE_CONTAINER_RUNTIME; CONTAINER_CLI overrides).
#
#   scripts/session-stack.sh up [--no-build]   builds the AppHost, starts the stack, waits for
#                                              the API and the web app, prints their addresses
#   scripts/session-stack.sh seed [set]        gives e2e@test.local sample data (after up); a
#                                              second run of a set adds nothing. The sets:
#       basic (the default)  a Korean skill, a resource of ten words, six quiz answers
#       languages            basic, and a Spanish skill and resource of ten words with Spanish
#                            among the profile's study languages: the Study language toggle
#                            shows, and target-language scoping has two languages to tell apart
#       many                 basic, and 30 Korean lists of 100 words (3,000 words, ten answered
#                            in each list): screens that do work per word, at the Captain's scale
#       reading              basic, and three texts for the Reading activity: a story in scenes
#                            with speakers, a talk in paragraphs, and one unbroken run of sentences
#   scripts/session-stack.sh display-language [en|ko]
#                                              sets e2e@test.local's display language (its
#                                              profile), which the web app and the iOS app show;
#                                              without one, prints the one last set (en at up)
#   scripts/session-stack.sh web-shot <png> [--locale en|ko]
#                                              records a screenshot of the web app that you took
#                                              with Playwright (scripts/session-runs.sh); the
#                                              locale is the profile's display language unless given
#   scripts/session-stack.sh urls              prints API=<address> and WEBAPP=<address>
#   scripts/session-stack.sh down              stops it and removes its containers and volumes
#
# Its ports are its own: Aspire's --isolated mode gives the dashboard and the services random
# ports, but not the AppHost's resource service, which the http launch profile fixes at 20137
# (DOTNET_RESOURCE_SERVICE_ENDPOINT_URL); a second stack on this Mac (anyone's) then fails with
# "address already in use". `up` picks a free port for it and passes it as
# ASPIRE_RESOURCE_SERVICE_ENDPOINT_URL, which the AppHost reads before the DOTNET_ name the
# profile sets.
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
# its two named volumes, the containers that mount them, and the stack's other containers (by
# the label its DCP gives them), which leave volumes without a name. On a Docker of this user's
# own (Colima under its home, as a fix session has) the unused ones made since `up` are removed
# too; on any other Docker they are left, because nothing says whose they are.
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
APPHOST="$ROOT/src/SentenceStudio.AppHost/SentenceStudio.AppHost.csproj"
# The container CLI follows the runtime Aspire uses (ASPIRE_CONTAINER_RUNTIME); CONTAINER_CLI overrides.
CONTAINER_CLI="${CONTAINER_CLI:-${ASPIRE_CONTAINER_RUNTIME:-$(command -v docker >/dev/null 2>&1 && echo docker || echo podman)}}"
# Outside the worktree, so the worktree stays as git has it.
STATE="${TMPDIR:-/tmp}/sstudio-session-stack-$(printf '%s' "$ROOT" | shasum | cut -c1-12)"
# The runtime the stack was started on, so `down` removes its containers and volumes from that
# one whatever the environment says by then.
[ -s "$STATE/runtime" ] && CONTAINER_CLI="$(cat "$STATE/runtime")"
# The source tree of the last AppHost build, kept across down and up.
BUILT="$STATE.built-src-tree"
WAIT=300

say() { printf '%s\n' "$*" >&2; }
stop() { say "STOP: $*"; exit 1; }

# Ends a command that runs over its time, with what it started. (A watch by the clock: aspire
# and the container CLI do not end on an alarm.) $1 seconds, rest: the command.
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
  until within 10 "$CONTAINER_CLI" info >/dev/null 2>&1; do
    tries=$((tries + 1))
    [ "$tries" -lt 9 ] || stop "the container runtime is not up ($CONTAINER_CLI info did not answer in 90 s)."
    [ "$tries" -gt 1 ] || say "waiting for $CONTAINER_CLI"
    sleep 5
  done
  [ -e "$STATE/name" ] && stop "a stack of this worktree is already recorded in $STATE: run $0 down first."
  mkdir -p "$STATE/data" || stop "$STATE could not be made."
  local name="sstack-$(date +%Y%m%d%H%M%S)-$$"
  printf '%s\n' "$name" > "$STATE/name"
  printf '%s\n' "$CONTAINER_CLI" > "$STATE/runtime"

  if [ "$build" = yes ]; then
    # The source as it is built, for the run records (scripts/session-runs.sh). Kept beside the
    # state so an `up --no-build` later knows what its binaries are.
    "$ROOT/scripts/session-src-tree.sh" > "$BUILT.tmp" 2>/dev/null || stop "the source tree could not be read (scripts/session-src-tree.sh)."
    say "building the AppHost (half a minute, or two to three from nothing)"
    dotnet build "$APPHOST" -p:IncludeMobileTargets=false -p:ValidateXcodeVersion=false -nologo -v:q \
        > "$STATE/build.log" 2>&1 \
      || { rm -f "$BUILT.tmp"; grep -E ' error ' "$STATE/build.log" | sort -u | head -10 >&2; stop "the AppHost did not build (log: $STATE/build.log)."; }
    mv "$BUILT.tmp" "$BUILT"
  fi
  if [ -s "$BUILT" ]; then cp "$BUILT" "$STATE/src-tree"; else
    say "no build of this worktree by $0 is recorded, so its web runs are recorded with source \"unknown\"."
    echo unknown > "$STATE/src-tree"
  fi
  echo en > "$STATE/display-language"

  export ASPIRE_ALLOW_UNSECURED_TRANSPORT=true
  # Aspire on the same runtime as this script's commands (CONTAINER_CLI can differ from it).
  export ASPIRE_CONTAINER_RUNTIME="$CONTAINER_CLI"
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
  # The resource service's port (see the top): free now, and taken by the AppHost a second later.
  local service_port
  service_port="$(free_port)" || stop "no free port for the resource service."
  export ASPIRE_RESOURCE_SERVICE_ENDPOINT_URL="http://localhost:$service_port"
  printf '%s\n' "$service_port" > "$STATE/resource-service-port"

  within 20 "$CONTAINER_CLI" volume ls -q 2>/dev/null | sort > "$STATE/volumes-before"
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
  date +%s > "$STATE/started"
  # The DCP process that serves the API made every container of this stack and labels them
  # with its process id; `down` removes what is left of them by that label.
  local api_port
  api_port="$(sed -n 's/^API=.*:\([0-9][0-9]*\).*/\1/p' "$STATE/addresses")"
  local dcp one
  [ -z "$api_port" ] || dcp="$(lsof -nP -iTCP:"$api_port" -sTCP:LISTEN -t 2>/dev/null | head -1)"
  one="$(within 20 "$CONTAINER_CLI" ps -q --filter "label=com.microsoft.developer.usvc-dev.creatorProcessId=${dcp:-none}" 2>/dev/null | head -1)"
  # With its start time, so a later process given the same id is never taken for it.
  [ -z "$one" ] || within 20 "$CONTAINER_CLI" inspect "$one" \
      --format "$dcp {{index .Config.Labels \"com.microsoft.developer.usvc-dev.creatorProcessStartTime\"}}" \
      > "$STATE/dcp" 2>/dev/null
  cat "$STATE/addresses"
}

# A TCP port nothing listens on now.
free_port() {
  python3 -I -c 'import socket
s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1]); s.close()'
}

# The API of this stack and nothing else, in $API: the address must be the one `up` recorded
# and still be what this worktree's AppHost serves, on this Mac.
stack_api() {
  local name="" recorded current api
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
  API="${api%/}"
}

# Signs e2e@test.local in at $API; the token in $TOKEN.
sign_in() {
  TOKEN="$(curl -sS --max-time 30 -H 'Content-Type: application/json' \
      -d '{"email":"e2e@test.local","password":"E2E1234!"}' "$API/api/auth/login" \
    | python3 -c 'import json,sys; print(json.load(sys.stdin)["token"])' 2>/dev/null)" \
    || stop "e2e@test.local could not sign in at $API."
  [ -n "$TOKEN" ] || stop "e2e@test.local could not sign in at $API."
}

# Sample data for e2e@test.local, through the API of this stack and nothing else.
seed() {
  local set="${1:-basic}" result
  case "$set" in basic|languages|many|reading) ;; *) stop "there is no set \"$set\": basic, languages, many or reading." ;; esac
  stack_api; sign_in
  [ "$set" = many ] && say "adding 3,000 words (a few seconds)"
  result="$(curl -sS --max-time 600 -X POST -H "Authorization: Bearer $TOKEN" \
      -w '\n%{http_code}' "$API/api/v1/dev/sample-data?set=$set")" || stop "the sample-data request to $API failed."
  case "$(printf '%s' "$result" | tail -1)" in
    200) ;;
    404) stop "$API has no sample-data route: the stack was started without DevSampleData__Enabled (run down, then up)." ;;
    *) printf '%s\n' "$result" | sed '$d' >&2; stop "the sample-data request answered $(printf '%s' "$result" | tail -1)." ;;
  esac
  printf '%s' "$result" | sed '$d' | python3 -c '
import json, sys
r = json.load(sys.stdin)
if r["alreadyPresent"]:
    print("e2e@test.local already has the %s sample data; nothing added." % r["set"])
    sys.exit(0)
print("Sample data %s for e2e@test.local:" % r["set"])
for part in r["parts"]:
    if part["name"] == "study-languages":
        print("  study languages  %s%s" % (", ".join(part["words"]), " (already)" if part["alreadyPresent"] else ""))
    elif part["alreadyPresent"]:
        print("  %-15s  already there (%d list(s))" % (part["name"], part["resources"]))
    else:
        sample = ", ".join(part["words"][:5])
        print("  %-15s  %s: %d list(s), %d words added (%s, ...), %d quiz answers, a third of them wrong"
              % (part["name"], part["language"], part["resources"], part["wordsAdded"], sample, part["answers"]))'
}

# The profile's display language, which the web app and the iOS app show (the Android app
# follows its own app locale: scripts/session-android.sh emulator locale).
display_language() {
  local locale="${1:-}" language profile body code
  case "$locale" in en) language=English ;; ko) language=Korean ;; *) stop "display-language en|ko" ;; esac
  stack_api; sign_in
  profile="$(printf '%s' "$TOKEN" | python3 -I -c '
import base64, json, sys
payload = sys.stdin.read().split(".")[1]
claims = json.loads(base64.urlsafe_b64decode(payload + "=" * (-len(payload) % 4)))
print(claims.get("user_profile_id") or claims.get("UserProfileId") or "")')"
  [ -n "$profile" ] || stop "the sign-in token names no profile."
  body="$(curl -sS --max-time 30 -H "Authorization: Bearer $TOKEN" "$API/api/v1/profile/$profile")" \
    || stop "the profile could not be read at $API."
  # PUT /api/v1/profile/me takes every editable field: the stored ones go back unchanged.
  body="$(printf '%s' "$body" | python3 -I -c '
import json, sys
p = json.load(sys.stdin)
print(json.dumps({"displayName": p.get("displayName") or "E2E Tester", "nativeLanguage": p["nativeLanguage"],
                  "targetLanguage": p["targetLanguage"], "displayLanguage": sys.argv[1],
                  "preferredSessionMinutes": p["preferredSessionMinutes"], "targetCefrLevel": p.get("targetCefrLevel") or "A1"}))' "$language")" \
    || stop "the profile at $API could not be read."
  code="$(curl -sS --max-time 30 -o "$STATE/profile-put.json" -w '%{http_code}' -X PUT \
      -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' -d "$body" "$API/api/v1/profile/me")" \
    || stop "the profile could not be saved at $API."
  [ "$code" = 200 ] || { cat "$STATE/profile-put.json" >&2; stop "saving the profile answered $code."; }
  printf '%s\n' "$locale" > "$STATE/display-language"
  say "e2e@test.local's display language is $language"
}

# Records a web screenshot the session took with its own Playwright, against this stack.
web_shot() {
  local file="${1:-}" locale="" started
  [ -n "$file" ] || stop "web-shot <png> [--locale en|ko]"
  shift
  while [ $# -gt 0 ]; do
    case "$1" in
      --locale) [ $# -ge 2 ] || stop "--locale en|ko"; locale="$2"; shift 2 ;;
      *) stop "unknown option: $1" ;;
    esac
  done
  stack_api
  [ -n "$locale" ] || locale="$(cat "$STATE/display-language" 2>/dev/null || echo en)"
  [ -f "$file" ] || stop "there is no file $file."
  started="$(cat "$STATE/started" 2>/dev/null)"
  [ -n "$started" ] || stop "the stack's start time is not recorded; run $0 down, then up."
  [ "$(stat -f %m "$file")" -gt "$started" ] || stop "$file is older than this stack: take it again against this stack."
  "$ROOT/scripts/session-runs.sh" record web "$locale" "$(cat "$STATE/src-tree")" "$file"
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
      left="$(within 20 "$CONTAINER_CLI" ps -aq --filter "volume=$name-db" --filter "volume=$name-storage" 2>/dev/null)"
      [ -z "$left" ] || within 60 "$CONTAINER_CLI" rm -f $left >/dev/null 2>&1
      # The stack's other containers (the cache) are meant to end with it, but a forced stop
      # can end DCP first and leave them running.
      # Empty when no DCP was found at up: a failed read leaves them unset under bash 4 and later.
      local dcp="" started=""
      read -r dcp started < "$STATE/dcp" 2>/dev/null
      case "$dcp" in ""|*[!0-9]*) ;; *)
        [ -z "${started:-}" ] || left="$(within 20 "$CONTAINER_CLI" ps -aq \
            --filter "label=com.microsoft.developer.usvc-dev.creatorProcessId=$dcp" \
            --filter "label=com.microsoft.developer.usvc-dev.creatorProcessStartTime=$started" 2>/dev/null)"
        [ -z "${started:-}" ] || [ -z "$left" ] || within 60 "$CONTAINER_CLI" rm -f $left >/dev/null 2>&1 ;;
      esac
      within 30 "$CONTAINER_CLI" volume rm "$name-db" "$name-storage" >/dev/null 2>&1
      # Only on a Docker of this user's own: the docker command, aimed at Colima under this home.
      # The DOCKER_HOST alone says nothing about where a podman command looks.
      case "$CONTAINER_CLI ${DOCKER_HOST:-}" in
        "docker unix://$HOME/.colima/"*)
          if [ -f "$STATE/volumes-before" ]; then
            # The stack's other containers take a moment to go; their volumes are unused after.
            sleep 5
            left="$(within 20 "$CONTAINER_CLI" volume ls -q --filter dangling=true 2>/dev/null | sort \
                      | comm -13 "$STATE/volumes-before" - | grep -E '^[0-9a-f]{64}$')"
            [ -z "$left" ] || within 30 "$CONTAINER_CLI" volume rm $left >/dev/null 2>&1
          fi ;;
      esac ;;
  esac
  rm -rf "$STATE"
  say "stopped"
}

case "${1:-}" in
  up) shift; up "$@" ;;
  seed) seed "${2:-}" ;;
  display-language)
    if [ -n "${2:-}" ]; then display_language "$2"
    else [ -e "$STATE/name" ] || stop "no stack of this worktree, started by $0, is up."; cat "$STATE/display-language" 2>/dev/null || echo en; fi ;;
  web-shot) shift; web_shot "$@" ;;
  urls) [ -e "$STATE/name" ] && addresses || stop "no stack of this worktree, started by $0, is up." ;;
  down) down ;;
  *) sed -n '2,/^set -uo pipefail/p' "$0" | sed -e '$d' -e 's/^# \{0,1\}//' >&2; exit 2 ;;
esac
