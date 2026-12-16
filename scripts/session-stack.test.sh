#!/bin/bash
# Tests for scripts/session-stack.sh down: which unnamed volumes it removes. Stub aspire, docker
# and podman on PATH, a made-up home and temp folder; nothing real is started or removed.
#
# Run from anywhere:  scripts/session-stack.test.sh
set -uo pipefail

SUBJECT="$(cd "$(dirname "$0")" && pwd)/session-stack.sh"
WORK="$(mktemp -d -t session-stack-test)"
trap 'rm -rf "$WORK"' EXIT
passed=0 failed=0
LEFTOVER=0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef

mkdir -p "$WORK/bin"
for cli in docker podman; do
  cat > "$WORK/bin/$cli" <<STUB
#!/bin/sh
echo "$cli \$*" >> "\$STUB_CALLS"
case "\$1 \$2" in "volume ls") echo $LEFTOVER ;; esac
exit 0
STUB
done
printf '#!/bin/sh\nexit 0\n' > "$WORK/bin/aspire"
chmod +x "$WORK/bin/"*

# $1: name; $2: runtime recorded at up; $3: "removed" or "kept" for the leftover volume.
expect() {
  local name=$1 runtime=$2 want=$3
  local home="$WORK/home-$runtime" tmp="$WORK/tmp-$runtime/"
  mkdir -p "$home" "$tmp"
  local state="${tmp}sstudio-session-stack-$(printf '%s' "$(cd "$(dirname "$SUBJECT")/.." && pwd)" | shasum | cut -c1-12)"
  mkdir -p "$state"
  echo sstack-test > "$state/name"
  echo "$runtime" > "$state/runtime"
  : > "$state/volumes-before"
  : > "$WORK/calls"
  env -i PATH="$WORK/bin:/usr/bin:/bin" HOME="$home" TMPDIR="$tmp" STUB_CALLS="$WORK/calls" \
    DOCKER_HOST="unix://$home/.colima/default/docker.sock" ASPIRE_CONTAINER_RUNTIME="$runtime" \
    /bin/bash "$SUBJECT" down >/dev/null 2>&1
  local got=kept
  grep -q "volume rm $LEFTOVER" "$WORK/calls" && got=removed
  if [ "$got" = "$want" ]; then passed=$((passed + 1)); echo "  ok   - $name"
  else failed=$((failed + 1)); echo "  FAIL - $name: the unnamed volume was $got"; sed 's/^/         /' "$WORK/calls"; fi
}

expect "docker on this user's Colima: new unnamed volumes go"        docker removed
expect "podman with a Colima DOCKER_HOST left set: they stay"         podman kept

echo "passed: $passed   failed: $failed"
[ "$failed" -eq 0 ]
