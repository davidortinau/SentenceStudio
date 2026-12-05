"""scripts/checkout-currency-hint.sh: when a checkout says its rules are behind main, and how."""
import json
import os
import pathlib
import re
import subprocess
import tempfile
import time
import unittest

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
SCRIPT = ROOT / "scripts" / "checkout-currency-hint.sh"
RUNNER = ROOT / "scripts" / "admin-feedback-check.sh"

# The developer's own git settings (signing, hooks, templates) and a session's variables stay out.
ENV = {k: v for k, v in os.environ.items() if not k.startswith(("GIT_", "CLAUDE_", "SSTUDIO_"))}
ENV.update(GIT_CONFIG_GLOBAL=os.devnull, GIT_CONFIG_NOSYSTEM="1",
           GIT_AUTHOR_NAME="t", GIT_AUTHOR_EMAIL="t@example.invalid",
           GIT_COMMITTER_NAME="t", GIT_COMMITTER_EMAIL="t@example.invalid")
DAY = 86400


def git(where, *args):
    done = subprocess.run(["git", "-C", str(where), *args], env=ENV, check=True, capture_output=True, text=True)
    return done.stdout.strip()


class CheckoutTests(unittest.TestCase):
    """`upstream` stands for GitHub and `here` for a checkout of it."""

    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.base = pathlib.Path(tmp.name)
        self.upstream = self.base / "upstream"
        self.upstream.mkdir()
        git(self.upstream, "init", "-q", "-b", "main")
        self.commit(self.upstream, {"AGENTS.md": "rules 1\n", "src/app.cs": "code 1\n"})
        self.here = self.base / "here"
        git(self.base, "clone", "-q", str(self.upstream), str(self.here))

    def commit(self, where, files):
        for name, text in files.items():
            path = where / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(text, encoding="utf-8")
        git(where, "add", "-A")
        git(where, "commit", "-q", "-m", "change")

    def main_gets(self, files):
        """A change lands on main and this checkout fetches it."""
        self.commit(self.upstream, files)
        git(self.here, "fetch", "-q", "origin")

    def fetch_head(self, where):
        return pathlib.Path(git(where, "rev-parse", "--path-format=absolute", "--git-path", "FETCH_HEAD"))

    def aged(self, days, *paths):
        """Dates the given files, or every sign of a fetch of main there is, `days` back."""
        common = pathlib.Path(git(self.here, "rev-parse", "--path-format=absolute", "--git-common-dir"))
        signs = [common / "FETCH_HEAD", *common.glob("worktrees/*/FETCH_HEAD"),
                 common / "logs/refs/remotes/origin/main", common / "logs/refs/remotes/origin/HEAD"]
        at = time.time() - days * DAY - 60
        for path in paths or [sign for sign in signs if sign.exists()]:
            os.utime(path, (at, at))

    def says(self, *args, where=None, **env):
        done = subprocess.run([str(SCRIPT), *args, str(where or self.here)], env={**ENV, **env},
                              capture_output=True, text=True)
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertEqual(done.stderr, "")
        return done.stdout.strip()

    def test_a_current_checkout_says_nothing(self):
        self.assertEqual(self.says(), "")
        self.assertEqual(self.says("--hook"), "")

    def test_main_changing_only_code_says_nothing(self):
        self.main_gets({"src/app.cs": "code 2\n"})
        self.assertEqual(self.says(), "")

    def test_main_changing_one_rule_file_is_said(self):
        self.main_gets({"AGENTS.md": "rules 2\n"})
        self.assertEqual(self.says(), "This checkout's rules are behind main: 1 rule file changed on "
                                      "origin/main since it was updated (AGENTS.md).")

    def test_every_kind_of_rule_file_counts_and_is_named(self):
        self.main_gets({"src/AGENTS.md": "a\n", "CLAUDE.md": "b\n", ".claude/skills/x/SKILL.md": "c\n",
                        ".mcp.json": "{}\n", ".squad/skills/y/SKILL.md": "d\n", "docs/notes.md": "e\n"})
        said = self.says()
        self.assertIn("5 rule files changed", said)
        self.assertIn("(AGENTS.md, CLAUDE.md, .claude/, .mcp.json, .squad/skills/)", said)

    def test_a_branch_with_its_own_rule_change_is_not_behind(self):
        git(self.here, "switch", "-q", "-c", "work")
        self.commit(self.here, {"AGENTS.md": "rules of the branch\n"})
        self.main_gets({"src/app.cs": "code 2\n"})
        self.assertEqual(self.says(), "")

    def test_a_branch_main_took_with_the_same_content_is_not_behind(self):
        git(self.here, "switch", "-q", "-c", "work")
        self.commit(self.here, {"AGENTS.md": "rules 2\n"})
        self.main_gets({"AGENTS.md": "rules 2\n"})
        self.assertEqual(self.says(), "")

    def test_a_branch_is_behind_on_what_main_changed_and_not_on_its_own_change(self):
        git(self.here, "switch", "-q", "-c", "work")
        self.commit(self.here, {"AGENTS.md": "rules of the branch\n"})
        self.main_gets({".mcp.json": "{}\n"})
        self.assertIn("1 rule file changed on origin/main since it was updated (.mcp.json).", self.says())

    def test_a_fetch_a_day_old_or_more_is_said(self):
        git(self.here, "fetch", "-q", "origin")
        self.assertEqual(self.says(), "")
        self.aged(1)
        self.assertEqual(self.says(), "No fetch of origin/main is recorded here for 1 day, so a checkout "
                                      "behind main may not show.")
        self.aged(3)
        self.assertIn("recorded here for 3 days", self.says())

    def test_a_clone_that_never_fetched_is_measured_from_the_day_it_was_made(self):
        self.assertFalse(self.fetch_head(self.here).exists())
        self.assertEqual(self.says(), "")
        self.aged(21)
        self.assertIn("recorded here for 21 days", self.says())

    def test_a_fetch_of_another_branch_alone_does_not_count(self):
        git(self.upstream, "branch", "other")
        git(self.here, "fetch", "-q", "origin")
        self.aged(3)
        git(self.here, "fetch", "-q", "origin", "refs/heads/other")
        self.assertNotIn("'main'", self.fetch_head(self.here).read_text(encoding="utf-8"))
        self.assertIn("recorded here for 3 days", self.says())

    def test_main_moving_counts_after_another_fetch_rewrote_the_record(self):
        git(self.upstream, "branch", "other")
        self.aged(5)
        self.main_gets({"src/app.cs": "code 2\n"})
        git(self.here, "fetch", "-q", "origin", "refs/heads/other")
        self.assertEqual(self.says(), "")

    def test_a_fetch_in_any_worktree_counts_for_all_of_them(self):
        side = self.base / "side"
        git(self.here, "worktree", "add", "-q", "-b", "side", str(side))
        self.aged(5)
        git(side, "fetch", "-q", "origin")
        self.assertEqual(self.says(where=side), "")
        self.assertEqual(self.says(), "")
        self.aged(3, self.fetch_head(side))
        self.assertIn("recorded here for 3 days", self.says(where=side))
        self.assertIn("recorded here for 3 days", self.says())

    def test_both_findings_are_said_together(self):
        self.main_gets({"AGENTS.md": "rules 2\n"})
        self.aged(2)
        said = self.says()
        self.assertIn("1 rule file changed", said)
        self.assertIn("recorded here for 2 days", said)
        self.assertEqual(len(said.splitlines()), 1)

    def test_the_skip_variable_silences_it(self):
        self.main_gets({"AGENTS.md": "rules 2\n"})
        self.assertEqual(self.says(SSTUDIO_SKIP_CHECKOUT_HINT="1"), "")
        self.assertEqual(self.says("--hook", SSTUDIO_SKIP_CHECKOUT_HINT="1"), "")

    def test_it_says_nothing_where_it_cannot_tell(self):
        self.assertEqual(self.says(where=self.base), "", "not a repository")
        self.assertEqual(self.says(where=self.upstream), "", "no origin/main")
        self.assertEqual(self.says(where=self.base / "missing"), "", "no such folder")

    def test_the_hook_form_is_json_for_the_user_and_the_session(self):
        self.main_gets({"AGENTS.md": "rules 2\n"})
        out = json.loads(self.says("--hook"))
        self.assertEqual(out["systemMessage"], self.says())
        self.assertEqual(out["hookSpecificOutput"]["hookEventName"], "SessionStart")
        context = out["hookSpecificOutput"]["additionalContext"]
        self.assertTrue(context.startswith(out["systemMessage"]))
        self.assertIn("as they are on origin/main", context)
        self.assertIn("Do not switch or merge this checkout unless the Captain asks", context)

    def test_a_file_name_never_reaches_the_json(self):
        self.main_gets({'.claude/skills/a"b\\c/SKILL.md': "x\n"})
        out = json.loads(self.says("--hook"))
        self.assertIn("1 rule file changed", out["systemMessage"])
        self.assertIn("(.claude/)", out["systemMessage"])


def rule_files(path):
    block = re.search(r"^RULE_FILES=\((.*?)\)$", path.read_text(encoding="utf-8"), re.S | re.M).group(1)
    return re.findall(r"'([^']+)'", block)


class WiringTests(unittest.TestCase):
    def test_the_rule_files_are_the_ones_the_feedback_runner_guards(self):
        self.assertEqual(len(rule_files(SCRIPT)), 6)
        self.assertEqual(rule_files(SCRIPT), rule_files(RUNNER))

    def test_a_claude_session_runs_it_when_it_starts_and_not_when_it_compacts(self):
        settings = json.loads((ROOT / ".claude" / "settings.json").read_text(encoding="utf-8"))
        groups = [group for group in settings["hooks"]["SessionStart"]
                  if any("scripts/checkout-currency-hint.sh --hook" in hook.get("command", "") for hook in group["hooks"])]
        self.assertEqual(len(groups), 1)
        # Compaction comes in the middle of a task, where the same warning again is an interruption.
        self.assertEqual(groups[0]["matcher"].split("|"), ["startup", "resume", "clear"])
        self.assertTrue(os.access(SCRIPT, os.X_OK))


if __name__ == "__main__":
    unittest.main()
