import os
import subprocess
import tempfile
import time
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parents[1]
CHECK = HERE / "admin-feedback-check.sh"


class RunLockTests(unittest.TestCase):
    """One run at a time, and a run that died does not keep the lock (scripts/admin-feedback-check.sh).
    On 2026-12-12 Lilliput restarted during a pass; its lock stopped every pass for the next hours."""

    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.out = Path(folder.name)
        self.lock = self.out / ".lock"
        text = CHECK.read_text(encoding="utf-8")
        start = text.index('LOCK="$OUT/.lock"')
        end = text.index("\n", text.index("trap 'declare -F stop_keeping_status", start)) + 1
        self.assertIn('echo "$$" > "$LOCK/holder"', text[start:end])
        self.block = text[start:end]

    def take(self, mode="--pass", then="echo took"):
        """Runs the script's lock lines as a run in `mode` would, then `then` while it holds the lock."""
        harness = f"""set -uo pipefail
OUT={self.out}; MODE={mode}; RUN={self.out}/run.md; : > "$RUN"
RELEASE_LIMIT=6600; TRIAGE_LIMIT=1500; FIX_LIMIT=1800; GATE_LIMIT=900; PROOF_LIMIT=900; CHECKS_WAIT=3000
{self.block}
{then}
"""
        return subprocess.run(["/bin/bash", "-c", harness], capture_output=True, text=True, timeout=30)

    def held_by(self, holder):
        self.lock.mkdir()
        if holder is not None:
            (self.lock / "holder").write_text(f"{holder}\n", encoding="utf-8")

    def process(self, name):
        """A process that stays for the test, started from a script called `name`."""
        script = self.out / "bin" / name
        script.parent.mkdir(exist_ok=True)
        script.write_text("#!/bin/bash\nsleep 60 & wait\n", encoding="utf-8")
        running = subprocess.Popen(["/bin/bash", str(script)])
        self.addCleanup(running.wait)
        self.addCleanup(running.terminate)
        return running.pid

    def test_a_run_takes_a_free_lock_says_who_holds_it_and_gives_it_back(self):
        done = self.take(then='cat "$LOCK/holder"; echo "$$"')
        self.assertEqual(done.returncode, 0, done.stderr)
        holder, own = done.stdout.split()
        self.assertEqual(holder, own)
        self.assertFalse(self.lock.exists())

    def test_a_lock_whose_run_is_gone_is_taken(self):
        gone = subprocess.Popen(["/usr/bin/true"])
        gone.wait()
        self.held_by(gone.pid)
        done = self.take()
        self.assertEqual((done.returncode, done.stdout), (0, "took\n"), done.stderr)
        self.assertFalse(self.lock.exists())

    def test_a_lock_whose_process_id_another_program_has_now_is_taken(self):
        self.held_by(self.process("something-else.sh"))
        self.assertEqual(self.take().stdout, "took\n")

    def test_a_lock_a_running_check_holds_is_left_and_a_pass_is_idle(self):
        holder = self.process("admin-feedback-check.sh")
        self.held_by(holder)
        done = self.take()
        self.assertEqual((done.returncode, done.stdout), (10, ""), done.stderr)
        self.assertEqual((self.lock / "holder").read_text(encoding="utf-8").strip(), str(holder))
        self.assertFalse((self.out / "run.md").exists())
        done = self.take(mode="--home-check")
        self.assertEqual(done.returncode, 1)
        self.assertIn("Another run of the check holds the lock", done.stderr)
        self.assertTrue((self.lock / "holder").exists())

    def test_a_lock_older_than_a_run_can_be_is_taken_whoever_holds_it(self):
        # (6600 + 1500 + 1800 + 900 + 2 * 900 + 3000) / 60 + 25 minutes is the longest a run may take.
        longest = (6600 + 1500 + 1800 + 900 + 2 * 900 + 3000) + 25 * 60
        for holder in (None, self.process("admin-feedback-check.sh")):
            with self.subTest(holder=holder):
                self.held_by(holder)
                self.assertEqual(self.take().returncode, 10)
                self.assertTrue(self.lock.is_dir())
                before = time.time() - longest - 120
                os.utime(self.lock, (before, before))
                self.assertEqual(self.take().stdout, "took\n")
                self.assertFalse(self.lock.exists())

    def test_a_run_that_lost_its_lock_does_not_remove_the_new_holders(self):
        done = self.take(then='echo 1 > "$LOCK/holder"')
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertEqual((self.lock / "holder").read_text(encoding="utf-8"), "1\n")


if __name__ == "__main__":
    unittest.main()
