"""Offline tests for a release at the Captain's word (scripts/admin-feedback-release.sh).

The script runs here in a repository made for the test, with stand-ins for GitHub (gh), for the
phone (xcrun) and for the three scripts that reach Azure and build the app. Nothing reaches
Azure, nothing is built and no phone is touched."""

import os
import shutil
import stat
import subprocess
import tempfile
import unittest
from pathlib import Path


REPO = Path(__file__).resolve().parents[2]

# gh, as scripts/admin-feedback-pr.py main-ci asks it: main's newest commit, its workflow
# runs and its checks, from files under $STUB.
GH = """#!/bin/bash
case "$*" in
  *"/commits/main "*) echo "{\\"sha\\": \\"$(cat "$STUB/main")\\"}" ;;
  *"/actions/runs"*) echo '{"id": 1, "name": "CI", "status": "completed", "conclusion": "success", "url": "u", "path": ".github/workflows/ci.yml", "suite": 5}' ;;
  *"/check-runs"*) sha="${*#*/commits/}"; sha="${sha%%/*}"; cat "$STUB/checks-$sha" 2>/dev/null || cat "$STUB/checks" ;;
  *) echo "unexpected gh call: $*" >&2; exit 1 ;;
esac
"""
# The phone: whether it answers, and whether the app is running on it.
XCRUN = """#!/bin/bash
echo "$*" >> "$STUB/xcrun.log"
case "$*" in
  *"info details"*) [ -f "$STUB/phone-away" ] && exit 1; exit 0 ;;
  *"info processes"*) [ -f "$STUB/app-running" ] && echo "4242   /private/var/containers/Bundle/SentenceStudio.Native.iOS.app/SentenceStudio.Native.iOS"; echo "17   /usr/libexec/SentenceStudio.Maui"; exit 0 ;;
  *"process terminate"*) [ -f "$STUB/app-suspended" ] || rm -f "$STUB/app-running"; exit 0 ;;
  *"process signal"*) rm -f "$STUB/app-running"; exit 0 ;;
esac
"""
BACKUP = """#!/bin/bash
echo "backup $*" >> "$STUB/steps.log"
[ "$1" = close ] && { rm -f "$STUB/access/rule"; exit 0; }
[ -f "$STUB/backup-fails" ] && { echo "FAIL: the dump failed; do not deploy a migration or data change"; exit 1; }
echo "backup: /tmp/sstudio-prod-backup/sentencestudio.dump (11M), 75 of 75 tables"
"""
DEPLOY = """#!/bin/bash
echo "deploy $* at $(git rev-parse HEAD)" >> "$STUB/steps.log"
ls .azure >> "$STUB/azure-seen.log"
[ -f "$STUB/deploy-fails" ] && { echo "FAIL: revision api--0000053 is not Healthy"; exit 1; }
[ -f "$STUB/deploy-ships-nothing" ] && { echo "note: already in the log"; exit 0; }
echo "- 2026-12-02 20:00 UTC \\`$(git rev-parse HEAD)\\` $(git log -1 --format=%s) (API revision \\`api--0000053\\`)" >> docs/deploy-log.md
"""
PHONE = """#!/bin/bash
echo "phone $*" >> "$STUB/steps.log"
case " $* " in
  *" --yes "*)
    echo "- 2026-12-02 20:05 UTC \\`$(git rev-parse HEAD)\\` $(git log -1 --format=%s) (phone \\`$1\\`)" >> docs/app-install-log.md
    echo "ok:   installed on $1"; exit 0 ;;
esac
xcrun devicectl device info details --device x >/dev/null 2>&1 || { echo "STOP: $1 is not reachable; wake and unlock it, then rerun"; exit 1; }
[ -n "$(xcrun devicectl device info processes --device x | grep SentenceStudio.Native.iOS)" ] && { echo "STOP: SentenceStudio is running on $1; ask the Captain to close it first"; exit 1; }
echo "READY: rerun with --yes --no-build"; exit 2
"""


def git(folder, *args):
    done = subprocess.run(["git", "-C", str(folder), *args], capture_output=True, text=True)
    if done.returncode != 0:
        raise AssertionError(f"git {' '.join(args)}: {done.stderr}")
    return done.stdout.strip()


def executable(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")
    path.chmod(path.stat().st_mode | stat.S_IXUSR)


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.dir = Path(folder.name).resolve()
        self.stub = self.dir / "stub"
        self.origin = self.dir / "origin.git"
        self.root = self.dir / "runner"
        self.tree = self.dir / "release"
        subprocess.run(["git", "init", "-q", "--bare", "-b", "main", str(self.origin)], check=True)
        subprocess.run(["git", "clone", "-q", str(self.origin), str(self.root)], check=True, capture_output=True)
        for name, value in (("user.name", "Test"), ("user.email", "test@example.invalid"), ("commit.gpgsign", "false")):
            git(self.root, "config", name, value)
        for name in ("admin-feedback-release.sh", "admin-feedback-pr.py"):
            (self.root / "scripts").mkdir(exist_ok=True)
            shutil.copy(REPO / "scripts" / name, self.root / "scripts" / name)
        executable(self.root / "scripts" / "prod-db-access.sh", BACKUP)
        executable(self.root / "scripts" / "prod-deploy.sh", DEPLOY)
        executable(self.root / "scripts" / "ios-phone.sh", PHONE)
        (self.root / "docs").mkdir()
        (self.root / "docs" / "deploy-log.md").write_text("# Deploys\n", encoding="utf-8")
        (self.root / "docs" / "app-install-log.md").write_text("# Installs\n", encoding="utf-8")
        (self.root / "src").mkdir()
        (self.root / "src" / "NuGet.config").write_text("<tracked/>\n", encoding="utf-8")
        (self.root / "src" / "App.cs").write_text("// the app\n", encoding="utf-8")
        git(self.root, "add", "-A")
        git(self.root, "commit", "-q", "-m", "The first release's commit")
        git(self.root, "push", "-q", "origin", "HEAD:main")
        executable(self.stub / "bin" / "gh", GH)
        executable(self.stub / "bin" / "xcrun", XCRUN)
        (self.stub / "mirror.config").write_text("<mirror/>\n", encoding="utf-8")
        (self.stub / "azure" / "sstudio-prod-biz").mkdir(parents=True)
        self.green()

    def head(self):
        return git(self.root, "rev-parse", "origin/main")

    def green(self, conclusion="success", status="completed", at=None):
        """What the checks say: for every commit, or (at) for one."""
        git(self.root, "fetch", "-q", "origin")
        (self.stub / "main").write_text(self.head(), encoding="utf-8")
        (self.stub / (f"checks-{at}" if at else "checks")).write_text(
            '{"id": 1, "name": "Test (Api.Tests)", "status": "%s", "conclusion": %s, "url": "u", "suite": 5, '
            '"app": "github-actions", "title": null, "ended": null}\n' % (status, f'"{conclusion}"' if conclusion else "null"),
            encoding="utf-8")

    def commit(self, path, text, subject):
        git(self.root, "pull", "-q", "--ff-only", "origin", "main")
        (self.root / path).write_text(text, encoding="utf-8")
        git(self.root, "add", "-A")
        git(self.root, "commit", "-q", "-m", subject)
        git(self.root, "push", "-q", "origin", "HEAD:main")
        self.green()

    def release(self, *args):
        env = {**os.environ, "STUB": str(self.stub), "FEEDBACK_RELEASE_PATH": str(self.stub / "bin"),
               "FEEDBACK_CHECK_DIR": str(self.dir / "check"), "FEEDBACK_RELEASE_TREE": str(self.tree),
               "FEEDBACK_AZD_ENV": str(self.stub / "azure"), "FEEDBACK_NUGET_CONFIG": str(self.stub / "mirror.config"),
               "FEEDBACK_DB_ACCESS": str(self.stub / "access"),
               "GIT_AUTHOR_NAME": "Test", "GIT_AUTHOR_EMAIL": "test@example.invalid",
               "GIT_COMMITTER_NAME": "Test", "GIT_COMMITTER_EMAIL": "test@example.invalid"}
        done = subprocess.run(["/bin/bash", str(self.root / "scripts" / "admin-feedback-release.sh"), *args],
                              capture_output=True, text=True, env=env, timeout=120)
        return done.returncode, done.stdout

    def steps(self):
        try:
            return (self.stub / "steps.log").read_text(encoding="utf-8").splitlines()
        except OSError:
            return []

    def on_main(self, log):
        git(self.root, "fetch", "-q", "origin")
        return git(self.root, "show", f"origin/main:docs/{log}")

    def test_a_release_backs_up_deploys_installs_and_puts_the_log_lines_on_main(self):
        released = self.head()
        code, said = self.release("all")
        self.assertEqual(code, 0, said)
        self.assertEqual(self.steps(), ["backup backup", f"deploy deploy at {released}", "phone Duotopia", "phone Duotopia --yes --no-build"])
        self.assertIn(f"RELEASE: production runs {released[:8]} since ", said)
        self.assertIn("API revision api--0000053", said)
        self.assertIn("A backup was taken first (11M), 75 of 75 tables.", said)
        # The reply goes on a public issue: no folder of this Mac is in it.
        self.assertNotIn(str(self.dir), said)
        self.assertNotIn("/tmp/", said)
        self.assertIn(f"RELEASE: Duotopia runs {released[:8]} since ", said)
        self.assertIn("RELEASE: the log lines are on main", said)
        self.assertIn(f"`{released}`", self.on_main("deploy-log.md"))
        self.assertIn(f"`{released}`", self.on_main("app-install-log.md"))
        self.assertIn("docs(release): production and Duotopia run " + released[:8], git(self.root, "log", "-1", "--format=%s", "origin/main"))
        # Built from the mirror's package configuration, which never reaches main.
        self.assertEqual((self.tree / "src" / "NuGet.config").read_text(encoding="utf-8"), "<mirror/>\n")
        self.assertEqual(git(self.root, "show", "origin/main:src/NuGet.config"), "<tracked/>")
        self.assertTrue((self.tree / ".azure" / "sstudio-prod-biz").is_dir())

    def test_the_log_commit_is_no_reason_to_release_again_or_to_wait_and_a_real_change_is(self):
        released = self.head()
        self.release("all")
        # The log lines are main's newest commit now, and its checks are still running.
        self.green()
        self.green(None, "in_progress", at=self.head())
        self.assertNotEqual(self.head(), released)
        (self.stub / "steps.log").unlink()
        code, said = self.release("all")
        self.assertEqual(code, 0, said)
        self.assertEqual(self.steps(), [])
        self.assertIn("production already runs everything on main but documents", said)
        self.assertIn("Duotopia already runs everything on main but documents", said)
        self.commit("src/App.cs", "// the app, changed\n", "A change to the app")
        changed = self.head()
        (self.stub / "azure" / "set-since").touch()
        code, said = self.release("azure")
        self.assertEqual(code, 0, said)
        self.assertEqual(self.steps(), ["backup backup", f"deploy deploy at {changed}"])
        self.assertNotIn("Duotopia", said)
        # The azd environment is copied afresh for each release.
        self.assertIn("set-since", (self.stub / "azure-seen.log").read_text(encoding="utf-8").split())

    def test_checks_still_running_on_a_change_start_nothing_and_say_wait(self):
        self.green(None, "in_progress")
        code, said = self.release("all")
        self.assertEqual(code, 3)
        self.assertIn("RELEASE: waiting: the checks on main's newest commit", said)
        self.assertEqual(self.steps(), [])

    def test_what_only_has_to_pass_is_waited_for_a_while_and_then_answered(self):
        state = self.dir / "check" / "state"
        state.mkdir(parents=True)
        (self.stub / "checks").write_text("", encoding="utf-8")
        code, said = self.release("all")
        self.assertEqual(code, 3)
        self.assertIn("waiting: the checks on main's newest commit", said)
        self.assertIn("cannot be read (no checks reported", said)
        # The runner's mark, as old as the wait: after a quarter of an hour it is answered.
        mark = state / "release-waiting"
        mark.write_text("123\n", encoding="utf-8")
        os.utime(mark, (mark.stat().st_atime, mark.stat().st_mtime - 16 * 60))
        code, said = self.release("all")
        self.assertEqual(code, 1)
        self.assertIn("nothing was released: the checks on main's newest commit", said)
        self.assertIn("lasted more than 15 minutes", said)
        # Checks that are running are waited for however long the mark has been there.
        self.green(None, "in_progress")
        self.assertEqual(self.release("all")[0], 3)
        self.assertEqual(self.steps(), [])

    def test_once_a_step_may_start_the_request_no_longer_waits(self):
        state = self.dir / "check" / "state"
        state.mkdir(parents=True)
        (state / "release-waiting").write_text("123\n", encoding="utf-8")
        (self.stub / "deploy-fails").touch()
        self.release("azure")
        # A pass that dies during the release must not find the request waiting and run it again.
        self.assertFalse((state / "release-waiting").exists())
        self.assertEqual((state / "releasing").read_text(encoding="utf-8"), "azure\n")

    def test_a_deploy_that_made_no_revision_is_not_called_a_release(self):
        (self.stub / "deploy-ships-nothing").touch()
        code, said = self.release("azure")
        self.assertEqual(code, 1)
        self.assertIn("ended without a new line in docs/deploy-log.md, so production is not known to run it", said)
        self.assertNotIn("production runs", said)

    def test_a_backup_that_left_access_open_has_it_closed(self):
        (self.stub / "backup-fails").touch()
        (self.stub / "access").mkdir()
        (self.stub / "access" / "rule").touch()
        code, said = self.release("azure")
        self.assertEqual(code, 1)
        self.assertEqual(self.steps(), ["backup backup", "backup close"])
        self.assertIn("Access to the database, which it had left open, was closed again.", said)

    def test_nothing_is_released_while_mains_checks_are_not_green(self):
        self.green("failure")
        code, said = self.release("all")
        self.assertEqual(code, 1)
        self.assertIn("nothing was released: main's own checks are not green (red at ", said)
        self.assertEqual(self.steps(), [])

    def test_a_backup_that_fails_stops_the_deploy_and_leaves_the_phone_as_it_is(self):
        (self.stub / "backup-fails").touch()
        code, said = self.release("all")
        self.assertEqual(code, 1)
        self.assertEqual(self.steps(), ["backup backup"])
        self.assertIn("production was not deployed: the database backup failed (FAIL: the dump failed", said)
        self.assertIn("Duotopia was left as it is, because production was not deployed", said)
        self.assertEqual(self.on_main("deploy-log.md"), "# Deploys")

    def test_a_deploy_that_fails_is_said_and_writes_no_line(self):
        (self.stub / "deploy-fails").touch()
        code, said = self.release("azure")
        self.assertEqual(code, 1)
        self.assertIn("did not pass (FAIL: revision api--0000053 is not Healthy)", said)
        self.assertEqual(self.on_main("deploy-log.md"), "# Deploys")

    def test_a_suspended_app_that_does_not_end_when_asked_is_ended_by_force(self):
        (self.stub / "app-running").touch()
        (self.stub / "app-suspended").touch()
        code, said = self.release("phone")
        self.assertEqual(code, 0, said)
        log = (self.stub / "xcrun.log").read_text(encoding="utf-8")
        self.assertIn("process signal --device", log)
        self.assertIn("--pid 4242 --signal SIGKILL", log)
        self.assertNotIn("--pid 17", log)

    def test_the_app_running_on_the_phone_is_ended_and_only_the_native_one(self):
        (self.stub / "app-running").touch()
        code, said = self.release("phone")
        self.assertEqual(code, 0, said)
        self.assertEqual(self.steps(), ["phone Duotopia", "phone Duotopia --no-build", "phone Duotopia --yes --no-build"])
        ended = [line for line in (self.stub / "xcrun.log").read_text(encoding="utf-8").splitlines() if "terminate" in line]
        self.assertEqual(len(ended), 1)
        self.assertIn("--pid 4242", ended[0])
        git(self.root, "fetch", "-q", "origin")
        self.assertIn("docs(release): Duotopia runs ", git(self.root, "log", "-1", "--format=%s", "origin/main"))

    def test_a_phone_that_does_not_answer_fails_that_step_and_production_is_still_recorded(self):
        (self.stub / "phone-away").touch()
        code, said = self.release("all")
        self.assertEqual(code, 1)
        self.assertIn("RELEASE: production runs ", said)
        # Found before the build, which takes half an hour.
        self.assertIn("Duotopia was not updated: it does not answer.", said)
        self.assertIn("`/release phone`", said)
        self.assertEqual([step for step in self.steps() if step.startswith("phone")], [])
        self.assertIn("api--0000053", self.on_main("deploy-log.md"))
        self.assertEqual(self.on_main("app-install-log.md"), "# Installs")

    def test_a_dry_run_says_what_it_would_do_and_does_none_of_it(self):
        code, said = self.release("all", "--dry-run")
        self.assertEqual(code, 0, said)
        self.assertIn("dry run at " + self.head()[:8], said)
        self.assertIn("azure: would back the database up and deploy", said)
        self.assertIn("phone: would build", said)
        self.assertEqual(self.steps(), [])

    def test_a_file_a_build_left_changed_is_put_back_and_a_log_line_left_behind_is_pushed(self):
        self.release("all", "--dry-run")
        (self.tree / "src" / "App.cs").write_text("// cut short by a build\n", encoding="utf-8")
        with open(self.tree / "docs" / "deploy-log.md", "a", encoding="utf-8") as log:
            log.write("- 2026-12-01 03:07 UTC `" + "c" * 40 + "` An earlier release (API revision `api--0000052`)\n")
        code, said = self.release("azure")
        self.assertEqual(code, 0, said)
        self.assertEqual((self.tree / "src" / "App.cs").read_text(encoding="utf-8"), "// the app\n")
        log = self.on_main("deploy-log.md")
        self.assertIn("c" * 40, log)
        self.assertIn("api--0000053", log)

    def test_anything_but_all_azure_or_phone_is_a_wrong_call(self):
        self.assertEqual(self.release("everything")[0], 2)
        self.assertEqual(self.release()[0], 2)


if __name__ == "__main__":
    unittest.main()
