// Issue 478: the switch that runs one case alone (VIEW_TESTS_ONLY, read in Main.cs where the
// cases are picked). The case here runs this program in a process of its own with the switch
// set, twice:
//
// - Naming the font omission case (issue 400). That case starts the program three more times
//   against folders of its own, and those runs inherit the switch. They used to read it,
//   pick nothing and end with exit 0, so the omission case failed whenever it was run alone. It
//   passes only when its three runs each end as it expects, so its PASS line is the proof that
//   all three ran.
// - Naming no case. The program then drew nothing, printed "0 passed, 0 failed." and ended
//   with exit 0, which a misspelled or renamed case's name turned into a green run. It must
//   say that no case has the name and end with an exit code of its own.
static class Issue478OneCaseAloneCases
{
    internal const string Variable = "VIEW_TESTS_ONLY";
    internal const string NoCaseNamed = "No case is named";
    internal const int NoCaseExit = 2;

    internal static (string Name, Action Test)[] Cases(string fontsLeftOutCase) =>
    [
        ("One case alone: the switch runs the case it names and no other, the font omission case through its three runs, and a name no case has runs nothing and fails (issue 478)", () =>
        {
            var (exit, output) = Alone(fontsLeftOutCase);
            if (exit != 0 || !output.Contains($"PASS {fontsLeftOutCase}") || !output.Contains("1 passed, 0 failed."))
                throw new Exception($"Run alone by its exact name, the font omission case does not pass as the one case run (exit {exit}): {output}");

            const string unknown = "A name no case has";
            (exit, output) = Alone(unknown);
            if (exit != NoCaseExit || !output.Contains($"{NoCaseNamed} \"{unknown}\"")
                || output.Split('\n').Any(line => line.StartsWith("PASS ") || line.StartsWith("FAIL ") || line.Contains(" passed, ")))
                throw new Exception($"Given a name no case has, the program does not say so and end with exit {NoCaseExit} without running a case (exit {exit}): {output}");
        }),
    ];

    static (int Exit, string Output) Alone(string name)
    {
        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath
            ?? throw new Exception("This program's own path is not known."))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment[Variable] = name;
        using var process = System.Diagnostics.Process.Start(start)
            ?? throw new Exception("The program did not start in a process of its own.");
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        // The omission case's own three runs have two minutes each.
        if (!process.WaitForExit(400_000))
        {
            process.Kill();
            throw new Exception($"The program run for one case alone did not end in time: {name}");
        }
        return (process.ExitCode, output + errors.Result);
    }
}
