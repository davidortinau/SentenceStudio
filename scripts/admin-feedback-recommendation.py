#!/usr/bin/env python3
"""The reviewer's newest recommendation, at the top of a pull request's description.

The Captain, 2026-12-01: "Right now I have to scroll and find the comment with the most current
recommendation, which is a pain. Instead, I would like that recommendation to be put on the
primary PR description." This writes one block between two markers at the top of the
description and replaces it each time, so the first thing on the page is what the reviewer
(.github/workflows/pr-review.md) thinks of the commit that is the head now.

It is a fixed script; no model writes the description. It runs on GitHub with GitHub Actions'
own token:
  - in the reviewer's workflow, once the review and its check are posted (the job
    "recommendation" in pr-review.md);
  - when commits are pushed to a pull request, or its description is edited
    (.github/workflows/pr-recommendation.yml): a recommendation for an older commit is never
    left standing as the current one, and a block that somebody else wrote or removed is put
    right.

What it says is what the runner says on the status issue (review_of in admin-feedback-pr.py):
a recommendation is repeated plainly only when the check names the head commit and the
reviewer's own unedited review of that commit says the same. Anything else is said to be
unconfirmed. Every open pull request has the block, so the first thing in a description is
never somebody else's text. The description is still text that a fix session's App can edit,
so the check `Merge recommendation` stays the thing to trust; this block is where he reads it
first.

Usage: admin-feedback-recommendation.py <pull request number> [--head <commit>] [--dry-run]
"""

import importlib.util
import json
import re
import subprocess
import sys
import time
from datetime import datetime, timezone
from pathlib import Path

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("admin_feedback_pr", HERE / "admin-feedback-pr.py")
pr = importlib.util.module_from_spec(spec)
spec.loader.exec_module(pr)

OPEN = "<!-- merge-recommendation:v1 -->"
CLOSE = "<!-- /merge-recommendation -->"
# Every block in a description, whichever version wrote it, with the blank lines after it. Each
# marker has to stand on a line of its own, as the script writes it: a sentence that quotes the
# two markers (this file's own documents do) is not a block, and nothing between them is lost.
BLOCK = re.compile(r"^[ \t]*<!-- merge-recommendation:v[0-9]+ -->[ \t]*\r?\n"
                   r".*?^[ \t]*<!-- /merge-recommendation -->[ \t]*(?:\r?\n)*", re.DOTALL | re.MULTILINE)
HEADING = "### Merge recommendation:"
# The reviewer's three recommendations, as the first line of its review gives them.
SAID = ("merge", "fix first", "your call")
PLAIN = re.compile(r"^(merge|fix first|your call)(?: \((\d{1,3}) to (fix|decide)\))?$")
REASON_LENGTH = 300
# GitHub refuses a longer description.
BODY_LENGTH = 65536
# Every time the Captain is shown is his own (AGENTS.md).
HIS_ZONE = "America/Chicago"
ASK = "Comment `/review` to ask for one."
BY_ITSELF = "The reviewer reads a fix session's pull request by itself when the session ends. "
# GitHub can go on showing the commit before a push as the head for a moment.
HEAD_LOOKS = 5
HEAD_WAIT = 3


def when(text):
    """A time GitHub gave, as the Captain's clock shows it: "11:05 PM CST, Nov 30"."""
    try:
        at = datetime.fromisoformat((text or "").replace("Z", "+00:00"))
    except ValueError:
        return ""
    if at.tzinfo is None:
        at = at.replace(tzinfo=timezone.utc)
    try:
        from zoneinfo import ZoneInfo
        at = at.astimezone(ZoneInfo(HIS_ZONE))
    except Exception:  # no time zone data on this machine: say the zone it is in
        at = at.astimezone(timezone.utc)
    hour = at.hour % 12 or 12
    return f"{hour}:{at:%M} {at:%p} {at:%Z}, {at:%b} {at.day}"


def plain(text):
    """Text of the reviewer's, as one line of words and nothing more. It is a model's text, read
    from a pull request that may have set out to mislead it, and it goes where the Captain
    reads first: it must not be able to end the block, start a heading, show a link of its own,
    notify anybody, or name an issue in a way that closes it when the pull request merges."""
    text = re.sub(r"[<>]", "", text or "")           # no HTML, no comment, no marker
    text = re.sub(r"\s+", " ", text).strip()
    text = text.lstrip("#-*+|=~_ ")                   # no heading, list, table or rule
    text = re.sub(r"([\[\]])", r"\\\1", text)         # no link, no image
    text = text.replace("://", ": //")               # no address GitHub would make a link of
    text = re.sub(r"#(?=\d)", "no. ", text)          # "fixes #12" in a description closes issue 12
    text = re.sub(r"\bGH-(?=\d)", "GH ", text, flags=re.IGNORECASE)
    return re.sub(r"@(?=\w)", "@ ", text)            # nobody is notified


def reason(review):
    """The one sentence the reviewer gives under its recommendation: the first paragraph after
    the heading, up to the line that names the commit."""
    kept = []
    for line in (review.get("body") or "").lstrip().splitlines()[1:]:
        line = line.strip()
        if not line:
            if kept:
                break
            continue
        if line.startswith(("#", "**", "Reviewed commit", "- ", "1.", "|", "```", ">")):
            break
        kept.append(line)
    text = plain(" ".join(kept))
    return text if len(text) <= REASON_LENGTH else text[:REASON_LENGTH - 3].rstrip() + "..."


def link(number, review):
    return f"https://github.com/{pr.REPO}/pull/{number}#pullrequestreview-{review['id']}"


def framed(heading, *paragraphs):
    lines = [OPEN, f"{HEADING} {heading}"]
    for paragraph in paragraphs:
        if paragraph:
            lines += ["", paragraph]
    # The rule sets the block apart from the description under it. The blank line before it
    # matters: a rule straight under a line of text would turn that line into a heading.
    lines += ["", "---", CLOSE]
    return "\n".join(lines)


def block_for(number, head):
    """The block for a pull request whose head is this commit."""
    words = pr.review_of(head, number)
    reviews = pr.reviewers_reviews(number)
    newest = reviews[-1] if reviews else None
    short = head[:8]
    if PLAIN.match(words) and newest is not None:
        at = when(newest.get("at"))
        return framed(
            words[0].upper() + words[1:],
            reason(newest),
            f"Reviewed commit `{short}`, the current head{', at ' + at if at else ''}. "
            f"[Read the review]({link(number, newest)}).")
    if words == "not reviewed":
        run = pr.reviewers_check(head) or {}
        where = f"[its check](https://github.com/{pr.REPO}/runs/{run['id']})" if run.get("id") else "its check"
        return framed("not reviewed",
                      f"The reviewer could not review commit `{short}`; the reason is in {where}. "
                      "Comment `/review` to ask again.")
    of_head = newest is not None and pr.same_commit(newest.get("commit") or "", head)
    if words and words != "running" or of_head:
        what = f"its check says \"{plain(words)}\"" if words and words != "running" else "its review has no finished check"
        return framed("unconfirmed",
                      f"What the reviewer left on commit `{short}` does not add up: {what}. "
                      "Do not act on it. Comment `/review` to ask again.")
    if newest is None:
        return framed("not reviewed yet", "The reviewer has not read this pull request. " + BY_ITSELF + ASK)
    # The commit is GitHub's own record of where the review was posted, not the review's word
    # for it, and what the review said is repeated only when GitHub says nobody edited it.
    read = (newest.get("commit") or "")[:8]
    last = pr.said(newest) if pr.unedited(number, newest["id"]) else ""
    at = when(newest.get("at"))
    told = (f"The last review said **{last[0].upper() + last[1:]}** for commit `{read}`" if last in SAID
            else f"The last review read commit `{read}`")
    return framed(
        "none for the current commit",
        f"{told}{' at ' + at if at else ''}. Commits were pushed since; the head is now `{short}`. "
        f"[Last review]({link(number, newest)}).",
        BY_ITSELF + ASK)


def splice(body, block):
    """The description with this block first and no other block in it. Everything else is kept
    as it was, and a description with no block and none to add is returned untouched."""
    body = body or ""
    rest = BLOCK.sub("", body)
    if not block:
        return rest
    newline = "\r\n" if "\r\n" in rest else "\n"
    rest = rest.lstrip("\r\n")
    block = block.replace("\n", newline)
    return block + newline + newline + rest if rest else block


def read(number):
    return pr.gh_lines("api", f"repos/{pr.REPO}/pulls/{number}", "--jq", "{state, head: .head.sha, body}")[0]


def write(number, body):
    try:
        done = subprocess.run(["gh", "api", "-X", "PATCH", f"repos/{pr.REPO}/pulls/{number}", "--input", "-",
                               "--jq", ".number"],
                              input=json.dumps({"body": body}), capture_output=True, text=True, timeout=pr.GH_SECONDS)
    except subprocess.TimeoutExpired:
        raise pr.GitHubError(f"gh did not answer in {pr.GH_SECONDS} s")
    if done.returncode != 0:
        raise pr.GitHubError((done.stderr or done.stdout).strip()[:300] or f"gh ended with code {done.returncode}")


def bring_up_to_date(number, dry_run=False, expect=None, sleep=time.sleep):
    """Puts the block right on one pull request. Returns what it did, in a few words.
    expect: the head the event that started this run named, when there was one."""
    waited = 0
    for _ in range(HEAD_LOOKS + 3):
        seen = read(number)
        if seen.get("state") != "open":
            return "not open, left as it is"
        if expect and not pr.same_commit(seen["head"], expect) and waited < HEAD_LOOKS:
            # Not the commit that was pushed: GitHub is behind, or a newer push has come (its
            # own run follows). Look again a few times, then go by what GitHub shows.
            waited += 1
            sleep(HEAD_WAIT)
            continue
        block = block_for(number, seen["head"])
        # The description is read again last, so that what a session wrote while the reviewer's
        # record was being read is not written over. GitHub offers no way to make the two one
        # step: an edit that lands between this read and the write below is lost.
        now = read(number)
        if now.get("head") == seen["head"]:
            break
    else:
        return "the head kept moving, left for the next run"
    body = now.get("body") or ""
    new = splice(body, block)
    no_room = len(new) > BODY_LENGTH
    if no_room:
        # An older block must not stay and go on speaking for a commit it was not written for:
        # the description is written without any.
        new, block = splice(body, None), ""
    if new == body:
        return "no room for a block, left without one" if no_room else "already right"
    heading = ("no block, the description has no room for one" if no_room
               else block.splitlines()[1][len(HEADING):].strip())
    if dry_run:
        return f"would write: {heading}\n{block}".rstrip()
    write(number, new)
    return f"written: {heading}"


def main(args):
    dry_run = "--dry-run" in args
    args = [arg for arg in args if arg != "--dry-run"]
    expect = None
    if "--head" in args:
        at = args.index("--head")
        expect = args[at + 1] if at + 1 < len(args) else ""
        args = args[:at] + args[at + 2:]
        if not re.fullmatch(r"[0-9a-f]{40}", expect):
            args = []
    if len(args) != 1 or not re.fullmatch(r"[0-9]{1,7}", args[0]):
        print(__doc__.strip().splitlines()[-1], file=sys.stderr)
        return 2
    try:
        print(f"RECOMMENDATION: pull request #{args[0]}: {bring_up_to_date(int(args[0]), dry_run, expect)}")
    except pr.GitHubError as error:
        print(f"RECOMMENDATION: pull request #{args[0]}: not written: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
