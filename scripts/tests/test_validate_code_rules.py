import importlib.util
import pathlib
import unittest

SPEC = importlib.util.spec_from_file_location(
    "validate_code_rules", pathlib.Path(__file__).resolve().parent.parent / "validate-code-rules.py")
rules = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(rules)


class EmptyCatchTests(unittest.TestCase):
    def test_bare_empty_catch_is_found(self):
        self.assertEqual(rules.check_text("try { a(); }\ncatch { }\n"), [(2, "empty-catch")])

    def test_catch_of_exception_with_only_a_comment_is_found(self):
        text = "try { a(); }\ncatch (Exception ex)\n{\n    // ignore\n}\n"
        self.assertEqual(rules.check_text(text), [(2, "empty-catch")])

    def test_specific_exception_is_allowed(self):
        self.assertEqual(rules.check_text("try { a(); } catch (IOException) { }\n"), [])

    def test_catch_that_logs_is_allowed(self):
        self.assertEqual(rules.check_text("try { a(); } catch (Exception ex) { log(ex); }\n"), [])

    def test_marker_on_the_line_above_allows_it(self):
        text = "// code-rules: allow empty-catch (crash handler)\ntry { a(); } catch { }\n"
        self.assertEqual(rules.check_text(text), [])

    def test_block_marker_allows_everything_between(self):
        text = ("// code-rules: allow empty-catch begin\n"
                "try { a(); } catch { }\n\n\ntry { b(); } catch { }\n"
                "// code-rules: allow empty-catch end\n"
                "try { c(); } catch { }\n")
        self.assertEqual(rules.check_text(text), [(7, "empty-catch")])


class EmojiTests(unittest.TestCase):
    def test_emoji_in_a_log_message_is_found(self):
        self.assertEqual(rules.check_text('_logger.LogDebug("\U0001F4CA Loaded {Count}", n);\n'), [(1, "emoji")])

    def test_symbol_in_dingbat_range_is_found(self):
        self.assertEqual(rules.check_text('var mark = "✅";\n'), [(1, "emoji")])

    def test_korean_and_arrows_are_not_emoji(self):
        self.assertEqual(rules.check_text('var s = "안녕 → ×";\n'), [])

    def test_marker_allows_data(self):
        text = 'var music = new[] { "♪" }; // code-rules: allow emoji (transcript data)\n'
        self.assertEqual(rules.check_text(text), [])


class RazorAsyncVoidTests(unittest.TestCase):
    def test_async_void_not_subscribed_is_found(self):
        text = "@code {\n    private async void Save() { await x; }\n}\n"
        self.assertEqual(rules.check_text(text, razor=True), [(2, "async-void")])

    def test_async_void_subscribed_to_an_event_is_an_event_handler(self):
        text = "@code {\n    void Init() { Svc.Changed += OnChanged; }\n    private async void OnChanged() { await x; }\n}\n"
        self.assertEqual(rules.check_text(text, razor=True), [])

    def test_csharp_files_are_left_to_the_analyzer(self):
        self.assertEqual(rules.check_text("private async void Save() { }\n"), [])


class MoreEmojiTests(unittest.TestCase):
    def test_media_glyphs_used_as_emoji_are_found(self):
        for glyph in ("\u25b6", "\u25c0", "\u23ed", "\u2705\ufe0f"):
            self.assertEqual(rules.check_text(f'Trace("{glyph}Start");\n'), [(1, "emoji")], glyph)

    def test_plain_bullets_and_shapes_are_not(self):
        self.assertEqual(rules.check_text('var s = "\u2022 \u25cf \u25a0";\n'), [])


class CSharpRuleTests(unittest.TestCase):
    def check(self, text):
        return [rule for _, rule in rules.check_text(text, csharp=True)]

    def test_raw_ddl_in_a_string_is_found(self):
        self.assertEqual(self.check('cmd.CommandText = $"ALTER TABLE \\"{t}\\" ADD COLUMN x";\n'), ["raw-ddl"])

    def test_raw_ddl_in_a_verbatim_or_raw_string_is_found(self):
        verbatim = 'cmd.CommandText = @"\n    ALTER TABLE ""Word"" ADD COLUMN x";\n'
        raw = 'var sql = """\n    CREATE TABLE IF NOT EXISTS t (x int)\n    """;\n'
        self.assertEqual(self.check(verbatim), ["raw-ddl"])
        self.assertEqual(self.check(raw), ["raw-ddl"])

    def test_a_block_allows_exactly_the_statements_it_names(self):
        def block(count, statements):
            body = "".join(f'Run("ALTER TABLE t{i} ADD COLUMN x");\n' for i in range(statements))
            return f"// code-rules: allow raw-ddl begin (legacy; {count})\n{body}// code-rules: allow raw-ddl end\n"
        self.assertEqual(self.check(block("2 statements", 2)), [])
        self.assertEqual(self.check(block("2 statements", 3)), ["raw-ddl"])
        self.assertEqual(self.check(block("1 statement", 1)), [])
        self.assertEqual(self.check(block("no count", 1)), ["raw-ddl"])

    def test_ddl_words_outside_a_string_are_not(self):
        self.assertEqual(self.check("// we never ALTER TABLE here\nvar x = 1;\n"), [])

    def test_logging_the_drift_warning_instead_of_throwing_is_found(self):
        self.assertEqual(self.check("o.ConfigureWarnings(w => w.Log(CoreEventId.X, RelationalEventId.PendingModelChangesWarning));\n"),
                         ["pending-model-changes"])

    def test_ignoring_the_drift_warning_is_found(self):
        self.assertEqual(self.check("o.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));\n"),
                         ["pending-model-changes"])

    def test_singleton_context_is_found(self):
        self.assertEqual(self.check("services.AddSingleton<ApplicationDbContext>();\n"), ["singleton-dbcontext"])


class HistoryCommentTests(unittest.TestCase):
    def test_a_dated_attribution_or_a_date_in_a_comment_is_found(self):
        self.assertEqual(rules.check_text("// Words stay hidden (Captain, 2026-11-06).\nvar x = 1;\n", csharp=True),
                         [(1, "history-comment")])
        self.assertEqual(rules.check_text("    /// Seen on the phone 2026-11-30.\n", csharp=True), [(1, "history-comment")])

    def test_the_reason_alone_and_dates_in_code_are_not(self):
        self.assertEqual(rules.check_text("// Only the server decides word owners.\n", csharp=True), [])
        self.assertEqual(rules.check_text('var since = DateOnly.Parse("2026-11-06");\n', csharp=True), [])
        self.assertEqual(rules.check_text("// Ask the Captain before installing on his phone.\n", csharp=True), [])



class BrandNameTests(unittest.TestCase):
    def test_the_name_with_a_capital_is_found_and_lowercase_is_not(self):
        self.assertEqual(rules.check_text("<value>Welcome to Moeum</value>\n"), [(1, "brand-name")])
        self.assertEqual(rules.check_text("<value>moeum v{0}</value>\n"), [])

    def test_the_name_an_app_shows_is_checked(self):
        self.assertEqual(rules.check_name(["<ApplicationTitle>Moeum</ApplicationTitle>"]), [(1, "brand-name")])


if __name__ == "__main__":
    unittest.main()
