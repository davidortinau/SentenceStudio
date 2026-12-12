#!/usr/bin/env python3
"""Which model works a fix session, and what the check does when the account's usage limit is
reached (2026-12-03): scripts/admin-feedback-usage.py `limit`, and the steps of
scripts/admin-feedback-check.sh that choose the model and read the limit, taken out of the
script and run with a stand-in for gh.

Run: python3 -I scripts/tests/test_admin_feedback_models.py
"""

import importlib.util
import os
import subprocess
import tempfile
import time
import unittest
from datetime import datetime, timezone
from pathlib import Path

SCRIPTS = Path(__file__).resolve().parents[1]
CHECK = SCRIPTS / "admin-feedback-check.sh"
USAGE = SCRIPTS / "admin-feedback-usage.py"
spec = importlib.util.spec_from_file_location("admin_feedback_usage", USAGE)
usage = importlib.util.module_from_spec(spec)
spec.loader.exec_module(usage)

SEEN = "You've hit your Fable limit · resets Dec 4 at 3am (America/Chicago). Switch to another model to continue."
SEEN_SAME_DAY = "You've hit your Fable limit · resets 3am (America/Chicago). Switch to another model to continue."

GH = """#!/bin/bash
# A stand-in for gh: an issue's labels, or no answer.
[ -f "$STUB/unreachable" ] && exit 1
cat "$STUB/labels"
"""


def utc(text):
    return int(datetime.fromisoformat(text).replace(tzinfo=timezone.utc).timestamp())


class LimitResetTests(unittest.TestCase):
    def test_other_ways_of_naming_the_reset_are_read(self):
        now = self.NOW
        self.assertEqual(usage.limit_reset("You've hit your limit \u00b7 resets December 4 at 3am (America/Chicago)", now),
                         utc("2026-12-04T09:05:00"))
        self.assertEqual(usage.limit_reset("You've hit your limit \u00b7 resets 9pm (UTC)", now), utc("2026-12-03T21:05:00"))
        self.assertEqual(usage.limit_reset("You've hit your limit \u00b7 resets in 5 hours", now),
                         int(now.timestamp()) + 5 * 3600 + 300)
        self.assertEqual(usage.limit_reset("You've hit your limit \u00b7 resets in 2h 30m", now),
                         int(now.timestamp()) + 9000 + 300)
        self.assertEqual(usage.limit_reset("You've hit your limit \u00b7 resets at 3am (America/Chicago)", now),
                         utc("2026-12-04T09:05:00"))
        self.assertEqual(usage.limit_reset("You've hit your limit \u00b7 resets tomorrow at 9am (America/Chicago)", now),
                         utc("2026-12-04T15:05:00"))
        self.assertEqual(usage.limit_reset("Claude usage limit reached. Your limit will reset at 3pm (America/Chicago).", now),
                         utc("2026-12-03T21:05:00"))
        self.assertEqual(usage.limit_reset("5-hour limit reached \u2219 resets 2pm (America/Chicago)", now),
                         utc("2026-12-03T20:05:00"))

    def test_a_reset_that_has_just_passed_is_five_minutes_on_not_a_day_or_a_year(self):
        just_after = datetime(2026, 12, 4, 9, 0, 20, tzinfo=timezone.utc)  # 3:00:20 AM CST
        self.assertEqual(usage.limit_reset(SEEN, just_after), int(just_after.timestamp()) + 300)
        self.assertEqual(usage.limit_reset(SEEN_SAME_DAY, just_after), int(just_after.timestamp()) + 300)

    NOW = datetime(2026, 12, 3, 14, 0, tzinfo=timezone.utc)  # 8:00 AM CST

    def test_the_replies_seen_reset_five_minutes_after_3_am_central(self):
        self.assertEqual(usage.limit_reset(SEEN, self.NOW), utc("2026-12-04T09:05:00"))
        self.assertEqual(usage.limit_reset(SEEN_SAME_DAY, self.NOW), utc("2026-12-04T09:05:00"))

    def test_a_reset_later_the_same_day_is_today(self):
        line = "You've hit your Opus limit · resets 4:30pm (America/Chicago)."
        self.assertEqual(usage.limit_reset(line, self.NOW), utc("2026-12-03T22:35:00"))

    def test_a_limit_with_no_time_waits_an_hour_and_work_is_no_limit(self):
        self.assertEqual(usage.limit_reset("You've hit your limit.", self.NOW), int(self.NOW.timestamp()) + 3600)
        self.assertIsNone(usage.limit_reset("RESULT: pr https://github.com/a/b/pull/1", self.NOW))
        self.assertIsNone(usage.limit_reset("RESULT: stuck: the rate limit test fails", self.NOW))
        self.assertIsNone(usage.limit_reset("RESULT: failed: usage limit reached in the API test", self.NOW))

    def test_a_reset_read_as_far_off_is_held_to_a_week(self):
        line = "You've hit your limit · resets Dec 2 at 3am (America/Chicago)."
        self.assertEqual(usage.limit_reset(line, self.NOW), int(self.NOW.timestamp()) + 7 * 86400)

    def test_the_command_exits_0_only_for_a_limit(self):
        with tempfile.TemporaryDirectory() as folder:
            reply = Path(folder) / "reply.md"
            reply.write_text(SEEN + "\n", encoding="utf-8")
            said = subprocess.run(["python3", "-I", str(USAGE), "limit", str(reply)], capture_output=True, text=True)
            self.assertEqual(said.returncode, 0)
            self.assertGreater(int(said.stdout), time.time())
            reply.write_text("RESULT: pr https://github.com/a/b/pull/1\n", encoding="utf-8")
            said = subprocess.run(["python3", "-I", str(USAGE), "limit", str(reply)], capture_output=True, text=True)
            self.assertEqual(said.returncode, 1)
            said = subprocess.run(["python3", "-I", str(USAGE), "limit", str(Path(folder) / "none")], capture_output=True)
            self.assertEqual(said.returncode, 1)


class ChooseModelTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name).resolve()
        (self.root / "bin").mkdir()
        gh = self.root / "bin" / "gh"
        gh.write_text(GH, encoding="utf-8")
        gh.chmod(0o755)
        self.text = CHECK.read_text(encoding="utf-8")

    def step(self, starts_with, ends_with="\n}\n"):
        start = self.text.index(starts_with)
        return self.text[start:self.text.index(ends_with, start) + len(ends_with)]

    def run_step(self, commands, labels="", setting=""):
        (self.root / "labels").write_text(labels + "\n", encoding="utf-8")
        harness = f"""set -uo pipefail
export STUB={self.root} PATH={self.root}/bin:/usr/bin:/bin {setting}
REPO=someone/app ROOT={SCRIPTS.parent} OUT={self.root} FEEDBACK_TZ=America/Chicago
{self.step('FIX_MODEL_STRONG=', "FIX_EFFORT=high" + chr(10))}
{self.step('MODEL_LIMITS=')}
{self.step('moment() {')}
{self.step('FIX_HELD=""')}
{self.step('MODEL_NOTE=""')}
{self.step('LIMIT_LINE=""')}
{commands}
"""
        return subprocess.run(["/bin/bash", "-c", harness], capture_output=True, text=True, timeout=60)

    def model(self, labels, *args, setting=""):
        said = self.run_step(f'choose_model 7 {" ".join(args)}; echo "$FIX_MODEL"', labels, setting)
        self.assertEqual(said.returncode, 0, said.stderr)
        return said.stdout.strip()

    def test_follow_ups_get_the_plainer_model_unless_broken_or_safety(self):
        self.assertEqual(self.model("feedback-follow-up follow-up:learner"), "claude-sonnet-5-5")
        self.assertEqual(self.model("feedback-follow-up follow-up:housekeeping"), "claude-sonnet-5-5")
        self.assertEqual(self.model("feedback-attempted feedback-follow-up"), "claude-sonnet-5-5")
        self.assertEqual(self.model("feedback-follow-up follow-up:broken"), "claude-opus-5-5")
        self.assertEqual(self.model("feedback-follow-up follow-up:safety"), "claude-opus-5-5")

    def test_what_a_learner_or_the_captain_filed_gets_the_stronger_model(self):
        self.assertEqual(self.model("bug feedback-check"), "claude-opus-5-5")
        self.assertEqual(self.model(""), "claude-opus-5-5")

    def test_the_reviewers_findings_get_the_plainer_model_whatever_the_issue(self):
        self.assertEqual(self.model("bug feedback-check", "plain"), "claude-sonnet-5-5")

    def limit(self, model, seconds):
        (self.root / "state" / "model-limits").mkdir(parents=True, exist_ok=True)
        (self.root / "state" / "model-limits" / model).write_text(f"{int(time.time()) + seconds}\n", encoding="utf-8")

    def test_a_model_at_its_limit_hands_the_session_to_the_other(self):
        self.limit("claude-opus-5-5", 3600)
        said = self.run_step('choose_model 7 && echo "$FIX_MODEL|$MODEL_NOTE"', "bug")
        model, note = said.stdout.strip().split("|", 1)
        self.assertEqual(model, "claude-sonnet-5-5")
        self.assertIn("claude-opus-5-5 has reached its usage limit", note)
        self.assertEqual(self.model("feedback-follow-up"), "claude-sonnet-5-5")

    def test_a_limit_that_has_passed_is_no_limit(self):
        self.limit("claude-opus-5-5", -1)
        self.assertEqual(self.model("bug"), "claude-opus-5-5")

    def test_both_at_their_limits_start_nothing_and_name_the_earlier_reset(self):
        self.limit("claude-opus-5-5", 7200)
        self.limit("claude-sonnet-5-5", 3600)
        said = self.run_step('choose_model 7 || echo "none: $FIX_HELD"', "bug")
        self.assertTrue(said.stdout.startswith("none: the usage limit of claude-opus-5-5 (until "), said.stdout)
        self.assertIn(" and claude-sonnet-5-5 (until ", said.stdout)
        said = self.run_step('fix_model_free || echo held', setting="FEEDBACK_FIX_MODEL=claude-haiku-5-5")
        self.assertEqual(said.stdout.strip(), "")
        said = self.run_step('FEEDBACK_FIX_MODEL=claude-opus-5-5; fix_model_free || echo "$FIX_HELD"')
        self.assertNotIn("sonnet", said.stdout)
        self.assertIn("claude-opus-5-5", said.stdout)

    def test_his_revise_and_unread_labels_get_the_stronger_model(self):
        self.assertEqual(self.model("feedback-follow-up follow-up:learner", "strong"), "claude-opus-5-5")
        (self.root / "unreachable").write_text("", encoding="utf-8")
        self.assertEqual(self.model("feedback-follow-up"), "claude-opus-5-5")

    def test_one_setting_puts_every_session_on_one_model(self):
        self.assertEqual(self.model("bug", setting="FEEDBACK_FIX_MODEL=claude-fable-5-2"), "claude-fable-5-2")
        self.assertEqual(self.model("feedback-follow-up", setting="FEEDBACK_FIX_MODEL_PLAIN=claude-haiku-5-5"),
                         "claude-haiku-5-5")

    def test_hit_limit_marks_the_model_only_when_the_session_did_nothing(self):
        reply, record = self.root / "reply.md", self.root / "record.json"
        reply.write_text(SEEN + "\n", encoding="utf-8")
        record.write_text('{"tool_calls": 0, "turns": 1}', encoding="utf-8")
        said = self.run_step(f'FIX_MODEL=claude-opus-5-5; hit_limit {reply} {record} && echo "$LIMIT_LINE"')
        self.assertTrue(said.stdout.startswith("You've hit your Fable limit"), said.stderr)
        until = int((self.root / "state" / "model-limits" / "claude-opus-5-5").read_text())
        self.assertGreater(until, time.time())

    def test_a_session_that_worked_and_then_hit_the_limit_is_handled_as_any_other(self):
        reply, record = self.root / "reply.md", self.root / "record.json"
        reply.write_text(SEEN + "\n", encoding="utf-8")
        record.write_text('{"tool_calls": 41, "turns": 30}', encoding="utf-8")
        said = self.run_step(f'FIX_MODEL=claude-opus-5-5; hit_limit {reply} {record} || echo "worked"')
        self.assertEqual(said.stdout.strip(), "worked")
        self.assertFalse((self.root / "state" / "model-limits" / "claude-opus-5-5").exists())
        reply.write_text("RESULT: diagnosed\n", encoding="utf-8")
        record.write_text('{"tool_calls": 0}', encoding="utf-8")
        said = self.run_step(f'FIX_MODEL=claude-opus-5-5; hit_limit {reply} {record} || echo "no limit"')
        self.assertEqual(said.stdout.strip(), "no limit")


class LimitPathTests(unittest.TestCase):
    """The order of the steps in the two stages: a limit returns before an issue is marked
    worked or a request is answered."""

    def setUp(self):
        self.text = CHECK.read_text(encoding="utf-8")

    def stage(self, name):
        start = self.text.index(f"\n{name}() {{")
        return self.text[start:self.text.index("\n}\n", start)]

    def test_an_issue_is_not_marked_worked_when_the_limit_was_reached(self):
        stage = self.stage("fix_stage")
        limit = stage.index("if hit_limit")
        # The model is chosen before anything is spent: with both at their limits, nothing is.
        self.assertLess(stage.index('choose_model "$issue"'), stage.index("session_ready"))
        self.assertIn('"fix limit"', stage[limit:])
        self.assertLess(limit, stage.index("--add-label feedback-attempted >/dev/null 2>&1 || true"))
        self.assertIn("return", stage[limit:stage.index("\n  fi\n", limit)])

    def test_a_request_goes_back_to_waiting_when_the_limit_was_reached(self):
        stage = self.stage("follow_up_stage")
        limit = stage.index("if hit_limit")
        block = stage[limit:stage.index("\n  fi\n", limit)]
        self.assertLess(limit, stage.index("answer_requests"))
        self.assertLess(stage.index("choose_model"), stage.index('>> "$HANDLED"'))
        self.assertIn('mv "$HANDLED.tmp" "$HANDLED"', block)
        self.assertIn("ready_again", block)
        self.assertIn("return 0", block)

    def test_the_handled_list_loses_only_this_passes_ids(self):
        with tempfile.TemporaryDirectory() as folder:
            handled = Path(folder) / "handled"
            handled.write_text("11\n12\n13\n5:12,13\n", encoding="utf-8")
            block = self.stage("follow_up_stage")
            start = block.index("    local drop=(")
            end = 'mv "$HANDLED.tmp" "$HANDLED"'
            lines = block[start:block.index(end, start) + len(end)]
            subprocess.run(["/bin/bash", "-c", f'HANDLED={handled} pr=5 ids=12,13\nf() {{\n{lines}\n}}\nf'], check=True)
            self.assertEqual(handled.read_text(encoding="utf-8"), "11\n")

    def test_with_both_at_their_limits_only_fix_work_is_held(self):
        gate = self.stage("pass_gate")
        self.assertIn("elif ! fix_model_free; then", gate)
        self.assertNotIn("loop-paused", self.stage("finish"))
        self.assertIn("${FIX_HELD:-the daily cap", self.stage("fix_stage"))


if __name__ == "__main__":
    unittest.main()
