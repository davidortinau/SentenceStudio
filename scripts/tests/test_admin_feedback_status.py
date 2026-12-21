"""Offline tests for the feedback check's status issue (scripts/admin-feedback-status.py)."""

import importlib.util
import json
import os
import tempfile
import time
import unittest
from pathlib import Path
from unittest import mock


SCRIPT = Path(__file__).resolve().parents[1] / "admin-feedback-status.py"
SPEC = importlib.util.spec_from_file_location("admin_feedback_status", SCRIPT)
status = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(status)


class StatusTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.dir = Path(folder.name)
        (self.dir / "state").mkdir()
        patch = mock.patch.object(status, "OUT", self.dir)
        patch.start()
        self.addCleanup(patch.stop)
        # Never this machine's own launchd file.
        agent = mock.patch.object(status, "AGENT", self.dir / "agent.plist")
        agent.start()
        self.addCleanup(agent.stop)
        # The Captain's zone, whatever this machine's is.
        zone = mock.patch.object(status, "ZONE", "America/Chicago")
        zone.start()
        self.addCleanup(zone.stop)
        # Never this checkout's own deploy and install logs.
        release = mock.patch.object(status, "release_note", return_value=[])
        release.start()
        self.addCleanup(release.stop)
        self.release_note = release.temp_original

    def test_only_fix_sessions_started_today_count_toward_the_cap(self):
        today = time.strftime("%Y-%m-%d", time.gmtime())
        records = [
            {"stage": "fix", "at": f"{today}T01:00:00Z"},
            {"stage": "fix follow-up", "at": f"{today}T02:00:00Z"},
            {"stage": "triage", "at": f"{today}T03:00:00Z"},
            {"stage": "fix", "at": "2020-01-01T01:00:00Z"},
        ]
        self.assertEqual(status.sessions_today(records), 2)

    def test_a_damaged_usage_line_is_skipped(self):
        (self.dir / "usage.jsonl").write_text('{"stage": "fix", "at": "x"}\nnot json\n[]\n', encoding="utf-8")
        self.assertEqual(len(status.usage()), 1)

    def test_passes_are_newest_first_with_the_time_their_sessions_took(self):
        history = self.dir / "history.log"
        history.write_text("20261119T100705Z  FIX RESULT: diagnosed (#223) \n"
                           "20261119T220707Z  FIX RESULT: pr x (#235) \n"
                           "garbage\n", encoding="utf-8")
        records = [{"at": "2026-11-19T22:07:07Z", "wall_seconds": 24},
                   {"at": "2026-11-19T22:07:07Z", "wall_seconds": 708}]
        rows = status.passes(history, records)
        # The stamps are UTC; the Captain reads his own time.
        self.assertEqual(rows, ["- 2026-11-19 4:07 PM CST, 12 min: FIX RESULT: pr x (#235)",
                                "- 2026-11-19 4:07 AM CST: FIX RESULT: diagnosed (#223)"])

    def test_times_are_the_captains_own_in_winter_and_in_summer(self):
        self.assertEqual(status.local(time.strptime("2026-11-30 01:41", "%Y-%m-%d %H:%M")), "2026-11-29 7:41 PM CST")
        self.assertEqual(status.local(time.strptime("2026-07-04 17:05", "%Y-%m-%d %H:%M")), "2026-07-04 12:05 PM CDT")
        self.assertEqual(status.local(time.strptime("2026-07-04 05:00", "%Y-%m-%d %H:%M")), "2026-07-04 12:00 AM CDT")
        self.assertNotIn("UTC", status.render("", None, [], [], [], [], 0, 12))

    def test_a_zone_the_system_does_not_know_falls_back_to_the_captains(self):
        with mock.patch.object(status, "ZONE", "Nowhere/Nothing"):
            self.assertEqual(status.local(time.strptime("2026-11-30 01:41", "%Y-%m-%d %H:%M")), "2026-11-29 7:41 PM CST")

    def test_the_cap_says_when_its_day_ends_in_his_time(self):
        with mock.patch.object(status, "now", lambda: time.strptime("2026-11-29 15:29", "%Y-%m-%d %H:%M")):
            self.assertEqual(status.clock(status.cap_day_ends()), "6:00 PM CST")
            self.assertIn("Fix sessions today: 3 of 36. The count starts again at 6:00 PM CST.",
                          status.render("", None, [], [], [], [], 3, 36))
        with mock.patch.object(status, "now", lambda: time.strptime("2026-07-04 15:29", "%Y-%m-%d %H:%M")):
            self.assertEqual(status.clock(status.cap_day_ends()), "7:00 PM CDT")

    def test_the_session_in_flight_is_named(self):
        (self.dir / "state" / "session-in-flight").write_text("issue 123 239 /tmp/tree\n", encoding="utf-8")
        self.assertIn("issue #239", status.in_flight())
        (self.dir / "state" / "session-in-flight").write_text("follow-up 123 238 1,2 /tmp/tree\n", encoding="utf-8")
        self.assertIn("pull request #238", status.in_flight())
        (self.dir / "state" / "session-in-flight").write_text("nonsense\n", encoding="utf-8")
        self.assertIsNone(status.in_flight())

    def test_the_timestamp_alone_does_not_count_as_a_change(self):
        first = status.render("", None, [], [], [], [], 0, 12)
        with mock.patch.object(status, "now", return_value=time.gmtime(time.time() + 3600)):
            later = status.render("", None, [], [], [], [], 0, 12)
        self.assertNotEqual(first, later)
        self.assertEqual(status.fingerprint(first), status.fingerprint(later))
        self.assertNotEqual(status.fingerprint(first), status.fingerprint(status.render("", None, ["- #1 (app)"], [], [], [], 0, 12)))

    def test_an_unchanged_status_is_not_written_again(self):
        def gather(windows, handled):
            return ["- #239 (app)"], [], []
        with mock.patch.object(status, "gather", gather), \
                mock.patch.object(status, "status_issue", return_value=7) as found, \
                mock.patch.object(status.subprocess, "run", return_value=mock.Mock(returncode=0)) as ran:
            status.update(12, [], set(), "")
            status.update(12, [], set(), "")
        self.assertEqual(ran.call_count, 1)
        self.assertEqual(found.call_count, 1)

    def write_calls(self, spare, quota=None, held=False):
        """How many times the issue is written by one update."""
        def gather(windows, handled):
            return ["- #239 (app)"], [], []
        import fcntl
        other = open(self.dir / "state" / "status.lock", "a", encoding="utf-8")
        self.addCleanup(other.close)
        if held:
            fcntl.flock(other, fcntl.LOCK_EX)
        with mock.patch.object(status, "gather", gather), \
                mock.patch.object(status, "status_issue", return_value=7), \
                mock.patch.object(status, "LOCK_SECONDS", 0), \
                mock.patch.object(status, "calls_to_spare", return_value=quota) as asked, \
                mock.patch.object(status.subprocess, "run", return_value=mock.Mock(returncode=0)) as ran:
            status.update(12, [], set(), "", spare=spare)
        return ran.call_count, asked.call_count

    def test_one_rewrite_holds_the_lock_at_a_time(self):
        import fcntl
        with status.one_at_a_time(0) as first:
            self.assertTrue(first)
            with status.one_at_a_time(0) as second:
                self.assertFalse(second)
            with open(self.dir / "state" / "status.lock", "a", encoding="utf-8") as other:
                with self.assertRaises(OSError):
                    fcntl.flock(other, fcntl.LOCK_EX | fcntl.LOCK_NB)
        with status.one_at_a_time(0) as after:
            self.assertTrue(after)

    def test_a_spare_rewrite_is_skipped_while_another_runs(self):
        self.assertEqual(self.write_calls(spare=True, quota=True, held=True), (0, 0))

    def test_a_spare_rewrite_is_skipped_when_few_calls_are_left(self):
        self.assertEqual(self.write_calls(spare=True, quota=False), (0, 1))

    def test_a_spare_rewrite_writes_otherwise(self):
        self.assertEqual(self.write_calls(spare=True, quota=True), (1, 1))

    def test_the_runs_own_rewrite_goes_ahead_after_its_wait_and_asks_nothing(self):
        self.assertEqual(self.write_calls(spare=False, held=True), (1, 0))

    def test_calls_to_spare_reads_both_limits(self):
        def left(core, graphql):
            return json.dumps({"core": {"remaining": core, "limit": 5000},
                               "graphql": {"remaining": graphql, "limit": 5000}})
        with mock.patch.object(status, "gh", return_value=left(4000, 4000)):
            self.assertTrue(status.calls_to_spare())
        with mock.patch.object(status, "gh", return_value=left(4000, 900)):
            self.assertFalse(status.calls_to_spare())
        with mock.patch.object(status, "gh", side_effect=status.pr.GitHubError("down")):
            self.assertFalse(status.calls_to_spare())

    def test_the_idle_line_says_how_often_launchd_starts_it(self):
        import plistlib
        said = {}
        for seconds in (60, 300, 90, 0):
            with open(self.dir / "agent.plist", "wb") as agent:
                plistlib.dump({"StartInterval": seconds}, agent)
            said[seconds] = status.looks_every()
        self.assertEqual(said, {60: "every minute", 300: "every 5 minutes", 90: "every 90 seconds", 0: "regularly"})
        (self.dir / "agent.plist").unlink()
        self.assertEqual(status.looks_every(), "regularly")
        self.assertIn("looks for work every 5 minutes",
                      status.render("", None, [], [], [], [], 0, 12, "every 5 minutes"))

    def test_the_cap_is_said_from_the_sessions_counted_as_it_writes(self):
        today = time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())
        (self.dir / "usage.jsonl").write_text(
            "".join(json.dumps({"stage": "fix", "at": today}) + "\n" for _ in range(2)), encoding="utf-8")
        printed = []
        with mock.patch.object(status, "gather", lambda windows, handled: ([], [], [])), \
                mock.patch("builtins.print", lambda *a, **k: printed.append(a[0])):
            status.update(2, [], set(), "", show=True)
            status.update(3, [], set(), "", show=True)
        self.assertIn("The daily cap of 2 fix sessions is reached", printed[0])
        self.assertNotIn("daily cap", printed[1])

    def test_a_pause_after_failures_is_said_until_it_ends(self):
        paused = self.dir / "state" / "loop-paused-until"
        paused.write_text(f"{int(time.time()) + 600}\n", encoding="utf-8")
        self.assertIn("Paused until", status.paused_note())
        paused.write_text(f"{int(time.time()) - 1}\n", encoding="utf-8")
        self.assertEqual(status.paused_note(), "")

    def test_a_model_at_its_usage_limit_is_said_until_it_resets(self):
        limits = self.dir / "state" / "model-limits"
        self.assertEqual(status.limits_note(limits), "")
        limits.mkdir(parents=True)
        (limits / "claude-opus-5-5").write_text(f"{int(time.time()) + 600}\n", encoding="utf-8")
        (limits / "claude-sonnet-5-5").write_text(f"{int(time.time()) - 1}\n", encoding="utf-8")
        note = status.limits_note(limits)
        self.assertTrue(note.startswith("At its usage limit: claude-opus-5-5 until "), note)
        self.assertNotIn("sonnet", note)

    # ---- what he reads first: whether it is working, then what needs him

    def test_now_comes_first_then_what_needs_him_which_says_nothing_when_nothing_does(self):
        body = status.render("", None, [], [], [], [], 0, 12)
        self.assertIn("\n\n## Now\n\nIdle: ", body)
        self.assertIn("\n\n## Needs you\n\nNothing.\n\n## Queue", body)
        self.assertLess(body.index("## Now"), body.index("## Needs you"))
        working = "Working on issue #7 since 2026-12-12 11:40 AM CST."
        body = status.render("", working, [], ["- #9 for #8: ..."], ["- #7 Slider: the session ended stuck, with no pull request (2026-12-01)"],
                             [], 0, 12, needs=["- #9 (issue #8): the reviewer leaves it to you (your call (2 to decide))"],
                             release=["Production runs abc."])
        self.assertEqual(body.splitlines()[2:5], ["## Now", "", working])
        self.assertLess(body.index("## Now"), body.index("## Needs you"))
        needs = body.split("## Needs you")[1].split("\n## ")[0]
        self.assertIn("- #9 (issue #8): the reviewer leaves it to you", needs)
        self.assertIn("- #7 Slider: the session ended stuck", needs)
        self.assertNotIn("Nothing.", needs)
        self.assertIn("(2026-12-01)\n\n## Release\n\nProduction runs abc.\n\n## Queue", body)
        self.assertNotIn("\n\n\n", body)

    def test_a_long_queue_is_counted_not_listed(self):
        queue = [f"- #{n} (follow-up)" for n in range(100, 100 + status.QUEUE_SHOWN + 30)]
        body = status.render("", None, queue, [], [], [], 0, 12)
        self.assertIn(queue[status.QUEUE_SHOWN - 1], body)
        self.assertNotIn(queue[status.QUEUE_SHOWN], body)
        self.assertIn("- and 30 more, in the order the check takes them", body)

    def test_why_a_pull_request_waits_for_him(self):
        item = {"pr": 9, "issue": 8, "head": "965e004353007c3a", "draft": False, "mergeable": "MERGEABLE", "labels": []}
        green = ["CHECKS: pull request #9 at 965e0043: 14 passed, 0 failed, 1 skipped"]
        why = lambda words, lines=green, passing=(), running=None, **changes: status.needs_him(
            {**item, **changes}, words, lines, set(passing), running)
        # Not yet his: no review, checks still running, a session on it, a pass about to be, a draft.
        self.assertEqual(why(""), "")
        self.assertEqual(why("merge", ["CHECKS: pull request #9 at 965e0043: still running (5 passed, 0 failed, 8 not finished)"]), "")
        self.assertEqual(why("your call (1 to decide)", running=9), "")
        self.assertEqual(why("fix first (1 to fix)", passing=[9]), "")
        self.assertEqual(why("your call (1 to decide)", draft=True), "")
        self.assertIn("leaves it to you (your call (2 to decide))", why("your call (2 to decide)"))
        with mock.patch.object(status.pr, "fix_rounds", return_value=2):
            self.assertIn("the 2 passes a review may start by itself are used up", why("fix first (1 to fix)"))
        with mock.patch.object(status.pr, "fix_rounds", return_value=1):
            self.assertIn("the pass a review may start by itself is used up", why("fix first (1 to fix)"))
        with mock.patch.object(status.pr, "fix_rounds", return_value=0):
            self.assertIn("its findings start no pass by themselves", why("fix first (1 to fix)"))
        self.assertIn("conflicts with `main`", why("merge", mergeable="CONFLICTING"))
        red = ["CHECKS: pull request #9 at 965e0043: 12 passed, 2 failed, 1 skipped",
               "- failed: Test (Api.Tests) (passes on main) https://example.invalid/1",
               "- failed: Build WebApp (also fails on main) https://example.invalid/2"]
        self.assertEqual(why("merge", red), "the reviewer says Merge, and checks are red: Test (Api.Tests)")
        # Ready, and why the check did not merge it itself: the runner's own record, then the list.
        self.assertIn("ready: the reviewer says Merge and the checks passed. It waits for your merge because "
                      "the runner has not checked the proof and the diff of this head", why("merge"))
        (self.dir / "state" / "verdicts.json").write_text(json.dumps({
            "9": {"proof": "verified", "diff": "1 to look at", "head": "965e004353007c3a"}}), encoding="utf-8")
        self.assertIn("because the diff has something to look at (1 to look at)", why("merge"))
        (self.dir / "state" / "verdicts.json").write_text(json.dumps({
            "9": {"proof": "verified", "diff": "clean", "head": "965e004353007c3a"}}), encoding="utf-8")
        # Nothing known in its way and not looked at yet with this head: it does not need him yet.
        self.assertEqual(why("merge"), "")
        # What the merge's last look found is said, unless it passes by itself.
        looked = lambda reason, head="965e004353007c3a": (self.dir / "state" / "merge-looked.json").write_text(
            json.dumps({"pulls": {"9": {"head": head, "why": reason}}}), encoding="utf-8")
        looked("he labelled it hold")
        self.assertIn("It waits for your merge because he labelled it hold", why("merge"))
        looked("it changes a file that is not source, a test or a plain document")
        self.assertIn("because it changes a file that is not source", why("merge"))
        for passing in ("", "another was merged first; it is next", "`main`'s own checks are not green (running at bbbbbbbb)",
                        "its checks have not finished"):
            looked(passing)
            self.assertEqual(why("merge"), "", passing)
        looked("`main`'s own checks are not green (red at bbbbbbbb: Test (Api.Tests))")
        self.assertIn("`main`'s own checks are not green (red", why("merge"))
        # A look at an earlier head says nothing of this one.
        looked("he labelled it hold", head="0" * 40)
        self.assertEqual(why("merge"), "")

    def test_an_issue_left_open_says_what_became_of_it(self):
        results = status.last_results([
            {"stage": "fix", "issue": 254, "at": "2026-11-20T10:00:00Z", "result_line": "RESULT: pr https://github.com/davidortinau/SentenceStudio/pull/255"},
            {"stage": "fix", "issue": 484, "at": "2026-12-02T15:28:00Z", "result_line": "RESULT: failed"},
            {"stage": "fix", "issue": 266, "at": "2026-11-25T15:28:00Z", "result_line": "RESULT: pr https://github.com/davidortinau/Microsoft.SwiftUI/pull/5"},
            {"stage": "triage", "issue": None, "at": "2026-12-02T15:28:00Z", "result_line": "RESULT: nothing-new"}])
        self.assertEqual(status.left_open({"number": 254, "title": "Quiz text entry layout"}, results),
                         "- #254 Quiz text entry layout: pull request #255 is merged or closed and the issue is still open")
        self.assertEqual(status.left_open({"number": 484, "title": "Last screens"}, results),
                         "- #484 Last screens: the session ended failed, with no pull request (2026-12-02)")
        self.assertEqual(status.left_open({"number": 266, "title": "Bridge"}, results),
                         "- #266 Bridge: its pull request is in another repository and the issue is still open (2026-11-25)")
        self.assertEqual(status.left_open({"number": 1, "title": "Old"}, results), "- #1 Old: worked, with no pull request")

    def test_the_release_note_says_what_runs_and_how_to_release(self):
        root = self.dir / "checkout"
        (root / "docs").mkdir(parents=True)
        (root / "docs" / "deploy-log.md").write_text(
            "# Deploys\n- 2026-12-02 03:07 UTC `" + "a" * 40 + "` Merge (API revision `api--0000052`)\n", encoding="utf-8")
        (root / "docs" / "app-install-log.md").write_text(
            "- 2026-12-02 03:10 UTC `" + "b" * 40 + "` Merge (phone `Duotopia`)\n", encoding="utf-8")
        done = mock.Mock(returncode=0, stdout="7\n")
        with mock.patch.object(status.subprocess, "run", return_value=done):
            said = self.release_note(root)
        self.assertEqual(said[0], "Production runs aaaaaaaa (`main` is 7 commits on). The phone runs bbbbbbbb (`main` is 7 commits on).")
        self.assertIn("`/release`", said[1])
        self.assertEqual(self.release_note(self.dir / "nowhere"), [])

    def test_a_release_that_is_running_is_said(self):
        self.assertIsNone(status.releasing())
        (self.dir / "state" / "release-waiting").write_text("123\n", encoding="utf-8")
        self.assertIn("A `/release` of yours has waited for `main`'s checks since ", status.releasing())
        (self.dir / "state" / "releasing").write_text("phone\n", encoding="utf-8")
        self.assertIn("Releasing `main` onto the phone since ", status.releasing())

    def test_a_pull_request_carries_what_the_runner_found(self):
        self.assertEqual(status.checked(257, "965e0043"), "")
        (self.dir / "state" / "verdicts.json").write_text(json.dumps({
            "257": {"proof": "verified", "diff": "clean", "head": "965e004353007c3a"},
            "255": {"proof": "same", "diff": "2 to look at", "head": "56f2a4a6aaaa"},
            "250": {"proof": "a verdict this version does not know", "diff": "clean", "head": "c1101f5b"},
        }), encoding="utf-8")
        self.assertEqual(status.head_in("CHECKS: pull request #257 at 965e0043: 21 passed, 0 failed, 1 skipped"), "965e0043")
        self.assertEqual(status.checked(257, "965e0043"), ". Proof verified; diff: nothing to look at")
        self.assertEqual(status.checked(255, "56f2a4a6"), ". Proof NOT shown; diff: 2 to look at")
        self.assertEqual(status.checked(250, "c1101f5b"), "")
        self.assertEqual(status.checked(1, "abcdef12"), "")
        # A push after the runner looked: its verdict was about another commit.
        self.assertIn("has not checked", status.checked(257, "0a0a0a0a"))
        self.assertIn("has not checked", status.checked(257, ""))
        (self.dir / "state" / "verdicts.json").write_text("[1, 2]", encoding="utf-8")
        self.assertEqual(status.checked(257, "965e0043"), "")


class QueueTests(unittest.TestCase):
    """What waits for a pass, as the status issue lists it."""

    def test_a_pass_the_reviewers_findings_start_is_named_as_one(self):
        waiting = [{"pr": 297, "issue": 290, "ids": ["41", "r7"]}, {"pr": 312, "issue": 306, "ids": ["v900"]}]
        with mock.patch.object(status.pr, "own_pull_requests", return_value=[]), \
             mock.patch.object(status.pr, "pending", return_value=waiting) as asked, \
             mock.patch.object(status.pr, "waiting_issues", return_value=[(321, "app"), (320, "follow-up")]), \
             mock.patch.object(status.pr, "gh_lines", return_value=[]), \
             mock.patch.object(status, "in_flight_number", return_value=None):
            queue, prs, waiting_on_you, needs = status.gather([], set())

        # In the order the work is taken.
        self.assertEqual(queue, ["- `/revise` on #297 (issue #290)", "- #321 (app)",
                                 "- the reviewer's findings on #312 (issue #306)", "- #320 (follow-up)"])
        self.assertEqual((prs, waiting_on_you), ([], []))
        asked.assert_called_once_with(set(), every=True)

    def test_the_passes_the_runner_recorded_reach_the_count(self):
        with tempfile.TemporaryDirectory() as folder:
            kept = Path(folder) / "handled"
            kept.write_text("v900\n312:v900\n", encoding="utf-8")
            with mock.patch.object(status, "update") as asked:
                self.assertEqual(status.main(["update", "--handled", str(kept)]), 0)
        self.assertEqual(asked.call_args[0][2].passes, {312: {"v900"}})


class ReviewNoteTests(unittest.TestCase):
    """The reviewer's recommendation leads a pull request's line on the status issue."""

    def test_the_recommendation_comes_first_and_stands_out(self):
        with mock.patch.object(status.pr, "review_of", return_value="fix first (2 to fix)") as asked:
            self.assertEqual(status.review_note("16ce7bba", 280), "**Review: fix first (2 to fix).** ")
        asked.assert_called_once_with("16ce7bba", 280, status.OUT / "state" / "reviews-borne-out.json")

    def test_no_recommendation_adds_nothing(self):
        with mock.patch.object(status.pr, "review_of", return_value=""):
            self.assertEqual(status.review_note("16ce7bba", 280), "")

    def test_a_head_that_is_not_known_is_not_asked_about(self):
        with mock.patch.object(status.pr, "review_of") as asked:
            self.assertEqual(status.review_note("", 280), "")
        asked.assert_not_called()

    def test_github_not_answering_is_said(self):
        with mock.patch.object(status.pr, "review_of", side_effect=status.pr.GitHubError("HTTP 502")):
            self.assertEqual(status.review_note("16ce7bba", 280), "**Review: could not be read.** ")


class NextStepTests(unittest.TestCase):
    """What happens next to each pull request, in its description and as a label (Captain,
    2026-12-12: is a Fix first pull request queued for a pass, or waiting for him?)."""

    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.dir = Path(folder.name)
        (self.dir / "state").mkdir()
        for name, value in (("OUT", self.dir), ("ZONE", "America/Chicago")):
            patch = mock.patch.object(status, name, value)
            patch.start()
            self.addCleanup(patch.stop)

    def item(self, number=774, **more):
        return {"pr": number, "issue": 550, "head": "8987536f00", "draft": False, "mergeable": "MERGEABLE", "labels": [], **more}

    def step(self, item, words="fix first (1 to fix)", lines=("CHECKS: pull request #774 at 8987536f: 16 passed, 0 failed",),
             why="", running=None, place=None, unread=False):
        return status.next_step(item, words, list(lines), why, running, place, unread)

    def test_a_running_session_says_lem_is_working_and_on_what(self):
        (self.dir / "state" / "session-in-flight").write_text("follow-up 1 774 7654493644 /tree\n", encoding="utf-8")
        key, said = self.step(self.item(), running=774)
        self.assertEqual(key, "working")
        self.assertIn("**Next: Lem is working on it**, on your `/revise`, since ", said)
        (self.dir / "state" / "session-in-flight").write_text("follow-up 1 774 v6311081361 /tree\n", encoding="utf-8")
        self.assertIn("on a pass on the reviewer's findings", self.step(self.item(), running=774)[1])

    def test_a_queued_pass_says_where_in_line_and_which_of_the_reviews_passes_it_is(self):
        found = {"pr": 774, "issue": 550, "ids": ["v6311081361"], "round": 2, "rounds": 2}
        self.assertEqual(self.step(self.item(), place=(3, found)),
                         ("queued", "**Next: queued for Lem**, 3rd in line: a pass on the reviewer's findings, the 2nd of "
                                    "the 2 the review may start by itself. Nothing is needed from you."))
        asked = {"pr": 774, "issue": 550, "ids": ["7654493644"]}
        self.assertEqual(self.step(self.item(), place=(1, asked))[1],
                         "**Next: queued for Lem**, first in line: your `/revise`. Nothing is needed from you.")

    def test_what_needs_him_says_why_and_a_parked_draft_needs_him_too(self):
        why = "the reviewer still says Fix first and the 2 passes a review may start by itself are used up"
        self.assertEqual(self.step(self.item(), why=why), ("you", f"**Next: you.** The{why[3:]}."))
        key, said = self.step(self.item(draft=True), words="merge")
        self.assertEqual(key, "you")
        self.assertIn("It is a draft", said)

    def test_what_comes_by_itself_is_waiting(self):
        self.assertEqual(self.step(self.item(), words="")[0], "waiting")
        self.assertIn("waiting for the reviewer", self.step(self.item(), words="")[1])
        running = ("CHECKS: pull request #774 at 8987536f: still running (10 passed, 0 failed, 6 not finished)",)
        self.assertIn("waiting for the checks", self.step(self.item(), words="merge", lines=running)[1])
        self.assertIn("the check's own merge", self.step(self.item(), words="merge")[1])

    def test_checks_held_for_approval_need_him_not_the_reviewer(self):
        held = ("CHECKS: pull request #774 at 8987536f: 0 passed, 0 failed, 0 skipped, 3 held for approval",
                "- held: workflow CI waits for its run to be approved on GitHub (Approve and run)")
        for words in ("", "merge", "fix first (1 to fix)"):
            key, said = self.step(self.item(), words=words, lines=held)
            self.assertEqual(key, "you")
            self.assertIn("Approve and run", said)

    def test_a_pull_request_whose_review_could_not_be_read_is_left_as_it_is(self):
        self.assertIsNone(self.step(self.item(), unread=True))
        self.assertIsNone(self.step(self.item(), words=None, why="the reviewer still says Fix first", unread=True))
        # Still said when it is known: a pass waits for it.
        found = {"pr": 774, "issue": 550, "ids": ["1"]}
        self.assertEqual(self.step(self.item(), words=None, place=(1, found), unread=True)[0], "queued")

    def test_ordinals(self):
        self.assertEqual([status.ordinal(n) for n in (1, 2, 3, 4, 11, 12, 13, 21, 22, 101, 111)],
                         ["1st", "2nd", "3rd", "4th", "11th", "12th", "13th", "21st", "22nd", "101st", "111th"])

    # ---- the block in the description

    REVIEW = ("<!-- merge-recommendation:v1 -->\n### Merge recommendation: Fix first (1 to fix)\n\nWhy.\n\n---\n"
              "<!-- /merge-recommendation -->")

    def test_the_block_goes_right_under_the_reviewers_and_replaces_its_old_self(self):
        body = self.REVIEW + "\n\n## Problem\nIt broke."
        once = status.splice_next(body, status.next_block("**Next: you.** A."))
        self.assertEqual(once, self.REVIEW + "\n\n<!-- next-step:v1 -->\n**Next: you.** A.\n<!-- /next-step -->\n\n## Problem\nIt broke.")
        twice = status.splice_next(once, status.next_block("**Next: waiting.** B."))
        self.assertEqual(twice.count("<!-- next-step:v1 -->"), 1)
        self.assertNotIn("A.", twice)
        self.assertTrue(twice.startswith(self.REVIEW))
        self.assertTrue(twice.endswith("## Problem\nIt broke."))
        self.assertEqual(status.splice_next(twice, status.next_block("**Next: waiting.** B.")), twice)

    def test_with_no_review_the_block_goes_first_and_the_reviewers_block_goes_above_it_later(self):
        body = status.splice_next("## Problem\r\nIt broke.", status.next_block("**Next: waiting.** C."))
        self.assertTrue(body.startswith("<!-- next-step:v1 -->\r\n**Next: waiting.** C.\r\n<!-- /next-step -->\r\n\r\n## Problem"))
        # What the reviewer's script does with the description when its review comes.
        with_review = status.recommendation.splice(body, self.REVIEW)
        self.assertLess(with_review.index("merge-recommendation:v1"), with_review.index("next-step:v1"))
        self.assertLess(with_review.index("next-step:v1"), with_review.index("## Problem"))
        self.assertEqual(status.splice_next("", status.next_block("x")), status.next_block("x"))

    # ---- writing it

    def put(self, own, steps, body="## Problem"):
        sent = {"read": 0, "write": [], "add": [], "remove": [], "gh": []}
        def read(number):
            sent["read"] += 1
            return {"body": body}
        with mock.patch.object(status.recommendation, "read", side_effect=read), \
             mock.patch.object(status.recommendation, "write", side_effect=lambda n, b: sent["write"].append((n, b))), \
             mock.patch.object(status.recommendation, "add_label", side_effect=lambda n, l: sent["add"].append((n, l))), \
             mock.patch.object(status.recommendation, "remove_label", side_effect=lambda n, l: sent["remove"].append((n, l))), \
             mock.patch.object(status, "gh", side_effect=lambda *a: sent["gh"].append(a) or ""):
            failed = status.put_next_steps(steps, own)
        return failed, sent

    def test_a_step_is_written_once_and_again_only_when_it_or_the_head_changes(self):
        steps = {774: ("queued", "**Next: queued for Lem**, first in line: your `/revise`.")}
        failed, sent = self.put([self.item()], steps)
        self.assertEqual(failed, "")
        self.assertEqual(sent["read"], 1)
        self.assertEqual(sent["write"], [(774, status.next_block(steps[774][1]) + "\n\n## Problem")])
        self.assertEqual(sent["add"], [(774, "next:lem-queued")])
        self.assertEqual(sent["gh"][0][:3], ("label", "create", "next:lem-queued"))
        # The next look reads the write back once, in case the reviewer's workflow wrote over it.
        _, sent = self.put([self.item(labels=["next:lem-queued"])], steps, body=sent["write"][0][1])
        self.assertEqual((sent["read"], sent["write"]), (1, []))
        # From then on, with the label on it, GitHub is asked nothing.
        _, sent = self.put([self.item(labels=["next:lem-queued", "review:fix-first"])], steps)
        self.assertEqual((sent["read"], sent["write"], sent["add"], sent["remove"], sent["gh"]), (0, [], [], [], []))
        # A new head (a session pushed and may have rewritten the description) is read again.
        _, sent = self.put([self.item(head="99999999", labels=["next:lem-queued"])], steps)
        self.assertEqual(sent["read"], 1)
        # A new step changes the label and the description.
        working = {774: ("working", "**Next: Lem is working on it**.")}
        _, sent = self.put([self.item(head="99999999", labels=["next:lem-queued"])], working)
        self.assertEqual((sent["remove"], sent["add"]), ([(774, "next:lem-queued")], [(774, "next:lem-working")]))
        self.assertEqual(len(sent["write"]), 1)

    def test_a_line_the_reviewers_workflow_wrote_over_is_put_back_on_the_next_look(self):
        steps = {774: ("working", "**Next: Lem is working on it**.")}
        _, sent = self.put([self.item(labels=["next:lem-working"])], steps)
        self.assertEqual(len(sent["write"]), 1)
        stale = status.next_block("**Next: queued for Lem**, first in line: your `/revise`.") + "\n\n## Problem"
        _, sent = self.put([self.item(labels=["next:lem-working"])], steps, body=stale)
        self.assertEqual(len(sent["write"]), 1)
        self.assertIn("working on it", sent["write"][0][1])

    def test_a_description_too_long_for_github_is_left_and_not_tried_every_minute(self):
        steps = {774: ("you", "**Next: you.** A.")}
        long = "x" * status.recommendation.BODY_LENGTH
        _, sent = self.put([self.item(labels=["next:you"])], steps, body=long)
        self.assertEqual((sent["read"], sent["write"]), (1, []))
        _, sent = self.put([self.item(labels=["next:you"])], steps, body=long)
        self.assertEqual(sent["read"], 0)

    def test_a_description_that_already_says_it_is_not_written(self):
        steps = {774: ("you", "**Next: you.** A.")}
        _, sent = self.put([self.item(labels=["next:you"])], steps, body=status.next_block("**Next: you.** A.") + "\n\n## Problem")
        self.assertEqual((sent["read"], sent["write"]), (1, []))

    def test_it_is_read_again_after_an_hour_and_closed_pull_requests_are_forgotten(self):
        steps = {774: ("you", "**Next: you.** A."), 775: ("you", "**Next: you.** B.")}
        self.put([self.item(labels=["next:you"]), self.item(775, labels=["next:you"])], steps)
        kept = self.dir / "state" / "next-steps.json"
        record = json.loads(kept.read_text(encoding="utf-8"))
        record["774"]["at"] -= status.NEXT_RECHECK + 1
        kept.write_text(json.dumps(record), encoding="utf-8")
        _, sent = self.put([self.item(labels=["next:you"])], {774: steps[774]})
        self.assertEqual(sent["read"], 1)
        self.assertEqual(sorted(json.loads(kept.read_text(encoding="utf-8"))), ["774"])

    def test_what_was_written_is_kept_as_it_goes_so_a_stopped_rewrite_does_not_start_over(self):
        steps = {774: ("you", "**Next: you.** A."), 775: ("you", "**Next: you.** B.")}
        def write(number, body):
            if number == 775:
                raise SystemExit(143)  # the run stops its keeper part way
        with mock.patch.object(status.recommendation, "read", return_value={"body": ""}), \
             mock.patch.object(status.recommendation, "write", side_effect=write):
            with self.assertRaises(SystemExit):
                status.put_next_steps(steps, [self.item(labels=["next:you"]), self.item(775, labels=["next:you"])])
        kept = json.loads((self.dir / "state" / "next-steps.json").read_text(encoding="utf-8"))
        self.assertEqual(sorted(kept), ["774"])
        self.assertFalse((self.dir / "state" / "next-steps.part").exists())

    def test_one_pull_request_that_fails_does_not_stop_the_others(self):
        steps = {774: ("you", "**Next: you.** A."), 775: ("you", "**Next: you.** B.")}
        def read(number):
            if number == 774:
                raise status.pr.GitHubError("HTTP 502")
            return {"body": ""}
        with mock.patch.object(status.recommendation, "read", side_effect=read), \
             mock.patch.object(status.recommendation, "write") as wrote:
            failed = status.put_next_steps(steps, [self.item(labels=["next:you"]), self.item(775, labels=["next:you"])])
        self.assertEqual(failed, "#774: HTTP 502")
        wrote.assert_called_once()
        self.assertEqual(wrote.call_args.args[0], 775)

    def test_the_status_issue_is_written_even_when_a_step_could_not_be(self):
        def gather(windows, handled):
            status.LOOKED.update(steps={774: ("you", "x")}, own=[self.item()])
            return [], [], [], []
        with mock.patch.object(status, "gather", gather), \
             mock.patch.object(status, "put_next_steps", return_value="#774: HTTP 502"), \
             mock.patch.object(status, "status_issue", return_value=242), \
             mock.patch.object(status, "release_note", return_value=[]), \
             mock.patch.object(status.subprocess, "run", return_value=mock.Mock(returncode=0)) as ran:
            with self.assertRaisesRegex(status.pr.GitHubError, "next step could not be written on #774"):
                status.write(36, [], set(), "")
        self.assertEqual(ran.call_args.args[0][:3], ["gh", "issue", "edit"])

    def test_gather_gives_each_pull_request_its_step_and_place_in_line(self):
        own = [self.item(297), self.item(312), self.item(400)]
        waiting = [{"pr": 297, "issue": 290, "ids": ["41"]}, {"pr": 312, "issue": 306, "ids": ["v900"], "round": 1, "rounds": 2}]
        with mock.patch.object(status.pr, "own_pull_requests", return_value=own), \
             mock.patch.object(status.pr, "pending", return_value=waiting), \
             mock.patch.object(status.pr, "waiting_issues", return_value=[(321, "app")]), \
             mock.patch.object(status.pr, "gh_lines", return_value=[]), \
             mock.patch.object(status.pr, "checks", return_value=(["CHECKS: pull request at 8987536f: 1 passed, 0 failed"], None)), \
             mock.patch.object(status, "review_words", return_value="your call (1 to decide)"), \
             mock.patch.object(status, "checked", return_value=""), \
             mock.patch.object(status, "next_note", return_value=""), \
             mock.patch.object(status, "in_flight_number", return_value=None):
            status.gather([], set())
        steps = status.LOOKED["steps"]
        self.assertEqual(steps[297], ("queued", "**Next: queued for Lem**, first in line: your `/revise`. Nothing is needed from you."))
        # The issue from the app is second in line.
        self.assertIn("3rd in line: a pass on the reviewer's findings, the 1st of the 2", steps[312][1])
        self.assertEqual(steps[400], ("you", "**Next: you.** The reviewer leaves it to you (your call (1 to decide))."))

    def test_gather_leaves_a_pull_request_whose_review_pending_could_not_read(self):
        def pending(handled, every=False):
            status.pr.UNREAD.clear()
            status.pr.UNREAD.add(312)
            return []
        self.addCleanup(status.pr.UNREAD.clear)
        with mock.patch.object(status.pr, "own_pull_requests", return_value=[self.item(312)]), \
             mock.patch.object(status.pr, "pending", side_effect=pending), \
             mock.patch.object(status.pr, "waiting_issues", return_value=[]), \
             mock.patch.object(status.pr, "gh_lines", return_value=[]), \
             mock.patch.object(status.pr, "checks", return_value=(["CHECKS: pull request at 8987536f: 1 passed, 0 failed"], None)), \
             mock.patch.object(status, "review_words", return_value="fix first (1 to fix)"), \
             mock.patch.object(status, "checked", return_value=""), \
             mock.patch.object(status, "next_note", return_value=""), \
             mock.patch.object(status, "in_flight_number", return_value=None):
            _, _, _, needs = status.gather([], set())
        self.assertEqual((status.LOOKED["steps"][312], needs), (None, []))


if __name__ == "__main__":
    unittest.main()
