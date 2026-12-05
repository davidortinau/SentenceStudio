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
# Logs as files: aged() below rewrites the times in them.
ENV = {k: v for k, v in os.environ.items() if not k.startswith(("GIT_", "CLAUDE_", "SSTUDIO_"))}
ENV.update(GIT_CONFIG_GLOBAL=os.devnull, GIT_CONFIG_NOSYSTEM="1", GIT_DEFAULT_REF_FORMAT="files",
           GIT_AUTHOR_NAME="t", GIT_AUTHOR_EMAIL="t@example.invalid",
           GIT_COMMITTER_NAME="t", GIT_COMMITTER_EMAIL="t@example.invalid")
DAY = 86400
EVERY_FORM = ((), ("--hook",), ("--remind",), ("--files",))
BEHIND_ON_AGENTS = ("This checkout's rules are behind main: 1 rule file changed on origin/main "
                    "since it was updated (AGENTS.md).")
MOVE_IT = "has such a checkout brought to origin/main before work starts"
LEAVE_IT = "do not switch or merge it unless the Captain asks"
TELL = "Tell the Captain when you next report."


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

    def git_folder(self):
        return pathlib.Path(git(self.here, "rev-parse", "--path-format=absolute", "--git-common-dir"))

    def fetch_head(self, where):
        return pathlib.Path(git(where, "rev-parse", "--path-format=absolute", "--git-path", "FETCH_HEAD"))

    def logs(self):
        return [log for log in (self.git_folder() / "logs/refs/remotes/origin" / name for name in ("main", "HEAD"))
                if log.exists()]

    def aged(self, days, *fetch_heads):
        """Dates the given FETCH_HEADs, or every record of a fetch of main there is, `days` back."""
        at = int(time.time()) - days * DAY - 60
        if not fetch_heads:
            folder = self.git_folder()
            fetch_heads = [path for path in (folder / "FETCH_HEAD", *folder.glob("worktrees/*/FETCH_HEAD")) if path.exists()]
            for log in self.logs():
                entries = log.read_text(encoding="utf-8")
                log.write_text(re.sub(r"> \d+ ([+-]\d{4})\t", rf"> {at} \1\t", entries), encoding="utf-8")
        for path in fetch_heads:
            os.utime(path, (at, at))

    def says(self, *args, where=None, cwd=None, **env):
        """Everything it prints. With `cwd` it is run there and given no folder."""
        folder = [] if cwd else [str(where or self.here)]
        done = subprocess.run([str(SCRIPT), *args, *folder], env={**ENV, **env}, cwd=cwd,
                              capture_output=True, text=True)
        self.assertEqual(done.returncode, 0, done.stderr)
        self.assertEqual(done.stderr, "")
        return done.stdout.strip()

    def finding(self, **how):
        return self.says(**how).partition("\n")[0]

    def advice(self, **how):
        return self.says(**how).partition("\n")[2]

    # What is behind

    def test_a_current_checkout_says_nothing(self):
        for form in EVERY_FORM:
            self.assertEqual(self.says(*form), "", form)

    def test_main_changing_only_code_says_nothing(self):
        self.main_gets({"src/app.cs": "code 2\n"})
        self.assertEqual(self.says(), "")

    def test_main_changing_one_rule_file_is_said(self):
        self.main_gets({"AGENTS.md": "rules 2\n"})
        self.assertEqual(self.finding(), BEHIND_ON_AGENTS)

    def test_every_kind_of_rule_file_counts_and_is_named(self):
        self.main_gets({"src/AGENTS.md": "a\n", "CLAUDE.md": "b\n", ".claude/skills/x/SKILL.md": "c\n",
                        ".mcp.json": "{}\n", ".squad/skills/y/SKILL.md": "d\n", "docs/notes.md": "e\n"})
        said = self.finding()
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
        self.assertIn("1 rule file changed on origin/main since it was updated (.mcp.json).", self.finding())
        self.assertEqual(self.says("--files"), ".mcp.json")

    def test_the_files_form_lists_the_rule_files_behind_and_no_other_file(self):
        self.main_gets({"AGENTS.md": "rules 2\n", ".claude/skills/x/SKILL.md": "c\n", "src/app.cs": "code 2\n"})
        self.assertEqual(self.says("--files").splitlines(), [".claude/skills/x/SKILL.md", "AGENTS.md"])

    def test_rule_files_brought_up_to_date_without_a_commit_are_not_behind(self):
        self.main_gets({"AGENTS.md": "rules 2\n"})
        self.assertEqual(self.finding(), BEHIND_ON_AGENTS)
        git(self.here, "checkout", "origin/main", "--", "AGENTS.md")
        self.assertEqual(self.says(), "")

    def test_it_says_the_same_from_a_folder_inside_the_checkout(self):
        self.main_gets({"AGENTS.md": "rules 2\n"})
        inside = self.here / "src"
        for form in EVERY_FORM:
            whole = self.says(*form)
            self.assertNotEqual(whole, "", form)
            self.assertEqual(self.says(*form, where=inside), whole, form)
            self.assertEqual(self.says(*form, cwd=inside), whole, form)

    def test_a_checkout_without_history_in_common_says_which_rule_files_differ(self):
        shallow = self.base / "shallow"
        git(self.base, "clone", "-q", "--depth", "1", self.upstream.as_uri(), str(shallow))
        self.commit(self.upstream, {"AGENTS.md": "rules 2\n", "src/app.cs": "code 2\n"})
        git(shallow, "fetch", "-q", "--depth", "1", "origin")
        self.assertEqual(self.finding(where=shallow),
                         "This checkout shares no history with origin/main, so which of its rules are behind "
                         "cannot be told. Rule files that differ from origin/main: 1 (AGENTS.md).")
        self.assertEqual(self.says("--files", where=shallow), "AGENTS.md")
        self.assertIn(f"What this checkout holds that main does not cannot be told either, so {LEAVE_IT}",
                      self.advice(where=shallow))

    # What a session is told to do

    def test_a_checkout_with_nothing_to_merge_is_to_be_brought_to_main(self):
        self.main_gets({"AGENTS.md": "rules 2\n"})
        told = self.advice()
        self.assertTrue(told.startswith("For a session: Nothing in this checkout is waiting to merge"), told)
        self.assertIn(MOVE_IT, told)
        self.assertIn("unless the Captain's request is about this older commit", told)
        self.assertNotIn(LEAVE_IT, told)

    def test_a_checkout_with_a_commit_main_does_not_have_is_left_where_it_is(self):
        git(self.here, "switch", "-q", "-c", "work")
        self.commit(self.here, {"src/app.cs": "code of the branch\n"})
        self.main_gets({"AGENTS.md": "rules 2\n"})
        told = self.advice()
        self.assertTrue(told.startswith(f"For a session: {TELL}"), told)
        self.assertIn("read those files as they are on origin/main", told)
        self.assertIn("scripts/checkout-currency-hint.sh --files lists them", told)
        self.assertIn(f"This checkout holds work that is not on main, so {LEAVE_IT}", told)
        self.assertNotIn(MOVE_IT, told)

    def test_a_checkout_with_a_change_not_committed_is_left_where_it_is(self):
        self.main_gets({"AGENTS.md": "rules 2\n"})
        (self.here / "src/app.cs").write_text("code in progress\n", encoding="utf-8")
        told = self.advice()
        self.assertIn(LEAVE_IT, told)
        self.assertNotIn(MOVE_IT, told)

    def test_it_changes_nothing_in_the_checkout(self):
        self.main_gets({".mcp.json": "{}\n"})
        git(self.here, "merge", "-q", "--ff-only", "origin/main")
        self.main_gets({"AGENTS.md": "rules 2\n"})
        # A file whose date changed and whose content did not is what git diff and git status
        # rewrite the index for: a rule file that is as on main, and a file of code.
        for name in (".mcp.json", "src/app.cs"):
            os.utime(self.here / name, (1_000_000_000, 1_000_000_000))
        index = self.git_folder() / "index"
        before = index.read_bytes()
        for form in EVERY_FORM:
            self.assertNotEqual(self.says(*form), "", form)
        self.assertEqual(index.read_bytes(), before)
        self.assertEqual(git(self.here, "status", "--porcelain"), "")

    # When main was last fetched

    def test_a_fetch_a_day_old_or_more_is_said(self):
        git(self.here, "fetch", "-q", "origin")
        self.assertEqual(self.says(), "")
        self.aged(1)
        self.assertEqual(self.finding(), "No fetch of origin/main is recorded here for 1 day, so a checkout "
                                         "behind main may not show.")
        self.assertTrue(self.advice().startswith("For a session: Run git fetch origin, then "
                                                 "scripts/checkout-currency-hint.sh again"))
        self.aged(3)
        self.assertIn("recorded here for 3 days", self.finding())

    def test_a_clone_that_never_fetched_is_measured_from_the_day_it_was_made(self):
        self.assertFalse(self.fetch_head(self.here).exists())
        self.assertEqual(self.says(), "")
        self.aged(21)
        self.assertIn("recorded here for 21 days", self.finding())

    def test_a_fetch_of_another_branch_alone_does_not_count(self):
        git(self.upstream, "branch", "other")
        git(self.here, "fetch", "-q", "origin")
        self.aged(3)
        git(self.here, "fetch", "-q", "origin", "refs/heads/other")
        self.assertNotIn("'main'", self.fetch_head(self.here).read_text(encoding="utf-8"))
        self.assertIn("recorded here for 3 days", self.finding())
        # It also erased the record of the fetch of main before it, which the session is told.
        self.assertIn("A fetch of one other branch erases git's record of an earlier fetch of main", self.advice())

    def test_a_fetch_of_another_remote_that_has_a_main_does_not_count(self):
        other = self.base / "other"
        other.mkdir()
        git(other, "init", "-q", "-b", "main")
        self.commit(other, {"readme.md": "another repository\n"})
        git(self.here, "remote", "add", "bridge", str(other))
        self.aged(5)
        git(self.here, "fetch", "-q", "bridge")
        self.assertIn("branch 'main' of ", self.fetch_head(self.here).read_text(encoding="utf-8"))
        self.assertIn("recorded here for 5 days", self.finding())

    def test_origin_is_known_by_its_address_however_it_is_written(self):
        head = git(self.here, "rev-parse", "origin/main")
        local = str(self.upstream)
        for origin, written, counts in (
                ("git@github.com:o/r.git", "github.com:o/r", True),
                ("https://someone:secret@example.com/o/r.git/", "https://example.com/o/r", True),
                (f"{local}/.git", f"{local}/", True),
                (f"file://{local}/.git", f"file://{local}/", True),
                ("git@github.com:o/r.git", "github.com:o/another", False),
                ("https://example.com/o/r.git", "https://example.org/o/r", False)):
            with self.subTest(origin=origin, written=written):
                self.aged(5)
                git(self.here, "config", "remote.origin.url", origin)
                self.fetch_head(self.here).write_text(f"{head}\t\tbranch 'main' of {written}\n", encoding="utf-8")
                if counts:
                    self.assertEqual(self.says(), "")
                else:
                    self.assertIn("recorded here for 5 days", self.finding())

    def test_git_tidying_its_logs_does_not_count_as_a_fetch(self):
        self.main_gets({"src/app.cs": "code 2\n"})
        self.aged(5)
        self.assertIn("recorded here for 5 days", self.finding())
        git(self.here, "reflog", "expire", "--all")
        git(self.here, "gc", "-q")
        for log in self.logs():
            os.utime(log, None)
        self.assertEqual(len(self.logs()), 2)
        self.assertIn("recorded here for 5 days", self.finding())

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
        self.assertIn("recorded here for 3 days", self.finding(where=side))
        self.assertIn("recorded here for 3 days", self.finding())

    def test_both_findings_are_said_together_and_the_fetch_comes_first(self):
        self.main_gets({"AGENTS.md": "rules 2\n"})
        self.aged(2)
        said = self.finding()
        self.assertIn("1 rule file changed", said)
        self.assertIn("recorded here for 2 days", said)
        self.assertEqual(len(self.says().splitlines()), 2)
        told = self.advice()
        self.assertTrue(told.startswith("For a session: Run git fetch origin"), told)
        self.assertIn("If the fetch cannot run: Nothing in this checkout is waiting to merge", told)

    # The forms it is said in

    def test_the_skip_variable_silences_it(self):
        self.main_gets({"AGENTS.md": "rules 2\n"})
        for form in EVERY_FORM:
            self.assertEqual(self.says(*form, SSTUDIO_SKIP_CHECKOUT_HINT="1"), "", form)

    def test_it_says_nothing_where_it_cannot_tell(self):
        for form in EVERY_FORM:
            self.assertEqual(self.says(*form, where=self.base), "", "not a repository")
            self.assertEqual(self.says(*form, where=self.upstream), "", "no origin/main")
            self.assertEqual(self.says(*form, where=self.base / "missing"), "", "no such folder")

    def test_the_hook_form_is_json_for_the_user_and_the_session(self):
        git(self.here, "switch", "-q", "-c", "work")
        self.commit(self.here, {"src/app.cs": "code of the branch\n"})
        self.main_gets({"AGENTS.md": "rules 2\n"})
        out = json.loads(self.says("--hook"))
        self.assertEqual(sorted(out), ["hookSpecificOutput", "systemMessage"])
        self.assertEqual(out["systemMessage"], BEHIND_ON_AGENTS)
        self.assertEqual(out["hookSpecificOutput"]["hookEventName"], "SessionStart")
        # The session is told what a person running the script reads.
        self.assertEqual(out["hookSpecificOutput"]["additionalContext"],
                         f"{self.finding()} {self.advice().removeprefix('For a session: ')}")
        self.assertIn(TELL, out["hookSpecificOutput"]["additionalContext"])

    def test_the_reminder_form_is_for_the_session_alone(self):
        git(self.here, "switch", "-q", "-c", "work")
        self.commit(self.here, {"src/app.cs": "code of the branch\n"})
        self.main_gets({"AGENTS.md": "rules 2\n"})
        out = json.loads(self.says("--remind"))
        self.assertEqual(list(out), ["hookSpecificOutput"])
        self.assertEqual(out["hookSpecificOutput"]["hookEventName"], "SessionStart")
        context = out["hookSpecificOutput"]["additionalContext"]
        self.assertTrue(context.startswith(BEHIND_ON_AGENTS))
        self.assertIn("read those files as they are on origin/main", context)
        self.assertIn(LEAVE_IT, context)
        # The Captain was told when the session started.
        self.assertNotIn(TELL, context)
        self.aged(2)
        self.assertNotIn(TELL, json.loads(self.says("--remind"))["hookSpecificOutput"]["additionalContext"])

    def test_a_file_name_never_reaches_the_json(self):
        self.main_gets({'.claude/skills/a"b\\c/SKILL.md': "x\n"})
        for form in ("--hook", "--remind"):
            context = json.loads(self.says(form))["hookSpecificOutput"]["additionalContext"]
            self.assertIn("1 rule file changed", context)
            self.assertIn("(.claude/)", context)
            self.assertNotIn("SKILL.md", context)


def rule_files(path):
    block = re.search(r"^RULE_FILES=\((.*?)\)$", path.read_text(encoding="utf-8"), re.S | re.M).group(1)
    return re.findall(r"'([^']+)'", block)


def kinds(path, function):
    """The names a function gives the kinds of rule file, each with the pattern it is known by."""
    text = path.read_text(encoding="utf-8")
    body = text[text.index(f"\n{function}() {{\n"):]
    body = body[:body.index("\n}\n")]
    named = re.findall(r"grep -qiE '([^']+)' && \w+=\"\$\w+, ([^\"]+)\"", body)
    return named, re.search(r'\|\| \w+=", ([^"]+)"', body).group(1)


class WiringTests(unittest.TestCase):
    def test_the_rule_files_are_the_ones_the_feedback_runner_guards(self):
        self.assertEqual(len(rule_files(SCRIPT)), 6)
        self.assertEqual(rule_files(SCRIPT), rule_files(RUNNER))

    def test_the_kinds_are_named_as_the_feedback_runner_names_them(self):
        named, other = kinds(SCRIPT, "kinds")
        self.assertEqual([name for _, name in named], ["AGENTS.md", "CLAUDE.md", ".claude/", ".mcp.json", ".squad/skills/"])
        self.assertEqual(other, "of another kind")
        self.assertEqual((named, other), kinds(RUNNER, "rules_changed"))

    def test_a_claude_session_runs_it_when_it_starts_and_is_reminded_after_a_compaction(self):
        settings = json.loads((ROOT / ".claude" / "settings.json").read_text(encoding="utf-8"))
        ran = {}
        for group in settings["hooks"]["SessionStart"]:
            for hook in group["hooks"]:
                form = re.search(r"/scripts/checkout-currency-hint\.sh (--\w+) ", hook.get("command", ""))
                if form:
                    ran.setdefault(form.group(1), []).append(group["matcher"])
        # A compaction comes in the middle of a task: the session is told again, since the summary
        # may have dropped it, and the Captain is not shown the warning a second time.
        self.assertEqual(ran, {"--hook": ["startup|resume|clear"], "--remind": ["compact"]})
        self.assertTrue(os.access(SCRIPT, os.X_OK))


if __name__ == "__main__":
    unittest.main()
