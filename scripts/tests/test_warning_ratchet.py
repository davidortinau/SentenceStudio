import importlib.util
import pathlib
import unittest

SPEC = importlib.util.spec_from_file_location(
    "warning_ratchet", pathlib.Path(__file__).resolve().parent.parent / "warning-ratchet.py")
ratchet = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(ratchet)

LOG = """\
/home/runner/work/x/x/src/SentenceStudio.Shared/A.cs(10,5): warning CS0618: 'X' is obsolete [/home/runner/work/x/x/src/SentenceStudio.Shared/SentenceStudio.Shared.csproj]
/home/runner/work/x/x/src/SentenceStudio.Shared/A.cs(10,5): warning CS0618: 'X' is obsolete [/home/runner/work/x/x/src/SentenceStudio.Shared/SentenceStudio.Shared.csproj]
/Users/me/repo/src/SentenceStudio.Api/B.cs(3,1): warning CS8602: Dereference of a possibly null reference. [/Users/me/repo/src/SentenceStudio.Api/SentenceStudio.Api.csproj::TargetFramework=net10.0]
/Users/me/repo/src/SentenceStudio.Api/SentenceStudio.Api.csproj : warning NU1903: Package 'P' has a known vulnerability [/Users/me/repo/src/SentenceStudio.Api/SentenceStudio.Api.csproj]
Build succeeded.
"""


class CountTests(unittest.TestCase):
    def test_each_warning_is_counted_once_per_project_and_code_and_nuget_is_left_out(self):
        self.assertEqual(ratchet.counts(LOG), {
            "SentenceStudio.Shared": {"CS0618": 1},
            "SentenceStudio.Api": {"CS8602": 1},
        })

    def test_a_rise_and_a_new_code_fail_a_fall_passes(self):
        before = {"P": {"CS1": 2, "CS2": 1}}
        rises, falls = ratchet.compare({"P": {"CS1": 3, "CS3": 1}}, before)
        self.assertEqual(rises, ["P CS1: 2 -> 3", "P CS3: 0 -> 1"])
        self.assertEqual(falls, ["P CS2: 1 -> 0"])


class ConfigFaultTests(unittest.TestCase):
    def test_a_broken_analyzer_config_fails_the_check(self):
        import tempfile, os
        with tempfile.NamedTemporaryFile("w", suffix=".log", delete=False) as log:
            log.write("CSC : warning MultipleGlobalAnalyzerKeys: Multiple global analyzer config files set the same key\n")
        try:
            self.assertEqual(ratchet.main(["x", "check", "Api", log.name]), 1)
        finally:
            os.unlink(log.name)


if __name__ == "__main__":
    unittest.main()
