#!/usr/bin/env python3
"""Which of the feedback check's own pull requests it merges by itself, and the merging
(docs/admin-feedback-check.md, "A merge with nobody asked"; Captain, 2026-12-02).

Until then every pull request waited for the Captain: he merged them in bursts of five to ten
an hour after a median wait of twelve hours, most of them on the reviewer's "Merge" with
nothing else to look at. Now the runner merges one, under his login, when all of this holds.

What the locks are. A fix session reads what learners wrote and may be misled, and its GitHub
App can push to its branch, edit any comment or description, set and remove labels and mark a
draft ready. So each test below that keeps something out of main reads what the session and
its App cannot write: GitHub's own list of the files a pull request changes, GitHub's record
of who did what on it, the reviewer's review and check (GitHub Actions' login), and GitHub's
checks.

- It is the open pull request of a branch feedback/issue-<n> into main, not from a fork.
- No session is working on it.
- The files it changes, as GitHub lists them, are all of a kind a fix may change with nobody
  looking (allowed): source under src/ of a known kind, tests, and documents that are not
  the check's own instructions; added or changed, never removed or renamed; a test file that
  already existed only gains lines. That leaves out every script, workflow, project and
  build file, package configuration, migration and the AppHost (which azd runs on this Mac
  at a deploy), whatever the runner's own look at the diff said.
- The reviewer's newest review, unedited, says "Merge" for the head commit, and the check
  `Merge recommendation` on that commit says the same (scripts/admin-feedback-pr.py,
  review_of).
- Every workflow on the head commit has finished, none of its checks failed or was
  cancelled, and the workflow REQUIRED (ci.yml, the one that builds and tests) ran on it and
  passed. A check main fails too still counts against it here: it waits.
- Nothing of his stands against it, read from GitHub's record of who did what (guards): the
  label HOLD ("hold") that he put on and nobody but he took off; a draft he made that nobody
  but he made ready; a `/revise` of his, or a review of his asking for changes, newer than
  the reviewer's review of this head, answered or not (a pass that failed or was declined
  leaves the head, and so the review, as they were); a comment of his that someone else
  edited or deleted.
- Merging it would start no work: its list of what is next (scripts/admin-feedback-next.py)
  is as the runner posted it and holds nothing his merge would file under the appetite. A
  list from before the bar (its items name no kind), one that could not be taken, or one he
  was not shown waits for his merge, because his merge is what accepts it.
- The runner's own run of the session's proof on this head was "verified" and its look at
  the diff found "nothing to look at" (scripts/admin-feedback-verify.py). These two are a
  measure of the work and not a lock: they are made in the session's own checkout, which is
  the session user's to change. The locks are the ones above.
- Read once more, by itself, as the last thing: still open, ready, into main, the same head,
  and GitHub says it merges cleanly.
- main's own checks are green on its newest commit: not red, and not still running. One
  pull request is merged at a look, so the next is tried against a main that holds this one
  and has passed with it.

It is merged by squashing, with the head commit named, so a commit pushed after these tests
were made is not merged with it. The pull request's number goes into state/auto-merged
(nothing on its list is ever filed by itself) and a comment on it says why it was merged.
Nothing is deployed by a merge: production and the phone change at his `/release`.

  admin-feedback-merge.py ready [--handled FILE] [--running N] [--appetite A]
      One line for each open pull request of the check's: "<pr> yes" or "<pr> no: <why>".
      Changes nothing.
  admin-feedback-merge.py merge [--handled FILE] [--running N] [--appetite A]
      Merges the first one that is ready and prints a line beginning "MERGED:". Exit 3 when
      GitHub could not be read. What each open pull request was found to be is kept in
      state/merge-looked.json, which the status issue reads.

FEEDBACK_AUTO_MERGE=off in the job's environment stops it; so does the label `hold` on one
pull request. --running is the pull request a session is on; --handled the runner's file of
answered requests; --appetite the job's (wide, bar or narrow; bar when not given).
"""
import importlib.util
import json
import os
import re
import subprocess
import sys
import time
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
OWNER = pr.REPO.split("/")[0]
HOLD = "hold"
REQUIRED = ".github/workflows/ci.yml"
# The most files a pull request may change and still be merged with nobody looking.
MOST_FILES = 60
# Source a fix may change: what is compiled into the apps and the server, and their texts.
SOURCE = (".cs", ".razor", ".resx", ".css")
# Never, wherever they are: run on this Mac at a build or a deploy, or the database's shape.
NEVER = re.compile(r"(^|/)(Migrations|SentenceStudio\.AppHost|SentenceStudio\.ServiceDefaults|MauiServiceDefaults)(/|$)", re.I)
# Documents that are instructions to a session, the reviewer or whoever deploys.
RULES = re.compile(r"^docs/(admin-|pr-review|deploy-|engineering-guide|coach/)|(^|/)(AGENTS|CLAUDE)(\.local)?\.md$", re.I)


def enabled():
    return os.environ.get("FEEDBACK_AUTO_MERGE", "on").strip().lower() != "off"


def allowed(files):
    """Why the files a pull request changes keep it for him, or nothing. files: as GitHub
    lists them (filename, status, deletions). See the module's text."""
    if not files:
        return "GitHub lists no changed file"
    if len(files) > MOST_FILES:
        return f"it changes {len(files)} files"
    for file in files:
        path, status = str(file.get("filename") or ""), file.get("status")
        if status not in ("added", "modified"):
            return f"a file is {status}"
        if NEVER.search(path) or any(part.startswith(".") for part in path.split("/")):
            return "it changes a file a build or a deploy runs, or the database's shape"
        if path.startswith("src/") and path.endswith(SOURCE):
            continue
        if path.startswith("tests/") and path.endswith(".cs"):
            if status == "modified" and int(file.get("deletions") or 0) > 0:
                return "it changes lines of an existing test"
            continue
        if path.startswith("docs/") and path.endswith(".md") and not RULES.search(path):
            continue
        return "it changes a file that is not source, a test or a plain document"
    return ""


def files_of(number):
    return pr.gh_lines("api", f"repos/{pr.REPO}/pulls/{number}/files?per_page=100", "--paginate", "--jq",
                       ".[] | {filename, status, deletions}")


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


def record_of(number):
    """GitHub's record of who did what on the pull request: who last edited each comment, and
    its labelling, draft and deleted-comment events, oldest first."""
    owner, name = pr.REPO.split("/")
    return pr.gh_lines(
        "api", "graphql", "-F", f"owner={owner}", "-F", f"name={name}", "-F", f"number={number}", "-f",
        "query=query($owner: String!, $name: String!, $number: Int!) { repository(owner: $owner, name: $name) {"
        " pullRequest(number: $number) {"
        " comments(last: 100) { nodes { author { login } editor { login } lastEditedAt } }"
        " timelineItems(last: 250, itemTypes: [LABELED_EVENT, UNLABELED_EVENT, CONVERT_TO_DRAFT_EVENT,"
        " READY_FOR_REVIEW_EVENT, COMMENT_DELETED_EVENT]) { nodes { __typename"
        " ... on LabeledEvent { actor { login } label { name } }"
        " ... on UnlabeledEvent { actor { login } label { name } }"
        " ... on ConvertToDraftEvent { actor { login } }"
        " ... on ReadyForReviewEvent { actor { login } }"
        " ... on CommentDeletedEvent { actor { login } deletedCommentAuthor { login } } } } } } }",
        "--jq", ".data.repository.pullRequest | {comments: .comments.nodes, events: .timelineItems.nodes}")[0]


def login(found):
    return (found or {}).get("login")


def guards(number, reviewed_at, requests, reviews):
    """Why something of the Captain's stands against a merge with nobody asked, or nothing.
    reviewed_at: when the reviewer posted its review of this head. requests: his `/revise`
    comments and reviews; reviews: every review sent."""
    record = record_of(number)
    held = drafted = False
    for event in record.get("events") or []:
        kind, his = event.get("__typename"), login(event.get("actor")) == OWNER
        label = (event.get("label") or {}).get("name")
        if kind == "LabeledEvent" and label == HOLD and his:
            held = True
        elif kind == "UnlabeledEvent" and label == HOLD and his:
            held = False
        elif kind == "ConvertToDraftEvent" and his:
            drafted = True
        elif kind == "ReadyForReviewEvent" and his:
            drafted = False
        elif kind == "CommentDeletedEvent" and login(event.get("deletedCommentAuthor")) == OWNER and not his:
            return "a comment of his was deleted by someone else"
    if held:
        return f"he labelled it {HOLD}"
    if drafted:
        return "he made it a draft"
    for comment in record.get("comments") or []:
        if login(comment.get("author")) == OWNER and comment.get("lastEditedAt") and login(comment.get("editor")) != OWNER:
            return "a comment of his was edited by someone else"
    if any((request.get("created_at") or "") > reviewed_at for request in requests):
        return "he asked for a change after the review of this head"
    if any(pr.owner_wrote(review) and review.get("state") == "CHANGES_REQUESTED"
           and (review.get("created_at") or "") > reviewed_at for review in reviews):
        return "a review of his asks for changes"
    return ""


def list_says(number, appetite="bar"):
    """Why the pull request's list of what is next keeps it for his merge, or nothing."""
    later.OUT = OUT
    if (later.folder() / f"{int(number)}.unread").exists():
        return "its list of what is next could not be taken"
    kept = later.load(number)
    if not kept:
        return ""
    waits = later.waiting(kept)
    if not waits:
        return ""
    if not kept.get("posted_at") or not later.as_posted(kept):
        return "its list of what is next is not as the check posted it"
    if any("kind" not in item for _, item in waits):
        return "its list of what is next was posted before the bar: your merge decides what starts"
    count = sum(1 for _, item in waits if later.by_itself(item, appetite))
    return f"merging it would start {count} follow-up{'' if count == 1 else 's'}: your merge accepts those" if count else ""


def as_it_is_now(item):
    """Why the pull request, read by itself this moment, is not the one every other test
    read, or does not merge cleanly; nothing when it is and does. GitHub's list of pull
    requests does not say whether one merges cleanly (it answers "unknown" until someone asks
    about that one, and again for a moment after main moves, so it is asked twice)."""
    for attempt in (1, 2):
        now = pr.gh_lines("pr", "view", str(item["pr"]), "--repo", pr.REPO, "--json",
                          "state,isDraft,headRefOid,baseRefName,mergeable,isCrossRepository", "--jq", ".")[0]
        if now.get("state") != "OPEN" or now.get("isDraft") or now.get("isCrossRepository") or now.get("baseRefName") != "main":
            return "it is no longer an open pull request into main that is ready"
        if now.get("headRefOid") != item.get("head"):
            return "its head moved while it was read"
        if now.get("mergeable") == "MERGEABLE":
            return ""
        if now.get("mergeable") != "UNKNOWN" or attempt == 2:
            break
        time.sleep(5)
    return f"GitHub does not say it merges cleanly ({(now.get('mergeable') or 'unknown').lower()})"


def why_not(item, handled, running, appetite="bar"):
    """Why this pull request of the check's is not merged by itself, or nothing when it is to
    be. The tests that ask GitHub least come first: most pull requests stop at one of them."""
    head = item.get("head") or ""
    if item.get("draft"):
        return "a draft"
    if item.get("base") != "main" or not head:
        return "not into main"
    if item["pr"] == running:
        return "a session is working on it"
    said = runner_checked(item["pr"], head)
    if said:
        return said
    said = allowed(files_of(item["pr"]))
    if said:
        return said
    words = pr.review_of(head, item["pr"])
    if words != "merge":
        return f"the review says: {words or 'nothing yet'}"
    said = checks_say(head)
    if said:
        return said
    requests, answered, reviews = pr.requests_on(item["pr"])
    if any(request["id"] not in answered | handled for request in requests):
        return "a request of his waits on it"
    theirs = pr.reviewers_reviews(item["pr"])
    said = guards(item["pr"], (theirs[-1].get("at") or "") if theirs else "", requests, reviews)
    if said:
        return said
    return list_says(item["pr"], appetite) or as_it_is_now(item)


def looked(handled, running, appetite="bar"):
    """Each open pull request of the check's with why it is not merged by itself ("" = it is)."""
    found = []
    for item in pr.own_pull_requests():
        try:
            found.append((item, why_not(item, handled, running, appetite)))
        except (pr.GitHubError, KeyError, IndexError, TypeError, ValueError) as error:
            found.append((item, f"it could not be read ({type(error).__name__} {str(error)[:120]})"))
    return found


def keep_looked(found, note=""):
    """What this look found, for the status issue: why each pull request waits, by its head."""
    path = OUT / "state" / "merge-looked.json"
    kept = {"at": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()), "note": note,
            "pulls": {str(item["pr"]): {"head": item.get("head") or "", "why": why} for item, why in found}}
    try:
        path.parent.mkdir(parents=True, exist_ok=True)
        fresh = path.with_suffix(".tmp")
        fresh.write_text(json.dumps(kept, indent=1) + "\n", encoding="utf-8")
        fresh.replace(path)
    except OSError:
        pass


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


def still_open(number):
    """Whether the pull request is open now. When that cannot be read it is not taken to be."""
    try:
        return pr.gh_lines("pr", "view", str(number), "--repo", pr.REPO, "--json", "state", "--jq", ".")[0].get("state") == "OPEN"
    except (pr.GitHubError, IndexError, AttributeError):
        return False


def merge(item):
    remember(item["pr"])
    try:
        # --admin: the rule on main lets only an administrator update it, and the runner's
        # login is the owner's. The head is named, so nothing pushed since is merged with it.
        gh("pr", "merge", str(item["pr"]), "--repo", pr.REPO, "--squash", "--admin", "--match-head-commit", item["head"])
    except pr.GitHubError:
        # A merge that failed leaves it open and his to merge, and then his merge is to
        # count as his. One that GitHub made and did not answer for stays the check's.
        if still_open(item["pr"]):
            forget(item["pr"])
        raise
    try:
        gh("pr", "comment", str(item["pr"]), "--repo", pr.REPO, "--body-file", "-", text=(
            f"Merged by the feedback check itself, at {item['head'][:8]}: the reviewer said Merge for this commit, "
            "every check on it passed, it changes only source, tests and plain documents, the runner saw the proof "
            "fail without the fix and pass with it, and nothing on its list of what is next starts by itself. "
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
    appetite = pr.option(args, "--appetite")
    appetite = appetite if appetite in ("wide", "bar", "narrow") else "bar"
    try:
        found = looked(handled, running, appetite)
        if mode == "ready":
            for item, why in found:
                print(item["pr"], f"no: {why}" if why else "yes")
            return 0
        ready = [item for item, why in found if not why]
        note = ""
        if ready and not enabled():
            note = "merging with nobody asked is turned off (FEEDBACK_AUTO_MERGE=off)"
        elif ready:
            state = pr.main_ci()
            if not state.startswith("MAIN CI: green"):
                # Not a line of the summary: it would be said at every look while it lasts.
                note = f"`main`'s own checks are not green ({state.removeprefix('MAIN CI: ')[:80]})"
        if not ready or note:
            keep_looked([(item, why or note) for item, why in found], note)
            return 0
        item = ready[0]
        try:
            merge(item)
        except pr.GitHubError as error:
            print(f"pull request #{item['pr']} could not be merged: {error}", file=sys.stderr)
            keep_looked([(other, why or ("GitHub refused the merge" if other is item else "another was tried first"))
                         for other, why in found])
            return 3
        keep_looked([(other, why or "another was merged first; it is next") for other, why in found if other is not item])
        print(f"MERGED: pull request #{item['pr']} (issue #{item['issue']}) was merged by the check itself at "
              f"{item['head'][:8]}: review Merge, checks green, only source, tests and documents changed, proof verified.")
        return 0
    except (pr.GitHubError, KeyError, IndexError, TypeError, ValueError, OSError) as error:
        print(f"STOP: GitHub could not be read: {error}", file=sys.stderr)
        return 3


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
