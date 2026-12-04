import importlib.util
import pathlib
import unittest

SPEC = importlib.util.spec_from_file_location(
    "validate_pr_evidence", pathlib.Path(__file__).resolve().parent.parent / "validate-pr-evidence.py")
evidence = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(evidence)

SHOT = ("![quiz](https://raw.githubusercontent.com/davidortinau/SentenceStudio/"
        + "a" * 40 + "/issue-12/20261203T000000Z-quiz.jpg)")


class EvidenceTests(unittest.TestCase):
    def test_no_ui_change_needs_nothing(self):
        self.assertEqual(evidence.says("", ["src/SentenceStudio.Shared/Services/X.cs"]), "")

    def test_ui_change_without_a_section_fails(self):
        self.assertIn("no \"## Evidence\"", evidence.says("## Summary\nx\n", ["src/SentenceStudio.UI/Pages/Index.razor"]))

    def test_a_screenshot_from_the_evidence_branch_passes(self):
        body = f"## Summary\nx\n\n## Evidence\n\n{SHOT}\n\n## Activity log\n..."
        self.assertEqual(evidence.says(body, ["src/SentenceStudio.Native.iOS/Features/Quiz/QuizScreen.cs"]), "")

    def test_a_reasoned_none_passes(self):
        body = "## Evidence\n\nEvidence: none - only the accessibility identifier changed\n"
        self.assertEqual(evidence.says(body, ["src/SentenceStudio.Native.Android/AndroidSliceShell.Quiz.Compose.cs"]), "")

    def test_an_empty_section_or_an_outside_image_fails(self):
        body = "## Evidence\n\n![x](https://example.com/x.png)\n"
        self.assertIn("no screenshot", evidence.says(body, ["src/SentenceStudio.Shared/Resources/Strings/AppResources.resx"]))

    def test_an_image_in_another_section_does_not_count(self):
        body = f"## Summary\n{SHOT}\n\n## Evidence\n\nsee above\n"
        self.assertIn("no screenshot", evidence.says(body, ["src/SentenceStudio.UI/Shared/Toast.razor"]))


class WiderPathTests(unittest.TestCase):
    def test_code_behind_styles_and_native_files_count_as_ui(self):
        for path in ("src/SentenceStudio.UI/Pages/Quiz.razor.cs",
                     "src/SentenceStudio.WebApp/Components/Layout/MainLayout.razor.css",
                     "src/SentenceStudio.Native.Android/AndroidSamCards.cs",
                     "src/SentenceStudio.Native.iOS/Features/Sam/SamScreen.cs"):
            self.assertEqual(evidence.ui_files([path]), [path], path)

    def test_ios_platform_services_do_not(self):
        self.assertEqual(evidence.ui_files(["src/SentenceStudio.Native.iOS/Platform/NativeKeychain.cs",
                                            "src/SentenceStudio.Native.iOS/Program.cs"]), [])

    def test_a_heading_with_words_after_it_counts(self):
        body = "## Evidence (screenshots)\n\nEvidence: none - only the automation ID changed\n"
        self.assertEqual(evidence.says(body, ["src/SentenceStudio.UI/Pages/Index.razor"]), "")


if __name__ == "__main__":
    unittest.main()
