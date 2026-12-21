"""Offline tests for `scripts/admin-api.sh diagnostics` and its helper (docs/admin-api.md).

The script runs here with stand-ins for az (Key Vault) and curl (the API), under a HOME made for
the test: nothing reaches Azure or production. Each stand-in answers from files under $STUB and
logs how it was called, so a test can check which secret was read and that the token travelled
only in the header."""

import json
import os
import re
import shutil
import stat
import subprocess
import tempfile
import unittest
from pathlib import Path


REPO = Path(__file__).resolve().parents[2]
SCRIPT = REPO / "scripts" / "admin-api.sh"
PROD = "https://api.agreeablesky-76d2f81f.westus3.azurecontainerapps.io"
DIAGNOSTICS_TOKEN = "ssadm_" + "d" * 32 + "_" + "D" * 43
FEEDBACK_TOKEN = "ssadm_" + "f" * 32 + "_" + "F" * 43

# Reads a secret from $STUB/secret-<name>; an absent file is a secret Key Vault does not have.
AZ = """#!/bin/bash
printf '%s\\n' "$*" >> "$STUB/az.log"
name=""
while [ $# -gt 0 ]; do
  [ "$1" = --name ] && name="$2"
  shift
done
[ -f "$STUB/secret-$name" ] || exit 1
cat "$STUB/secret-$name"
"""

# Answers a request from $STUB/routes/<path>.status and .body (the path's slashes as _), logs its
# arguments and the header it was given on fd 3, and writes the status as --write-out would.
CURL = """#!/bin/bash
printf '%s\\n' "$*" >> "$STUB/curl.args"
out=""; url=""
while [ $# -gt 0 ]; do
  case "$1" in
    --output) out="$2"; shift ;;
    --write-out|--request|--header|--data|--max-time) shift ;;
    -*) ;;
    *) url="$1" ;;
  esac
  shift
done
cat <&3 >> "$STUB/curl.headers"
path="${url#*://}"; path="/${path#*/}"; path="${path%%\\?*}"
key="$(printf '%s' "$path" | tr '/' '_')"
printf '%s\\n' "$url" >> "$STUB/curl.urls"
if [ -f "$STUB/routes/$key.status" ]; then
  cp "$STUB/routes/$key.body" "$out" 2>/dev/null || : > "$out"
  cat "$STUB/routes/$key.status"
else
  : > "$out"
  printf 404
fi
"""

SCHEMA = {
    "snapshotUtc": "2026-12-20T22:41:00Z",
    "build": {"version": "1.0.0", "commit": "0" * 40, "revision": "api--0000058"},
    "migrations": [{"context": "application", "historyTable": "__EFMigrationsHistory", "historyTableFound": True,
                    "applied": ["20261220180000_DropCoreSyncTracking"], "unknownToBuild": [], "notApplied": []}],
    "tables": [{"schema": "public", "name": "VocabularyWord",
                "columns": [{"name": "Id", "type": "text", "nullable": False}]}],
    "indexes": [{"schema": "public", "table": "VocabularyWord", "name": "PK_VocabularyWord", "unique": True}],
    "triggers": [],
    "functions": [],
    "nonConforming": {"names": 0, "columnTypes": 0, "migrationIds": 0, "buildValues": 0},
}
TABLES = {"snapshotUtc": "2026-12-20T22:41:00Z",
          "tables": [{"schema": "public", "name": "VocabularyWord", "rows": 4466}], "nonConformingNames": 0}
TOKEN = {"id": "0123456789abcdef0123456789abcdef", "name": "diagnostics", "permissions": ["diagnostics"],
         "expiresAtUtc": "2027-01-19T22:00:00Z", "nowUtc": "2026-12-20T22:00:00Z"}


def executable(path, text):
    path.write_text(text)
    path.chmod(path.stat().st_mode | stat.S_IXUSR)


class DiagnosticsTests(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp(prefix="admin-api-diagnostics-test-"))
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.stub = self.tmp / "stub"
        self.home = self.tmp / "home"
        (self.stub / "bin").mkdir(parents=True)
        (self.stub / "routes").mkdir()
        self.home.mkdir()
        executable(self.stub / "bin" / "az", AZ)
        executable(self.stub / "bin" / "curl", CURL)
        (self.stub / "secret-admin-diagnostics-token").write_text(DIAGNOSTICS_TOKEN + "\n")
        (self.stub / "secret-admin-agent-token").write_text(FEEDBACK_TOKEN + "\n")
        self.answer("/api/admin/token", 200, TOKEN)
        self.answer("/api/admin/sync-health/schema", 200, SCHEMA)
        self.answer("/api/admin/sync-health/tables", 200, TABLES)
        self.answer("/api/admin/sync-health/app", 200, {"apiVersion": "1.0.0+" + "0" * 40, "nonConformingValues": 0})
        env = {k: v for k, v in os.environ.items()
               if k not in ("ADMIN_API_BASE", "ADMIN_AGENT_TOKEN", "ADMIN_DIAGNOSTICS_TOKEN", "SSTUDIO_DIAGNOSTICS_DIR",
                             "SSTUDIO_FEEDBACK_CHECK")}
        self.env = dict(env, STUB=str(self.stub), HOME=str(self.home), TZ="UTC",
                        PATH=str(self.stub / "bin") + os.pathsep + env["PATH"])

    def answer(self, path, status, body):
        key = path.replace("/", "_")
        (self.stub / "routes" / (key + ".status")).write_text(str(status))
        (self.stub / "routes" / (key + ".body")).write_text(json.dumps(body) if body is not None else "")

    def run_script(self, *args, **env):
        return subprocess.run(["bash", str(SCRIPT), *args], env=dict(self.env, **env), cwd=self.tmp,
                              stdout=subprocess.PIPE, stderr=subprocess.PIPE, universal_newlines=True)

    def log(self, name):
        path = self.stub / name
        return path.read_text() if path.exists() else ""

    def recorded(self):
        files = sorted((self.home / "sstudio-diagnostics").glob("*.jsonl"))
        return [json.loads(line) for path in files for line in path.read_text().splitlines()]

    def test_a_report_reads_the_diagnostics_secret_asks_about_the_token_first_and_is_kept(self):
        done = self.run_script("diagnostics", "schema")

        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertIn("--name admin-diagnostics-token", self.log("az.log"))
        self.assertNotIn("admin-agent-token", self.log("az.log"))
        self.assertEqual(self.log("curl.urls").split(), [PROD + "/api/admin/token", PROD + "/api/admin/sync-health/schema"])
        self.assertEqual(self.log("curl.headers").split("\n")[:2],
                         ["X-Admin-Token: " + DIAGNOSTICS_TOKEN, "X-Admin-Token: " + DIAGNOSTICS_TOKEN])
        self.assertNotIn(DIAGNOSTICS_TOKEN, self.log("curl.args") + self.log("az.log"))
        self.assertNotIn(DIAGNOSTICS_TOKEN, done.stdout + done.stderr)

        shown = json.loads(done.stdout)
        self.assertEqual(shown["snapshotUtc"], {"utc": "2026-12-20T22:41:00Z", "local": "4:41 PM CST Dec 20, 2026"})
        self.assertIn("expires 4:00 PM CST Jan 19, 2027", done.stderr)

        lines = self.recorded()
        self.assertEqual([(l["report"], l["status"]) for l in lines], [("schema", 200)])
        self.assertEqual(lines[0]["response"], SCHEMA)
        self.assertEqual(lines[0]["host"], PROD.split("//")[1])
        self.assertRegex(lines[0]["recordedAtLocal"], r"^\d{1,2}:\d\d (AM|PM) C[SD]T ")

    def test_each_report_has_its_route_and_the_token_command_reads_only_the_token(self):
        for report in ("app", "tables"):
            done = self.run_script("diagnostics", report)
            self.assertEqual(done.returncode, 0, done.stderr)
            self.assertTrue(self.log("curl.urls").split()[-1].endswith("/api/admin/sync-health/" + report))
        done = self.run_script("diagnostics", "token")
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertTrue(self.log("curl.urls").split()[-1].endswith("/api/admin/token"))
        self.assertEqual(json.loads(done.stdout)["permissions"], ["diagnostics"])
        self.assertEqual([l["report"] for l in self.recorded()], ["app", "tables", "token"])

    def test_a_dead_token_is_told_apart_from_a_build_without_the_route(self):
        self.answer("/api/admin/token", 404, None)
        dead = self.run_script("diagnostics", "schema")
        self.assertEqual(dead.returncode, 1)
        self.assertIn("diagnostics token is not accepted", dead.stderr)
        self.assertEqual(self.log("curl.urls").split(), [PROD + "/api/admin/token"])

        self.answer("/api/admin/token", 200, TOKEN)
        self.answer("/api/admin/sync-health/schema", 404, None)
        older = self.run_script("diagnostics", "schema")
        self.assertEqual(older.returncode, 1)
        self.assertIn("does not have this report yet", older.stderr)
        self.assertEqual(self.recorded()[-1]["status"], 404)

    def test_a_live_token_without_diagnostics_sends_no_report(self):
        self.answer("/api/admin/token", 200, dict(TOKEN, permissions=["reports", "triage"]))
        done = self.run_script("diagnostics", "tables")
        self.assertEqual(done.returncode, 1)
        self.assertIn("does not hold diagnostics", done.stderr)
        self.assertEqual(len(self.log("curl.urls").split()), 1)

    def test_production_takes_only_the_key_vault_token_however_its_host_is_written(self):
        for variable in ("ADMIN_DIAGNOSTICS_TOKEN", "ADMIN_AGENT_TOKEN"):
            done = self.run_script("diagnostics", "schema", **{variable: DIAGNOSTICS_TOKEN})
            self.assertEqual(done.returncode, 2)
            self.assertIn("%s is set and the API is production" % variable, done.stderr)
        self.assertEqual(self.log("az.log"), "")
        self.assertEqual(self.log("curl.urls"), "")

        done = self.run_script("diagnostics", "schema",
                               ADMIN_API_BASE="HTTPS://API.AGREEABLESKY-76D2F81F.WESTUS3.AZURECONTAINERAPPS.IO:443//")
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertIn("admin-diagnostics-token", self.log("az.log"))
        self.assertTrue(self.log("curl.urls").startswith(PROD + "/"))

    def test_another_api_takes_the_diagnostics_variable_and_never_reads_key_vault(self):
        local = "http://localhost:5199"
        missing = self.run_script("diagnostics", "schema", ADMIN_API_BASE=local, ADMIN_AGENT_TOKEN=FEEDBACK_TOKEN)
        self.assertEqual(missing.returncode, 2)
        self.assertIn("ADMIN_DIAGNOSTICS_TOKEN must be too", missing.stderr)

        done = self.run_script("diagnostics", "schema", ADMIN_API_BASE=local, ADMIN_DIAGNOSTICS_TOKEN=DIAGNOSTICS_TOKEN)
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertEqual(self.log("az.log"), "")
        self.assertEqual(self.log("curl.urls").split()[0], local + "/api/admin/token")
        self.assertEqual(self.recorded()[-1]["host"], "localhost")

    def test_the_feedback_commands_still_read_their_own_secret(self):
        done = self.run_script("whoami")
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertIn("--name admin-agent-token", self.log("az.log"))
        self.assertNotIn("admin-diagnostics-token", self.log("az.log"))
        self.assertEqual(self.recorded(), [], "only diagnostics answers are kept")

    def test_snapshots_are_kept_once_and_the_diff_says_only_what_changed(self):
        self.assertEqual(self.run_script("diagnostics", "snapshot", "before").returncode, 0)
        again = self.run_script("diagnostics", "snapshot", "before")
        self.assertEqual(again.returncode, 2)
        self.assertIn("already exists", again.stderr)

        schema = json.loads(json.dumps(SCHEMA))
        schema["build"]["revision"] = "api--0000059"
        schema["migrations"][0]["applied"].insert(0, "20261221000000_AddThing")
        schema["tables"][0]["columns"].append({"name": "Thing", "type": "integer", "nullable": True})
        schema["triggers"].append({"schema": "public", "table": "VocabularyWord", "name": "VocabularyWord_change"})
        self.answer("/api/admin/sync-health/schema", 200, schema)
        self.answer("/api/admin/sync-health/tables", 200,
                    dict(TABLES, tables=[{"schema": "public", "name": "VocabularyWord", "rows": 4470}]))
        self.assertEqual(self.run_script("diagnostics", "snapshot", "after").returncode, 0)

        urls_before_diff = self.log("curl.urls")
        done = self.run_script("diagnostics", "diff", "before", "after")
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertEqual(self.log("curl.urls"), urls_before_diff, "a diff sends nothing")
        self.assertEqual(done.stdout.splitlines()[1:], [
            "build revision: api--0000058 -> api--0000059",
            "migration applied (application): 20261221000000_AddThing",
            "column added: public.VocabularyWord.Thing integer",
            "trigger added: public.VocabularyWord.VocabularyWord_change",
            "rows public.VocabularyWord: 4466 -> 4470 (+4)",
        ])
        same = self.run_script("diagnostics", "diff", "before", "before")
        self.assertEqual(same.stdout.splitlines()[1:], ["no change"])
        self.assertEqual([l["report"] for l in self.recorded()], ["schema", "tables", "schema", "tables"])

    def test_names_and_reports_are_held_to_what_they_can_be(self):
        for args in (["diagnostics"], ["diagnostics", "learners"], ["diagnostics", "snapshot", "../x"],
                     ["diagnostics", "diff", "a"], ["diagnostics", "schema", "extra"]):
            done = self.run_script(*args)
            self.assertEqual(done.returncode, 2, args)
        self.assertEqual(self.log("curl.urls"), "")

    def test_the_feedback_checks_sessions_are_denied_diagnostics(self):
        check = (REPO / "scripts" / "admin-feedback-check.sh").read_text()
        for form in ("scripts/admin-api.sh diagnostics:*", "./scripts/admin-api.sh diagnostics:*"):
            self.assertEqual(check.count('"Bash(%s)"' % form), 2,
                             "both the triage and the fix sessions deny %s" % form)

        # The deny rules match only some ways of writing the command; the script itself refuses
        # while the marker the check exports is set, in both the triage and the fix sessions.
        self.assertEqual(check.count("export SSTUDIO_FEEDBACK_CHECK=1"), 2)
        done = self.run_script("diagnostics", "schema", SSTUDIO_FEEDBACK_CHECK="1")
        self.assertEqual(done.returncode, 2)
        self.assertIn("may not read the diagnostics reports", done.stderr)
        self.assertEqual(self.log("az.log") + self.log("curl.urls"), "")


if __name__ == "__main__":
    unittest.main()
