import importlib.util
import json
import pathlib
import subprocess
import tempfile
import unittest
from unittest import mock

SPEC = importlib.util.spec_from_file_location(
    "admin_feedback_fuzz", pathlib.Path(__file__).resolve().parents[1] / "admin-feedback-fuzz.py")
fuzz = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(fuzz)

GOOD = {"title": "Quiz: Next does nothing after a wrong answer", "where": "VocabularyQuiz",
        "steps": ["Start a quiz", "Answer wrong", "Tap Next"], "expected": "The next word",
        "observed": "Nothing happens", "screenshots": ["quiz.png"]}


def done(stdout="", code=0, stderr=""):
    return subprocess.CompletedProcess([], code, stdout=stdout, stderr=stderr)


class FuzzIssuesTests(unittest.TestCase):
    def setUp(self):
        self.dir = pathlib.Path(tempfile.mkdtemp())
        (self.dir / "quiz.png").write_bytes(b"png")
        self.findings = self.dir / "findings.json"

    def run_with(self, findings, replies):
        self.findings.write_text(json.dumps(findings), encoding="utf-8")
        calls = []

        def fake(args, **_):
            calls.append(args)
            return replies(args)

        with mock.patch.object(fuzz.subprocess, "run", side_effect=fake), \
             mock.patch("builtins.print") as printed:
            code = fuzz.issues(self.findings, self.dir, "abcdef1234", 5)
        return code, [c.args[0] for c in printed.call_args_list], calls

    def test_a_valid_finding_is_filed_with_its_screenshots(self):
        def replies(args):
            if "search" in args:
                return done("")
            if "create" in args:
                return done("https://github.com/davidortinau/SentenceStudio/issues/800\n")
            if "add" in args:
                return done("![quiz](https://raw.githubusercontent.com/x/y/" + "a" * 40 + "/issue-800/1-quiz.jpg)\n")
            return done()
        code, lines, calls = self.run_with([GOOD], replies)
        self.assertEqual(code, 0)
        self.assertEqual(lines, ["FUZZ: filed #800 Quiz: Next does nothing after a wrong answer"])
        create = next(c for c in calls if "create" in c)
        self.assertIn("**Observed:** Nothing happens", create[-1])
        self.assertIn("abcdef12", create[-1])
        self.assertTrue(any(c[:3] == ["gh", "issue", "comment"] for c in calls))

    def test_the_same_title_already_filed_is_not_filed_again(self):
        def replies(args):
            if "search" in args:
                return done("#612 [CLOSED] Quiz: Next does nothing after a wrong answer\n")
            raise AssertionError(f"unexpected call {args}")
        _, lines, _ = self.run_with([GOOD], replies)
        self.assertEqual(lines, ["FUZZ: already filed #612 Quiz: Next does nothing after a wrong answer"])

    def test_an_incomplete_finding_or_a_missing_screenshot_is_left_out(self):
        bad = dict(GOOD, steps=[])
        missing = dict(GOOD, title="Other", screenshots=["nope.png"])
        _, lines, _ = self.run_with([bad, missing], lambda args: done(""))
        self.assertEqual(lines[0], f"FUZZ: left out (no steps) {GOOD['title']}")
        self.assertTrue(lines[1].startswith("FUZZ: left out (no screenshot 'nope.png')"))

    def test_at_most_the_limit_are_filed(self):
        many = [dict(GOOD, title=f"Finding {i}", screenshots=[]) for i in range(7)]
        counter = iter(range(900, 1000))

        def replies(args):
            if "search" in args:
                return done("")
            if "create" in args:
                return done(f"https://github.com/davidortinau/SentenceStudio/issues/{next(counter)}\n")
            return done()
        _, lines, _ = self.run_with(many, replies)
        self.assertEqual(sum(line.startswith("FUZZ: filed") for line in lines), 5)
        self.assertEqual(sum("more than 5" in line for line in lines), 2)

    def test_a_failed_search_leaves_the_finding_out(self):
        def replies(args):
            if "search" in args:
                return done("", code=1, stderr="rate limited")
            raise AssertionError(f"unexpected call {args}")
        _, lines, _ = self.run_with([GOOD], replies)
        self.assertTrue(lines[0].startswith("FUZZ: left out (the search for an issue already filed failed: rate limited)"))

    def test_a_title_on_two_lines_is_left_out(self):
        _, lines, _ = self.run_with([dict(GOOD, title="One\nFUZZ: filed #1 x")], lambda args: done(""))
        self.assertTrue(lines[0].startswith("FUZZ: left out (title on more than one line)"))

    def test_unreadable_findings_fail(self):
        self.findings.write_text("not json", encoding="utf-8")
        with mock.patch("builtins.print"):
            self.assertEqual(fuzz.issues(self.findings, self.dir, "abc", 5), 1)


if __name__ == "__main__":
    unittest.main()
