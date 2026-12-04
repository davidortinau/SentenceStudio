import importlib.util
import os
import re
import subprocess
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parents[1]
CHECK = HERE / "admin-feedback-check.sh"


def merge_module():
    spec = importlib.util.spec_from_file_location("admin_feedback_merge_freeze", HERE / "admin-feedback-merge.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


# The session's prompt carried the rule: it was built while the freeze was on.
GIVEN = 'rule="$(swiftui_rule {result})"; rm -f "$OUT/state/swiftui-freeze"; hold_if_deferred "$OUT/reply.md" {result} 42 "$rule"'


class SwiftUIFreezeTests(unittest.TestCase):
    """The freeze's pieces in scripts/admin-feedback-check.sh, taken out and run with stand-ins."""

    def run_steps(self, call, reply="", frozen=True):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        root = Path(folder.name)
        (root / "state").mkdir()
        if frozen:
            (root / "state" / "swiftui-freeze").write_text("", encoding="utf-8")
        (root / "reply.md").write_text(reply, encoding="utf-8")
        text = CHECK.read_text(encoding="utf-8")
        start = text.index('SWIFTUI_FREEZE="$OUT/state/swiftui-freeze"')
        end = text.index("\n}\n", text.index("hold_if_deferred() {")) + 3
        harness = f"""set -uo pipefail
OUT={root}; RUN={root}/run.md; REPO=o/r; : > "$RUN"
gh() {{ echo "gh $*" >> {root}/calls; }}
{text[start:end]}
{call}
"""
        done = subprocess.run(["/bin/bash", "-c", harness], capture_output=True, text=True, timeout=30)
        calls = (root / "calls").read_text(encoding="utf-8") if (root / "calls").exists() else ""
        return done.stdout, done.returncode, calls

    def test_the_rule_names_the_folders_and_the_result_of_its_stage(self):
        said, _, _ = self.run_steps("swiftui_rule stuck")
        self.assertIn("tests/SentenceStudio.Native.SwiftUIViews.Tests/", said)
        self.assertIn('reply "RESULT: stuck" with the next line exactly "Waits for the SwiftUI bridge rewrite"', said)
        self.assertEqual(self.run_steps("swiftui_rule stuck", frozen=False)[0], "")

    def test_a_deferral_holds_the_issue(self):
        for second in ("Waits for the SwiftUI bridge rewrite", "**Waits for the SwiftUI bridge rewrite.**",
                       "\n  Waits for the SwiftUI bridge rewrite"):
            _, code, calls = self.run_steps(GIVEN.format(result="diagnosed"),
                                            f"RESULT: diagnosed\n{second}\nThe quiz screen needs ...\n")
            self.assertEqual(code, 0, second)
            self.assertIn("gh issue edit 42 --repo o/r --add-label hold:swiftui-rewrite", calls)

    def test_anything_else_does_not(self):
        deferred = "RESULT: diagnosed\nWaits for the SwiftUI bridge rewrite\n"
        given = GIVEN.format(result="diagnosed")
        cases = [
            ("RESULT: pr https://github.com/o/r/pull/9\nWaits for the SwiftUI bridge rewrite\n", given),
            ("RESULT: diagnosed\nThe cause is ...\nWaits for the SwiftUI bridge rewrite\n", given),
            # The rule was not in the prompt (no freeze when the session started).
            (deferred, 'hold_if_deferred "$OUT/reply.md" diagnosed 42 ""'),
        ]
        for reply, call in cases:
            _, code, calls = self.run_steps(call, reply)
            self.assertEqual((code, calls), (1, ""), reply)

    def test_both_stages_hold_with_the_rule_their_own_prompt_carried(self):
        text = CHECK.read_text(encoding="utf-8")
        for result, prompt_start, ended in (("diagnosed", 'local prompt="Work GitHub issue', "[ $code -eq 0 ]"),
                                            ("stuck", 'local prompt="Continue your work', '[ "$finished" = yes ]')):
            rule = f'  local rule; rule="$(swiftui_rule {result})"\n  {prompt_start}'
            self.assertEqual(text.count(rule), 1, result)
            prompt_line = text[text.index(prompt_start):text.index("\n", text.index(prompt_start))]
            self.assertTrue(prompt_line.endswith('$rule"'), result)
            self.assertEqual(text.count(f'  {ended} && hold_if_deferred "$reply" {result} "$issue" "$rule"'), 1, result)
        self.assertEqual(text.count("hold_if_deferred \""), 2)

    def test_the_runner_and_the_merge_name_the_same_folders(self):
        text = CHECK.read_text(encoding="utf-8")
        runner = re.search(r'^SWIFTUI_PATHS="([^"]*)"', text, re.M).group(1).split()
        self.assertEqual(tuple(runner), merge_module().SWIFTUI_PATHS)
        for path in runner:
            self.assertTrue((HERE.parent / path).is_dir(), path)


if __name__ == "__main__":
    unittest.main()
