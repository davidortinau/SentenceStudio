#!/usr/bin/env python3
"""Which of the feedback check's own pull requests it merges by itself, and the merging
(docs/admin-feedback-check.md, "A merge with nobody asked"; Captain, 2026-12-02).

Until then every pull request waited for the Captain: he merged them in bursts of five to ten
an hour after a median wait of twelve hours, most of them on the reviewer's "Merge" with
nothing else to look at. Now the runner merges one, under his login, when all of this holds.
Each test reads what a fix session cannot write: the reviewer's review and check, GitHub's
checks, and the runner's own record of the proof it ran.

- It is the open pull request of a branch feedback/issue-<n> into main, not from a fork, not a
  draft, with no label HOLD ("hold"), and GitHub says it merges cleanly: read for that one
  pull request at that moment, with its head, which has to be the head every other test read.
- No session is working on it, and no request of his (`/revise`) waits on it.
- The reviewer's newest review, unedited, says "Merge" for the head commit, and the check
  `Merge recommendation` on that commit says the same (scripts/admin-feedback-pr.py,
  review_of).
- Every workflow on the head commit has finished, none of its checks failed or was
  cancelled, and the workflow REQUIRED (ci.yml, the one that builds and tests) ran on it and
  passed. A check main fails too still counts against it here: it waits.
- The runner ran the session's proof on this head and it was verified (the test fails
  without the fix and passes with it), and the diff touched nothing a fix should rarely
  touch (scripts/admin-feedback-verify.py: "verified" and "nothing to look at"). That leaves
  out a change to a workflow, to the check's own scripts and instructions, to a migration, to
  build or package configuration, and to an existing test.
- Merging it would start no work: its list of what is next (scripts/admin-feedback-next.py)
  is as the runner posted it and holds nothing that clears the bar. A list that would file a
  follow-up waits for his merge, because his merge is what accepts it.
- main's own checks are not red.

It is merged by squashing, with the head commit named, so a commit pushed after these tests
were made is not merged with it. The pull request's number goes into state/auto-merged
(nothing on its list is ever filed by itself) and a comment on it says why it was merged.
Nothing is deployed by a merge: production and the phone change at his `/release`.

  admin-feedback-merge.py ready [--handled FILE] [--running N]
      One line for each open pull request of the check's: "<pr> yes" or "<pr> no: <why>".
      Changes nothing.
  admin-feedback-merge.py merge [--handled FILE] [--running N] [--limit K]
      Merges the ones that are ready, at most K in one go (MERGES_A_PASS), and prints a line
      beginning "MERGED:" for each. Exit 3 when GitHub could not be read.

FEEDBACK_AUTO_MERGE=off in the job's environment stops it; so does the label `hold` on one
pull request. --running is the pull request a session is on; --handled the runner's file of
answered requests.
"""
import importlib.util
import json
import os
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent


def sibling(name):
    spec = importlib.util.spec_from_file_location(name.replace("-", "_"), HERE / f"{name}.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


pr = sibling("admin-feedback-pr")
later = sibling("admin-feedback-next")

OUT = Path(os.environ.get("FEEDBACK_CHECK_DIR") or os.path.expanduser("~/sstudio-feedback-check"))
HOLD = "hold"
REQUIRED = ".github/workflows/ci.yml"
MERGES_A_PASS = 3


def enabled():
    return os.environ.get("FEEDBACK_AUTO_MERGE", "on").strip().lower() != "off"


def runner_checked(number, head):
    """Why the runner's own record does not vouch for this head, or nothing when it does."""
    try:
        found = json.loads((OUT / "state" / "verdicts.json").read_text(encoding="utf-8")).get(str(number)) or {}
    except (OSError, ValueError, AttributeError):
        found = {}
    on = str(found.get("head") or "")
    if len(on) < 8 or not pr.same_commit(on, head):
        return "the runner has not checked the proof and the diff of this head"
    if found.get("proof") != "verified":
        return f"the proof is not verified ({found.get('proof')})"
    if found.get("diff") != "clean":
        return f"the diff has something to look at ({found.get('diff')})"
    return ""


def required_passed(head):
    """Whether the newest run of REQUIRED on the commit finished and passed."""
    runs = pr.gh_lines("api", f"repos/{pr.REPO}/actions/runs?head_sha={head}&per_page=100", "--paginate", "--jq",
                       ".workflow_runs[] | {id, status, conclusion, path}")
    theirs = [run for run in runs if run.get("path") == REQUIRED]
    if not theirs:
        return False
    newest = max(theirs, key=lambda run: run["id"])
    return newest.get("status") == "completed" and newest.get("conclusion") == "success"


def checks_say(head):
    """Why the checks on the commit do not let it merge, or nothing."""
    finished, _, bad, aside = pr.workflows(head)
    verdicts = pr.with_workflows(pr.by_name(pr.check_runs(head, aside)), bad)
    if not finished or not verdicts or any(v["verdict"] == "running" for v in verdicts.values()):
        return "its checks have not finished"
    failed = sorted(name for name, v in verdicts.items() if v["verdict"] == "failed")
    if failed:
        return f"checks did not pass: {', '.join(failed)[:160]}"
    if not required_passed(head):
        return f"the workflow {REQUIRED} has not passed on this head"
    return ""


def list_says(number):
    """Why the pull request's list of what is next keeps it for his merge, or nothing."""
    later.OUT = OUT
    kept = later.load(number)
    if not kept:
        return ""
    if not later.waiting(kept):
        return ""
    if not kept.get("posted_at") or not later.as_posted(kept):
        return "its list of what is next is not as the check posted it"
    count = later.starting(number)
    return f"merging it would start {count} follow-up{'' if count == 1 else 's'}: your merge accepts those" if count else ""


def as_it_is_now(item):
    """Why the pull request, read by itself this moment, is not the one the list showed, or
    does not merge cleanly; nothing when it is and does. GitHub's list of pull requests does
    not say whether one merges cleanly (it answers "unknown" until someone asks about that
    one), and a list can be a minute old."""
    now = pr.gh_lines("pr", "view", str(item["pr"]), "--repo", pr.REPO, "--json",
                      "state,isDraft,headRefOid,baseRefName,mergeable,isCrossRepository", "--jq", ".")[0]
    if now.get("state") != "OPEN" or now.get("isDraft") or now.get("isCrossRepository") or now.get("baseRefName") != "main":
        return "it is no longer an open pull request into main that is ready"
    if now.get("headRefOid") != item.get("head"):
        return "its head moved while it was read"
    if now.get("mergeable") != "MERGEABLE":
        return f"GitHub does not say it merges cleanly ({(now.get('mergeable') or 'unknown').lower()})"
    return ""


def why_not(item, handled, running):
    """Why this pull request of the check's is not merged by itself, or nothing when it is to
    be. The cheap tests first: most pull requests stop at one of them."""
    head = item.get("head") or ""
    if item.get("draft"):
        return "a draft"
    if item.get("base") != "main" or not head:
        return "not into main"
    if HOLD in (item.get("labels") or []):
        return f"labelled {HOLD}"
    if item["pr"] == running:
        return "a session is working on it"
    said = runner_checked(item["pr"], head)
    if said:
        return said
    said = as_it_is_now(item)
    if said:
        return said
    words = pr.review_of(head, item["pr"])
    if words != "merge":
        return f"the review says: {words or 'nothing yet'}"
    said = checks_say(head)
    if said:
        return said
    requests, answered, _ = pr.requests_on(item["pr"])
    if any(request["id"] not in answered | handled for request in requests):
        return "a request of his waits on it"
    return list_says(item["pr"])


def main_is_red():
    return pr.main_ci().startswith("MAIN CI: red")


def looked(handled, running):
    """Each open pull request of the check's with why it is not merged by itself ("" = it is)."""
    found = []
    for item in pr.own_pull_requests():
        try:
            found.append((item, why_not(item, handled, running)))
        except (pr.GitHubError, KeyError, IndexError, TypeError, ValueError) as error:
            found.append((item, f"it could not be read ({type(error).__name__} {str(error)[:120]})"))
    return found


def gh(*args, text=None):
    try:
        done = subprocess.run(["gh", *args], input=text, capture_output=True, text=True, timeout=pr.GH_SECONDS)
    except subprocess.TimeoutExpired:
        raise pr.GitHubError(f"gh did not answer in {pr.GH_SECONDS} s")
    if done.returncode != 0:
        raise pr.GitHubError((done.stderr or done.stdout).strip()[:300] or f"gh ended with code {done.returncode}")
    return done.stdout


def remember(number):
    """Before the merge: a list must never be filed for a merge the check made, even when the
    record of having made it could not be written after."""
    path = OUT / "state" / "auto-merged"
    path.parent.mkdir(parents=True, exist_ok=True)
    with open(path, "a", encoding="utf-8") as target:
        target.write(f"{int(number)}\n")


def forget(number):
    path = OUT / "state" / "auto-merged"
    try:
        kept = [line for line in path.read_text(encoding="utf-8").split() if line != str(int(number))]
        path.write_text("".join(f"{line}\n" for line in kept), encoding="utf-8")
    except OSError:
        pass


def merge(item):
    remember(item["pr"])
    try:
        # --admin: the rule on main lets only an administrator update it, and the runner's
        # login is the owner's. The head is named, so nothing pushed since is merged with it.
        gh("pr", "merge", str(item["pr"]), "--repo", pr.REPO, "--squash", "--admin", "--match-head-commit", item["head"])
    except pr.GitHubError:
        # Still open, so still his to merge: his merge is to count as his.
        forget(item["pr"])
        raise
    try:
        gh("pr", "comment", str(item["pr"]), "--repo", pr.REPO, "--body-file", "-", text=(
            f"Merged by the feedback check itself, at {item['head'][:8]}: the reviewer said Merge for this commit, "
            "every check on it passed, the runner saw the proof fail without the fix and pass with it, the diff "
            "touched nothing a fix should rarely touch, and nothing on its list of what is next starts by itself. "
            "It is on `main` and not deployed: `/release` on the status issue deploys. To undo it, revert the "
            f"merge commit. To keep a pull request from being merged this way, label it `{HOLD}`.\n"))
    except pr.GitHubError as error:
        print(f"the comment on pull request #{item['pr']} could not be posted: {error}", file=sys.stderr)


def main(args):
    mode = args[0] if args else ""
    if mode not in ("ready", "merge"):
        print(__doc__)
        return 2
    handled = pr.ids_in(pr.option(args, "--handled"))
    running = pr.option(args, "--running")
    running = int(running) if (running or "").isdigit() else None
    limit = pr.option(args, "--limit")
    limit = int(limit) if (limit or "").isdigit() else MERGES_A_PASS
    try:
        found = looked(handled, running)
        if mode == "ready":
            for item, why in found:
                print(item["pr"], f"no: {why}" if why else "yes")
            return 0
        ready = [item for item, why in found if not why]
        if not ready or not enabled():
            return 0
        if main_is_red():
            # Not a line of the summary: it would be said at every look while main is red.
            print(f"{len(ready)} could be merged by the check itself, and none was: main's own checks are red.",
                  file=sys.stderr)
            return 0
        failed = False
        for item in ready[:limit]:
            try:
                merge(item)
            except pr.GitHubError as error:
                print(f"pull request #{item['pr']} could not be merged: {error}", file=sys.stderr)
                failed = True
                continue
            print(f"MERGED: pull request #{item['pr']} (issue #{item['issue']}) was merged by the check itself at "
                  f"{item['head'][:8]}: review Merge, checks green, proof verified, nothing in the diff to look at.")
        return 3 if failed else 0
    except (pr.GitHubError, KeyError, IndexError, TypeError, ValueError, OSError) as error:
        print(f"STOP: GitHub could not be read: {error}", file=sys.stderr)
        return 3


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
