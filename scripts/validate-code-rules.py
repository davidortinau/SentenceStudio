#!/usr/bin/env python3
"""Code rules no analyzer covers, checked over the source tree (docs/quality-gates.md).

    scripts/validate-code-rules.py [ROOT]                     check
    scripts/validate-code-rules.py --update-baseline [ROOT]   record today's known findings

Rules:
  empty-catch  A catch of every exception (`catch`, `catch (Exception)`) whose block holds
               nothing: the failure disappears. Catch the specific exception you expect, or
               log it (AGENTS.md, Errors and logging).
  emoji        An emoji in source: UI text, log messages and comments carry none
               (AGENTS.md, Native UI rules).

A deliberate exception is marked in the code, so it is visible where it is:
  `code-rules: allow <rule>` on the line or the line above, or a block between
  `code-rules: allow <rule> begin` and `code-rules: allow <rule> end`.

Findings already in the code when a rule arrived are listed by file in
scripts/code-rules-baseline.json and do not fail the check; a file with more than its listed
count does, and so does any finding in a file not listed. The list only goes down: clear old
findings, then run --update-baseline.

Prints one line for each failing finding as path:line: rule: what to do, and exits 1 when there
is one.
"""
import json
import pathlib
import re
import sys

SOURCE_GLOBS = ("*.cs", "*.razor", "*.cshtml", "*.resx")
SKIP_PARTS = {"obj", "bin", "node_modules", "Migrations", "CompiledModels"}

EMPTY_CATCH = re.compile(
    r"catch(\s*\(\s*(System\.)?Exception(\s+\w+)?\s*\))?\s*\{(\s|//[^\n]*\n|/\*.*?\*/)*\}",
    re.S,
)
EMOJI = re.compile("[\U0001F300-\U0001FAFF☀-➿⬀-⯿]")

MESSAGES = {
    "empty-catch": "an empty catch of every exception hides the failure; catch the specific exception, or log it",
    "emoji": "no emoji in UI text, logs or comments; use words",
}


def allowed_lines(lines, rule):
    """Line numbers (1-based) a marker allows for `rule`."""
    allowed, inside = set(), False
    for number, line in enumerate(lines, 1):
        marker = f"code-rules: allow {rule}"
        if f"{marker} begin" in line:
            inside = True
        if inside:
            allowed.add(number)
        elif marker in line:
            allowed.update((number, number + 1))
        if f"{marker} end" in line:
            inside = False
    return allowed


def check_text(text):
    """Findings in one file's text, as (line, rule) pairs."""
    lines = text.splitlines()
    findings = []
    allowed = allowed_lines(lines, "empty-catch")
    for match in EMPTY_CATCH.finditer(text):
        line = text.count("\n", 0, match.start()) + 1
        if line not in allowed:
            findings.append((line, "empty-catch"))
    allowed = allowed_lines(lines, "emoji")
    for number, line in enumerate(lines, 1):
        if EMOJI.search(line) and number not in allowed:
            findings.append((number, "emoji"))
    return sorted(findings)


def source_files(root):
    for pattern in SOURCE_GLOBS:
        for path in (root / "src").rglob(pattern):
            if not SKIP_PARTS.intersection(path.relative_to(root).parts):
                yield path


def findings_by_file(root):
    """{relative path: {rule: [lines]}} for every file with a finding."""
    found = {}
    for path in sorted(source_files(root)):
        text = path.read_text(encoding="utf-8-sig", errors="replace")
        for line, rule in check_text(text):
            found.setdefault(str(path.relative_to(root)), {}).setdefault(rule, []).append(line)
    return found


def main(argv):
    args = argv[1:]
    update = "--update-baseline" in args
    args = [a for a in args if a != "--update-baseline"]
    root = pathlib.Path(args[0] if args else pathlib.Path(__file__).resolve().parent.parent)
    baseline_path = root / "scripts" / "code-rules-baseline.json"
    found = findings_by_file(root)
    if update:
        counts = {f: {r: len(lines) for r, lines in rules.items()} for f, rules in found.items()}
        baseline_path.write_text(json.dumps(counts, indent=2, sort_keys=True) + "\n", encoding="utf-8")
        print(f"baseline: {sum(sum(r.values()) for r in counts.values())} known findings in {len(counts)} files")
        return 0
    baseline = json.loads(baseline_path.read_text(encoding="utf-8")) if baseline_path.exists() else {}
    failing = known = 0
    for path, rules in found.items():
        for rule, lines in rules.items():
            allowed = baseline.get(path, {}).get(rule, 0)
            known += min(allowed, len(lines))
            if len(lines) > allowed:
                where = ", ".join(str(n) for n in lines)
                print(f"{path}:{lines[0]}: {rule}: {MESSAGES[rule]} "
                      f"({len(lines)} in the file at lines {where}; {allowed} known)")
                failing += len(lines) - allowed
    if failing:
        print(f"FAIL: {failing} new code-rule findings (scripts/validate-code-rules.py; docs/quality-gates.md)")
        return 1
    print(f"ok: no new code-rule findings ({known} known, listed in scripts/code-rules-baseline.json)")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
