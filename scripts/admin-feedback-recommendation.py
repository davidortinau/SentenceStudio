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
unconfirmed. The description is still text that a fix session's App can edit, so the check
`Merge recommendation` stays the thing to trust; this block is where he reads it first.

Usage: admin-feedback-recommendation.py <pull request number> [--dry-run]
"""

import importlib.util
import json
import re
import subprocess
import sys
from datetime import datetime, timezone
from pathlib import Path

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("admin_feedback_pr", HERE / "admin-feedback-pr.py")
pr = importlib.util.module_from_spec(spec)
spec.loader.exec_module(pr)

OPEN = "<!-- merge-recommendation:v1 -->"
CLOSE = "<!-- /merge-recommendation -->"
# Every block in a description, whichever version wrote it, with the blank lines after it.
BLOCK = re.compile(r"[ \t]*<!-- merge-recommendation:v[0-9]+ -->.*?<!-- /merge-recommendation -->[ \t]*(?:\r?\n)*",
                   re.DOTALL)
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
    """Text of the reviewer's, as one line that cannot end the block or start another."""
    text = re.sub(r"<!--|-->", "", text or "")
    return re.sub(r"\s+", " ", text).strip()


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
    """The block for a pull request whose head is this commit, or nothing when the reviewer has
    never looked at the pull request."""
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
        return None
    last = pr.said(newest)
    read = pr.read_commit(newest) or (newest.get("commit") or "")[:8]
    at = when(newest.get("at"))
    told = (f"The last review said **{last[0].upper() + last[1:]}** for commit `{read}`" if last in SAID
            else f"The last review read commit `{read}`")
    return framed(
        "none for the current commit",
        f"{told}{' at ' + at if at else ''}. Commits were pushed since; the head is now `{short}`. "
        f"[Last review]({link(number, newest)}).",
        "The reviewer reads a fix session's pull request again by itself when the session ends. " + ASK)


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


def bring_up_to_date(number, dry_run=False):
    """Puts the block right on one pull request. Returns what it did, in a few words."""
    for _ in range(3):
        seen = read(number)
        if seen.get("state") != "open":
            return "not open, left as it is"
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
    if new == body:
        return "already right"
    if len(new) > BODY_LENGTH:
        return "the description would be too long for GitHub, left as it is"
    heading = block.splitlines()[1][len(HEADING):].strip() if block else "block removed, the reviewer has not looked"
    if dry_run:
        return f"would write: {heading}\n{block or ''}".rstrip()
    write(number, new)
    return f"written: {heading}"


def main(args):
    dry_run = "--dry-run" in args
    args = [arg for arg in args if arg != "--dry-run"]
    if len(args) != 1 or not re.fullmatch(r"[0-9]{1,7}", args[0]):
        print(__doc__.strip().splitlines()[-1], file=sys.stderr)
        return 2
    try:
        print(f"RECOMMENDATION: pull request #{args[0]}: {bring_up_to_date(int(args[0]), dry_run)}")
    except pr.GitHubError as error:
        print(f"RECOMMENDATION: pull request #{args[0]}: not written: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
