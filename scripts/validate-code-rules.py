#!/usr/bin/env python3
"""Code rules no analyzer covers, checked over the source tree (docs/quality-gates.md).

    scripts/validate-code-rules.py [ROOT]                     check
    scripts/validate-code-rules.py --update-baseline [ROOT]   record today's known findings

Rules:
  empty-catch  A catch of every exception (`catch`, `catch (Exception)`) whose block holds
               nothing: the failure disappears. Catch the specific exception you expect, or
               log it (AGENTS.md, Product rules).
  emoji        An emoji in source or in the learning content (lib/content): UI text, log
               messages and comments carry none (AGENTS.md, Native UI).
  raw-ddl      CREATE, ALTER or DROP TABLE in a string outside a migration: schema changes go
               through EF migrations for both providers (AGENTS.md, Data, owners and migrations).
  pending-model-changes  Ignoring PendingModelChangesWarning: the check that a model change has
               its migration (AGENTS.md, Data, owners and migrations).
  singleton-dbcontext  A DbContext registered as a singleton (AGENTS.md, Product rules).
  history-comment  A date or a dated attribution in a comment ("Captain, 2026-11-14"): the commit
               and the pull request carry history; a comment says why the code is as it is
               (AGENTS.md, Working style).
  global-json  A committed global.json: it is developer-specific (AGENTS.md, Build, run and verify).
  brand-name   The app's name with a capital. It is written moeum, also at the start of a sentence.
  async-void   An `async void` method in a Razor file that the file does not subscribe to an
               event with `+=`: an exception in it ends the circuit or the app. Return Task;
               Blazor's @onclick, EventCallback and @bind:after all take one. (C# files have
               the AsyncFixer03 analyzer; it does not see Razor.)

A deliberate exception is marked in the code, so it is visible where it is:
  `code-rules: allow <rule>` on the line or the line above, or a block between
  `code-rules: allow <rule> begin` and `code-rules: allow <rule> end`. A raw-ddl block also
  names how many statements it allows ("... begin (why; 12 statements)"); a different count is
  a finding at the block's first line.

Findings already in the code when a rule arrived are listed by file in
scripts/code-rules-baseline.json and do not fail the check; a file with more than its listed
count does, and so does any finding in a file not listed. The list only goes down: clear old
findings, then run --update-baseline.

Prints one line for each failing finding as path:line: rule: what to do, and exits 1 when there
is one.
"""
import json
import subprocess
import pathlib
import re
import sys

SOURCE_GLOBS = ("*.cs", "*.razor", "*.cshtml", "*.resx", "*.html")
CONTENT_GLOBS = ("*.json",)
# Where the name of an app is set; only the name is checked there.
NAME_GLOBS = ("*.csproj", "*.plist", "AndroidManifest*.xml", "strings.xml")
SKIP_PARTS = {"obj", "bin", "node_modules", "Migrations", "CompiledModels", "lib"}

EMPTY_CATCH = re.compile(
    r"catch(\s*\(\s*(System\.)?Exception(\s+\w+)?\s*\))?\s*\{(\s|//[^\n]*\n|/\*.*?\*/)*\}",
    re.S,
)
BRAND_NAME = re.compile(r"\b(Moeum|MOEUM)\b")
EMOJI = re.compile(
    "[\U0001F000-\U0001FAFF\u2600-\u27BF\u2B00-\u2BFF\uFE0F"
    "\u23E9-\u23FA\u231A\u231B\u2328\u23CF\u25B6\u25C0\u25AA\u25AB\u25FB-\u25FE]")
RAZOR_ASYNC_VOID = re.compile(r"async\s+void\s+(\w+)\s*\(")

MESSAGES = {
    "empty-catch": "an empty catch of every exception hides the failure; catch the specific exception, or log it",
    "emoji": "no emoji in UI text, logs or comments; use words",
    "brand-name": "the app's name is all lowercase: moeum",
    "async-void": "async void outside an event handler; return Task (Blazor handlers accept one)",
    "raw-ddl": "a schema change outside a migration; write an EF migration for both providers",
    "pending-model-changes": "do not ignore PendingModelChangesWarning; add the missing migration",
    "singleton-dbcontext": "a DbContext is scoped or made by a factory, never a singleton",
    "global-json": "global.json is developer-specific; remove it from git (it is in .gitignore)",
    "history-comment": "no dates or dated attributions in comments; keep the reason, the commit keeps the history",
}

CS_PATTERNS = {
    # Ignored, or logged instead of thrown: either way the missing migration ships.
    "pending-model-changes": re.compile(r"\b(Ignore|Log)\([^;]*?PendingModelChangesWarning", re.S),
    "singleton-dbcontext": re.compile(r"AddSingleton<\s*\w*DbContext\s*>"),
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


BLOCK_COUNT = re.compile(r"code-rules: allow raw-ddl begin\b.*?\b(\d+) statements?\b")


def ddl_blocks(lines):
    """(begin line, end line, statements it allows or None) for each raw-ddl block."""
    blocks, begin, count = [], None, None
    for number, line in enumerate(lines, 1):
        if "code-rules: allow raw-ddl begin" in line:
            found = BLOCK_COUNT.search(line)
            begin, count = number, int(found.group(1)) if found else None
        elif "code-rules: allow raw-ddl end" in line and begin is not None:
            blocks.append((begin, number, count))
            begin = None
    return blocks


# C# string literals: raw ("""..."""), verbatim (@"...", $@"...", @$"..."), regular and
# interpolated ("...", $"..."). Table DDL inside any of them is a schema change at run time.
STRING_LITERAL = re.compile(
    r'\$*"""[\s\S]*?"""'
    r'|(?:\$@|@\$|@)"(?:[^"]|"")*"'
    r'|\$?"(?:[^"\\\n]|\\.)*"'
)
TABLE_DDL = re.compile(r"\b(CREATE|ALTER|DROP)\s+TABLE\b", re.I)


COMMENT_LINE = re.compile(r"^\s*(//|\*|/\*|<!--|@\*)")
HISTORY = re.compile(r"\b20\d\d-\d\d-\d\d\b|\bCaptain'?s?,? ?\(?20\d\d\b")


def check_text(text, razor=False, csharp=False):
    """Findings in one file's text, as (line, rule) pairs."""
    lines = text.splitlines()
    findings = []
    if csharp or razor:
        allowed = allowed_lines(lines, "history-comment")
        for number, line in enumerate(lines, 1):
            if COMMENT_LINE.match(line) and HISTORY.search(line) and number not in allowed:
                findings.append((number, "history-comment"))
    if csharp:
        allowed = allowed_lines(lines, "raw-ddl")
        statements = []
        for literal in STRING_LITERAL.finditer(text):
            for ddl in TABLE_DDL.finditer(literal.group(0)):
                number = text.count("\n", 0, literal.start() + ddl.start()) + 1
                statements.append(number)
                if number not in allowed:
                    findings.append((number, "raw-ddl"))
        # A block says how many statements it allows ("... begin (why; 12 statements)"), so one
        # added inside it is still found: the block itself is then the finding.
        for begin, end, count in ddl_blocks(lines):
            inside = sum(begin <= number <= end for number in statements)
            if count is None or inside != count:
                findings.append((begin, "raw-ddl"))
        for rule, pattern in CS_PATTERNS.items():
            allowed = allowed_lines(lines, rule)
            for match in pattern.finditer(text):
                number = text.count("\n", 0, match.start()) + 1
                if number not in allowed:
                    findings.append((number, rule))
    if razor:
        allowed = allowed_lines(lines, "async-void")
        for match in RAZOR_ASYNC_VOID.finditer(text):
            line = text.count("\n", 0, match.start()) + 1
            subscribed = re.search(rf"\+=\s*{re.escape(match[1])}\b", text)
            if not subscribed and line not in allowed:
                findings.append((line, "async-void"))
    allowed = allowed_lines(lines, "empty-catch")
    for match in EMPTY_CATCH.finditer(text):
        line = text.count("\n", 0, match.start()) + 1
        if line not in allowed:
            findings.append((line, "empty-catch"))
    allowed = allowed_lines(lines, "emoji")
    for number, line in enumerate(lines, 1):
        if EMOJI.search(line) and number not in allowed:
            findings.append((number, "emoji"))
    return sorted(findings + check_name(lines))


def check_name(lines):
    allowed = allowed_lines(lines, "brand-name")
    return [(number, "brand-name") for number, line in enumerate(lines, 1) if BRAND_NAME.search(line) and number not in allowed]


def source_files(root):
    """Source under src/ (vendored wwwroot/lib left out) and the learning content in lib/content,
    which the apps show as text."""
    for pattern in SOURCE_GLOBS:
        for path in (root / "src").rglob(pattern):
            if not SKIP_PARTS.intersection(path.relative_to(root / "src").parts):
                yield path
    for pattern in CONTENT_GLOBS:
        yield from (root / "lib" / "content").rglob(pattern)


def findings_by_file(root):
    """{relative path: {rule: [lines]}} for every file with a finding."""
    found = {}
    for path in sorted(source_files(root)):
        text = path.read_text(encoding="utf-8-sig", errors="replace")
        for line, rule in check_text(text, razor=path.suffix == ".razor", csharp=path.suffix == ".cs"):
            found.setdefault(str(path.relative_to(root)), {}).setdefault(rule, []).append(line)
    for pattern in NAME_GLOBS:
        for path in sorted((root / "src").rglob(pattern)):
            if SKIP_PARTS.intersection(path.relative_to(root / "src").parts):
                continue
            for line, rule in check_name(path.read_text(encoding="utf-8-sig", errors="replace").splitlines()):
                found.setdefault(str(path.relative_to(root)), {}).setdefault(rule, []).append(line)
    for name in ("global.json", "src/global.json"):
        tracked = subprocess.run(["git", "-C", str(root), "ls-files", "--error-unmatch", name],
                                 capture_output=True).returncode == 0
        if tracked:
            found.setdefault(name, {}).setdefault("global-json", []).append(1)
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
