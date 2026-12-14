import json
import os
import stat
import subprocess
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parents[1]
CHECK = HERE / "admin-feedback-check.sh"


class NoHooksTests(unittest.TestCase):
    """Sessions start with hooks off and the checkout hint silenced (scripts/admin-feedback-check.sh)."""

    def folder(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        return Path(folder.name)

    def executable(self, path, body):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(body, encoding="utf-8")
        path.chmod(path.stat().st_mode | stat.S_IXUSR)

    def test_every_session_turns_hooks_off(self):
        root = self.folder()
        # A stand-in claude that writes its arguments, and a usage filter that passes them on.
        self.executable(root / "bin" / "claude", '#!/bin/bash\nprintf "%s\\n" "$@"\n')
        (root / "scripts").mkdir()
        (root / "scripts" / "admin-feedback-usage.py").write_text(
            "import sys\nopen(sys.argv[sys.argv.index('--reply') + 1], 'w').write(sys.stdin.read())\n", encoding="utf-8")
        text = CHECK.read_text(encoding="utf-8")
        start = text.index("NO_HOOKS=")
        end = text.index("\n}\n", text.index("session() {")) + 3
        self.assertLess(start, text.index("session() {"), "NO_HOOKS must be set before session()")
        self.assertIn("claude ", text[start:end])
        harness = f"""set -uo pipefail
ROOT={root}; PATH={root}/bin:$PATH
{text[start:end]}
session 30 {root}/reply {root}/errors {root}/record -p hello --setting-sources project
"""
        done = subprocess.run(["/bin/bash", "-c", harness], capture_output=True, text=True, timeout=30)
        self.assertEqual(done.returncode, 0, done.stderr)
        args = (root / "reply").read_text(encoding="utf-8").splitlines()
        given = args[args.index("--settings") + 1]
        self.assertEqual(json.loads(given), {"disableAllHooks": True})

    def test_a_session_has_the_checkout_hint_silenced(self):
        root = self.folder()
        (root / "home").mkdir()
        (root / "home" / ".claude-token").write_text("token", encoding="utf-8")
        text = CHECK.read_text(encoding="utf-8")
        start = text.index("IFS= read -r -d '' SESSION_SCRIPT <<'EOS'")
        end = text.index("\nEOS\n", start) + 5
        harness = f"""{text[start:end]}
HOME={root}/home /bin/bash -c "$SESSION_SCRIPT" session {root} 30 name mail {root}/gh "" /usr/bin/env
"""
        done = subprocess.run(["/bin/bash", "-c", harness], capture_output=True, text=True, timeout=30)
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertIn("SSTUDIO_SKIP_CHECKOUT_HINT=1", done.stdout.splitlines())


if __name__ == "__main__":
    unittest.main()
