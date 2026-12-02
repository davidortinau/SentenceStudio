"""Offline tests for the pull requests the feedback check merges by itself
(scripts/admin-feedback-merge.py). GitHub is a set of stand-ins: nothing is read or merged."""

import importlib.util
import json
import tempfile
import unittest
from pathlib import Path
from unittest import mock


SCRIPT = Path(__file__).resolve().parents[1] / "admin-feedback-merge.py"
SPEC = importlib.util.spec_from_file_location("admin_feedback_merge", SCRIPT)
merge = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(merge)

HEAD = "a" * 40
CI_RUN = {"id": 5, "status": "completed", "conclusion": "success", "path": merge.REQUIRED}


def pull(number=671, **changes):
    return {"pr": number, "issue": number - 200, "branch": f"feedback/issue-{number - 200}", "head": HEAD,
            "draft": False, "base": "main", "mergeable": "MERGEABLE", "labels": [], "url": "u", **changes}


def check(name, conclusion="success", status="completed"):
    return {"name": name, "status": status, "conclusion": conclusion, "url": "u"}


class MergeTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.dir = Path(folder.name)
        (self.dir / "state").mkdir()
        self.verdict(proof="verified", diff="clean")
        self.review = "merge"
        self.workflows = (True, 3, [], set())
        self.checks = [check("Build Api"), check("Test (Api.Tests)"), check("Docs", "skipped")]
        self.runs = [CI_RUN]
        self.requests = ([], set(), [])
        self.pulls = [pull()]
        self.now = {"state": "OPEN", "isDraft": False, "headRefOid": HEAD, "baseRefName": "main",
                    "mergeable": "MERGEABLE", "isCrossRepository": False}
        self.wrote = []
        self.main_ci = "MAIN CI: green at bbbbbbbb (14 checks)"
        for patch in (mock.patch.object(merge, "OUT", self.dir),
                      mock.patch.object(merge.pr, "own_pull_requests", lambda: self.pulls),
                      mock.patch.object(merge.pr, "review_of", lambda head, number: self.review),
                      mock.patch.object(merge.pr, "workflows", lambda head: self.workflows),
                      mock.patch.object(merge.pr, "check_runs", lambda head, aside: self.checks),
                      mock.patch.object(merge.pr, "gh_lines", lambda *args: [self.now] if args[:2] == ("pr", "view") else self.runs),
                      mock.patch.object(merge.pr, "requests_on", lambda number: self.requests),
                      mock.patch.object(merge.pr, "main_ci", lambda: self.main_ci),
                      mock.patch.object(merge.later, "as_posted", lambda kept: self.as_posted),
                      mock.patch.object(merge, "gh", self.write),
                      mock.patch("sys.stderr")):
            patch.start()
            self.addCleanup(patch.stop)
        self.as_posted = True
        self.merge_fails = False

    def verdict(self, number=671, head=HEAD, **said):
        (self.dir / "state" / "verdicts.json").write_text(json.dumps({str(number): {"head": head, **said}}), encoding="utf-8")

    def listed(self, items, number=671, posted="2026-12-02T10:00:00Z"):
        (self.dir / "state" / "next").mkdir(exist_ok=True)
        (self.dir / "state" / "next" / f"{number}.json").write_text(json.dumps(
            {"pr": number, "issue": number - 200, "posted_at": posted, "comment_id": 1, "comment_sha": "x", "items": items}),
            encoding="utf-8")

    def write(self, *args, text=None):
        if args[:2] == ("pr", "merge") and self.merge_fails:
            raise merge.pr.GitHubError("Pull request is not mergeable")
        self.wrote.append((args, text))
        return ""

    def why(self, handled=(), running=None, **changes):
        return merge.why_not(pull(**changes), set(handled), running)

    def test_everything_in_order_is_merged_and_said(self):
        self.assertEqual(self.why(), "")
        with mock.patch("builtins.print") as printed:
            self.assertEqual(merge.main(["merge"]), 0)
        self.assertEqual(self.wrote[0][0], ("pr", "merge", "671", "--repo", merge.pr.REPO, "--squash", "--admin", "--match-head-commit", HEAD))
        self.assertEqual(self.wrote[1][0][:3], ("pr", "comment", "671"))
        self.assertIn("Merged by the feedback check itself, at aaaaaaaa", self.wrote[1][1])
        self.assertIn("MERGED: pull request #671 (issue #471) was merged by the check itself at aaaaaaaa", printed.call_args[0][0])
        # Its list is never filed by itself: the next script reads this.
        self.assertEqual((self.dir / "state" / "auto-merged").read_text(encoding="utf-8"), "671\n")

    def test_what_keeps_a_pull_request_for_him(self):
        self.assertEqual(self.why(draft=True), "a draft")
        self.assertEqual(self.why(base="release"), "not into main")
        self.assertEqual(self.why(labels=["hold"]), "labelled hold")
        self.assertEqual(self.why(running=671), "a session is working on it")

    def test_it_is_read_again_by_itself_before_anything_else_is_believed(self):
        # The list does not say whether one merges cleanly: only a look at that one does.
        self.assertEqual(self.why(mergeable=""), "")
        for change, why in (({"mergeable": "CONFLICTING"}, "does not say it merges cleanly (conflicting)"),
                            ({"mergeable": "UNKNOWN"}, "does not say it merges cleanly (unknown)"),
                            ({"headRefOid": "c" * 40}, "its head moved while it was read"),
                            ({"state": "MERGED"}, "no longer an open pull request into main that is ready"),
                            ({"isDraft": True}, "no longer an open pull request into main that is ready"),
                            ({"baseRefName": "other"}, "no longer an open pull request into main that is ready")):
            with mock.patch.dict(self.now, change):
                self.assertIn(why, self.why(), change)

    def test_the_runners_own_proof_of_this_head_has_to_be_verified_and_the_diff_clean(self):
        for said, why in (({"proof": "none", "diff": "clean"}, "the proof is not verified (none)"),
                          ({"proof": "same", "diff": "clean"}, "the proof is not verified (same)"),
                          ({"proof": "verified", "diff": "1 to look at"}, "the diff has something to look at (1 to look at)")):
            self.verdict(**said)
            self.assertEqual(self.why(), why)
        # A verdict on an earlier head says nothing of this one.
        self.verdict(head="c" * 40, proof="verified", diff="clean")
        self.assertIn("has not checked the proof and the diff of this head", self.why())
        (self.dir / "state" / "verdicts.json").unlink()
        self.assertIn("has not checked", self.why())

    def test_only_a_merge_the_review_of_this_head_bears_out(self):
        for words in ("", "running", "your call (1 to decide)", "fix first (2 to fix)", "merge, but no review of this commit says so",
                      "merge, but it read an earlier commit (cccccccc)", "not reviewed"):
            self.review = words
            self.assertTrue(self.why().startswith("the review says: "), words)

    def test_every_check_has_to_have_passed_and_the_build_and_test_workflow_to_have_run(self):
        self.workflows = (False, 3, [], set())
        self.assertEqual(self.why(), "its checks have not finished")
        self.workflows = (True, 3, [], set())
        self.checks = [check("Build Api"), check("Test (Api.Tests)", None, "in_progress")]
        self.assertEqual(self.why(), "its checks have not finished")
        self.checks = [check("Build Api"), check("Test (Api.Tests)", "failure")]
        self.assertEqual(self.why(), "checks did not pass: Test (Api.Tests)")
        # A job no runner took proved nothing.
        self.checks = [check("Build Api"), check("Unit Tests", "cancelled")]
        self.assertEqual(self.why(), "checks did not pass: Unit Tests")
        self.checks = []
        self.assertEqual(self.why(), "its checks have not finished")
        # Green checks from the small workflows alone are not enough.
        self.checks = [check("Squad Label Enforce")]
        self.runs = []
        self.assertIn(f"the workflow {merge.REQUIRED} has not passed on this head", self.why())
        self.runs = [{**CI_RUN, "id": 4}, {**CI_RUN, "id": 9, "conclusion": "failure"}]
        self.assertIn("has not passed on this head", self.why())

    def test_a_request_of_his_that_waits_keeps_it(self):
        self.requests = ([{"id": "41"}], set(), [])
        self.assertEqual(self.why(), "a request of his waits on it")
        self.assertEqual(self.why(handled={"41"}), "")
        self.requests = ([{"id": "41"}], {"41"}, [])
        self.assertEqual(self.why(), "")

    def test_a_list_that_would_start_work_waits_for_his_merge(self):
        self.listed([{"title": "T", "body": "B", "kind": "housekeeping"}, {"title": "U", "body": "B"}])
        self.assertEqual(self.why(), "")
        self.listed([{"title": "T", "body": "B", "kind": "housekeeping"}, {"title": "U", "body": "B", "kind": "learner"},
                     {"title": "V", "body": "B", "kind": "rest"}])
        self.assertEqual(self.why(), "merging it would start 2 follow-ups: your merge accepts those")
        # One already filed or left out no longer waits.
        self.listed([{"title": "U", "body": "B", "kind": "learner", "skipped": True}])
        self.assertEqual(self.why(), "")
        # A list he was not shown as it is: his to look at.
        self.listed([{"title": "T", "body": "B"}], posted=None)
        self.assertEqual(self.why(), "its list of what is next is not as the check posted it")
        self.listed([{"title": "T", "body": "B"}])
        self.as_posted = False
        self.assertEqual(self.why(), "its list of what is next is not as the check posted it")

    def test_nothing_is_merged_while_main_is_red_or_when_turned_off(self):
        self.main_ci = "MAIN CI: red at bbbbbbbb: Test (Api.Tests)"
        self.assertEqual(merge.main(["merge"]), 0)
        self.assertEqual(self.wrote, [])
        self.main_ci = "MAIN CI: running at bbbbbbbb"
        with mock.patch.dict(merge.os.environ, {"FEEDBACK_AUTO_MERGE": "off"}):
            self.assertEqual(merge.main(["merge"]), 0)
        self.assertEqual(self.wrote, [])
        with mock.patch("builtins.print"):
            self.assertEqual(merge.main(["merge"]), 0)
        self.assertEqual(len(self.wrote), 2)

    def test_at_most_a_few_in_one_go_and_ready_changes_nothing(self):
        self.pulls = [pull(n) for n in range(671, 677)]
        (self.dir / "state" / "verdicts.json").write_text(json.dumps(
            {str(n): {"head": HEAD, "proof": "verified", "diff": "clean"} for n in range(671, 677)}), encoding="utf-8")
        with mock.patch("builtins.print") as printed:
            self.assertEqual(merge.main(["ready"]), 0)
        self.assertEqual([call[0] for call in printed.call_args_list][:2], [(671, "yes"), (672, "yes")])
        self.assertEqual(self.wrote, [])
        with mock.patch("builtins.print"):
            self.assertEqual(merge.main(["merge"]), 0)
        self.assertEqual([args[2] for args, _ in self.wrote if args[:2] == ("pr", "merge")], ["671", "672", "673"])

    def test_a_merge_github_refuses_is_said_and_stays_his(self):
        self.merge_fails = True
        self.assertEqual(merge.main(["merge"]), 3)
        self.assertEqual(self.wrote, [])
        self.assertEqual((self.dir / "state" / "auto-merged").read_text(encoding="utf-8"), "")

    def test_one_that_cannot_be_read_does_not_hold_up_another(self):
        self.pulls = [pull(671), pull(672)]
        (self.dir / "state" / "verdicts.json").write_text(json.dumps(
            {str(n): {"head": HEAD, "proof": "verified", "diff": "clean"} for n in (671, 672)}), encoding="utf-8")
        def review_of(head, number):
            if number == 671:
                raise merge.pr.GitHubError("HTTP 502")
            return "merge"
        with mock.patch.object(merge.pr, "review_of", review_of), mock.patch("builtins.print"):
            self.assertEqual(merge.main(["merge"]), 0)
        self.assertEqual([args[2] for args, _ in self.wrote if args[:2] == ("pr", "merge")], ["672"])


if __name__ == "__main__":
    unittest.main()
