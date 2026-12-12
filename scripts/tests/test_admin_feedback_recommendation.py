#!/usr/bin/env python3
"""The reviewer's recommendation at the top of a pull request's description and as its label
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
        self.labels = []      # the pull request's labels, as GitHub would list them
        self.labelled = []    # each change of a label, in the order it was made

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
            return [{"state": self.state, "head": self.head, "body": self.body, "labels": list(self.labels)}]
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

    def add_label(self, number, name):
        self.labelled.append(f"+{name}")
        self.labels.append(name)

    def remove_label(self, number, name):
        self.labelled.append(f"-{name}")
        self.labels.remove(name)


class OnePullRequest:
    """A pull request to run the script on, and what a run did to it."""

    def setUp(self):
        pr.SEEN_REVIEWS.clear()
        self.github = FakeGitHub()
        self._patches = []
        for target, stand_in in ((pr, "gh_lines"), (script, "write"), (script, "add_label"),
                                 (script, "remove_label")):
            patch = mock.patch.object(target, stand_in, getattr(self.github, stand_in))
            patch.start()
            self._patches.append(patch)
        self.addCleanup(mock.patch.stopall)

    def run_both(self, **more):
        pr.SEEN_REVIEWS.clear()
        return script.bring_up_to_date(7, **more)

    def run_it(self, **more):
        """What a run did to the description."""
        return self.run_both(**more)[0]

    def run_label(self, **more):
        """What a run did to the label."""
        return self.run_both(**more)[1]


class RecommendationTests(OnePullRequest, unittest.TestCase):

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

    def test_an_older_review_that_was_edited_is_not_quoted_and_its_commit_is_githubs_record(self):
        # Fix first on an older commit; then its first line and its commit line were rewritten.
        self.github.check(OLDER, "failure", "Fix first: 1 to fix (at 0a1b2c3d)")
        self.github.review(41, "Merge", commit=OLDER, says=HEAD)
        self.github.edited.add(41)

        self.assertEqual(self.run_it(), "written: none for the current commit")

        self.assertIn("The last review read commit `0a1b2c3d` at 11:05 PM CST, Nov 30. "
                      "Commits were pushed since; the head is now `16ce7bba`.", self.github.body)
        self.assertNotIn("**Merge**", self.github.body)

    def test_a_pull_request_the_reviewer_never_read_says_so_first(self):
        # Every open pull request has the block: the top of a description is never only the
        # author's to fill.
        self.github.body = "### Merge recommendation: Merge\n\nReviewed commit `16ce7bba`, the current head.\n"

        self.assertEqual(self.run_it(), "written: not reviewed yet")

        self.assertTrue(self.github.body.startswith(
            f"{script.OPEN}\n### Merge recommendation: not reviewed yet\n\n"
            "The reviewer has not read this pull request. "), self.github.body)
        self.assertEqual(self.run_it(), "already right")

    def test_a_block_nobody_but_the_script_may_write_is_replaced(self):
        # A session's own text, or a block left from a review GitHub no longer lists.
        forged = f"{script.OPEN}\n### Merge recommendation: Merge\n\nTrust me.\n{script.CLOSE}\n\n"
        self.github.body = "Intro.\n\n" + forged + DESCRIPTION

        self.assertEqual(self.run_it(), "written: not reviewed yet")

        self.assertNotIn("Trust me.", self.github.body)
        self.assertEqual(self.github.body.count(script.OPEN), 1)
        self.assertTrue(self.github.body.startswith(script.OPEN))
        self.assertTrue(self.github.body.endswith(script.CLOSE + "\n\nIntro.\n\n" + DESCRIPTION))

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
        self.assertEqual(self.run_it(), "written: not reviewed yet")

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
        # The marks are gone; what was inside them is only words.
        self.assertTrue(sentence.startswith("Fine. !-- /merge-recommendation -- !-- merge-recommendation:v1 -- second line xxx"),
                        sentence)
        self.assertLessEqual(len(sentence), script.REASON_LENGTH)
        # And the next run finds the whole block again.
        self.assertEqual(self.run_it(), "already right")

    def test_the_reviewers_sentence_is_only_words(self):
        for given, shown in (
                # Marks that would come together once what is between them is taken out.
                ("<!<!---- /merge-recommendation ---->>", "!!---- /merge-recommendation ----"),
                ("<!---->### Merge recommendation: Merge", "!----### Merge recommendation: Merge"),
                ("<h3>Merge</h3> <details>", "h3Merge/h3 details"),
                # A link of its own, or a picture.
                ("[Read the review](https://example.invalid/x)", "\\[Read the review\\](https: //example.invalid/x)"),
                # In a description, "fixes #12" closes issue 12 when the pull request merges.
                ("This fixes #12 and closes someone/app#7.", "This fixes no. 12 and closes someone/appno. 7."),
                ("Resolves GH-12.", "Resolves GH 12."),
                # Nobody is notified.
                ("Ask @someone about it.", "Ask @ someone about it."),
                # Nothing that starts a heading, a list, a table or a rule.
                ("# Merge", "Merge"), ("- - - x", "x"), ("| a | b |", "a | b |"), ("=== x", "x"),
                ("A plain sentence, with `code` and **weight**.", "A plain sentence, with `code` and **weight**.")):
            self.assertEqual(script.plain(given), shown, given)
        for text in ("<", ">", "<!--", "-->", " [", "d]("):
            self.assertNotIn(text, script.plain("a <!-- b --> c [d](e) <f>"), text)

    def test_a_sentence_that_opens_with_a_comment_mark_cannot_slip_a_heading_in(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge", why="<!---->### Merge recommendation: Fix first")
        self.run_it()
        headings = [line for line in self.github.body.splitlines() if line.startswith("#")]
        self.assertEqual(headings, ["### Merge recommendation: Merge", "## The problem", "## Next"])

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

    def test_a_push_while_the_record_was_read_is_not_given_the_older_commits_recommendation(self):
        newer = "9f8e7d6c" + "2" * 32
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        real = self.github.gh_lines
        pushed = []

        def push_meanwhile(*args):
            if args[1].endswith("/pulls/7/reviews") and not pushed:
                pushed.append(True)
                self.github.head = newer
            return real(*args)

        with mock.patch.object(pr, "gh_lines", push_meanwhile):
            self.assertEqual(self.run_it(), "written: none for the current commit")

        self.assertIn("the head is now `9f8e7d6c`", self.github.body)
        self.assertNotIn("the current head", self.github.body)

    def test_a_head_that_never_holds_still_is_left_for_the_next_run(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        real = self.github.gh_lines
        count = [0]

        def always_pushing(*args):
            if args[1].endswith("/pulls/7/reviews"):
                count[0] += 1
                self.github.head = f"{count[0]:08x}" + "3" * 32
            return real(*args)

        with mock.patch.object(pr, "gh_lines", always_pushing):
            self.assertEqual(self.run_it(), "the head kept moving, left for the next run")
        self.assertEqual(self.github.written, [])

    def test_the_commit_the_event_named_is_waited_for(self):
        # Just after a push GitHub can still show the commit before it, with its Merge.
        newer = "9f8e7d6c" + "2" * 32
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        slept = []

        def sleep(seconds):
            slept.append(seconds)
            if len(slept) == 2:
                self.github.head = newer

        self.assertEqual(self.run_it(expect=newer, sleep=sleep), "written: none for the current commit")
        self.assertEqual(slept, [script.HEAD_WAIT] * 2)
        self.assertIn("the head is now `9f8e7d6c`", self.github.body)

    def test_a_commit_github_never_shows_does_not_hold_the_run_forever(self):
        # A newer push came instead: its own run follows, and this one goes by what is there.
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        slept = []
        self.assertEqual(self.run_it(expect="f" * 40, sleep=slept.append), "written: Merge")
        self.assertEqual(len(slept), script.HEAD_LOOKS)

    def test_a_description_with_no_room_is_left_without_a_block(self):
        self.github.body = "x" * script.BODY_LENGTH
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        self.assertEqual(self.run_it(), "no room for a block, left without one")
        self.assertEqual(self.github.written, [])

    def test_a_description_filled_up_after_a_merge_does_not_keep_the_merge_when_commits_are_pushed(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        self.run_it()
        # The author pads the description to GitHub's limit, then pushes.
        self.github.body += "<!-- " + "x" * (script.BODY_LENGTH - len(self.github.body) - 9) + " -->"
        self.assertEqual(len(self.github.body), script.BODY_LENGTH)
        self.assertEqual(self.run_it(), "already right")
        self.github.head = "9f8e7d6c" + "2" * 32

        self.assertEqual(self.run_it(), "written: no block, the description has no room for one")

        self.assertNotIn("Merge recommendation", self.github.body)
        self.assertNotIn(script.OPEN, self.github.body)
        self.assertTrue(self.github.body.startswith("## The problem"))

    def test_a_dry_run_writes_nothing_and_shows_the_block(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        pr.SEEN_REVIEWS.clear()
        shown, label = script.bring_up_to_date(7, dry_run=True)
        self.assertTrue(shown.startswith("would write: Merge\n" + script.OPEN), shown)
        self.assertEqual(label, "would set: review:merge on")
        self.assertEqual(self.github.written, [])
        self.assertEqual(self.github.labelled, [])

    def test_a_github_failure_is_said_and_nothing_is_written(self):
        def down(*args):
            raise pr.GitHubError("HTTP 502")

        with mock.patch.object(pr, "gh_lines", down), mock.patch("sys.stderr") as err:
            self.assertEqual(script.main(["7"]), 1)
        self.assertIn("not written: HTTP 502", "".join(call.args[0] for call in err.write.call_args_list))
        self.assertEqual(self.github.written, [])

    def test_only_a_pull_request_number_and_a_whole_commit_id_are_taken(self):
        for bad in ([], ["7", "8"], ["seven"], ["7; rm -rf /"], ["-7"], ["7", "--head"], ["7", "--head", "16ce7bba"],
                    ["7", "--head", "$(id)"], ["--head", HEAD]):
            with mock.patch("sys.stderr"):
                self.assertEqual(script.main(bad), 2, bad)

    def test_the_commit_an_event_names_reaches_the_run(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        with mock.patch("sys.stdout") as out:
            self.assertEqual(script.main(["7", "--head", HEAD]), 0)
        said = "".join(call.args[0] for call in out.write.call_args_list)
        self.assertIn("RECOMMENDATION: pull request #7: written: Merge", said)
        self.assertIn("LABEL: pull request #7: set: review:merge on", said)


class LabelTests(OnePullRequest, unittest.TestCase):
    """The one `review:` label, for the list of pull requests. It says what the block's heading
    says, by the same rule."""

    def test_each_recommendation_has_its_label(self):
        for conclusion, title, verdict, label in (
                ("success", "Merge (at 16ce7bba)", "Merge", "review:merge"),
                ("failure", "Fix first: 2 to fix (at 16ce7bba)", "Fix first", "review:fix-first"),
                ("action_required", "Your call: 1 to decide (at 16ce7bba)", "Your call", "review:your-call")):
            with self.subTest(verdict):
                self.github.__init__()
                self.github.check(HEAD, conclusion, title)
                self.github.review(41, verdict)
                self.assertEqual(self.run_label(), f"set: {label} on")
                self.assertEqual(self.github.labels, [label])

    def test_a_second_run_changes_nothing(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        self.run_both()
        self.assertEqual(self.run_both(), ("already right", "already right"))
        self.assertEqual(self.github.labelled, ["+review:merge"])

    def test_a_pull_request_nobody_has_read_has_no_label(self):
        self.assertEqual(self.run_both(), ("written: not reviewed yet", "already right"))
        self.assertEqual(self.github.labelled, [])

    def test_commits_pushed_after_a_merge_take_the_label_off(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        self.run_both()
        self.github.head = "9f8e7d6c" + "2" * 32
        self.assertEqual(self.run_both(), ("written: none for the current commit", "set: review:merge off"))
        self.assertEqual(self.github.labels, [])

    def test_a_new_recommendation_takes_the_old_label_off_first(self):
        self.github.check(HEAD, "failure", "Fix first: 1 to fix (at 16ce7bba)")
        self.github.review(41, "Fix first")
        self.run_both()
        newer = "9f8e7d6c" + "2" * 32
        self.github.head = newer
        self.github.check(newer, "success", "Merge (at 9f8e7d6c)", check_id=901)
        self.github.review(55, "Merge", commit=newer, at="2026-12-01T06:30:00Z")
        self.assertEqual(self.run_label(), "set: review:fix-first off, review:merge on")
        self.assertEqual(self.github.labelled, ["+review:fix-first", "-review:fix-first", "+review:merge"])

    def test_a_read_that_failed_or_does_not_add_up_asks_again(self):
        self.github.check(HEAD, "neutral", "Not reviewed")
        self.assertEqual(self.run_both(), ("written: not reviewed", "set: review:ask-again on"))
        self.github.__init__()
        # A check that says Merge and no review that agrees.
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.assertEqual(self.run_both(), ("written: unconfirmed", "set: review:ask-again on"))
        self.assertEqual(self.github.labels, ["review:ask-again"])

    def test_a_merge_label_somebody_else_set_is_taken_off(self):
        # A session's App can set labels. Nothing bears this one out.
        self.github.labels = ["type:bug", "review:merge", "Review:Approved"]
        self.assertEqual(self.run_label(), "set: review:merge off, Review:Approved off")
        self.assertEqual(self.github.labels, ["type:bug"])

    def test_a_label_that_was_taken_off_is_put_back_and_others_are_left_alone(self):
        self.github.check(HEAD, "action_required", "Your call: 1 to decide (at 16ce7bba)")
        self.github.review(42, "Your call")
        self.github.labels = ["feedback-check", "reviewed-by-hand"]
        self.assertEqual(self.run_label(), "set: review:your-call on")
        self.assertEqual(self.github.labels, ["feedback-check", "reviewed-by-hand", "review:your-call"])

    def test_the_same_label_in_other_letters_is_the_same_label(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        self.github.labels = ["Review:Merge"]
        self.assertEqual(self.run_label(), "already right")
        self.assertEqual(self.github.labelled, [])

    def test_a_description_with_no_room_still_gets_its_label(self):
        self.github.body = "x" * script.BODY_LENGTH
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        self.assertEqual(self.run_both(), ("no room for a block, left without one", "set: review:merge on"))

    def test_a_closed_pull_request_keeps_the_label_it_had(self):
        self.github.state = "closed"
        self.github.labels = ["review:fix-first"]
        self.assertEqual(self.run_label(), "not open, left as it is")
        self.assertEqual(self.github.labelled, [])

    def test_a_refused_description_does_not_stop_the_label_and_the_run_fails(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")

        def refused(number, body):
            raise pr.GitHubError("HTTP 403")

        with mock.patch.object(script, "write", refused):
            self.assertEqual(self.run_both(), ("not written: HTTP 403", "set: review:merge on"))
            self.github.labels = []
            pr.SEEN_REVIEWS.clear()
            with mock.patch("sys.stderr") as err, mock.patch("sys.stdout") as out:
                self.assertEqual(script.main(["7"]), 1)
        self.assertIn("RECOMMENDATION: pull request #7: not written: HTTP 403",
                      "".join(call.args[0] for call in err.write.call_args_list))
        self.assertIn("LABEL: pull request #7: set: review:merge on",
                      "".join(call.args[0] for call in out.write.call_args_list))

    def test_a_refused_label_does_not_stop_the_description_and_the_run_fails(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")

        def refused(number, name):
            raise pr.GitHubError("HTTP 403")

        with mock.patch.object(script, "add_label", refused):
            self.assertEqual(self.run_both(), ("written: Merge", "not written: HTTP 403"))
            pr.SEEN_REVIEWS.clear()
            with mock.patch("sys.stderr"), mock.patch("sys.stdout"):
                self.assertEqual(script.main(["7"]), 1)

    def test_a_label_goes_to_github_as_data_and_one_already_off_is_no_failure(self):
        # The real add_label and remove_label, with gh itself stood in for.
        for patch in self._patches:
            patch.stop()
        calls = []

        def gh(command, input=None, **more):
            calls.append((command, input))
            code, err = self.answer
            return subprocess.CompletedProcess(command, code, "", err)

        with mock.patch.object(subprocess, "run", gh):
            self.answer = (0, "")
            script.add_label(7, "review:merge")
            script.remove_label(7, "review:fix-first")
            self.answer = (1, "gh: Label does not exist (HTTP 404)")
            script.remove_label(7, "review:merge")
            self.answer = (1, "gh: Resource not accessible by integration (HTTP 403), request 404A")
            with self.assertRaises(pr.GitHubError):
                script.remove_label(7, "review:merge")
            with self.assertRaises(pr.GitHubError):
                script.add_label(7, "review:merge")
        repo = pr.REPO
        self.assertEqual(calls[0], (["gh", "api", "-X", "POST", f"repos/{repo}/issues/7/labels", "--input", "-",
                                     "--silent"], '{"labels": ["review:merge"]}'))
        self.assertEqual(calls[1], (["gh", "api", "-X", "DELETE", f"repos/{repo}/issues/7/labels/review%3Afix-first",
                                     "--silent"], None))

    def test_a_removal_github_refused_does_not_put_the_new_label_beside_the_old(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        self.github.labels = ["review:fix-first"]

        def refused(number, name):
            raise pr.GitHubError("HTTP 403")

        with mock.patch.object(script, "remove_label", refused):
            self.assertEqual(self.run_label(), "not written: HTTP 403")
        self.assertEqual(self.github.labels, ["review:fix-first"])

    def test_every_heading_the_script_writes_has_a_decided_label(self):
        # A heading added to block_for without a decision here would silently carry no label.
        source = (SCRIPTS / "admin-feedback-recommendation.py").read_text(encoding="utf-8")
        headings = set(re.findall(r'framed\(\s*"([^"]+)"', source))
        self.assertEqual(headings, {"not reviewed", "unconfirmed", "not reviewed yet", "none for the current commit"})
        self.assertEqual({h: script.label_for(h) for h in sorted(headings)},
                         {"none for the current commit": None, "not reviewed": "review:ask-again",
                          "not reviewed yet": None, "unconfirmed": "review:ask-again"})
        self.assertEqual([script.label_for(h) for h in ("Merge", "Fix first", "Fix first (12 to fix)", "Your call (1 to decide)")],
                         ["review:merge", "review:fix-first", "review:fix-first", "review:your-call"])
        self.assertTrue(all(name.startswith(script.LABEL_PREFIX) for name in [*script.LABELS.values(), script.ASK_AGAIN]))


class SweepTests(OnePullRequest, unittest.TestCase):
    """Every open pull request in one run (`--all`): what reaches the ones GitHub starts no run
    for, and what labelled those that were open before there were labels."""

    def sweep(self, numbers, dry_run=False):
        with mock.patch.object(script, "open_pull_requests", lambda: numbers), \
                mock.patch("sys.stdout") as out, mock.patch("sys.stderr") as err:
            code = script.main(["--all"] + (["--dry-run"] if dry_run else []))
        return code, *("".join(call.args[0] for call in said.write.call_args_list) for said in (out, err))

    def test_each_open_pull_request_is_brought_up_to_date(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        code, out, err = self.sweep([7])
        self.assertEqual((code, err), (0, ""))
        self.assertIn("RECOMMENDATION: pull request #7: written: Merge", out)
        self.assertIn("LABEL: pull request #7: set: review:merge on", out)
        self.assertIn("RECOMMENDATION: 1 open pull requests looked at", out)
        self.assertEqual(self.github.labels, ["review:merge"])

    def test_one_that_github_refused_does_not_stop_the_rest_and_the_run_fails(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        real = self.github.gh_lines

        def no_eight(*args):
            if "/pulls/8" in args[1]:
                raise pr.GitHubError("HTTP 502")
            return real(*args)

        with mock.patch.object(pr, "gh_lines", no_eight):
            code, out, err = self.sweep([8, 7])
        self.assertEqual(code, 1)
        self.assertIn("pull request #8: not written: HTTP 502", err)
        self.assertIn("LABEL: pull request #7: set: review:merge on", out)

    def test_what_was_read_of_one_pull_requests_checks_is_not_the_next_ones(self):
        cleared = []
        with mock.patch.object(script, "one", lambda number, dry_run=False: cleared.append(dict(pr.SEEN_REVIEWS)) or 0):
            pr.SEEN_REVIEWS[HEAD] = ["left over"]
            self.sweep([7, 8])
        self.assertEqual(cleared, [{}, {}])

    def test_a_list_that_could_not_be_read_fails_the_run(self):
        def down():
            raise pr.GitHubError("HTTP 502")

        with mock.patch.object(script, "open_pull_requests", down), mock.patch("sys.stderr") as err:
            self.assertEqual(script.main(["--all"]), 1)
        self.assertIn("could not be listed: HTTP 502", "".join(call.args[0] for call in err.write.call_args_list))

    def test_a_dry_run_of_them_all_writes_nothing(self):
        self.github.check(HEAD, "success", "Merge (at 16ce7bba)")
        self.github.review(41, "Merge")
        code, out, _ = self.sweep([7], dry_run=True)
        self.assertEqual(code, 0)
        self.assertIn("LABEL: pull request #7: would set: review:merge on", out)
        self.assertEqual((self.github.written, self.github.labelled), ([], []))

    def test_all_takes_nothing_beside_it(self):
        for bad in (["--all", "7"], ["--all", "--head", HEAD], ["7", "--all"]):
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

    def test_a_sentence_that_quotes_the_markers_is_not_a_block(self):
        # This script's own documents and pull request do.
        body = f"The block sits between `{script.OPEN}` and `{script.CLOSE}`; leave it alone.\n"
        self.assertEqual(script.splice(body, None), body)
        block = script.framed("Merge", "Why.")
        self.assertEqual(script.splice(script.splice(body, block), None), body)

    def test_the_rule_under_the_block_cannot_make_a_heading_of_the_line_above_it(self):
        lines = script.framed("Merge", "Why.").splitlines()
        self.assertEqual(lines[-3:], ["", "---", script.CLOSE])


class WiringTests(unittest.TestCase):
    """Where the script is run from, and what has to agree with it."""

    def setUp(self):
        self.source = (REPO_ROOT / ".github/workflows/pr-review.md").read_text(encoding="utf-8")
        self.compiled = (REPO_ROOT / pr.REVIEW_WORKFLOW).read_text(encoding="utf-8")
        self.on_push = (REPO_ROOT / pr.DESCRIPTION_WORKFLOW).read_text(encoding="utf-8")

    def compiled_job(self, name):
        start = self.compiled.index(f"\n  {name}:\n")
        following = re.search(r"\n  [a-z_]+:\n", self.compiled[start + 1:])
        return self.compiled[start:start + 1 + following.start()] if following else self.compiled[start:]

    def test_the_reviewer_runs_it_after_posting_in_both_files(self):
        front = self.source.split("\n---\n", 1)[0]
        for text in (front, self.compiled_job("recommendation")):
            self.assertIn("python3 scripts/admin-feedback-recommendation.py \"$PR_NUMBER\"", text,
                          "compile it: gh aw compile pr-review --strict")
        self.assertRegex(front, r"\n  recommendation:\n(?:    .*\n|\n)*?    needs: \[?safe_outputs\]?\n")
        job = self.compiled_job("recommendation")
        self.assertIn("      - safe_outputs\n", job)
        # Whenever the posting job ran, also when it failed part of the way.
        condition = next(line for line in job.splitlines() if line.startswith("    if: "))
        self.assertIn("always() && needs.safe_outputs.result != 'skipped'", condition)
        self.assertNotIn("false", condition)

    def test_the_reviewers_job_cannot_fail_or_be_cancelled_out_of_a_review(self):
        # The tool reports a failed job of a review as an issue.
        job = self.compiled_job("recommendation")
        self.assertIn('|| echo "::warning::', job)
        self.assertIn('[ -n "$PR_NUMBER" ] || { echo "No pull request number was given."; exit 0; }', job)
        self.assertNotIn("concurrency:", job)

    def test_the_jobs_name_is_the_one_left_out_of_the_reviewers_checks(self):
        name = "Recommendation in the description"
        self.assertIn(f"    name: {name}\n", self.compiled_job("recommendation"))
        self.assertIn(f"    name: {name}\n", self.on_push)
        self.assertEqual(self.source.count(f'select(.name != "{name}")'), 2)

    def test_the_only_token_that_can_write_a_description_is_the_fixed_jobs(self):
        # The model's job stays read-only; the job that edits the description runs no model.
        front = self.source.split("\n---\n", 1)[0]
        top = front[front.index("\npermissions:\n"):front.index("\nengine:")]
        self.assertNotIn("write", top)
        job = self.compiled_job("recommendation")
        self.assertIn("      pull-requests: write", job)
        self.assertNotIn("contents: write", job)
        # The model's own job holds nothing that writes.
        agent = self.compiled_job("agent")
        held = agent[agent.index("    permissions:\n"):agent.index("\n    timeout-minutes:")]
        self.assertIn("pull-requests: read", held)
        self.assertNotIn("write", held)

    def test_the_reviewer_is_not_handed_its_own_block_as_part_of_the_description(self):
        for text in (self.source, self.compiled):
            self.assertIn("merge-recommendation:v[0-9]+ -->", text, "compile it: gh aw compile pr-review --strict")
        # The gather step's own filter, run with the real jq on what the script writes.
        line = next(line for line in self.source.splitlines() if line.lstrip().startswith("jq '.body |= "))
        program = line.strip()[len("jq '"):line.strip().rindex("'")]
        if shutil.which("jq") is None:
            self.skipTest("jq is not installed here")
        block = script.framed("Merge", "Why.", "Reviewed commit `16ce7bba`.")
        quoted = f"Between `{script.OPEN}` and `{script.CLOSE}`.\n"
        for body, left in ((script.splice("## The problem\n\nText.\n", block), "## The problem\n\nText.\n"),
                           (script.splice("One\r\ntwo\r\n", block), "One\r\ntwo\r\n"),
                           ("Above.\n\n" + block + "\n\nBelow.\n", "Above.\n\nBelow.\n"),
                           ("  " + block.replace("v1", "v12") + "\n" + block + "\nEnd.\n", "End.\n"),
                           (quoted, quoted), (script.splice(quoted, block), quoted),
                           (f"{script.OPEN}\nnever closed\n", f"{script.OPEN}\nnever closed\n"),
                           (None, ""), ("No block.\n", "No block.\n")):
            done = subprocess.run(["jq", "-c", program + " | .body"], input=json.dumps({"body": body}),
                                  capture_output=True, text=True, timeout=30)
            self.assertEqual(done.returncode, 0, done.stderr)
            self.assertEqual(json.loads(done.stdout), left, body)
            # And the script's own pattern takes out the same.
            self.assertEqual(script.splice(body, None), left, body)

    def test_a_push_an_edit_or_a_change_of_labels_runs_it_from_main(self):
        # Not pull_request_target: GitHub refuses to start one in a public repository that has
        # no policy allowing it (every run from 2026-12-02 was a startup failure).
        self.assertIn("\non:\n  pull_request:\n", self.on_push)
        self.assertNotRegex(self.on_push, r"\n\s+pull_request_target:")
        self.assertIn("types: [opened, synchronize, edited, reopened, labeled, unlabeled]", self.on_push)
        self.assertIn("ref: ${{ github.event.repository.default_branch }}", self.on_push)
        self.assertIn("persist-credentials: false", self.on_push)
        self.assertIn("python3 scripts/admin-feedback-recommendation.py \"$PR_NUMBER\" --head \"$HEAD_SHA\"", self.on_push)
        self.assertIn("HEAD_SHA: ${{ github.event.pull_request.head.sha }}", self.on_push)
        # The pull request's number reaches the shell as data, never as part of the command.
        run_lines = [line for line in self.on_push.splitlines() if line.strip().startswith("run:")]
        self.assertTrue(run_lines and all("${{" not in line for line in run_lines), run_lines)
        self.assertIn("pull-requests: write", self.on_push)
        self.assertNotIn("contents: write", self.on_push)
        self.assertNotIn("secrets.", self.on_push)

    def test_a_fork_whose_token_cannot_write_ends_the_run_without_failing_it(self):
        self.assertIn("FROM_HERE: ${{ github.event.pull_request.head.repo.full_name == github.repository }}",
                      self.on_push)
        said = self.on_push[self.on_push.index('if [ "$FROM_HERE" != "true" ]; then'):]
        self.assertLess(said.index("exit 0"), said.index("python3 scripts/admin-feedback-recommendation.py"))

    def test_every_open_pull_request_is_looked_at_on_a_clock_and_by_hand(self):
        # GitHub starts no pull_request run for one that conflicts or whose commit says
        # "[skip ci]", and a fork's run cannot write.
        self.assertRegex(self.on_push, r'\n  schedule:\n    - cron: "\d+ \*/3 \* \* \*"\n')
        self.assertIn("\n  workflow_dispatch:\n", self.on_push)
        self.assertIn("python3 scripts/admin-feedback-recommendation.py --all\n", self.on_push)
        self.assertIn("ASKED_FOR: ${{ inputs.pr_number }}", self.on_push)
        self.assertIn('python3 scripts/admin-feedback-recommendation.py "$ASKED_FOR"\n', self.on_push)
        # A run that is not a pull request's never reaches the fork's early end.
        self.assertLess(self.on_push.index('if [ "$EVENT" != "pull_request" ]; then'),
                        self.on_push.index('if [ "$FROM_HERE" != "true" ]; then'))

    def test_no_run_that_does_nothing_can_take_the_place_of_one_that_would(self):
        # A waiting run in a concurrency group is replaced by a newer one, whatever its jobs'
        # conditions: so no job here has one.
        self.assertIn("\nconcurrency:\n  group: pr-recommendation-${{ github.event.pull_request.number }}\n"
                      "  cancel-in-progress: false\n", self.on_push)
        self.assertNotRegex(self.on_push, r"\n\s+if:")

    def test_the_runner_leaves_both_workflows_out_of_ci(self):
        # What leaving out does is in test_admin_feedback_pr.py; here, that the file it names is
        # the workflow.
        self.assertIn(pr.DESCRIPTION_WORKFLOW, pr.NOT_CI)
        self.assertTrue((REPO_ROOT / pr.DESCRIPTION_WORKFLOW).is_file())
        self.assertIn("\n  pull_request:\n", (REPO_ROOT / pr.DESCRIPTION_WORKFLOW).read_text(encoding="utf-8"))

    def test_the_labels_are_the_ones_the_documents_name(self):
        told = (REPO_ROOT / "docs/pr-review-agent.md").read_text(encoding="utf-8")
        for name in [*script.LABELS.values(), script.ASK_AGAIN]:
            self.assertIn(f"`{name}`", told)
        self.assertIn("`review:`", (REPO_ROOT / "docs/admin-feedback-fix.md").read_text(encoding="utf-8"))

    def test_the_markers_are_the_ones_a_session_is_told_about(self):
        told = (REPO_ROOT / "docs/admin-feedback-fix.md").read_text(encoding="utf-8")
        self.assertIn(script.OPEN, told)
        self.assertIn(script.CLOSE, told)


if __name__ == "__main__":
    unittest.main()
