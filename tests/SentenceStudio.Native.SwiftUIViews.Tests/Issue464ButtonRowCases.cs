using System.Collections.Immutable;
using Microsoft.SwiftUI;
using SentenceStudio.Contracts.LearnerMemory;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Features.Onboarding;
using SentenceStudio.Native.iOS.Features.Sam;
using SentenceStudio.Native.iOS.Styling;

// Issue 464: the rows of buttons that issue 363 listed and did not draw, because their files
// were not compiled into this program. Of the rows that issue names, two files hold rows of
// two or more buttons: Sam's settings (SamSettingsView.Row, used for the delete confirmation,
// the forget-all confirmation, a remembered fact's Edit and Forget, its edit's Save and Cancel,
// and a candidate's Save, Edit and Not now) and onboarding (Back and Next). The others are not
// rows of buttons (the dashboard's two welcome cards, the activity log's progress beside Load
// more, the settings sidebar's symbol, title and chevron inside one button, the account
// views' symbol beside a line of text).
//
// Each row is taken from the page the app builds (SamSettingsView.Sections in a NativeForm
// page, OnboardingView.Page) and drawn alone, as the issue 363 case draws its rows
// (ButtonRowFit in Main.cs: each button by itself, then the row at the width it has). These
// rows are rows of a Form, whose side insets are the system's and cannot be read from the
// built page (RoomInPage refuses a Form), so the room is the screen less FormInsets: 16 points
// of section margin and 20 of row inset on each side, as an inset grouped Form has on a
// phone. That number is this case's assumption, not a measurement of a phone.
//
// What was drawn (2026-12-01): every row is one row at 330 and 402 points in English and
// Korean; the widest is forget everything's two buttons, 205 points of 258 in English. No row
// was changed. Two limits of that drawing: these are system buttons (NativeForm.Bordered,
// Prominent and Destructive set a style and colours and no font), so the app's text size does
// not change them (the same widths at 1 and 1.5), and this macOS host draws a system button at
// the Mac's control size (24 points high), which is smaller than a phone's. What a phone
// draws at the system's larger text sizes is not shown here.
static class Issue464ButtonRowCases
{
    const double FormInsets = 72;

    public static (string Name, Action Test)[] Cases(
        Func<SwiftView, string, SwiftView?> parent,
        Func<SwiftView, double, (double Needed, double Widest, bool OneRow, bool Stacked, string Detail)> fit) =>
    [
        ("Button rows: the buttons of Sam's settings and onboarding's Back and Next are in one row of their Form where they fit it and one under another where they do not, in English and Korean (issue 464)", () =>
        {
            var wrong = new List<string>();
            var (sideBySide, stacked) = (0, 0);
            foreach (var language in new[] { "en", "ko" })
            foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
            foreach (var screen in new[] { 330d, 402d })
            {
                var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
                string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
                var forget = Words("Coach_MemoryForget");
                if (forget == "Coach_MemoryForget" || (language == "ko") != forget.Any(letter => letter >= '가'))
                    throw new Exception($"The app's {language} strings were not read: Forget is \"{forget}\".");
                var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                    AppearanceSelection.Default.WithFontScale(scale)), screen);
                var goal = Fact("f-1", CoachMemoryKind.PersistentStudyGoal);
                var depth = Fact("f-2", CoachMemoryKind.ExplanationDepth);
                var remembered = new NativeSamMemoryState(NativeSamMemoryAvailability.Available,
                    Active: [goal, depth], Candidates: [goal, depth]);
                SwiftView Settings(NativeSamSettingsState? settings, NativeSamMemoryState memory) =>
                    NativeForm.Page(look, SamSettingsView.Sections(look,
                            new NativeSamState(PersonaCulture: language, Settings: settings, Memory: memory),
                            Words, NoActions()),
                        "native.settings.form", "native.settings.screen");
                var rows = new (string Name, string Button, int Buttons, Func<SwiftView> Page)[]
                {
                    ("Sam's settings, delete history: Cancel and the confirm button", "native.sam.settings.delete.cancel", 2,
                        () => Settings(new NativeSamSettingsState(IsAvailable: true, ConfirmingDelete: true), remembered)),
                    ("Sam's settings, forget everything: the confirm button and Cancel", "native.sam.memory.forgetall.confirm", 2,
                        () => Settings(null, remembered with { ConfirmingForgetAll = true })),
                    ("Sam's settings, a remembered goal: Edit and Forget", "native.sam.memory.active.0.edit", 2,
                        () => Settings(null, remembered)),
                    ("Sam's settings, a goal being edited: Save and Cancel", "native.sam.memory.active.0.saveedited", 2,
                        () => Settings(null, remembered with { EditingId = "f-1", EditText = "Travel" })),
                    ("Sam's settings, a suggested goal: Save, Edit and Not now", "native.sam.memory.candidate.0.save", 3,
                        () => Settings(null, remembered with { Tab = NativeSamMemoryTab.Candidates })),
                    ("Sam's settings, a suggested preference: Save and Not now", "native.sam.memory.candidate.1.save", 2,
                        () => Settings(null, remembered with { Tab = NativeSamMemoryTab.Candidates })),
                    ("Onboarding, Back and Next", "native.onboarding.back", 2,
                        () => OnboardingView.Page(look, 3, new NativeOnboardingDraft("Sam", "English", "Korean"),
                            null, false, false, 0, false, Words, _ => { }, () => { }, () => { }, _ => { },
                            () => { }, _ => { })),
                };
                var room = screen - FormInsets;
                foreach (var (name, button, buttons, build) in rows)
                {
                    using var page = build();
                    var row = parent(page, button)
                        ?? throw new Exception($"{name}: the page has no button {button}.");
                    if (row.Kind != "hstack" || row.Children.Count != buttons)
                        throw new Exception($"{name}: {button} is no longer in a row of {buttons}; draw the row it is in now.");
                    var drawn = fit(row, room);
                    var at = $"{name} ({language}, text size {scale:0.##}, {screen} points)";
                    var detail = $"{drawn.Detail}; the room is the screen less {FormInsets} points of Form insets";
                    if (Environment.GetEnvironmentVariable("ISSUE_464_DRAWN") is not null)
                        Console.WriteLine($"     {at}: {(drawn.OneRow ? "one row" : drawn.Stacked ? "stacked" : "neither")}; {detail}");
                    // Within two points of the room either is right: the paint is not the measure.
                    if (drawn.Widest > room)
                        wrong.Add($"{at}: a button by itself is wider than the room, so its label wraps where it stands ({detail})");
                    else if (drawn.Needed <= room - 2 && !drawn.OneRow)
                        wrong.Add($"{at}: the buttons fit one row and are not in it ({detail})");
                    else if (drawn.Needed >= room + 2 && !drawn.Stacked)
                        wrong.Add($"{at}: the buttons do not fit one row and are not one under the other, each at its own size ({detail})");
                    else if (!drawn.OneRow && !drawn.Stacked)
                        wrong.Add($"{at}: the buttons are neither in one row nor one under the other ({detail})");
                    sideBySide += drawn.OneRow ? 1 : 0;
                    stacked += drawn.Stacked ? 1 : 0;
                }
            }
            if (wrong.Count > 0)
                throw new Exception($"{wrong.Count} drawings are wrong: {string.Join("; ", wrong)}.");
            if (sideBySide == 0)
                throw new Exception("The case drew no row side by side.");
        }),
    ];

    static CoachMemoryFactDto Fact(string id, CoachMemoryKind kind) => new(
        id, kind, CoachMemoryStatus.Active, CoachMemoryScope.Global, null, new CoachMemoryValueDto(),
        "Travel", CoachMemoryProvenance.UserConfirmed, 1,
        new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
        null, null, null, null, 1);

    static SamSettingsActions NoActions() => new(
        () => { }, () => { }, () => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { },
        () => { }, () => { }, () => { }, () => { }, () => { });
}
