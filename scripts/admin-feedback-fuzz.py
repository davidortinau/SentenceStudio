#!/usr/bin/env python3
"""Files what a fuzz session found after a release (docs/admin-feedback-fuzz.md).

    scripts/admin-feedback-fuzz.py issues --findings FILE --shots DIR --release SHA [--max N]

FILE is the session's JSON: a list of findings, each
    {"title": "...", "where": "a destination or activity in docs/feature-map.md",
     "steps": ["...", ...], "expected": "...", "observed": "...", "screenshots": ["name.png", ...]}
Screenshots are files in DIR. Each valid finding not already filed (an open or closed issue with
the same title) becomes an issue through scripts/admin-feedback-issue.sh, which labels it for the
fix stage and refuses private data; its screenshots go on the evidence branch
(scripts/pr-evidence.sh) and into a comment. At most N (default 5) are filed in one run.

Prints one line per finding, "FUZZ: filed #<n> <title>", "FUZZ: already filed #<n> <title>" or
"FUZZ: left out (<why>) <title>". Exit 0 when the findings could be read, 1 when not.
"""
import argparse
import json
import pathlib
import re
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent
MAX_TITLE = 120


def problem_of(finding, shots):
    """Why a finding cannot be filed, or ''."""
    if not isinstance(finding, dict):
        return "not an object"
    for key in ("title", "where", "expected", "observed"):
        if not isinstance(finding.get(key), str) or not finding[key].strip():
            return f"no {key}"
    if len(finding["title"]) > MAX_TITLE:
        return "title too long"
    if any(c in finding["title"] for c in "\r\n"):
        return "title on more than one line"
    steps = finding.get("steps")
    if not isinstance(steps, list) or not steps or not all(isinstance(s, str) and s.strip() for s in steps):
        return "no steps"
    for name in finding.get("screenshots") or []:
        if not isinstance(name, str) or "/" in name or ".." in name or not (shots / name).is_file():
            return f"no screenshot {name!r}"
    return ""


def body_of(finding, release):
    steps = "\n".join(f"{i}. {step.strip()}" for i, step in enumerate(finding["steps"], 1))
    return (
        f"Found by the fuzz pass after the release of `{release[:8]}` (docs/admin-feedback-fuzz.md), "
        f"on a session stack with a test account.\n\n"
        f"**Where:** {finding['where'].strip()}\n\n**Steps**\n\n{steps}\n\n"
        f"**Expected:** {finding['expected'].strip()}\n\n**Observed:** {finding['observed'].strip()}\n"
    )


def run(*args):
    return subprocess.run(list(args), capture_output=True, text=True, cwd=HERE.parent)


class SearchFailed(Exception):
    pass


def already_filed(title):
    """The number of an issue with this exact title, or None. Raises SearchFailed when GitHub
    could not be asked: a finding is then left out rather than filed a second time."""
    words = re.sub(r'["\\]', " ", title).strip()
    found = run("bash", str(HERE / "admin-feedback-issue.sh"), "search", f'"{words}" in:title')
    if found.returncode != 0:
        raise SearchFailed((found.stderr or found.stdout).strip()[:200] or f"exit {found.returncode}")
    for line in found.stdout.splitlines():
        match = re.match(r"#(\d+) \[\w+\] (.*)$", line.strip())
        if match and match.group(2).strip().casefold() == title.strip().casefold():
            return int(match.group(1))
    return None


def file_one(finding, shots, release):
    """(number, error)."""
    made = run("bash", str(HERE / "admin-feedback-issue.sh"), "create", finding["title"].strip(), body_of(finding, release))
    match = re.search(r"/issues/(\d+)", made.stdout)
    if made.returncode != 0 or not match:
        return None, (made.stderr or made.stdout).strip()[:200] or f"exit {made.returncode}"
    number = int(match.group(1))
    names = finding.get("screenshots") or []
    if names:
        links = run("bash", str(HERE / "pr-evidence.sh"), "add", str(number), *[str(shots / n) for n in names])
        if links.returncode == 0 and links.stdout.strip():
            run("gh", "issue", "comment", str(number), "--repo", "davidortinau/SentenceStudio",
                "--body", "## Evidence\n\n" + links.stdout.strip())
    return number, ""


def issues(findings_file, shots, release, most):
    try:
        findings = json.loads(pathlib.Path(findings_file).read_text(encoding="utf-8"))
    except (OSError, ValueError) as error:
        print(f"FUZZ: the findings could not be read ({type(error).__name__})")
        return 1
    if not isinstance(findings, list):
        print("FUZZ: the findings are not a list")
        return 1
    if not findings:
        print("FUZZ: nothing found")
        return 0
    filed = 0
    for finding in findings:
        title = (finding.get("title") if isinstance(finding, dict) else None) or "(no title)"
        why = problem_of(finding, shots)
        if why:
            print(f"FUZZ: left out ({why}) {title}")
            continue
        try:
            number = already_filed(title)
        except SearchFailed as error:
            print(f"FUZZ: left out (the search for an issue already filed failed: {error}) {title}")
            continue
        if number is not None:
            print(f"FUZZ: already filed #{number} {title}")
            continue
        if filed >= most:
            print(f"FUZZ: left out (more than {most} this run) {title}")
            continue
        number, error = file_one(finding, shots, release)
        if number is None:
            print(f"FUZZ: left out (could not be filed: {error}) {title}")
            continue
        filed += 1
        print(f"FUZZ: filed #{number} {title}")
    return 0


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    sub = parser.add_subparsers(dest="command", required=True)
    cmd = sub.add_parser("issues")
    cmd.add_argument("--findings", required=True)
    cmd.add_argument("--shots", required=True)
    cmd.add_argument("--release", required=True)
    cmd.add_argument("--max", type=int, default=5)
    args = parser.parse_args(argv[1:])
    return issues(args.findings, pathlib.Path(args.shots), args.release, args.max)


if __name__ == "__main__":
    sys.exit(main(sys.argv))
