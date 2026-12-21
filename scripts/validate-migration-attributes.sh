#!/usr/bin/env bash
set -euo pipefail
# ---------------------------------------------------------------------------
# validate-migration-attributes.sh
#
# Catches a recurring migration bug (RefreshToken, ActivitySession): a
# hand-written EF Core migration whose class is MISSING the [Migration("<id>")]
# attribute. Without it, EF never discovers the migration, so MigrateAsync
# SILENTLY skips it. EF runs only on the server, with PostgreSQL migrations
# only (SentenceStudio.Data.Ef); no client applies EF migrations.
#
# This check is STATIC and DETERMINISTIC. It runs in CI on every push/PR. A
# raw-DDL test CANNOT catch this bug (the SQL is valid; the migration is just
# never invoked).
# ---------------------------------------------------------------------------

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PG_DIR="$ROOT/src/SentenceStudio.Data.Ef/Migrations"

fail=0

check_dir() {
  local dir="$1" label="$2"
  # A missing folder means the migrations moved: fail rather than pass with nothing checked.
  [ -d "$dir" ] || { echo "  ❌ no $label migrations dir at $dir"; fail=1; return; }
  for f in "$dir"/*_*.cs; do
    [ -e "$f" ] || continue
    case "$f" in
      *Designer.cs) continue ;;
      *ModelSnapshot*) continue ;;
    esac
    local id base designer
    base="$(basename "$f" .cs)"
    id="$base"
    designer="$dir/$base.Designer.cs"

    # [Migration("<id>")] must be discoverable in the .cs OR its .Designer.cs
    if ! { grep -hq "Migration(\"$id\")" "$f" 2>/dev/null || \
           { [ -f "$designer" ] && grep -hq "Migration(\"$id\")" "$designer" 2>/dev/null; }; }; then
      echo "  ❌ $label: $base — MISSING [Migration(\"$id\")] attribute"
      echo "       EF will NOT discover or apply this migration. Add to the class:"
      echo "         [DbContext(typeof(ApplicationDbContext))]"
      echo "         [Migration(\"$id\")]"
      echo "       (plus 'using Microsoft.EntityFrameworkCore.Infrastructure;' and 'using SentenceStudio.Data;')"
      fail=1
      continue
    fi

    # [DbContext(...)] must also be present somewhere in the pair
    if ! { grep -hq "DbContext(" "$f" 2>/dev/null || \
           { [ -f "$designer" ] && grep -hq "DbContext(" "$designer" 2>/dev/null; }; }; then
      echo "  ❌ $label: $base — MISSING [DbContext(typeof(ApplicationDbContext))] attribute"
      fail=1
    fi
  done
}

echo "🔎 Validating EF migration [Migration]/[DbContext] attributes..."
echo "--- PostgreSQL (Migrations/) ---"
check_dir "$PG_DIR" "PostgreSQL"

echo
if [ "$fail" -ne 0 ]; then
  echo "❌ Migration attribute validation FAILED. Fix the migrations above before shipping."
  echo "   See .squad/skills/ef-dual-provider-migrations/SKILL.md."
  exit 1
fi
echo "✅ All migrations carry discoverable [Migration]/[DbContext] attributes."
