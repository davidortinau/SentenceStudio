#!/usr/bin/env python3
"""The reviewer's recommendation at the top of a pull request's description
(scripts/admin-feedback-recommendation.py), with a stand-in for gh that answers from tables, so
the runner's own rule for trusting a recommendation (review_of, borne_out) is the one that runs.

Run: python3 -I scripts/tests/test_admin_feedback_recommendation.py
"""

import importlib.util
import json
import re
import shutil
import subprocess
import unittest
from pathlib import Path
from unittest import mock

SCRIPTS = Path(__file__).resolve().parents[1]
REPO_ROOT = SCRIPTS.parent
spec = importlib.util.spec_from_file_location("admin_feedback_recommendation", SCRIPTS / "admin-feedback-recommendation.py")
script = importlib.util.module_from_spec(spec)
spec.loader.exec_module(script)
pr = script.pr

HEAD = "16ce7bba" + "0" * 32
OLDER = "0a1b2c3d" + "1" * 32
DESCRIPTION = "## The problem\n\nDone on the quiz summary failed.\n\n## Next\n\n- nothing\n"


def review_body(verdict, commit=HEAD, why="The fix does what the issue asks and its test fails without it."):
    return (f"## Merge recommendation: {verdict}\n\n{why}\n\nReviewed commit {commit[:8]}.\n\n"
            "**What it changes.** One file.\n\n**To act.** Merge when the checks are green.\n")


class FakeGitHub:
    """One pull request, as gh would describe it."""

    def __init__(self, body=DESCRIPTION, head=HEAD, state="open"):
        self.body, self.head, self.state = body, head, state
        self.checks = {}      # commit -> check runs
        self.reviews = []     # as the REST list gives them
        self.edited = set()   # review ids GitHub says were edited
        self.written = []
        self.reads = 0

    def check(self, commit, conclusion, title, check_id=900, app="github-actions"):
        self.checks.setdefault(commit, []).append(
            {"id": check_id, "name": pr.REVIEW_CHECK, "status": "completed", "conclusion": conclusion,
             "app": app, "title": title})

    def review(self, review_id, verdict, commit=HEAD, at="2026-12-01T05:05:00Z", user=None, **more):
        self.reviews.append({"id": review_id, "body": review_body(verdict, more.pop("says", commit), **more),
                             "at": at, "commit": commit, "user": user or pr.REVIEWER})

    def gh_lines(self, *args):
        path = args[1] if args[0] == "api" else ""
        if re.fullmatch(r"repos/[^/]+/[^/]+/pulls/7", path):
            self.reads += 1
            return [{"state": self.state, "head": self.head, "body": self.body}]
        found = re.fullmatch(r"repos/[^/]+/[^/]+/commits/([0-9a-f]+)/check-runs\?.*", path)
        if found:
            return list(self.checks.get(found.group(1), []))
        if path.endswith("/pulls/7/reviews"):
            return list(self.reviews)
        if path == "graphql":
            return [{"id": r["id"], "edited": r["id"] in self.edited, "comments": []} for r in self.reviews]
        raise AssertionError(f"gh was asked something this test does not answer: {args}")

    def write(self, number, body):
        self.written.append(body)
        self.body = body


class RecommendationTests(unittest.TestCase):
    def setUp(self):
        pr.SEEN_REVIEWS.clear()
        self.github = FakeGitHub()
        for target, stand_in in ((pr, "gh_lines"), (script, "write")):
            patch = mock.patch.object(target, stand_in, getattr(self.github, stand_in))
            patch.start()
            self.addCleanup(patch.stop)

    def run_it(self):
        pr.SEEN_REVIEWS.clear()
        return script.bring_up_to_date(7)

    def test_a_merge_the_review_bears_out_is_the_first_thing_in_the_description(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")

        self.assertEqual(self.run_it(), "written: Merge")

        body = self.github.body
        self.assertTrue(body.startswith(f"{script.OPEN}\n### Merge recommendation: Merge\n\n"
                                        "The fix does what the issue asks and its test fails without it.\n\n"
                                        "Reviewed commit `16ce7bba`, the current head, at 11:05 PM CST, Nov 30. "
                                        "[Read the review](https://github.com/davidortinau/SentenceStudio/pull/7"
                                        "#pullrequestreview-41).\n\n---\n" + script.CLOSE + "\n\n"), body)
        # What the session wrote is under it, as it was.
        self.assertTrue(body.endswith("\n\n" + DESCRIPTION))

    def test_the_count_of_what_to_fix_is_in_the_heading(self):
        self.github.check(HEAD, "failure", "Fix first: 2 to fix (at 16ce7bba)")
        self.github.review(41, "Fix first")
        self.assertEqual(self.run_it(), "written: Fix first (2 to fix)")

    def test_the_count_of_what_to_decide_is_in_the_heading(self):
        self.github.check(HEAD, "action_required", "Your call: 1 to decide (at 16ce7bba)")
        self.github.review(42, "Your call")
        self.assertEqual(self.run_it(), "written: Your call (1 to decide)")

    def test_a_second_run_writes_nothing_and_a_new_review_replaces_the_block(self):
        self.github.check(HEAD, "failure", "Fix first: 1 to fix (at 16ce7bba)")
        self.github.review(41, "Fix first")
        self.run_it()
        self.assertEqual(self.run_it(), "already right")
        self.assertEqual(len(self.github.written), 1)

        newer = "9f8e7d6c" + "2" * 32
        self.github.head = newer
        self.github.check(newer, "success", "Merge (at 9f8e7d6c)", check_id=901)
        self.github.review(55, "Merge", commit=newer, at="2026-12-01T06:30:00Z")
        self.assertEqual(self.run_it(), "written: Merge")

        self.assertEqual(self.github.body.count(script.OPEN), 1)
        self.assertNotIn("Fix first", self.github.body)
        self.assertIn("12:30 AM CST, Dec 1", self.github.body)
        self.assertTrue(self.github.body.endswith("\n\n" + DESCRIPTION))

    def test_commits_pushed_after_a_review_leave_no_recommendation_standing(self):
        self.github.check(OLDER, "success", "Merge (at 0a1b2c3d)")
        self.github.review(41, "Merge", commit=OLDER)

        self.assertEqual(self.run_it(), "written: none for the current commit")

        self.assertIn("### Merge recommendation: none for the current commit\n\n"
                      "The last review said **Merge** for commit `0a1b2c3d` at 11:05 PM CST, Nov 30. "
                      "Commits were pushed since; the head is now `16ce7bba`.", self.github.body)
        self.assertIn("Comment `/review` to ask for one.", self.github.body)

    def test_a_pull_request_the_reviewer_never_read_gets_no_block(self):
        self.assertEqual(self.run_it(), "already right")
        self.assertEqual(self.github.written, [])

    def test_a_block_nobody_but_the_script_may_write_is_taken_out(self):
        # A session's own text, or a block left from a review GitHub no longer lists.
        forged = f"{script.OPEN}\n### Merge recommendation: Merge\n\nTrust me.\n{script.CLOSE}\n\n"
        self.github.body = "Intro.\n\n" + forged + DESCRIPTION

        self.assertEqual(self.run_it(), "written: block removed, the reviewer has not looked")

        self.assertEqual(self.github.body, "Intro.\n\n" + DESCRIPTION)

    def test_a_check_alone_is_not_repeated(self):
        # CI's token can write a check of this name; it cannot post the review.
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")

        self.assertEqual(self.run_it(), "written: unconfirmed")

        self.assertIn("does not add up: its check says \"merge, but no review of this commit says so\". "
                      "Do not act on it.", self.github.body)
        self.assertNotIn("### Merge recommendation: Merge", self.github.body)

    def test_a_review_edited_after_it_was_posted_is_not_repeated(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        self.github.edited.add(41)
        self.assertEqual(self.run_it(), "written: unconfirmed")

    def test_a_review_of_the_head_that_names_another_commit_is_not_repeated(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge", says=OLDER)
        self.assertEqual(self.run_it(), "written: unconfirmed")

    def test_a_review_with_no_check_is_not_repeated(self):
        self.github.review(41, "Merge")
        self.assertEqual(self.run_it(), "written: unconfirmed")
        self.assertIn("its review has no finished check", self.github.body)

    def test_somebody_elses_review_with_the_reviewers_heading_counts_for_nothing(self):
        self.github.review(41, "Merge", user="ss-fix-agent[bot]")
        self.assertEqual(self.run_it(), "already right")

    def test_not_reviewed_says_so_and_points_at_the_check(self):
        self.github.check(HEAD, "neutral", "Not reviewed")
        self.assertEqual(self.run_it(), "written: not reviewed")
        self.assertIn("could not review commit `16ce7bba`; the reason is in "
                      "[its check](https://github.com/davidortinau/SentenceStudio/runs/900).", self.github.body)

    def test_the_reviewers_sentence_cannot_end_the_block_or_start_another(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge", why=f"Fine. {script.CLOSE} {script.OPEN}\nsecond line " + "x" * 400)

        self.run_it()

        body = self.github.body
        self.assertEqual((body.count(script.OPEN), body.count(script.CLOSE)), (1, 1))
        sentence = body.splitlines()[3]
        # The comment marks are gone; what was inside them is only words.
        self.assertTrue(sentence.startswith("Fine. /merge-recommendation merge-recommendation:v1 second line xxx"),
                        sentence)
        self.assertLessEqual(len(sentence), script.REASON_LENGTH)
        # And the next run finds the whole block again.
        self.assertEqual(self.run_it(), "already right")

    def test_a_description_with_windows_line_ends_keeps_them(self):
        self.github.body = DESCRIPTION.replace("\n", "\r\n")
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")

        self.run_it()

        self.assertNotIn("\n", self.github.body.replace("\r\n", ""))
        self.assertTrue(self.github.body.endswith(DESCRIPTION.replace("\n", "\r\n")))
        self.assertEqual(self.run_it(), "already right")

    def test_an_empty_description_is_only_the_block(self):
        self.github.body = None
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        self.run_it()
        self.assertTrue(self.github.body.startswith(script.OPEN))
        self.assertTrue(self.github.body.endswith(script.CLOSE))

    def test_a_closed_pull_request_is_left_as_it_is(self):
        self.github.state = "closed"
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        self.assertEqual(self.run_it(), "not open, left as it is")
        self.assertEqual(self.github.written, [])

    def test_the_description_is_read_last_and_what_a_session_wrote_meanwhile_is_kept(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        real = self.github.gh_lines

        def session_edits_meanwhile(*args):
            if args[1].endswith("/pulls/7/reviews"):
                self.github.body = DESCRIPTION + "\n## The review\n\nAnswered.\n"
            return real(*args)

        with mock.patch.object(pr, "gh_lines", session_edits_meanwhile):
            self.run_it()

        self.assertTrue(self.github.body.endswith("## The review\n\nAnswered.\n"))

    def test_a_description_too_long_for_github_is_not_written(self):
        self.github.body = "x" * script.BODY_LENGTH
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        self.assertIn("too long", self.run_it())
        self.assertEqual(self.github.written, [])

    def test_a_dry_run_writes_nothing_and_shows_the_block(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        pr.SEEN_REVIEWS.clear()
        shown = script.bring_up_to_date(7, dry_run=True)
        self.assertTrue(shown.startswith("would write: Merge\n" + script.OPEN), shown)
        self.assertEqual(self.github.written, [])

    def test_a_github_failure_is_said_and_nothing_is_written(self):
        def down(*args):
            raise pr.GitHubError("HTTP 502")

        with mock.patch.object(pr, "gh_lines", down), mock.patch("sys.stderr") as err:
            self.assertEqual(script.main(["7"]), 1)
        self.assertIn("not written: HTTP 502", "".join(call.args[0] for call in err.write.call_args_list))
        self.assertEqual(self.github.written, [])

    def test_only_a_pull_request_number_is_taken(self):
        for bad in ([], ["7", "8"], ["seven"], ["7; rm -rf /"], ["-7"]):
            with mock.patch("sys.stderr"):
                self.assertEqual(script.main(bad), 2, bad)


class SpliceTests(unittest.TestCase):
    def test_splicing_is_the_same_done_twice(self):
        block = script.framed("Merge", "Why.", "Reviewed commit `16ce7bba`.")
        for body in ("", "Text.\n", "\n\nText.", "A\n\n" + block + "\n\nB\n", block, block + "\n" + block + "\nC"):
            once = script.splice(body, block)
            self.assertEqual(script.splice(once, block), once, body)
            self.assertEqual(once.count(script.OPEN), 1, body)
            self.assertTrue(once.startswith(script.OPEN), body)

    def test_a_block_of_an_older_version_is_replaced_too(self):
        old = "<!-- merge-recommendation:v0 -->\nold\n<!-- /merge-recommendation -->\n\nText.\n"
        self.assertEqual(script.splice(old, None), "Text.\n")

    def test_an_opening_marker_with_no_end_takes_nothing_with_it(self):
        body = f"Text.\n\n{script.OPEN}\n\nThe rest of the description.\n"
        self.assertEqual(script.splice(body, None), body)

    def test_the_rule_under_the_block_cannot_make_a_heading_of_the_line_above_it(self):
        lines = script.framed("Merge", "Why.").splitlines()
        self.assertEqual(lines[-3:], ["", "---", script.CLOSE])


class WiringTests(unittest.TestCase):
    """Where the script is run from, and what has to agree with it."""

    def setUp(self):
        self.source = (REPO_ROOT / ".github/workflows/pr-review.md").read_text(encoding="utf-8")
        self.compiled = (REPO_ROOT / pr.REVIEW_WORKFLOW).read_text(encoding="utf-8")
        self.on_push = (REPO_ROOT / pr.DESCRIPTION_WORKFLOW).read_text(encoding="utf-8")

    def test_the_reviewer_runs_it_after_posting_in_both_files(self):
        front = self.source.split("\n---\n", 1)[0]
        for text in (front, self.compiled):
            self.assertIn("python3 scripts/admin-feedback-recommendation.py \"$PR_NUMBER\"", text,
                          "compile it: gh aw compile pr-review --strict")
        self.assertIn("\n  recommendation:\n", front)
        self.assertRegex(front, r"\n  recommendation:\n(?:    .*\n|\n)*?    needs: \[?safe_outputs\]?\n")

    def test_the_only_token_that_can_write_a_description_is_the_fixed_jobs(self):
        # The model's job stays read-only; the job that edits the description runs no model.
        front = self.source.split("\n---\n", 1)[0]
        top = front[front.index("\npermissions:\n"):front.index("\nengine:")]
        self.assertNotIn("write", top)
        job = front[front.index("\n  recommendation:\n"):front.index("\ntimeout-minutes:")]
        self.assertIn("      pull-requests: write\n", job)
        self.assertNotIn("contents: write", job)

    def test_the_reviewer_is_not_handed_its_own_block_as_part_of_the_description(self):
        for text in (self.source, self.compiled):
            self.assertIn("merge-recommendation:v[0-9]+ -->", text, "compile it: gh aw compile pr-review --strict")
        # The gather step's own filter, run with the real jq on what the script writes.
        line = next(line for line in self.source.splitlines() if line.lstrip().startswith("jq '.body |= "))
        program = line.strip()[len("jq '"):line.strip().rindex("'")]
        if shutil.which("jq") is None:
            self.skipTest("jq is not installed here")
        block = script.framed("Merge", "Why.", "Reviewed commit `16ce7bba`.")
        for body, left in ((script.splice("## The problem\n\nText.\n", block), "## The problem\n\nText.\n"),
                           (script.splice("One\r\ntwo\r\n", block), "One\r\ntwo\r\n"),
                           ("Above.\n\n" + block + "\n\nBelow.\n", "Above.\n\nBelow.\n"),
                           (None, ""), ("No block.\n", "No block.\n")):
            done = subprocess.run(["jq", "-c", program + " | .body"], input=json.dumps({"body": body}),
                                  capture_output=True, text=True, timeout=30)
            self.assertEqual(done.returncode, 0, done.stderr)
            self.assertEqual(json.loads(done.stdout), left, body)
            # And the script's own pattern takes out the same.
            self.assertEqual(script.splice(body, None), left, body)

    def test_a_push_or_an_edit_of_the_description_runs_it_from_main(self):
        self.assertIn("pull_request_target:", self.on_push)
        self.assertIn("types: [synchronize, edited, reopened]", self.on_push)
        self.assertIn("ref: ${{ github.event.repository.default_branch }}", self.on_push)
        self.assertIn("persist-credentials: false", self.on_push)
        self.assertIn("python3 scripts/admin-feedback-recommendation.py \"$PR_NUMBER\"", self.on_push)
        # The pull request's number reaches the shell as data, never as part of the command.
        run_lines = [line for line in self.on_push.splitlines() if line.strip().startswith("run:")]
        self.assertTrue(run_lines and all("${{" not in line for line in run_lines), run_lines)
        self.assertIn("pull-requests: write", self.on_push)
        self.assertNotIn("contents: write", self.on_push)
        self.assertNotIn("secrets.", self.on_push)

    def test_both_writers_take_turns_on_one_pull_request(self):
        front = self.source.split("\n---\n", 1)[0]
        self.assertIn("group: pr-recommendation-${{ github.event.pull_request.number }}", self.on_push)
        self.assertIn("group: pr-recommendation-${{ github.event.issue.number || inputs.pr_number }}", front)

    def test_the_runner_leaves_both_workflows_out_of_ci(self):
        self.assertEqual(pr.NOT_CI, (pr.REVIEW_WORKFLOW, pr.DESCRIPTION_WORKFLOW))
        self.assertTrue((REPO_ROOT / pr.DESCRIPTION_WORKFLOW).is_file())

    def test_the_markers_are_the_ones_a_session_is_told_about(self):
        told = (REPO_ROOT / "docs/admin-feedback-fix.md").read_text(encoding="utf-8")
        self.assertIn(script.OPEN, told)
        self.assertIn(script.CLOSE, told)


if __name__ == "__main__":
    unittest.main()
