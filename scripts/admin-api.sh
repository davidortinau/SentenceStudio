#!/bin/bash
# Calls the admin API as the maintenance agent, with the agent token (docs/admin-api.md).
#
#   scripts/admin-api.sh whoami                          the token: id, permissions, when it expires
#   scripts/admin-api.sh sam [filter]                    flagged Sam answers. filter is attention (the
#                                                        default: new, or flagged again since they were
#                                                        triaged), all, or one status: new, reviewed,
#                                                        accepted, deferred, dismissed
#   scripts/admin-api.sh sam-show <reportId>             one report and each flag on it, in codes
#   scripts/admin-api.sh sam-exchange <reportId>         the flagged question and answer (LEARNER CONTENT)
#   scripts/admin-api.sh sam-triage <reportId> <flagCount> <status|keep> [issueNumber|none]
#                                                        say the report was looked at as it stood with
#                                                        <flagCount> flags (its flagCount as you read
#                                                        it; refused if the learner has flagged again
#                                                        since). Set the status, or keep it; with a
#                                                        number, link that GitHub issue; with none,
#                                                        unlink it; with neither, the link stays
#   scripts/admin-api.sh sam-counts [sinceDate]          what Sam's ledger counts about its own turns
#                                                        (retried empty announcements, off-topic,
#                                                        limits, timeouts), added up across learners
#                                                        by kind and code. sinceDate is a UTC day,
#                                                        yyyy-mm-dd; without it, everything still kept
#   scripts/admin-api.sh github                          reports filed to GitHub from the app
#   scripts/admin-api.sh screen-state <reference>        a GitHub report's saved screen state (LEARNER CONTENT)
#
#   scripts/admin-api.sh diagnostics app|schema|tables   a diagnostics report (docs/admin-api.md): what
#                                                        is deployed and the sync at a glance; the
#                                                        migrations, build and schema inventory; an
#                                                        exact row count per table
#   scripts/admin-api.sh diagnostics token               the diagnostics token: name, expiry
#   scripts/admin-api.sh diagnostics snapshot <name>     schema and tables, kept under that name
#   scripts/admin-api.sh diagnostics diff <a> <b>        what changed between two snapshots (no request)
#
# Diagnostics uses its own token (Key Vault secret admin-diagnostics-token; ADMIN_DIAGNOSTICS_TOKEN
# for any other API), never the feedback check's. It asks GET /api/admin/token first, so a dead
# token is told apart from a build without the route. Times are shown in St. Louis time, and each
# answer is appended to ~/sstudio-diagnostics/YYYY-MM-DD.jsonl (SSTUDIO_DIAGNOSTICS_DIR moves it).
# Claude sessions may run it without asking; the feedback check's sessions may not (AGENTS.md).
#
# Prints the API's JSON on stdout and exits 0 for a 200. Anything else prints the status and the
# API's failure code on stderr and exits 1 (2 for a usage or token problem), so a caller can
# never mistake a refusal for an empty inbox.
#
# Production: the token is read from Key Vault (dbkv-rsn72awybem6s, secret admin-agent-token, or
# admin-diagnostics-token for diagnostics) through `az`, which must be signed in. Reading those
# two secrets is covered by the Captain's standing go (docs/admin-portal-plan.md, AGENTS.md);
# nothing else in Azure is.
# Any other API: set ADMIN_API_BASE and ADMIN_AGENT_TOKEN (ADMIN_DIAGNOSTICS_TOKEN for
# diagnostics) together. The production token is never read for, or sent to, anything but the
# production API, and neither variable is ever sent to production. The token is never printed and
# never placed on a command line.
set -euo pipefail

VAULT=dbkv-rsn72awybem6s
SECRET=admin-agent-token
TOKEN_VARIABLE=ADMIN_AGENT_TOKEN
DIAGNOSTICS_DIR="${SSTUDIO_DIAGNOSTICS_DIR:-$HOME/sstudio-diagnostics}"
HELPER="$(cd "$(dirname "$0")" && pwd)/admin-api-diagnostics.py"
PROD_HOST=api.agreeablesky-76d2f81f.westus3.azurecontainerapps.io
PROD="https://$PROD_HOST"

# Where the request goes. Anything that names the production host, however it is spelled (upper
# case, a port, extra slashes), is production and is reached only as $PROD: the choice of token
# below turns on this, and must not turn on spelling.
BASE="${ADMIN_API_BASE:-$PROD}"
BASE_HOST="$(python3 -I -c 'import sys
from urllib.parse import urlsplit, unquote
try:
    # As curl will read it: percent-escapes decoded, no trailing dot, lower case.
    print(unquote(urlsplit(sys.argv[1]).hostname or "").rstrip(".").lower())
except ValueError:
    print("")' "$BASE")"
if [ -z "$BASE_HOST" ]; then
  echo "STOP: ADMIN_API_BASE is not a URL with a host (for example http://localhost:5081)." >&2
  exit 2
fi
if [ "$BASE_HOST" = "$PROD_HOST" ]; then
  BASE="$PROD"
else
  while [ "${BASE%/}" != "$BASE" ]; do BASE="${BASE%/}"; done
fi

usage() { sed -n '2,42p' "$0" | sed 's/^# \{0,1\}//' >&2; exit 2; }

# An id travels in the URL path, so it is held to the characters a real id uses.
check_id() {
  case "$1" in
    ""|*[!A-Za-z0-9._-]*) echo "STOP: '$1' is not an id" >&2; exit 2 ;;
  esac
}

METHOD=GET; ROUTE=""; BODY=""; REPORT=""
case "${1:-}" in
  diagnostics)
    if [ -n "${SSTUDIO_FEEDBACK_CHECK:-}" ]; then
      echo "STOP: the feedback check's sessions may not read the diagnostics reports." >&2
      exit 2
    fi
    SECRET=admin-diagnostics-token; TOKEN_VARIABLE=ADMIN_DIAGNOSTICS_TOKEN
    case "${2:-}" in
      app|schema|tables) [ $# -eq 2 ] || usage; REPORT="$2"; ROUTE="/api/admin/sync-health/$2" ;;
      token) [ $# -eq 2 ] || usage; REPORT=token; ROUTE=/api/admin/token ;;
      snapshot)
        [ $# -eq 3 ] || usage
        case "$3" in
          ""|*[!A-Za-z0-9._-]*) echo "STOP: a snapshot name is letters, digits, dot, dash and underscore" >&2; exit 2 ;;
        esac
        [ ! -e "$DIAGNOSTICS_DIR/snapshots/$3.json" ] \
          || { echo "STOP: snapshot $3 already exists; choose another name" >&2; exit 2; }
        REPORT=snapshot ;;
      diff)
        # Reads two kept snapshots; sends nothing, so needs no token.
        [ $# -eq 4 ] || usage
        exec python3 -I "$HELPER" diff "$DIAGNOSTICS_DIR" "$3" "$4" ;;
      *) usage ;;
    esac ;;
  whoami) [ $# -eq 1 ] || usage; ROUTE=/api/admin/token ;;
  sam)
    [ $# -le 2 ] || usage
    case "${2:-attention}" in
      attention) ROUTE="/api/admin/reports/sam?take=200&attention=true" ;;
      all) ROUTE="/api/admin/reports/sam?take=200" ;;
      new|reviewed|accepted|deferred|dismissed) ROUTE="/api/admin/reports/sam?take=200&status=$2" ;;
      *) echo "STOP: the filter must be attention, all, new, reviewed, accepted, deferred or dismissed" >&2; exit 2 ;;
    esac ;;
  sam-show) [ $# -eq 2 ] || usage; check_id "$2"; ROUTE="/api/admin/reports/sam/$2" ;;
  sam-exchange) [ $# -eq 2 ] || usage; check_id "$2"; METHOD=POST; ROUTE="/api/admin/reports/sam/$2/exchange" ;;
  sam-triage)
    [ $# -eq 4 ] || [ $# -eq 5 ] || usage
    check_id "$2"
    case "$3" in
      ""|*[!0-9]*|0*) echo "STOP: flagCount must be the report's flagCount as you read it (a whole number)" >&2; exit 2 ;;
    esac
    METHOD=POST; ROUTE="/api/admin/reports/sam/$2/triage"
    BODY="{\"seenFlagCount\":$3"
    case "$4" in
      keep) ;;
      new|reviewed|accepted|deferred|dismissed) BODY="$BODY,\"status\":\"$4\"" ;;
      *) echo "STOP: status must be keep, new, reviewed, accepted, deferred or dismissed" >&2; exit 2 ;;
    esac
    if [ $# -eq 5 ]; then
      case "$5" in
        none) BODY="$BODY,\"unlinkIssue\":true" ;;
        ""|*[!0-9]*|0*) echo "STOP: the issue must be a whole number, or none to unlink" >&2; exit 2 ;;
        *) BODY="$BODY,\"issueNumber\":$5" ;;
      esac
    fi
    BODY="$BODY}" ;;
  sam-counts)
    [ $# -le 2 ] || usage
    ROUTE=/api/admin/reports/sam/counts
    if [ $# -eq 2 ]; then
      case "$2" in
        [0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]) ROUTE="$ROUTE?since=$2" ;;
        *) echo "STOP: sinceDate must be a UTC day as yyyy-mm-dd" >&2; exit 2 ;;
      esac
    fi ;;
  github) [ $# -eq 1 ] || usage; ROUTE="/api/admin/reports/github?take=200" ;;
  screen-state) [ $# -eq 2 ] || usage; check_id "$2"; METHOD=POST; ROUTE="/api/admin/reports/github/screen-states/$2" ;;
  *) usage ;;
esac

# Which token goes where is decided here, before anything is read or sent. A token is a way to
# sign in: the production one must never reach another host, nor a local one reach production.
if [ "$BASE" = "$PROD" ]; then
  for variable in ADMIN_AGENT_TOKEN ADMIN_DIAGNOSTICS_TOKEN; do
    if [ -n "${!variable:-}" ]; then
      echo "STOP: $variable is set and the API is production. Production takes only the Key Vault token: unset $variable, or point ADMIN_API_BASE at the local stack." >&2
      exit 2
    fi
  done
  if ! TOKEN="$(az keyvault secret show --vault-name "$VAULT" --name "$SECRET" --query value -o tsv 2>/dev/null)" \
     || [ -z "$TOKEN" ]; then
    echo "STOP: no agent token. Key Vault $VAULT has no readable secret $SECRET (is az signed in?)." >&2
    exit 2
  fi
else
  TOKEN="${!TOKEN_VARIABLE:-}"
  if [ -z "$TOKEN" ]; then
    echo "STOP: ADMIN_API_BASE is set, so $TOKEN_VARIABLE must be too. The production token is not sent to another API." >&2
    exit 2
  fi
fi
case "$TOKEN" in
  ssadm_*) ;;
  *) echo "STOP: what was read is not an agent token (it does not start with ssadm_)." >&2; exit 2 ;;
esac

OUT="$(mktemp)"
SCHEMA_OUT="$(mktemp)"
trap 'rm -f "$OUT" "$SCHEMA_OUT"' EXIT

# Sends one request; its status is left in STATUS and its body in $OUT. The header is read from a
# pipe, so the token is in no process's arguments and no file.
send() {
  local method="$1" route="$2" body="$3"
  local args=(--silent --show-error --max-time 30 --output "$OUT" --write-out '%{http_code}' --request "$method"
              --header @/dev/fd/3 --header 'Accept: application/json')
  if [ -n "$body" ]; then
    args+=(--header 'Content-Type: application/json' --data "$body")
  elif [ "$method" = POST ]; then
    args+=(--header 'Content-Length: 0')
  fi
  if ! STATUS="$(curl "${args[@]}" "$BASE$route" 3< <(printf 'X-Admin-Token: %s\n' "$TOKEN"))"; then
    echo "FAIL: $method ${route%%\?*} could not be sent to $BASE" >&2
    exit 1
  fi
}

# Says why a request that was not a 200 failed, and exits 1.
refused() {
  local method="$1" route="$2" code
  code="$(python3 -I -c 'import json,sys
try:
    print(json.load(open(sys.argv[1])).get("code") or "")
except Exception:
    print("")' "$OUT")"
  case "$STATUS" in
    404) echo "FAIL: 404 from $method ${route%%\?*}: the token is not accepted (expired, revoked, or its creator is no longer an admin or changed their password), or there is nothing at that id." >&2 ;;
    403) echo "FAIL: 403 ${code:-refused} from $method ${route%%\?*}: the token lacks the permission this needs." >&2 ;;
    *) echo "FAIL: $STATUS ${code:-} from $method ${route%%\?*}" >&2 ;;
  esac
  exit 1
}

if [ -z "$REPORT" ]; then
  send "$METHOD" "$ROUTE" "$BODY"
  if [ "$STATUS" = 200 ]; then
    cat "$OUT"
    echo
    exit 0
  fi
  refused "$METHOD" "$ROUTE"
fi

# ------------------------------------------------------------------ diagnostics
# The token first: a 404 here is always the token, so a 404 on a report after it is a build that
# does not have that route.
send GET /api/admin/token ""
if [ "$STATUS" = 404 ]; then
  echo "FAIL: the diagnostics token is not accepted (expired, revoked, or its creator is no longer an admin or changed their password). Ask the Captain for a new one; it is created at /admin/tokens and kept in Key Vault as $SECRET." >&2
  exit 1
fi
[ "$STATUS" = 200 ] || refused GET /api/admin/token
python3 -I "$HELPER" token "$OUT" || exit 1
if [ "$REPORT" = token ]; then
  python3 -I "$HELPER" record "$DIAGNOSTICS_DIR" token "$BASE_HOST" "$STATUS" "$OUT"
  python3 -I "$HELPER" show "$OUT"
  exit 0
fi

# Reads one report into $OUT, records it, and stops on anything but a 200.
report() {
  send GET "/api/admin/sync-health/$1" ""
  python3 -I "$HELPER" record "$DIAGNOSTICS_DIR" "$1" "$BASE_HOST" "$STATUS" "$OUT"
  case "$STATUS" in
    200) ;;
    404) echo "FAIL: 404 from GET /api/admin/sync-health/$1 with a live token: the API answering does not have this report yet (an older build)." >&2; exit 1 ;;
    *) refused GET "/api/admin/sync-health/$1" ;;
  esac
}

if [ "$REPORT" = snapshot ]; then
  report schema
  cp "$OUT" "$SCHEMA_OUT"
  report tables
  exec python3 -I "$HELPER" snapshot "$DIAGNOSTICS_DIR" "$3" "$BASE_HOST" "$SCHEMA_OUT" "$OUT"
fi

report "$REPORT"
python3 -I "$HELPER" show "$OUT"
