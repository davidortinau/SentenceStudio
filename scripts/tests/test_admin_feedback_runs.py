#!/usr/bin/env python3
"""The runs gate: which clients a change needs (scripts/admin-feedback-runs.py), what a session's
run record shows for the pull request's head, the tree id both sides compare
(scripts/session-src-tree.sh), the session's self-review (scripts/session-review.sh, with a
stand-in claude) and where the gate sits in scripts/admin-feedback-check.sh.

Run: python3 -I scripts/tests/test_admin_feedback_runs.py
"""

import hashlib
import importlib.util
import json
import os
import subprocess
import tempfile
import unittest
from pathlib import Path

SCRIPTS = Path(__file__).resolve().parents[1]
RUNS = SCRIPTS / "admin-feedback-runs.py"
SRC_TREE = SCRIPTS / "session-src-tree.sh"
REVIEW = SCRIPTS / "session-review.sh"
CHECK = SCRIPTS / "admin-feedback-check.sh"
spec = importlib.util.spec_from_file_location("admin_feedback_runs", RUNS)
runs = importlib.util.module_from_spec(spec)
spec.loader.exec_module(runs)
spec = importlib.util.spec_from_file_location("admin_feedback_usage", SCRIPTS / "admin-feedback-usage.py")
usage = importlib.util.module_from_spec(spec)
spec.loader.exec_module(usage)

GIT_ENV = {**os.environ, "GIT_AUTHOR_NAME": "t", "GIT_AUTHOR_EMAIL": "t@test.local",
           "GIT_COMMITTER_NAME": "t", "GIT_COMMITTER_EMAIL": "t@test.local", "GIT_CONFIG_GLOBAL": "/dev/null"}


class RequiredTests(unittest.TestCase):
    """Which clients a change needs, the same list as docs/app-run-acceptance.md."""

    def test_each_native_head_needs_its_own_client(self):
        self.assertEqual(runs.required(["src/SentenceStudio.Native.iOS/Views/Home.cs"]), (["ios"], False, True))
        self.assertEqual(runs.required(["src/SentenceStudio.Native.Android/Screens/Home.cs"]), (["android"], False, True))

    def test_the_shared_native_code_needs_both_phones(self):
        self.assertEqual(runs.required(["src/SentenceStudio.Native/Presenters/Quiz.cs"]), (["ios", "android"], False, True))

    def test_the_shared_razor_ui_and_the_web_app_need_the_browser(self):
        self.assertEqual(runs.required(["src/SentenceStudio.UI/Pages/Quiz.razor"]), (["web"], False, True))
        self.assertEqual(runs.required(["src/SentenceStudio.WebApp/Program.cs"]), (["web"], False, True))

    def test_text_needs_korean_on_every_client_the_code_needs(self):
        self.assertEqual(runs.required(["src/SentenceStudio.Native.iOS/Views/Home.cs",
                                        "src/SentenceStudio.Shared/Resources/Strings/AppResources.ko.resx"]),
                         (["ios"], True, True))

    def test_text_alone_needs_korean_on_all_three(self):
        self.assertEqual(runs.required(["src/SentenceStudio.Shared/Resources/Strings/AppResources.resx",
                                        "src/SentenceStudio.Shared/Resources/Strings/AppResources.ko.resx"]),
                         (["ios", "android", "web"], True, True))

    def test_tests_docs_scripts_and_markdown_never_need_a_run(self):
        self.assertEqual(runs.required(["tests/SentenceStudio.Native.Tests/QuizTests.cs", "docs/x.md", "scripts/a.sh",
                                        "src/SentenceStudio.Native.iOS/README.md", "README.md"]), ([], False, False))

    def test_other_code_needs_the_review_and_no_run(self):
        self.assertEqual(runs.required(["src/SentenceStudio.Api/Program.cs"]), ([], False, True))

    def test_a_native_project_is_not_taken_for_the_shared_native_folder(self):
        # src/SentenceStudio.Native.iOS starts with src/SentenceStudio.Native as a string.
        self.assertEqual(runs.required(["src/SentenceStudio.Native.iOS/A.cs"])[0], ["ios"])


class Repo:
    """A repository with main, a branch with a change, and the record in its git folder."""

    def __init__(self, test, files):
        folder = tempfile.TemporaryDirectory()
        test.addCleanup(folder.cleanup)
        self.root = Path(folder.name).resolve()
        self.tree = self.root / "work"
        self.tree.mkdir()
        self.git("init", "-q", "-b", "main")
        self.write({"src/SentenceStudio.Api/Program.cs": "main\n", "src/NuGet.config": "<config/>\n"})
        self.git("add", "-A")
        self.git("commit", "-qm", "main")
        self.git("update-ref", "refs/remotes/origin/main", "HEAD")
        self.git("switch", "-qc", "feedback/issue-1")
        self.write(files)
        self.git("add", "-A")
        self.git("commit", "-qm", "change")
        self.head = self.git("rev-parse", "HEAD").strip()
        self.folder = Path(self.git("rev-parse", "--absolute-git-dir").strip())

    def git(self, *args):
        return subprocess.run(["git", "-C", str(self.tree), *args], check=True, capture_output=True, text=True,
                              env=GIT_ENV).stdout

    def write(self, files):
        for name, text in files.items():
            path = self.tree / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(text, encoding="utf-8")

    def src_tree(self):
        return subprocess.run([str(SRC_TREE)], cwd=self.tree, check=True, capture_output=True, text=True,
                              env=GIT_ENV).stdout.strip()

    def shot(self, name, data=b"\x89PNG one"):
        path = self.root / name
        path.write_bytes(data)
        return str(path), hashlib.sha256(data).hexdigest()

    def record(self, *entries):
        with open(self.folder / "session-runs.jsonl", "a", encoding="utf-8") as out:
            for entry in entries:
                out.write(json.dumps(entry) + "\n")

    def run(self, client, locale="en", src_tree=None, shot=None):
        file, digest = shot or self.shot(f"{client}-{locale}.png")
        return {"kind": "run", "client": client, "locale": locale, "at": "2026-12-15T20:00:00Z",
                "src_tree": src_tree or self.src_tree(), "file": file, "sha256": digest}

    def check(self):
        done = subprocess.run(["python3", "-I", str(RUNS), "check", "--tree", str(self.tree), "--head", self.head],
                              capture_output=True, text=True, timeout=60)
        line = subprocess.run(["python3", "-I", str(RUNS), "check", "--tree", str(self.tree), "--head", self.head,
                               "--line"], capture_output=True, text=True, timeout=60)
        assert done.returncode == 0, done.stderr
        return json.loads(done.stdout), line.stdout.strip()


class SrcTreeTests(unittest.TestCase):
    def test_it_is_the_heads_tree_when_nothing_changed_since(self):
        repo = Repo(self, {"src/SentenceStudio.Native.iOS/A.cs": "a\n"})
        self.assertEqual(repo.src_tree(), repo.git("rev-parse", f"{repo.head}:src").strip())

    def test_changed_and_untracked_files_count_and_the_index_is_left_alone(self):
        repo = Repo(self, {"src/SentenceStudio.Native.iOS/A.cs": "a\n"})
        index = (repo.folder / "index").read_bytes()
        repo.write({"src/SentenceStudio.Native.iOS/B.cs": "new\n"})
        self.assertNotEqual(repo.src_tree(), repo.git("rev-parse", f"{repo.head}:src").strip())
        self.assertEqual((repo.folder / "index").read_bytes(), index)

    def test_the_package_mirror_config_left_alone_by_git_does_not_count(self):
        repo = Repo(self, {"src/SentenceStudio.Native.iOS/A.cs": "a\n"})
        repo.git("update-index", "--skip-worktree", "src/NuGet.config")
        repo.write({"src/NuGet.config": "<config mirror='yes'/>\n"})
        self.assertEqual(repo.src_tree(), repo.git("rev-parse", f"{repo.head}:src").strip())


class CheckTests(unittest.TestCase):
    def test_runs_of_this_src_on_every_client_and_a_clean_review_are_complete(self):
        repo = Repo(self, {"src/SentenceStudio.Native/Quiz.cs": "a\n"})
        repo.record(repo.run("ios"), repo.run("android"),
                    {"kind": "review", "src_tree": repo.src_tree(), "must_fix": 0, "file": "/x", "cost_usd": 1.0})
        result, line = repo.check()
        self.assertEqual(result["required"], ["ios", "android"])
        self.assertEqual(result["satisfied"], {"ios": "run", "android": "run"})
        self.assertEqual(result["missing"], [])
        self.assertEqual(line, "RUNS: complete (iOS run, Android run, self-review clean)")

    def test_a_run_of_other_code_does_not_count(self):
        repo = Repo(self, {"src/SentenceStudio.Native.iOS/A.cs": "a\n"})
        repo.record(repo.run("ios", src_tree="0" * 40),
                    {"kind": "review", "src_tree": repo.src_tree(), "must_fix": 0})
        result, line = repo.check()
        self.assertIsNone(result["satisfied"]["ios"])
        self.assertIn("other code than this commit's", result["missing"][0])
        self.assertEqual(line, "RUNS: incomplete (iOS run)")

    def test_a_run_whose_screenshot_is_gone_or_changed_does_not_count(self):
        repo = Repo(self, {"src/SentenceStudio.Native.iOS/A.cs": "a\n"})
        entry = repo.run("ios")
        Path(entry["file"]).write_bytes(b"something else")
        repo.record(entry, {"kind": "skip", "client": "android", "reason": "not needed", "src_tree": repo.src_tree()})
        result, _ = repo.check()
        self.assertIsNone(result["satisfied"]["ios"])

    def test_a_skip_with_its_reason_satisfies_a_client_and_its_korean(self):
        repo = Repo(self, {"src/SentenceStudio.Native/Quiz.cs": "a\n",
                           "src/SentenceStudio.Shared/Resources/Strings/AppResources.ko.resx": "<root/>\n"})
        repo.record(repo.run("ios", "ko"),
                    {"kind": "skip", "client": "android", "reason": "The emulator would not start.", "src_tree": repo.src_tree()},
                    {"kind": "skip", "client": "ios", "reason": "   ", "src_tree": repo.src_tree()},
                    {"kind": "review", "src_tree": repo.src_tree(), "must_fix": 0})
        result, line = repo.check()
        self.assertTrue(result["korean"])
        self.assertEqual(result["satisfied"], {"ios": "run", "android": "skip: The emulator would not start."})
        self.assertTrue(result["korean_seen"])
        self.assertEqual(line, "RUNS: complete (iOS run, Android skip, Korean seen, self-review clean)")

    def test_korean_is_needed_on_each_client_not_only_one(self):
        repo = Repo(self, {"src/SentenceStudio.Native/Quiz.cs": "a\n",
                           "src/SentenceStudio.Shared/Resources/Strings/AppResources.resx": "<root/>\n"})
        repo.record(repo.run("ios", "ko"), repo.run("android", "en"),
                    {"kind": "review", "src_tree": repo.src_tree(), "must_fix": 0})
        result, line = repo.check()
        self.assertFalse(result["korean_seen"])
        self.assertEqual(line, "RUNS: incomplete (Android Korean run)")

    def test_the_review_must_be_of_this_src_and_have_no_must_fix_left(self):
        repo = Repo(self, {"src/SentenceStudio.Api/Program.cs": "changed\n"})
        repo.record({"kind": "review", "src_tree": "1" * 40, "must_fix": 0})
        result, line = repo.check()
        self.assertEqual(result["required"], [])
        self.assertIsNone(result["review"])
        self.assertEqual(line, "RUNS: incomplete (self-review)")

        repo.record({"kind": "review", "src_tree": repo.src_tree(), "must_fix": 2})
        result, line = repo.check()
        self.assertEqual(result["review"], {"must_fix": 2})
        self.assertIn("the self-review found 2 must-fix items at this commit", result["missing"][0])
        self.assertEqual(line, "RUNS: incomplete (self-review must-fix)")

        # The last review of this src/ is the one that counts.
        repo.record({"kind": "review", "src_tree": repo.src_tree(), "must_fix": 0})
        self.assertEqual(repo.check()[1], "RUNS: complete (self-review clean)")

    def test_a_change_outside_src_needs_nothing(self):
        repo = Repo(self, {"docs/a.md": "a\n", "scripts/b.sh": "b\n"})
        self.assertEqual(repo.check()[1], "RUNS: not needed")

    def test_no_record_at_all_is_everything_missing(self):
        repo = Repo(self, {"src/SentenceStudio.UI/Pages/Quiz.razor": "a\n"})
        result, line = repo.check()
        self.assertEqual(line, "RUNS: incomplete (web run; self-review)")
        self.assertEqual(len(result["missing"]), 2)

    def test_the_head_on_github_is_what_counts_not_the_worktree(self):
        repo = Repo(self, {"src/SentenceStudio.Native.iOS/A.cs": "a\n"})
        repo.record(repo.run("ios"), {"kind": "review", "src_tree": repo.src_tree(), "must_fix": 0})
        repo.write({"src/SentenceStudio.Native.iOS/A.cs": "b\n"})
        repo.git("commit", "-qam", "not pushed")
        self.assertEqual(repo.check()[1], "RUNS: complete (iOS run, self-review clean)")

    def test_a_worktree_that_cannot_be_read_is_said_as_not_checked(self):
        repo = Repo(self, {"src/SentenceStudio.Native.iOS/A.cs": "a\n"})
        repo.head = "0" * 40
        done = subprocess.run(["python3", "-I", str(RUNS), "check", "--tree", str(repo.tree), "--head", repo.head, "--line"],
                              capture_output=True, text=True, timeout=60)
        self.assertEqual(done.returncode, 0)
        self.assertTrue(done.stdout.startswith("RUNS: not checked ("), done.stdout)

    def test_the_required_command_prints_json(self):
        repo = Repo(self, {"src/SentenceStudio.Native.Android/A.cs": "a\n"})
        done = subprocess.run(["python3", "-I", str(RUNS), "required", "--base", "origin/main", "--head", "HEAD",
                               "--repo-dir", str(repo.tree)], capture_output=True, text=True, timeout=60)
        self.assertEqual(json.loads(done.stdout), {"clients": ["android"], "korean": False, "src_changed": True})


class SessionIdTests(unittest.TestCase):
    def test_the_usage_record_keeps_the_session_id_it_is_resumed_by(self):
        recorded = usage.Usage()
        recorded.feed({"type": "system", "subtype": "init", "session_id": "0b8c6f0e-1d2c-4a51-9a8e-3c5d7f9a1b2c"})
        self.assertEqual(recorded.record()["session_id"], "0b8c6f0e-1d2c-4a51-9a8e-3c5d7f9a1b2c")

    def test_an_id_that_is_not_one_is_not_kept(self):
        recorded = usage.Usage()
        recorded.feed({"type": "system", "subtype": "init", "session_id": "x; rm -rf /"})
        self.assertIsNone(recorded.record()["session_id"])


CLAUDE = """#!/bin/bash
printf '%s\\n' "$@" > "$STUB/args"
printf '%s' "${CLAUDE_CODE_OAUTH_TOKEN-unset}" > "$STUB/token"
cat "$STUB/answer"
"""


class SessionReviewTests(unittest.TestCase):
    def setUp(self):
        self.repo = Repo(self, {"src/SentenceStudio.Native.iOS/A.cs": "a\n"})
        self.bin = self.repo.root / "bin"
        self.bin.mkdir()
        (self.bin / "claude").write_text(CLAUDE, encoding="utf-8")
        (self.bin / "claude").chmod(0o755)
        self.description = self.repo.root / "description.md"
        self.description.write_text("App run: yes, iOS\n", encoding="utf-8")

    def review(self, answer, **extra):
        (self.repo.root / "answer").write_text(json.dumps(answer), encoding="utf-8")
        self.home = self.repo.root / "home"
        self.home.mkdir(exist_ok=True)
        env = {**GIT_ENV, "STUB": str(self.repo.root), "PATH": f"{self.bin}:/usr/bin:/bin",
               "TMPDIR": str(self.repo.root), "HOME": str(self.home)}
        env.pop("CLAUDE_CODE_OAUTH_TOKEN", None)
        env.update(extra)
        return subprocess.run(["/bin/bash", str(REVIEW), str(self.description)], cwd=self.repo.tree,
                              capture_output=True, text=True, timeout=60, env=env)

    def records(self):
        path = self.repo.folder / "session-runs.jsonl"
        return [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines()] if path.exists() else []

    def test_findings_are_kept_and_recorded_with_their_must_fix_count(self):
        text = "## Merge recommendation: Fix first\n\nWhy.\n\n### Must fix (2)\n1. a\n2. b\n"
        done = self.review({"type": "result", "is_error": False, "result": text, "total_cost_usd": 1.25})
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertIn("### Must fix (2)", done.stdout)
        self.assertEqual((self.repo.folder / "session-review.md").read_text(encoding="utf-8"), text)
        entry = self.records()[-1]
        self.assertEqual((entry["kind"], entry["must_fix"], entry["cost_usd"], entry["src_tree"]),
                         ("review", 2, 1.25, self.repo.src_tree()))
        args = (self.repo.root / "args").read_text(encoding="utf-8").splitlines()
        self.assertEqual(args[args.index("--model") + 1], "claude-opus-5-5")
        self.assertEqual(args[args.index("--max-budget-usd") + 1], "3")
        self.assertEqual(json.loads(args[args.index("--settings") + 1]), {"disableAllHooks": True})
        self.assertIn("Bash(git diff:*)", args)
        self.assertNotIn("--dangerously-skip-permissions", args)
        # The diff it reads comes from the session; nothing in it may get the token file read out.
        self.assertIn("Read(~/.claude-token)", args)
        self.assertIn("Bash(git diff --no-index:*)", args)

    def test_a_merge_counts_no_must_fix(self):
        done = self.review({"type": "result", "is_error": False, "result": "## Merge recommendation: Merge\n\nFine.\n"})
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertEqual(self.records()[-1]["must_fix"], 0)

    def test_an_answer_that_is_not_a_review_records_nothing_and_fails(self):
        done = self.review({"type": "result", "is_error": True, "subtype": "error_max_budget_usd"})
        self.assertNotEqual(done.returncode, 0)
        self.assertIn("did not end with findings", done.stderr)
        self.assertEqual(self.records(), [])

    def token_seen(self):
        return (self.repo.root / "token").read_text(encoding="utf-8")

    def test_a_session_without_the_token_signs_the_review_in_with_its_token_file(self):
        # A fix session's Claude does not pass its token on to the commands it runs (issue 888).
        (self.repo.root / "home").mkdir(exist_ok=True)
        (self.repo.root / "home" / ".claude-token").write_text("from-file\r\n", encoding="utf-8")
        done = self.review({"type": "result", "is_error": False, "result": "## Merge recommendation: Merge\n"})
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertEqual(self.token_seen(), "from-file")

    def test_a_token_already_given_is_kept(self):
        (self.repo.root / "home").mkdir(exist_ok=True)
        (self.repo.root / "home" / ".claude-token").write_text("from-file\n", encoding="utf-8")
        done = self.review({"type": "result", "is_error": False, "result": "## Merge recommendation: Merge\n"},
                           CLAUDE_CODE_OAUTH_TOKEN="given")
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertEqual(self.token_seen(), "given")

    def test_no_token_and_no_file_leaves_it_unset(self):
        done = self.review({"type": "result", "is_error": False, "result": "## Merge recommendation: Merge\n"})
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertEqual(self.token_seen(), "unset")

    def test_it_wants_the_description(self):
        done = subprocess.run(["/bin/bash", str(REVIEW)], cwd=self.repo.tree, capture_output=True, text=True, timeout=30)
        self.assertEqual(done.returncode, 2)


class GatePlaceTests(unittest.TestCase):
    """Where the gate sits in the two stages of scripts/admin-feedback-check.sh."""

    def setUp(self):
        self.text = CHECK.read_text(encoding="utf-8")

    def stage(self, name):
        start = self.text.index(f"\n{name}() {{")
        return self.text[start:self.text.index("\n}\n", start)]

    def test_the_gate_comes_before_anything_reads_what_the_session_left(self):
        for name, call in (("fix_stage", 'runs_gate "${pr##*/}"'), ("follow_up_stage", 'runs_gate "$pr"')):
            stage = self.stage(name)
            gate = stage.index(call)
            self.assertEqual(stage.count("runs_gate "), 1, name)
            # After a limit is handled, and before the list, the proof and the processes' end.
            self.assertGreater(gate, stage.index("if hit_limit"), name)
            self.assertLess(gate, stage.index("record_next "), name)
            self.assertLess(gate, stage.index("verify_pr "), name)
            # The session's Docker, stack and simulator are up until stop_session_processes: the
            # first one after a limit was handled comes after the gate.
            limit_handled = stage.index("\n  fi\n", stage.index("if hit_limit"))
            self.assertLess(gate, stage.index("stop_session_processes", limit_handled), name)
            # The reviewer is asked last: request_review in a first pass, review_after_pass in a follow-up.
            ask = stage.index("request_review " if name == "fix_stage" else "review_after_pass ")
            self.assertLess(gate, ask, name)
            self.assertLess(stage.index("runs_said >> \"$checked\""), ask, name)
            self.assertIn("runs_summary", stage)
            self.assertIn('"fix gate"', stage)

    def test_a_follow_up_pass_is_still_a_draft_while_the_session_is_sent_back(self):
        stage = self.stage("follow_up_stage")
        self.assertLess(stage.index('runs_gate "$pr"'), stage.index("\n  ready_again\n"))

    def test_the_gate_resumes_the_same_session_once_with_its_own_limit(self):
        gate = self.stage("runs_gate")
        self.assertEqual(gate.count("fix_session "), 1)
        self.assertIn('"$GATE_LIMIT" "$id"', gate)
        self.assertIn("agent_login", gate)
        self.assertIn('${resume:+--resume "$resume"}', self.stage("fix_session"))
        self.assertIn("GATE_LIMIT=900", self.text)
        self.assertIn("FIX_LIMIT + GATE_LIMIT", self.text)

    def test_the_summary_line_reaches_the_history(self):
        self.assertIn("|DIFF|RUNS|CHECKS|", self.stage("finish"))

    def test_the_comment_on_the_pull_request_holds_only_the_runners_words(self):
        said = self.stage("runs_said")
        self.assertNotIn("GATE_RESULT", said)
        self.assertNotIn("LIMIT_LINE", said)


if __name__ == "__main__":
    unittest.main()
