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
  *"/check-runs"*) cat "$STUB/checks" ;;
  *) echo "unexpected gh call: $*" >&2; exit 1 ;;
esac
"""
# The phone: whether it answers, and whether the app is running on it.
XCRUN = """#!/bin/bash
echo "$*" >> "$STUB/xcrun.log"
case "$*" in
  *"info details"*) [ -f "$STUB/phone-away" ] && exit 1; exit 0 ;;
  *"info processes"*) [ -f "$STUB/app-running" ] && echo "4242   /private/var/containers/Bundle/SentenceStudio.Native.iOS.app/SentenceStudio.Native.iOS"; echo "17   /usr/libexec/SentenceStudio.Maui"; exit 0 ;;
  *"process terminate"*) rm -f "$STUB/app-running"; exit 0 ;;
esac
"""
BACKUP = """#!/bin/bash
echo "backup $*" >> "$STUB/steps.log"
[ -f "$STUB/backup-fails" ] && { echo "FAIL: the dump failed; do not deploy a migration or data change"; exit 1; }
echo "backup: /tmp/sstudio-prod-backup/sentencestudio.dump (11M), 75 of 75 tables"
"""
DEPLOY = """#!/bin/bash
echo "deploy $* at $(git rev-parse HEAD)" >> "$STUB/steps.log"
[ -f "$STUB/deploy-fails" ] && { echo "FAIL: revision api--0000053 is not Healthy"; exit 1; }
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

    def green(self, conclusion="success"):
        git(self.root, "fetch", "-q", "origin")
        (self.stub / "main").write_text(self.head(), encoding="utf-8")
        (self.stub / "checks").write_text(
            '{"id": 1, "name": "Test (Api.Tests)", "status": "completed", "conclusion": "%s", "url": "u", "suite": 5, '
            '"app": "github-actions", "title": null, "ended": null}\n' % conclusion, encoding="utf-8")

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
        self.assertIn("Backup: /tmp/sstudio-prod-backup/sentencestudio.dump (11M), 75 of 75 tables.", said)
        self.assertIn(f"RELEASE: Duotopia runs {released[:8]} since ", said)
        self.assertIn("RELEASE: the log lines are on main", said)
        self.assertIn(f"`{released}`", self.on_main("deploy-log.md"))
        self.assertIn(f"`{released}`", self.on_main("app-install-log.md"))
        self.assertIn("docs(release): production and Duotopia run " + released[:8], git(self.root, "log", "-1", "--format=%s", "origin/main"))
        # Built from the mirror's package configuration, which never reaches main.
        self.assertEqual((self.tree / "src" / "NuGet.config").read_text(encoding="utf-8"), "<mirror/>\n")
        self.assertEqual(git(self.root, "show", "origin/main:src/NuGet.config"), "<tracked/>")
        self.assertTrue((self.tree / ".azure" / "sstudio-prod-biz").is_dir())

    def test_the_log_commit_is_no_reason_to_release_again_and_a_real_change_is(self):
        self.release("all")
        self.green()
        (self.stub / "steps.log").unlink()
        code, said = self.release("all")
        self.assertEqual(code, 0, said)
        self.assertEqual(self.steps(), [])
        self.assertIn("production already runs everything on main but documents", said)
        self.assertIn("Duotopia already runs everything on main but documents", said)
        self.commit("src/App.cs", "// the app, changed\n", "A change to the app")
        changed = self.head()
        code, said = self.release("azure")
        self.assertEqual(code, 0, said)
        self.assertEqual(self.steps(), ["backup backup", f"deploy deploy at {changed}"])
        self.assertNotIn("Duotopia", said)

    def test_nothing_is_released_while_mains_checks_are_not_green(self):
        self.green("failure")
        code, said = self.release("all")
        self.assertEqual(code, 1)
        self.assertIn("nothing was released: main's own checks are not green (red at ", said)
        self.assertEqual(self.steps(), [])
        self.assertFalse(self.tree.exists())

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
        self.assertIn("Duotopia was not updated: STOP: Duotopia is not reachable", said)
        self.assertIn("`/release phone`", said)
        self.assertIn("api--0000053", self.on_main("deploy-log.md"))
        self.assertEqual(self.on_main("app-install-log.md"), "# Installs")

    def test_a_dry_run_says_what_it_would_do_and_does_none_of_it(self):
        code, said = self.release("all", "--dry-run")
        self.assertEqual(code, 0, said)
        self.assertIn("dry run at " + self.head()[:8], said)
        self.assertIn("azure: would back the database up and deploy", said)
        self.assertIn("phone: would build", said)
        self.assertEqual(self.steps(), [])

    def test_a_checkout_left_with_changes_is_not_released_from(self):
        self.release("all", "--dry-run")
        (self.tree / "src" / "App.cs").write_text("// changed by hand\n", encoding="utf-8")
        code, said = self.release("all")
        self.assertEqual(code, 1)
        self.assertIn("holds changes nobody committed", said)
        self.assertEqual(self.steps(), [])

    def test_anything_but_all_azure_or_phone_is_a_wrong_call(self):
        self.assertEqual(self.release("everything")[0], 2)
        self.assertEqual(self.release()[0], 2)


if __name__ == "__main__":
    unittest.main()
