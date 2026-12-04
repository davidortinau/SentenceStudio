using Microsoft.SwiftUI.Next.Elements;

namespace SentenceStudio.Native.iOS.Next;

internal sealed class NextAppComponent : Component, IDisposable
{
    private readonly NextApplicationController _controller;
    private readonly ReadinessComponent _readiness;
    private readonly SignInComponent _signIn;
    private readonly QuizSettingsComponent _quiz;
    private readonly QuizComponent _vocabQuiz;

    internal NextAppComponent(NextApplicationController controller)
    {
        _controller = controller;
        _readiness = new ReadinessComponent(controller);
        // Waits for Next runtime: password recovery and registration screens arrive in a later slice.
        _signIn = new SignInComponent(controller, PasswordField, forgotPassword: null, createAccount: null);
        _quiz = new QuizSettingsComponent(() => controller.Settings, NextApplicationController.Text,
            controller.SelectVoiceLanguage, controller.EditQuiz, controller.SaveQuiz);
        _vocabQuiz = new QuizComponent(controller);
        controller.Changed += OnChanged;
    }

    protected override Element Body() => new VStack("native.app.root")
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

    // Waits for Next runtime: TabView/NavigationSplitView and navigation paths. Until then the
    // shell is one NavigationStack: Study first, then Settings, with one destination at a time
    // (the vocabulary quiz or Voice & Quiz).
    private Navigation Shell()
    {
        var text = NextApplicationController.Text;
        return new Navigation("native.shell")
        {
            Title = text(_controller.Dashboard.IsNewUser ? "Dashboard_Welcome" : "Nav_Study"),
            Children = [new Form("native.shell.home")
            {
                Title = text(_controller.Dashboard.IsNewUser ? "Dashboard_Welcome" : "Nav_Study"),
                Children =
                [
                    .. DashboardSections.Create(_controller),
                    new Section("native.shell.settings")
                    {
                        Title = text("Settings_Title"),
                        Children = [new ActionButton("native.shell.settings.voice-quiz")
                        {
                            Title = text("Settings_VoiceQuizSection"),
                            Symbol = "speaker.wave.2",
                            IsEnabled = !_controller.IsBusy,
                            Action = _controller.OpenVoiceQuiz,
                        }],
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
            Destination = _controller.IsActivityOpen
                ? _controller.IsActivityPopPending ? null : ActivityPage()
                : _controller.IsQuizOpen
                ? new ComponentHost("native.quiz.host", _vocabQuiz)
                : _controller.Settings.IsOpen
                    ? new ComponentHost("native.settings.host", _quiz)
                    : null,
            Dismissed = _ =>
            {
                if (_controller.IsActivityOpen)
                    _controller.LeaveActivity();
                else if (_controller.IsQuizOpen)
                    _controller.LeaveQuiz();
                else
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

    // Waits for Next runtime: SecureField. Debug builds use a plain field only so that the
    // isolated test account can sign in; Release builds cannot sign in until secure input arrives.
    private Element PasswordField()
    {
#if DEBUG
        return new TextField(NativeAccess.Password)
        {
            Placeholder = NextApplicationController.Text(NativeText.Password),
            Value = _controller.Password,
            Changed = _controller.ChangePassword,
        };
#else
        return new Text(NativeAccess.Password)
        {
            Value = NextApplicationController.Text("NativeApp_NextRuntimePending")
        };
#endif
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
            if (_controller.IsActivityOpen && !_controller.HasActivityOpenFailed)
                _controller.Activity!.Component.Render("activity");
            else if (_controller.IsQuizOpen)
                _vocabQuiz.Render("quiz");
            else if (_controller.Settings.IsOpen)
                _quiz.Render("settings");
        }
        else
            _signIn.Render("sign-in");
        Render("application");
    }

    public void Dispose() => _controller.Changed -= OnChanged;
}
