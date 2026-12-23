#!/bin/bash
# Build the native iOS app and check that the .app holds what was just built.
#
#   scripts/ios-build.sh sim    [--api URL] [-- extra dotnet build args]
#   scripts/ios-build.sh device [--api URL] [-- extra dotnet build args]
#
#   sim:    Debug, iossimulator-arm64, API http://localhost:5081 (the local AppHost)
#   device: Release, ios-arm64, the production API, NativeAOT (the phones run only NativeAOT
#           builds; without it the project turns the interpreter on)
#
# Incremental builds have shipped stale copies of two generated outputs, so this script
# moves both aside before every build (they are regenerated):
#   obj/<cfg>/net11.0-ios/<rid>/R2R                            (an old AppLib, 2026-11-06)
#   obj/<cfg>/net11.0-ios/<rid>/Microsoft.SwiftUI.resources.zip (a stale runtime)
# After the build it checks the bundle ID, the API URL, that no SentenceStudio assembly
# in the .app is older than its own project's output, that the app's shim code matches
# the package's, and for Release that no Ailoha files are present.
#
# The last line printed is APP=<path to the .app>. Exit 0 = build and checks passed.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
PROD_API=https://api.agreeablesky-76d2f81f.westus3.azurecontainerapps.io
PROJ=src/SentenceStudio.Native.iOS/SentenceStudio.Native.iOS.csproj
HEAD_DIR=src/SentenceStudio.Native.iOS

TARGET="${1:-}"; shift || true
case "$TARGET" in
  sim)    CFG=Debug;   RID=iossimulator-arm64; API=http://localhost:5081; SLICE=simulator; AOT=0 ;;
  device) CFG=Release; RID=ios-arm64;          API=$PROD_API;            SLICE=device;    AOT=1 ;;
  *) echo "usage: $0 sim|device [--api URL] [-- extra dotnet build args]" >&2; exit 64 ;;
esac
EXTRA=()
AOT_ARGS=()
[ $AOT = 0 ] || AOT_ARGS=(-p:NativeAot=true -p:_IsPublishing=true)
while [ $# -gt 0 ]; do
  case "$1" in
    --api) API="$2"; shift 2 ;;
    --) shift; EXTRA=("$@"); break ;;
    *) echo "unknown option: $1" >&2; exit 64 ;;
  esac
done

OBJ=$HEAD_DIR/obj/$CFG/net11.0-ios/$RID
APP=$HEAD_DIR/bin/$CFG/net11.0-ios/$RID/SentenceStudio.Native.iOS.app
ASIDE="${TMPDIR:-/tmp}/sstudio-stale-ios-outputs/$(date +%Y%m%d-%H%M%S)-$CFG-$RID"
LOG="${TMPDIR:-/tmp}/sstudio-ios-build-$CFG-$RID.log"

for stale in "$OBJ/R2R" "$OBJ/Microsoft.SwiftUI.resources.zip"; do
  if [ -e "$stale" ]; then
    mkdir -p "$ASIDE"
    mv "$stale" "$ASIDE/"
  fi
done
# An app built here on an earlier SwiftUI runtime (the 0.1.x bridge, or this one before its
# rename) would be built into, keeping that runtime's framework beside the current one, and
# scripts/ios-phone.sh --no-build would install it. It goes aside whole.
# Likewise an app built when the app still used EF Core and CoreSync: a build into it leaves
# their assemblies in place, unused but shipped.
# A device app built without NativeAOT holds assemblies that a NativeAOT build into it
# would leave beside the new executable.
if ls -d "$APP"/Frameworks/MicrosoftSwiftUI?*.framework >/dev/null 2>&1 \
    || ls "$APP"/Microsoft.EntityFrameworkCore*.dll "$APP"/CoreSync*.dll >/dev/null 2>&1 \
    || { [ $AOT = 1 ] && ls "$APP"/*.dll >/dev/null 2>&1; }; then
  mkdir -p "$ASIDE"
  mv "$APP" "$ASIDE/"
  # Its signing stamps go too: with them the libraries copied into the new folder stay
  # unsigned, and the app is killed as it starts.
  if [ -e "$OBJ/codesign" ]; then mv "$OBJ/codesign" "$ASIDE/"; fi
fi
[ -d "$ASIDE" ] && echo "moved stale outputs to $ASIDE"

MARK=$(mktemp "${TMPDIR:-/tmp}/sstudio-ios-build-start.XXXXXX")
echo "building $CFG $RID against $API (log: $LOG)"
set +e
dotnet build "$PROJ" -f net11.0-ios -c "$CFG" -p:RuntimeIdentifier="$RID" \
  -p:ValidateXcodeVersion=false -p:NuGetAudit=false -p:NativeApiBaseUrl="$API" \
  -nologo -v:q ${AOT_ARGS[@]+"${AOT_ARGS[@]}"} ${EXTRA[@]+"${EXTRA[@]}"} > "$LOG" 2>&1
STATUS=$?
set -e
if [ $STATUS -ne 0 ]; then
  grep -E ' error ' "$LOG" | sort -u | head -20
  echo "FAIL: build exited $STATUS (full log: $LOG)"; rm -f "$MARK"; exit 1
fi

FAILS=0
fail() { echo "FAIL: $*"; FAILS=$((FAILS + 1)); }
ok() { echo "ok:   $*"; }

[ -d "$APP" ] || { echo "FAIL: no app at $APP"; rm -f "$MARK"; exit 1; }

BUNDLE=$(plutil -extract CFBundleIdentifier raw "$APP/Info.plist")
ok "bundle $BUNDLE"

if [ $AOT = 1 ]; then
  if ls "$APP"/*.dll >/dev/null 2>&1; then fail "not a NativeAOT app: the .app holds assemblies"
  else ok "NativeAOT: no assemblies in the .app"; fi
fi

BUILT_API=$(sed -n -E 's/.*"SentenceStudio[^"]*ApiBaseUrl", "([^"]*)".*/\1/p' \
  "$OBJ"/SentenceStudio.Native.iOS.AssemblyInfo.cs | head -1)
if [ "${BUILT_API%/}" = "${API%/}" ]; then ok "API $BUILT_API"; else fail "API is '$BUILT_API', expected $API"; fi

# An assembly the build did not touch (its project had no change, so MSBuild skipped the
# copy and kept its time) is stale only if its own project's output is newer than the app's
# copy (the old-R2R case). An app copy older than its project's newest output fails.
STALE=""
COUNT=0
for dll in "$APP"/SentenceStudio*.dll; do
  [ -e "$dll" ] || continue
  COUNT=$((COUNT + 1))
  [ "$dll" -nt "$MARK" ] && continue
  name=$(basename "$dll")
  # The project's own output for the iOS target when it has one (a multi-targeted project's
  # other targets build at other times), else its only target's.
  proj=src/${name%.dll}/bin/$CFG
  [ "$name" != SentenceStudio.Native.iOS.dll ] || proj=$HEAD_DIR/bin/$CFG
  src=$(ls -t "$proj"/net11.0-ios*/"$name" "$proj"/net11.0-ios*/*/"$name" 2>/dev/null | head -1 || true)
  [ -n "$src" ] || src=$(ls -t "$proj"/*/"$name" 2>/dev/null | head -1 || true)
  # No output found for it (a project folder not named after its assembly): the old rule,
  # older than this build, applies.
  if [ -z "$src" ] || [ "$src" -nt "$dll" ]; then STALE="$STALE $name"; fi
done
if [ -z "$STALE" ] && [ "$COUNT" -gt 0 ]; then
  ok "$COUNT SentenceStudio assemblies are current"
elif [ "$COUNT" -eq 0 ] && [ -x "$APP/SentenceStudio.Native.iOS" ] && [ "$APP/SentenceStudio.Native.iOS" -nt "$MARK" ]; then
  # NativeAOT compiles every assembly into the executable, so the app has no .dll to check.
  ok "NativeAOT executable written by this build"
else
  fail "assemblies older than their project's output:$STALE"
fi
rm -f "$MARK"

APP_SHIM="$APP/Frameworks/MicrosoftSwiftUI.framework/MicrosoftSwiftUI"
if [ "$SLICE" = simulator ]; then SLICE_DIR='*simulator*'; else SLICE_DIR='ios-arm64'; fi
PKG_SHIM=$(find "$OBJ/Microsoft.SwiftUI.resources.zip" -path "*/$SLICE_DIR/*" \
  -name MicrosoftSwiftUI -type f 2>/dev/null | head -1)
text_md5() { otool -arch arm64 -s __TEXT __text "$1" | tail -n +3 | md5; }
if [ -n "$PKG_SHIM" ] && [ -f "$APP_SHIM" ] && [ "$(text_md5 "$APP_SHIM")" = "$(text_md5 "$PKG_SHIM")" ]; then
  ok "Microsoft.SwiftUI runtime matches the package"
else
  fail "Microsoft.SwiftUI runtime in the app differs from the package (or one is missing)"
fi
# Any other framework named like the package's is an earlier runtime.
if ls -d "$APP"/Frameworks/MicrosoftSwiftUI?*.framework >/dev/null 2>&1; then
  fail "an earlier SwiftUI runtime is present in the app"
else
  ok "no earlier SwiftUI runtime"
fi

SERVER_ONLY=$(find "$APP" \( -iname 'Microsoft.EntityFrameworkCore*' -o -iname 'CoreSync*' \) | wc -l | tr -d ' ')
if [ "$SERVER_ONLY" = 0 ]; then ok "no EF Core or CoreSync assemblies"; else fail "$SERVER_ONLY EF Core or CoreSync files in the app"; fi

if [ "$CFG" = Release ]; then
  AILOHA=$(find "$APP" -iname '*ailoha*' | wc -l | tr -d ' ')
  if [ "$AILOHA" = 0 ]; then ok "no Ailoha files"; else fail "$AILOHA Ailoha files in a Release app"; fi
  PROFILE=$(security cms -D -i "$APP/embedded.mobileprovision" 2>/dev/null | plutil -extract Name raw - 2>/dev/null || true)
  if [ -n "$PROFILE" ]; then ok "profile $PROFILE"; else fail "no provisioning profile"; fi
fi

if [ $FAILS -gt 0 ]; then echo "FAIL: $FAILS check(s) failed"; exit 1; fi
echo "APP=$ROOT/$APP"
