"""scripts/session-runs.sh: the run and skip records a fix session's scripts write.

Each test works in a throwaway git repository holding a copy of the two scripts, so the
records land in that repository's git folder and nothing of this checkout is touched.
"""
import hashlib
import json
import os
import shutil
import subprocess
import tempfile
import unittest

SCRIPTS = os.path.normpath(os.path.join(os.path.dirname(__file__), ".."))
PNG = b"\x89PNG\r\n\x1a\n" + b"\x00" * 16


class SessionRunsTests(unittest.TestCase):
    def setUp(self):
        self.root = tempfile.mkdtemp(prefix="session-runs-test.")
        self.addCleanup(shutil.rmtree, self.root)
        os.makedirs(os.path.join(self.root, "scripts"))
        os.makedirs(os.path.join(self.root, "src"))
        for name in ("session-runs.sh", "session-src-tree.sh"):
            shutil.copy2(os.path.join(SCRIPTS, name), os.path.join(self.root, "scripts", name))
        with open(os.path.join(self.root, "src", "app.cs"), "w") as f:
            f.write("class App {}\n")
        self.git("init", "-q")
        self.git("add", "-A")
        self.git("-c", "user.email=t@t", "-c", "user.name=t", "commit", "-q", "-m", "start")

    def git(self, *args):
        return subprocess.run(["git", *args], cwd=self.root, check=True,
                              capture_output=True, text=True).stdout.strip()

    def runs(self, *args):
        return subprocess.run(["bash", os.path.join(self.root, "scripts", "session-runs.sh"), *args],
                              cwd=self.root, capture_output=True, text=True)

    def records(self):
        path = os.path.join(self.git("rev-parse", "--absolute-git-dir"), "session-runs.jsonl")
        if not os.path.exists(path):
            return []
        with open(path, encoding="utf-8") as f:
            return [json.loads(line) for line in f if line.strip()]

    def test_a_skip_records_the_source_as_committed_when_the_worktree_is_clean(self):
        result = self.runs("skip", "android", "no screen changes")

        self.assertEqual(result.returncode, 0, result.stderr)
        [record] = self.records()
        self.assertEqual(record["kind"], "skip")
        self.assertEqual(record["client"], "android")
        self.assertEqual(record["reason"], "no screen changes")
        self.assertEqual(record["src_tree"], self.git("rev-parse", "HEAD:src"))
        self.assertRegex(record["at"], r"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$")

    def test_a_skip_sees_uncommitted_files_and_leaves_the_index_alone(self):
        with open(os.path.join(self.root, "src", "new.cs"), "w") as f:
            f.write("class New {}\n")

        self.assertEqual(self.runs("skip", "ios", "simulator broken").returncode, 0)

        [record] = self.records()
        self.assertNotEqual(record["src_tree"], self.git("rev-parse", "HEAD:src"))
        self.assertEqual(self.git("diff", "--cached", "--name-only"), "")
        self.assertIn("?? src/new.cs", self.git("status", "--porcelain"))

    def test_a_run_records_the_file_its_hash_the_locale_and_the_built_tree(self):
        shot = os.path.join(self.root, "shot.png")
        with open(shot, "wb") as f:
            f.write(PNG)
        tree = self.git("rev-parse", "HEAD:src")

        result = self.runs("record", "web", "ko", tree, shot)

        self.assertEqual(result.returncode, 0, result.stderr)
        [record] = self.records()
        self.assertEqual(list(record), ["kind", "client", "locale", "at", "src_tree", "file", "sha256"])
        self.assertEqual((record["kind"], record["client"], record["locale"]), ("run", "web", "ko"))
        self.assertEqual(record["src_tree"], tree)
        self.assertEqual(record["file"], shot)
        self.assertEqual(record["sha256"], hashlib.sha256(PNG).hexdigest())

    def test_what_is_not_a_run_is_refused_and_writes_nothing(self):
        text = os.path.join(self.root, "shot.png")
        with open(text, "w") as f:
            f.write("not an image")
        tree = self.git("rev-parse", "HEAD:src")

        self.assertNotEqual(self.runs("record", "ios", "en", tree, text).returncode, 0)
        self.assertNotEqual(self.runs("record", "ios", "fr", tree, text).returncode, 0)
        self.assertNotEqual(self.runs("record", "tv", "en", tree, text).returncode, 0)
        self.assertNotEqual(self.runs("skip", "phone", "why").returncode, 0)
        self.assertNotEqual(self.runs("skip", "web", "  ").returncode, 0)
        self.assertEqual(self.records(), [])

    def test_show_marks_records_of_older_code(self):
        self.runs("skip", "web", "first")
        with open(os.path.join(self.root, "src", "app.cs"), "a") as f:
            f.write("// changed\n")
        self.runs("skip", "web", "second")

        shown = self.runs("show").stdout

        self.assertIn("first  (older code)", shown)
        self.assertIn("second  (current)", shown)


if __name__ == "__main__":
    unittest.main()
