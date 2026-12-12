#!/usr/bin/env python3
"""Whether a pull request that changes what a learner sees shows it (docs/quality-gates.md).

    scripts/validate-pr-evidence.py <pull-request-number>   check one on GitHub

A pull request that changes UI (Razor, a native screen or presenter, styles, the strings shown)
carries a section "## Evidence" holding either a screenshot from the repository's `evidence`
branch (scripts/pr-evidence.sh prints the Markdown) or one line

    Evidence: none - <why nothing on screen changed>

The feedback check's automatic merge asks this before merging (scripts/admin-feedback-merge.py);
a fix session runs it on its own pull request before it finishes. Exit 0 when it passes, 1 when
it does not, with the reason.
"""
import json
import re
import subprocess
import sys

REPO = "davidortinau/SentenceStudio"

# What a learner sees: the shared and web Razor UI with its code-behind, styles and scripts; every
# C# file of the native heads but their platform services; the native presenters; the strings.
UI_PATHS = re.compile(
    r"^src/("
    r"SentenceStudio\.UI/.*\.(razor|razor\.cs|razor\.css|css|js)"
    r"|SentenceStudio\.WebApp/(Components/.*\.(razor|razor\.cs|razor\.css)|wwwroot/.*\.(css|js))"
    r"|SentenceStudio\.Native\.iOS/(?!Platform/)(?!Program\.cs).*\.cs"
    r"|SentenceStudio\.Native\.Android/.*\.cs"
    r"|SentenceStudio\.Native/.*Presenter[^/]*\.cs"
    r"|SentenceStudio\.Shared/Resources/Strings/AppResources[^/]*\.resx"
    r")$"
)
SECTION = re.compile(r"^##\s+Evidence\b[^\n]*$(.*?)(?=^##\s|\Z)", re.M | re.S)
IMAGE = re.compile(r"!\[[^\]]*\]\(https://raw\.githubusercontent\.com/" + re.escape(REPO) + r"/[0-9a-f]{40}/[^)\s]+\)")
NONE = re.compile(r"^\s*Evidence:\s*none\s*[-—:]\s*(.{12,})$", re.M | re.I)


def ui_files(paths):
    return [path for path in paths if UI_PATHS.match(path)]


def says(body, paths):
    """Why the pull request does not show its UI change, or nothing when it does (or changes no UI)."""
    touched = ui_files(paths)
    if not touched:
        return ""
    section = SECTION.search(body or "")
    if not section:
        return (f"it changes UI ({touched[0]}{' and more' if len(touched) > 1 else ''}) and has no "
                "\"## Evidence\" section: add screenshots with scripts/pr-evidence.sh, or "
                "\"Evidence: none - <why nothing on screen changed>\"")
    text = section.group(1)
    if IMAGE.search(text) or NONE.search(text):
        return ""
    return ("its \"## Evidence\" section has no screenshot from the evidence branch and no "
            "\"Evidence: none - <reason>\" line")


def gh(*args):
    return subprocess.run(["gh", *args], capture_output=True, text=True, check=True).stdout


def main(argv):
    if len(argv) != 2 or not argv[1].isdigit():
        print(__doc__)
        return 2
    number = argv[1]
    body = json.loads(gh("api", f"repos/{REPO}/pulls/{number}", "--jq", "{body}")).get("body") or ""
    paths = [line for line in gh("api", f"repos/{REPO}/pulls/{number}/files?per_page=100", "--paginate",
                                 "--jq", ".[].filename").splitlines() if line]
    reason = says(body, paths)
    if reason:
        print(f"FAIL: pull request {number}: {reason}")
        return 1
    print(f"ok: pull request {number} " + ("shows its UI change" if ui_files(paths) else "changes no UI"))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
