using Microsoft.SwiftUI.Next.Elements;

namespace SentenceStudio.Native.iOS.Next;

internal sealed class NextAppComponent : Component, IDisposable
{
    private readonly NextApplicationController _controller;
    private readonly ReadinessComponent _readiness;
    private readonly SignInComponent _signIn;
    private readonly QuizSettingsComponent _quiz;
    private readonly AppearanceComponent _appearance;
    private readonly QuizComponent _vocabQuiz;
    private readonly SkillsListComponent _skillsList;
    private readonly SkillFormComponent _skillAdd;
    private readonly SkillFormComponent _skillEdit;
    private readonly VocabularyListComponent _vocabularyList;
    private readonly VocabularyWordComponent _wordAdd;
    private readonly VocabularyWordComponent _wordEdit;
    private readonly VocabularyDuplicatesComponent _duplicates;
    private readonly MinimalPairsListComponent _pairsList;
    private readonly MinimalPairsCreateComponent _pairCreate;
    private readonly MinimalPairsSessionComponent _pairSession;

    internal NextAppComponent(NextApplicationController controller)
    {
        _controller = controller;
        _readiness = new ReadinessComponent(controller);
        // Password recovery and registration screens arrive in slice 8 (onboarding).
        _signIn = new SignInComponent(controller, PasswordField, forgotPassword: null, createAccount: null);
        _quiz = new QuizSettingsComponent(() => controller.Settings, NextApplicationController.Text,
            controller.SelectVoiceLanguage, controller.EditQuiz, controller.SaveQuiz);
        _appearance = new AppearanceComponent(() => controller.Style, () => controller.Settings,
            NextApplicationController.Text, controller.SelectTheme, controller.SelectMode,
            controller.SetFontScale);
        _vocabQuiz = new QuizComponent(controller);
        _skillsList = new SkillsListComponent(controller);
        _skillAdd = new SkillFormComponent(controller, creating: true);
        _skillEdit = new SkillFormComponent(controller, creating: false);
        _vocabularyList = new VocabularyListComponent(controller);
        _wordAdd = new VocabularyWordComponent(controller, creating: true);
        _wordEdit = new VocabularyWordComponent(controller, creating: false);
        _duplicates = new VocabularyDuplicatesComponent(controller);
        _pairsList = new MinimalPairsListComponent(controller);
        _pairCreate = new MinimalPairsCreateComponent(controller);
        _pairSession = new MinimalPairsSessionComponent(controller);
        controller.Changed += OnChanged;
    }

    // Source ApplicationScene: the theme's tint, text, page colours and mode around the whole app.
    protected override Element Body() => _controller.Style.Root("native.app.theme", Content(),
        _controller.ChangeDynamicType, _controller.ChangeViewportWidth);

    private VStack Content() => new("native.app.root")
    {
        Children = _controller.IsLaunching
            ? [new Progress("native.app.loading")
            {
                Title = NextApplicationController.Text("Common_Loading")
            }]
            : IsWaitingForSync ? [new ComponentHost("native.auth.sync", _readiness)]
            : _controller.HasAuthenticatedShell ? [Shell()]
            : [new ComponentHost("native.auth.signin", _signIn)]
    };

    // Source ApplicationScene.InstallTabs: Study, Library and Settings in a tab bar, each with its
    // own navigation path. Sam joins the bar in its slice.
    private Tabs Shell()
    {
        var text = NextApplicationController.Text;
        return new Tabs("native.shell")
        {
            Selection = _controller.SelectedTab,
            Style = "tabBarOnly",
            Changed = _controller.SelectTab,
            Children =
            [
                new Tab(NextApplicationController.StudyTab)
                {
                    Title = text("Nav_Study"), Symbol = "graduationcap", Children = [StudyStack()]
                },
                new Tab(NextApplicationController.LibraryTab)
                {
                    Title = text("Nav_Library"), Symbol = "books.vertical", Children = [LibraryStack()]
                },
                new Tab(NextApplicationController.SettingsTab)
                {
                    Title = text("Settings_Title"), Symbol = "gearshape", Children = [SettingsStack()]
                },
            ],
        };
    }

    private NavigationStack StudyStack()
    {
        var text = NextApplicationController.Text;
        var title = text(_controller.Dashboard.IsNewUser ? "Dashboard_Welcome" : "Nav_Study");
        Element? page = _controller.IsActivityOpen
            ? _controller.IsActivityPopPending ? null : ActivityPage()
            : _controller.IsQuizOpen ? new ComponentHost("native.quiz.host", _vocabQuiz)
            : null;
        return new NavigationStack("native.study.stack")
        {
            Children = [new Form("native.shell.home")
            {
                Title = title,
                Children = [.. DashboardSections.Create(_controller)],
            }],
            Path = page is null ? [] : [page],
            // A refused pop (a save failure keeps the quiz open) keeps the page in the path,
            // and the next render shows it again.
            PathChanged = count =>
            {
                if (count > 0)
                    return;
                if (_controller.IsActivityOpen)
                    _controller.LeaveActivity();
                else if (_controller.IsQuizOpen)
                    _controller.LeaveQuiz();
            },
        };
    }

    // Source ApplicationScene.Library LibraryList: one row per page with its count. Resources
    // (slice 5) join as their page is ported.
    private NavigationStack LibraryStack()
    {
        var text = NextApplicationController.Text;
        var skills = _controller.Skills;
        var vocabulary = _controller.Vocabulary;
        var path = new List<Element>();
        var vocabularyFormOpen = false;
        var duplicatesShown = false;
        var pairsOpen = _controller.IsPairsOpen;
        var pairsChild = _controller.HasPairsChild;
        if (pairsOpen)
        {
            path.Add(new ComponentHost("native.minimalpairs.host", _pairsList));
            if (pairsChild)
                path.Add(_controller.PairsState.Page == NativeMinimalPairsPage.Create
                    ? new ComponentHost("native.minimalpairs.create.host", _pairCreate)
                    : new ComponentHost("native.minimalpairs.session.host", _pairSession));
        }
        else if (vocabulary is not null)
        {
            path.Add(new ComponentHost("native.vocabulary.host", _vocabularyList));
            vocabularyFormOpen = vocabulary.IsFormOpen;
            // A copy opened from Clean Up Duplicates returns to it; a word from the list closes it.
            duplicatesShown = vocabulary.DuplicatePanel is not null
                && (!vocabularyFormOpen || vocabulary.WordFromDuplicates);
            if (duplicatesShown)
                path.Add(new ComponentHost("native.vocabulary.duplicates.host", _duplicates));
            if (vocabularyFormOpen)
                path.Add(vocabulary.IsCreatingWord
                    ? new ComponentHost("native.vocabulary.add.host", _wordAdd)
                    : new ComponentHost("native.vocabulary.edit.host", _wordEdit));
        }
        else if (skills is not null)
        {
            path.Add(new ComponentHost("native.skills.host", _skillsList));
            if (skills.IsFormOpen)
                path.Add(skills.FormState.Creating
                    ? new ComponentHost("native.skills.add.host", _skillAdd)
                    : new ComponentHost("native.skills.edit.host", _skillEdit));
        }
        var shown = path.Count;
        return new NavigationStack("native.library.stack")
        {
            Children = [new Form("native.library.list")
            {
                Title = text("Nav_Library"),
                Children = [new Section("native.library.rows")
                {
                    Children =
                    [
                        LibraryRow("native.library.row.vocabulary", "character.book.closed", "Nav_Vocabulary",
                            _controller.LibraryVocabularyCount, _controller.OpenVocabulary),
                        LibraryRow("native.library.row.skills", "target", "Nav_Skills",
                            _controller.LibrarySkillCount, _controller.OpenSkills),
                        LibraryRow("native.library.row.minimal-pairs", "waveform", "Nav_MinimalPairs",
                            _controller.LibraryPairCount, OpenMinimalPairs),
                    ],
                }],
            }],
            Path = [.. path],
            PathChanged = count =>
            {
                if (pairsOpen)
                {
                    if (count == 0)
                        _controller.CloseMinimalPairs();
                    else if (count < shown && pairsChild)
                        _controller.ClosePairsChild();
                    return;
                }
                if (vocabulary is not null)
                {
                    if (count == 0)
                        _controller.CloseVocabulary();
                    else if (count < shown && vocabularyFormOpen)
                    {
                        _controller.CloseVocabularyWord();
                        if (duplicatesShown && count == 1)
                            _controller.CloseVocabularyDuplicates();
                    }
                    else if (count < shown && duplicatesShown)
                        _controller.CloseVocabularyDuplicates();
                    return;
                }
                if (count == 0)
                    _controller.CloseSkills();
                else if (count == 1 && skills is { IsFormOpen: true })
                    _controller.CloseSkillForm();
            },
        };
    }

    private void OpenMinimalPairs()
    {
        _pairsList.Reset();
        _controller.OpenMinimalPairs();
    }

    private static Element LibraryRow(string id, string symbol, string titleKey, int? count, Action open)
    {
        var text = NextApplicationController.Text;
        return new Button(id)
        {
            Action = open,
            Children = [new HStack(id + ".label")
            {
                Children =
                [
                    new Symbol(id + ".icon") { Name = symbol },
                    new Text(id + ".title") { Value = text(titleKey) },
                    new Spacer(id + ".spacer"),
                    new Caption(id + ".count")
                    {
                        Value = count?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty
                    },
                ],
            }],
        };
    }

    private NavigationStack SettingsStack()
    {
        var text = NextApplicationController.Text;
        return new NavigationStack("native.settings.stack")
        {
            Children = [new Form("native.settings.home")
            {
                Title = text("Settings_Title"),
                Children =
                [
                    new Section("native.shell.settings")
                    {
                        Children =
                        [
                            new ActionButton("native.settings.row.appearance")
                            {
                                Title = text("Settings_AppearanceSection"),
                                Symbol = "paintbrush",
                                IsEnabled = !_controller.IsBusy,
                                Action = _controller.OpenAppearance,
                            },
                            new ActionButton("native.shell.settings.voice-quiz")
                            {
                                Title = text("Settings_VoiceQuizSection"),
                                Symbol = "speaker.wave.2",
                                IsEnabled = !_controller.IsBusy,
                                Action = _controller.OpenVoiceQuiz,
                            },
                        ],
                    },
                    new Section("native.shell.account")
                    {
                        Children = [new ActionButton("native.shell.signout")
                        {
                            Title = text("Nav_Logout"),
                            Symbol = "rectangle.portrait.and.arrow.right",
                            IsEnabled = !_controller.IsBusy,
                            Action = _controller.SignOut,
                        }],
                    },
                ],
            }],
            Path = _controller.SettingsPage switch
            {
                NativeSettingsPage.Appearance =>
                    [new ComponentHost("native.settings.appearance.host", _appearance)],
                NativeSettingsPage.VoiceQuiz => [new ComponentHost("native.settings.host", _quiz)],
                _ => [],
            },
            PathChanged = count =>
            {
                if (count == 0 && _controller.SettingsPage is not null)
                    _controller.CloseVoiceQuiz();
            },
        };
    }

    // Source ActivityOpenFailureView: the shared error with Go Back when the open threw.
    private Element ActivityPage()
    {
        var activity = _controller.Activity!;
        if (!_controller.HasActivityOpenFailed)
            return new ComponentHost(_controller.ActivityHostId, activity.Component);
        var text = NextApplicationController.Text;
        return new Form(_controller.ActivityHostId + ".failed")
        {
            Title = text(activity.TitleKey),
            Children = [new Section("native.activity.open-failed")
            {
                Children =
                [
                    new Text("native.activity.open-failed.message") { Value = text(NativeText.UnexpectedError) },
                    new ActionButton("native.activity.open-failed.back")
                    {
                        Title = text("Common_GoBack"),
                        Symbol = "chevron.backward",
                        IsEnabled = !_controller.IsBusy,
                        Action = _controller.ExitActivity,
                    },
                ],
            }],
        };
    }

    // Source SignInView.SecretField: the field beside its label, with the show/hide button at
    // the row's end (its own target, so tapping the field does not toggle it).
    private Element PasswordField()
    {
        var text = NextApplicationController.Text;
        var enabled = !_controller.IsBusy;
        var label = text(NativeText.Password);
        var placeholder = text("Common_PasswordPlaceholder");
        Element input = _controller.ShowPassword
            ? new TextField(NativeAccess.Password + ".visible")
            {
                Placeholder = placeholder, Value = _controller.Password, IsEnabled = enabled,
                Changed = _controller.ChangePassword,
            }
            : new SecureField(NativeAccess.Password)
            {
                Placeholder = placeholder, Value = _controller.Password, IsEnabled = enabled,
                Changed = _controller.ChangePassword,
            };
        return new LabeledContent("native.auth.password.row")
        {
            Title = label,
            Children =
            [
                input,
                new Button(NativeAccess.PasswordVisibility)
                {
                    Action = _controller.TogglePassword,
                    Children = [new Symbol(NativeAccess.PasswordVisibility + ".icon")
                    {
                        Name = _controller.ShowPassword ? "eye.slash" : "eye"
                    }],
                },
            ],
        };
    }

    private bool IsWaitingForSync => _controller.Auth is
        { UserId: not null, Phase: NativePhase.Loading or NativePhase.PendingSync };

    private void OnChanged()
    {
        // An event re-renders only the component that owns the node, so state from the
        // controller must render each mounted child component as well.
        if (_controller.IsLaunching) { }
        else if (IsWaitingForSync)
            _readiness.Render("readiness");
        else if (_controller.HasAuthenticatedShell)
        {
            // Each tab keeps its own page, so both can be mounted at once.
            if (_controller.IsActivityOpen && !_controller.HasActivityOpenFailed)
                _controller.Activity!.Component.Render("activity");
            else if (_controller.IsQuizOpen)
                _vocabQuiz.Render("quiz");
            if (_controller.SettingsPage == NativeSettingsPage.Appearance)
                _appearance.Render("appearance");
            else if (_controller.SettingsPage == NativeSettingsPage.VoiceQuiz)
                _quiz.Render("settings");
            if (_controller.Skills is { } skills)
            {
                _skillsList.Render("skills");
                if (skills.IsFormOpen)
                    (skills.FormState.Creating ? _skillAdd : _skillEdit).Render("skill-form");
            }
            if (_controller.IsPairsOpen)
            {
                _pairsList.Render("minimal-pairs");
                if (_controller.HasPairsChild)
                    (_controller.PairsState.Page == NativeMinimalPairsPage.Create ? (Component)_pairCreate
                        : _pairSession).Render("minimal-pairs-child");
            }
            if (_controller.Vocabulary is { } vocabulary)
            {
                _vocabularyList.Render("vocabulary");
                if (vocabulary.DuplicatePanel is not null
                    && (!vocabulary.IsFormOpen || vocabulary.WordFromDuplicates))
                    _duplicates.Render("vocabulary-duplicates");
                if (vocabulary.IsFormOpen)
                    (vocabulary.IsCreatingWord ? _wordAdd : _wordEdit).Render("vocabulary-word");
            }
        }
        else
            _signIn.Render("sign-in");
        Render("application");
    }

    public void Dispose() => _controller.Changed -= OnChanged;
}
