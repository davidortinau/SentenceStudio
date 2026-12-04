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

    def test_the_bridge_section_is_what_the_release_last_decided_and_absent_without_it(self):
        self.assertEqual(status.bridge_note(), ("", ""))
        self.assertNotIn("## SwiftUI bridge", status.render("", None, [], [], [], [], 0, 12, bridge=""))
        (self.dir / "state" / "bridge-release-note").write_text("released\nVersion 0.1.0-preview.68 was packed.\n", encoding="utf-8")
        self.assertEqual(status.bridge_note(), ("released", "Version 0.1.0-preview.68 was packed."))
        body = status.render("", None, [], [], [], [], 0, 12, bridge=status.bridge_note()[1])
        self.assertIn("## SwiftUI bridge\n\nVersion 0.1.0-preview.68 was packed.\n\n## Open pull requests", body)

    def test_while_the_bridge_is_packed_the_check_does_not_say_it_is_idle(self):
        said = {}
        with mock.patch.object(status, "gather", return_value=([], [], [])), \
             mock.patch.object(status, "print", create=True), \
             mock.patch.object(status, "render", side_effect=lambda *a, **more: said.update(running=a[1], bridge=a[9]) or "body\n"):
            (self.dir / "state" / "bridge-release-note").write_text("packing\nPacking version 0.1.0-preview.68.\n", encoding="utf-8")
            status.write(12, [], set(), "", show=True)
            self.assertIn("Packing a new version of the SwiftUI bridge", said["running"])
            self.assertEqual(said["bridge"], "Packing version 0.1.0-preview.68.")
            (self.dir / "state" / "bridge-release-note").write_text("released\nVersion 0.1.0-preview.68 was packed.\n", encoding="utf-8")
            status.write(12, [], set(), "", show=True)
            self.assertIsNone(said["running"])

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

    # ---- what needs him (2026-12-02)

    def test_what_needs_him_comes_first_and_says_nothing_when_nothing_does(self):
        body = status.render("", None, [], [], [], [], 0, 12)
        self.assertIn("## Needs you\n\nNothing.\n\n## Now", body)
        body = status.render("", None, [], ["- #9 for #8: ..."], ["- #7 Slider: the session ended stuck, with no pull request (2026-12-01)"],
                             [], 0, 12, needs=["- #9 (issue #8): the reviewer leaves it to you (your call (2 to decide))"])
        self.assertLess(body.index("## Needs you"), body.index("## Now"))
        self.assertIn("- #9 (issue #8): the reviewer leaves it to you", body.split("## Now")[0])
        self.assertIn("- #7 Slider: the session ended stuck", body.split("## Now")[0])
        self.assertNotIn("Nothing.", body.split("## Now")[0])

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
        self.assertIn("passes a review may start are used up", why("fix first (1 to fix)"))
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


if __name__ == "__main__":
    unittest.main()
