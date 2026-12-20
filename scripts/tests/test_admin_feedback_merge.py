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
            "draft": False, "base": "main", "mergeable": "", "labels": [], "url": "u", **changes}


def changed(path, status="modified", deletions=0, patch="@@ -1 +1 @@\n+a line"):
    return {"filename": path, "status": status, "deletions": deletions, "patch": patch}


def event(kind, who="davidortinau", label=None, **more):
    return {"__typename": kind, "actor": {"login": who}, **({"label": {"name": label}} if label else {}), **more}


REVIEWED = "2026-12-02T10:00:00Z"


def check(name, conclusion="success", status="completed"):
    return {"name": name, "status": status, "conclusion": conclusion, "url": "u"}


class MergeTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.dir = Path(folder.name)
        (self.dir / "state").mkdir()
        # The machine's own freeze, if it has one, is not this test's.
        freeze = mock.patch.object(merge, "SWIFTUI_FREEZE", self.dir / "state" / "swiftui-freeze")
        freeze.start()
        self.addCleanup(freeze.stop)
        self.verdict(proof="verified", diff="clean")
        self.review = "merge"
        self.workflows = (True, 3, [], set())
        self.checks = [check("Build Api"), check("Test (Api.Tests)"), check("Docs", "skipped")]
        self.runs = [CI_RUN]
        self.requests = ([], set(), [])
        self.files = [changed("src/SentenceStudio.Native/NativeShownTerm.cs", deletions=3),
                      changed("tests/SentenceStudio.Native.Tests/NativeShownTermTests.cs", "added")]
        self.record = {"comments": [], "events": [], "all_comments": 0, "all_events": 0}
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
                      mock.patch.object(merge, "files_of", lambda number: self.files),
                      mock.patch.object(merge, "record_of", lambda number: self.record),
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
        items = [{"kind": "housekeeping", **item} if "kind" not in item and not item.pop("old", False) else item for item in items]
        (self.dir / "state" / "next").mkdir(exist_ok=True)
        (self.dir / "state" / "next" / f"{number}.json").write_text(json.dumps(
            {"pr": number, "issue": number - 200, "posted_at": posted, "comment_id": 1, "comment_sha": "x", "items": items}),
            encoding="utf-8")

    def write(self, *args, text=None):
        if args[:2] == ("pr", "merge") and self.merge_fails:
            if self.merge_fails == "after merging":
                self.now["state"] = "MERGED"
            raise merge.pr.GitHubError("Pull request is not mergeable")
        self.wrote.append((args, text))
        return ""

    def why(self, handled=(), running=None, **changes):
        return merge.why_not(pull(**changes), set(handled), running)

    def test_everything_in_order_is_merged_and_said(self):
        self.assertEqual(self.why(), "")
        with mock.patch("builtins.print") as printed:
            self.assertEqual(merge.main(["merge"]), 0)
        self.assertEqual(self.wrote[0][0][:8], ("pr", "merge", "671", "--repo", merge.pr.REPO, "--squash", "--admin", "--match-head-commit"))
        # The commit message on main is the runner's own: no title a session wrote.
        self.assertEqual(self.wrote[0][0][8:12], (HEAD, "--subject", "Feedback check: pull request #671 for issue #471 (#671)", "--body"))
        self.assertEqual(self.wrote[1][0][:3], ("pr", "comment", "671"))
        self.assertIn("Merged by the feedback check itself, at aaaaaaaa", self.wrote[1][1])
        self.assertIn("MERGED: pull request #671 (issue #471) was merged by the check itself at aaaaaaaa", printed.call_args[0][0])
        # Its list is never filed by itself: the next script reads this.
        self.assertEqual((self.dir / "state" / "auto-merged").read_text(encoding="utf-8"), "671\n")

    def test_what_keeps_a_pull_request_for_him(self):
        self.assertEqual(self.why(draft=True), "a draft")
        self.assertEqual(self.why(base="release"), "not into main")
        self.assertEqual(self.why(running=671), "a session is working on it")

    def test_ios_views_wait_while_the_swiftui_bridge_is_rewritten(self):
        ios = [changed("src/SentenceStudio.Native.iOS/Features/Activities/QuizScreen.cs")]
        shared = [changed("src/SentenceStudio.Native/Features/Quiz/QuizPresenter.cs")]
        freeze = self.dir / "state" / "swiftui-freeze"
        self.assertEqual(merge.allowed(ios), "")
        freeze.write_text("", encoding="utf-8")
        self.assertEqual(merge.allowed(ios), "it changes iOS views or their tests while the SwiftUI bridge is being rewritten")
        self.assertEqual(merge.allowed(shared), "")

    def test_only_source_tests_and_plain_documents_as_github_lists_them(self):
        fine = [changed("src/SentenceStudio.UI/Pages/Quiz.razor", deletions=9), changed("src/SentenceStudio.Shared/Resources/Strings/AppResources.ko.resx"),
                changed("tests/SentenceStudio.UI.Tests/QuizTests.cs"), changed("tests/SentenceStudio.UI.Tests/NewTests.cs", "added"),
                changed("docs/native-review-backlog.md", deletions=2)]
        self.assertEqual(merge.allowed(fine), "")
        not_a_fix = "it changes a file that is not source, a test or a plain document"
        runs = "it changes a file a build or a deploy runs, or the database's shape"
        for file, why in ((changed("scripts/ios-phone.sh"), not_a_fix), (changed("scripts/admin-feedback-check.sh"), not_a_fix),
                          (changed(".github/workflows/ci.yml"), runs), (changed("src/SentenceStudio.Api/SentenceStudio.Api.csproj"), not_a_fix),
                          (changed("src/Directory.Build.targets", "added"), not_a_fix), (changed("src/NuGet.config"), not_a_fix),
                          (changed("src/SentenceStudio.AppHost/Program.cs"), runs), (changed("src/SentenceStudio.Data.Ef/Migrations/20261202_X.cs", "added"), runs),
                          (changed("src/SentenceStudio.WebServiceDefaults/Extensions.cs"), runs), (changed("src/SentenceStudio.MauiServiceDefaults/X.cs"), runs),
                          (changed("docs/app-install-log.md"), not_a_fix), (changed("docs/deploy-log.md"), not_a_fix),
                          (changed("src/SentenceStudio.Api/Dockerfile"), not_a_fix), (changed(".config/dotnet-tools.json"), runs),
                          (changed("AGENTS.md"), not_a_fix), (changed("docs/admin-feedback-fix.md"), not_a_fix),
                          (changed("docs/deploy-runbook.md"), not_a_fix), (changed("src/.claude/settings.json"), runs),
                          (changed("tests/SentenceStudio.UI.Tests/SentenceStudio.UI.Tests.csproj"), not_a_fix),
                          (changed("tests/SentenceStudio.UI.Tests/QuizTests.cs", deletions=1), "it changes lines of an existing test"),
                          (changed("tests/SentenceStudio.UI.Tests/OldTests.cs", "removed"), "a file is removed"),
                          (changed("src/SentenceStudio.UI/Pages/Quiz.razor", "renamed"), "a file is renamed")):
            self.assertEqual(merge.allowed(fine + [file]), why, file["filename"])
        # A resource file: one that existed, and no entry that makes a build read a file or make a type.
        resx = "it adds a resource file, or a resource entry that is not plain text"
        text = "src/SentenceStudio.Shared/Resources/Strings/AppResources.resx"
        self.assertEqual(merge.allowed([changed(text, patch='@@ -10,3 +10,9 @@\n   </data>\n+  <data name="Quiz_Done" xml:space="preserve">\n'
                                                         '+    <value>Done &amp; dusted</value>\n+    <comment>The quiz summary</comment>\n+  </data>\n'
                                                         '+  <data name="Long" xml:space="preserve">\n+    <value>first line\n+second line</value>\n+  </data>\n'
                                                         '-  <data name="Old" type="System.String">')]), "")
        # Written around a search for the words: the attribute split over two lines, the name behind an entity.
        self.assertEqual(merge.allowed([changed(text, patch='+  <data name="a" type\n+="System.Resources.ResXFile&#82;ef, System.Windows.Forms">')]), resx)
        for file in (changed("src/SentenceStudio.Native.iOS/X.resx", "added"), changed(text, patch=None),
                     changed(text, patch='+  <data name="a" type="System.Resources.ResXFileRef, System.Windows.Forms">'),
                     changed(text, patch='+  <data name="a" mimetype="application/x-microsoft.net.object.binary.base64">')):
            self.assertEqual(merge.allowed([file]), resx, file)
        self.assertEqual(merge.allowed([]), "GitHub lists no changed file")
        self.assertIn("it changes 61 files", merge.allowed([changed(f"src/A{n}.cs") for n in range(61)]))
        # Whatever the runner's own look at the diff said: that look is made in the session's checkout.
        self.files = [changed("scripts/prod-deploy.sh")]
        self.assertEqual(self.why(), not_a_fix)

    def test_what_is_his_stands_whatever_the_sessions_app_did_after(self):
        def said(comments=(), events=()):
            self.record = {"comments": list(comments), "events": list(events),
                           "all_comments": len(comments), "all_events": len(events)}
            return self.why()
        self.assertEqual(said(), "")
        self.assertEqual(said(events=[event("LabeledEvent", label="hold")]), "he labelled it hold")
        # The App took the label off: it is still his hold. He took it off: it is not.
        self.assertEqual(said(events=[event("LabeledEvent", label="hold"), event("UnlabeledEvent", "ss-fix-agent", label="hold")]), "he labelled it hold")
        self.assertEqual(said(events=[event("LabeledEvent", label="hold"), event("UnlabeledEvent", label="hold")]), "")
        self.assertEqual(said(events=[event("LabeledEvent", "ss-fix-agent", label="hold"), event("LabeledEvent", label="bug")]), "")
        self.assertEqual(said(events=[event("CommentDeletedEvent", "ss-fix-agent", deletedCommentAuthor={"login": "davidortinau"})]),
                         "a comment of his was deleted by someone else")
        self.assertEqual(said(events=[event("CommentDeletedEvent", deletedCommentAuthor={"login": "davidortinau"})]), "")
        his = {"author": {"login": "davidortinau"}, "lastEditedAt": "2026-12-02T11:00:00Z"}
        self.assertEqual(said(comments=[{**his, "editor": {"login": "ss-fix-agent"}}]), "a comment of his was edited by someone else")
        self.assertEqual(said(comments=[{**his, "editor": {"login": "davidortinau"}}, {"author": {"login": "ss-fix-agent"},
                                        "lastEditedAt": "x", "editor": {"login": "ss-fix-agent"}}]), "")

    def test_a_record_longer_than_was_read_is_not_vouched_for(self):
        # The App adds and removes labels until his hold is out of the window: then it waits for him.
        flood = [event("LabeledEvent", "ss-fix-agent", label="bug")] * merge.WINDOW
        more = "more has happened on it than the check reads (over 100 comments or label events)"
        self.record = {"comments": [], "events": flood, "all_comments": 0, "all_events": merge.WINDOW + 2}
        self.assertEqual(self.why(), more)
        self.record = {"comments": [], "events": [], "all_comments": merge.WINDOW + 1, "all_events": 0}
        self.assertEqual(self.why(), more)
        self.record = {"comments": [], "events": flood, "all_comments": 0, "all_events": merge.WINDOW}
        self.assertEqual(self.why(), "")
        # A record GitHub did not count is not one with nothing on it.
        self.record = {"comments": [], "events": []}
        self.assertEqual(self.why(), more)
    def test_once_he_has_asked_for_a_change_or_reviewed_it_the_merge_is_his(self):
        # Answered or not, before the review or after: a pass that failed or was declined leaves
        # the head, the review and the runner's record as they were.
        asked = "he has asked for a change on it, so the merge is his"
        self.requests = ([{"id": "41", "created_at": "2026-12-02T09:30:00Z"}], {"41"}, [])
        self.assertEqual(self.why(), asked)
        self.assertEqual(self.why(handled={"41"}), asked)
        # A review of his, whatever became of it: dismissed, or its text edited away.
        for state in ("CHANGES_REQUESTED", "DISMISSED", "COMMENTED", "APPROVED"):
            self.requests = ([], set(), [{"user": "davidortinau", "assoc": "OWNER", "state": state, "created_at": "2026-12-02T09:30:00Z"}])
            self.assertEqual(self.why(), "he has reviewed it, so the merge is his", state)
        self.requests = ([], set(), [{"user": "github-actions[bot]", "assoc": "NONE", "state": "COMMENTED"},
                                     {"user": "someone-else", "assoc": "NONE", "state": "CHANGES_REQUESTED"}])
        self.assertEqual(self.why(), "")
    def test_it_is_read_again_by_itself_as_the_last_thing(self):
        # The list does not say whether one merges cleanly: only a look at that one does.
        self.assertEqual(merge.as_it_is_now(pull()), "")
        with mock.patch.object(merge.time, "sleep") as waited:
            with mock.patch.dict(self.now, {"mergeable": "UNKNOWN"}):
                self.assertIn("does not say it merges cleanly (unknown)", merge.as_it_is_now(pull()))
        waited.assert_called_once()
        for change, why in (({"mergeable": "CONFLICTING"}, "does not say it merges cleanly (conflicting)"),
                            ({"headRefOid": "c" * 40}, "its head moved while it was read"),
                            ({"state": "MERGED"}, "no longer an open pull request into main that is ready"),
                            ({"isDraft": True}, "no longer an open pull request into main that is ready"),
                            ({"baseRefName": "other"}, "no longer an open pull request into main that is ready")):
            with mock.patch.dict(self.now, change):
                self.assertIn(why, merge.as_it_is_now(pull()), change)
                # And then it is not merged, though everything else was in order.
                self.assertEqual(self.why(), "")
                self.assertEqual(merge.main(["merge"]), 0)
                self.assertEqual(self.wrote, [])
                self.assertIn(why, self.looked()["pulls"]["671"]["why"])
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
        self.as_posted = True
        # One posted before the bar told him that his merge files everything on it.
        self.listed([{"title": "T", "body": "B", "old": True}])
        self.assertIn("was posted before the bar: your merge decides what starts", self.why())
        # Under wide his merge would file the housekeeping too.
        self.listed([{"title": "T", "body": "B", "kind": "housekeeping"}])
        self.assertEqual(merge.why_not(pull(), set(), None, "wide"), "merging it would start 1 follow-up: your merge accepts those")
        self.assertEqual(merge.why_not(pull(), set(), None, "narrow"), "")
        # The session's list could not be taken at all: it may have held what is left of the issue.
        (self.dir / "state" / "next" / "671.json").unlink()
        (self.dir / "state" / "next" / "671.unread").touch()
        self.assertEqual(self.why(), "its list of what is next could not be taken")

    def looked(self):
        return json.loads((self.dir / "state" / "merge-looked.json").read_text(encoding="utf-8"))

    def test_nothing_is_merged_unless_main_is_green_or_when_turned_off(self):
        for state in ("MAIN CI: red at bbbbbbbb: Test (Api.Tests)", "MAIN CI: running at bbbbbbbb", "MAIN CI: unknown (HTTP 502)"):
            self.main_ci = state
            self.assertEqual(merge.main(["merge"]), 0)
            self.assertEqual(self.wrote, [])
            # Why it waits is kept for the status issue.
            self.assertIn("`main`'s own checks are not green", self.looked()["pulls"]["671"]["why"])
        self.main_ci = "MAIN CI: green at bbbbbbbb (14 checks)"
        with mock.patch.dict(merge.os.environ, {"FEEDBACK_AUTO_MERGE": "off"}):
            self.assertEqual(merge.main(["merge"]), 0)
        self.assertEqual(self.wrote, [])
        self.assertIn("turned off", self.looked()["pulls"]["671"]["why"])
        with mock.patch("builtins.print"):
            self.assertEqual(merge.main(["merge"]), 0)
        self.assertEqual(len(self.wrote), 2)

    def test_one_at_a_look_and_ready_changes_nothing(self):
        self.pulls = [pull(n) for n in range(671, 677)]
        (self.dir / "state" / "verdicts.json").write_text(json.dumps(
            {str(n): {"head": HEAD, "proof": "verified", "diff": "clean"} for n in range(671, 677)}), encoding="utf-8")
        with mock.patch("builtins.print") as printed:
            self.assertEqual(merge.main(["ready"]), 0)
        self.assertEqual([call[0] for call in printed.call_args_list][:2], [(671, "yes"), (672, "yes")])
        self.assertEqual(self.wrote, [])
        with mock.patch("builtins.print"):
            self.assertEqual(merge.main(["merge"]), 0)
        # One: the next is tried against a main that holds this one and has passed with it.
        self.assertEqual([args[2] for args, _ in self.wrote if args[:2] == ("pr", "merge")], ["671"])
        self.assertEqual(self.looked()["pulls"]["672"], {"head": HEAD, "why": "another was merged first; it is next"})
        self.assertNotIn("671", self.looked()["pulls"])

    def test_a_merge_github_refuses_is_said_and_stays_his(self):
        self.merge_fails = True
        self.assertEqual(merge.main(["merge"]), 3)
        self.assertEqual(self.wrote, [])
        self.assertEqual((self.dir / "state" / "auto-merged").read_text(encoding="utf-8"), "")
        self.assertEqual(self.looked()["pulls"]["671"]["why"], "GitHub refused the merge")

    def test_a_merge_that_went_through_without_an_answer_stays_the_checks_own(self):
        # gh timed out, and GitHub had merged: its list must still never file by itself.
        self.merge_fails = "after merging"
        self.assertEqual(merge.main(["merge"]), 3)
        self.assertEqual((self.dir / "state" / "auto-merged").read_text(encoding="utf-8"), "671\n")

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
        self.assertIn("it could not be read", self.looked()["pulls"]["671"]["why"])


if __name__ == "__main__":
    unittest.main()


class EvidenceGateTests(unittest.TestCase):
    """A pull request that changes UI is merged by itself only when it shows the change."""

    SHOT = ("![x](https://raw.githubusercontent.com/davidortinau/SentenceStudio/" + "b" * 40
            + "/issue-7/20261203T000000Z-x.jpg)")

    def test_ui_change_without_evidence_waits(self):
        files = [{"filename": "src/SentenceStudio.UI/Pages/Index.razor", "status": "modified"}]
        with mock.patch.object(merge.pr, "gh_lines", return_value=[{"body": "## Summary\nx\n"}]):
            self.assertIn("Evidence", merge.evidence_says(7, files))

    def test_ui_change_with_a_screenshot_passes(self):
        files = [{"filename": "src/SentenceStudio.UI/Pages/Index.razor", "status": "modified"}]
        with mock.patch.object(merge.pr, "gh_lines", return_value=[{"body": f"## Evidence\n{self.SHOT}\n"}]):
            self.assertEqual(merge.evidence_says(7, files), "")

    def test_no_ui_change_does_not_read_the_description(self):
        files = [{"filename": "src/SentenceStudio.Shared/Services/X.cs", "status": "modified"}]
        with mock.patch.object(merge.pr, "gh_lines", side_effect=AssertionError("read")):
            self.assertEqual(merge.evidence_says(7, files), "")
