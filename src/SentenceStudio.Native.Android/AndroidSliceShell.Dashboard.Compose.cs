using AndroidX.Compose;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The Self study card's choosers (iOS DashboardChooseOwn's selector): the target language's
/// resources as checkboxes, or one skill, in a bottom sheet.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private enum ChooseSelector { None, Resources, Skills }

    private readonly MutableState<int> _chooseSelector =
        new((int)ChooseSelector.None);

    private ComposableNode RenderChooseSelector(AndroidVisualPalette palette)
    {
        var choose = Dashboard.ChooseOwn;
        var sheet = new ModalBottomSheet(
            onDismissRequest: () => Publish(() => _chooseSelector.Value = (int)ChooseSelector.None))
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag("native.dashboard.choose.selector"))
        };
        var content = new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxWidth()
                .Padding(horizontal: AndroidVisualTheme.PagePadding,
                    vertical: AndroidVisualTheme.CardPadding)
        };
        if (choose?.ErrorKey is { } error)
            content.Add(StatusAlert(Localize(error), palette, error: true,
                automationId: "native.dashboard.choose.selector.error"));
        if (_chooseSelector.Value == (int)ChooseSelector.Resources)
        {
            content.Add(Heading(Localize("Dashboard_LearningResourcesLabel"),
                palette, 20));
            content.Add(new LazyColumn<NativeChooseOwnOption>(
                choose?.Resources.IsDefault == false ? choose.Resources : [],
                resource => ResourceOption(resource, palette))
            {
                Key = resource => resource.Id,
                Modifier = Modifier.FillMaxWidth().HeightIn(max: 440)
                    .TestTag("native.dashboard.choose.resources.list")
            });
        }
        else
        {
            content.Add(Heading(Localize("Dashboard_SkillProfileLabel"),
                palette, 20));
            content.Add(Action(Localize("Common_Clear"),
                "native.dashboard.choose.skill.clear",
                () =>
                {
                    SelectChooseSkill(null);
                    Publish(() => _chooseSelector.Value = (int)ChooseSelector.None);
                }, choose is { ErrorKey: null } && !Busy.Value,
                primary: false));
            content.Add(new LazyColumn<NativeChooseOwnOption>(
                choose?.Skills.IsDefault == false ? choose.Skills : [],
                skill => SkillOption(skill, palette))
            {
                Key = skill => skill.Id,
                Modifier = Modifier.FillMaxWidth().HeightIn(max: 440)
                    .TestTag("native.dashboard.choose.skills.list")
            });
        }
        content.Add(Action(Localize("Common_Close"),
            "native.dashboard.choose.selector.close",
            () => Publish(() => _chooseSelector.Value = (int)ChooseSelector.None),
            !Busy.Value, primary: false));
        sheet.Add(content);
        return sheet;
    }

    private ComposableNode ResourceOption(
        NativeChooseOwnOption resource, AndroidVisualPalette palette)
    {
        var label = resource.Title;
        var selected = Dashboard.ChooseOwn?.SelectedResourceIds.Contains(resource.Id)
            == true;
        return new Row(Arrangement.SpacedBy(8),
            Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight)
                .TestTag($"native.dashboard.choose.resource.{resource.Id}"),
            new Checkbox(@checked: selected,
                onCheckedChange: _ => ToggleChooseResource(resource.Id),
                enabled: Dashboard.ChooseOwn is { ErrorKey: null }
                    && !Busy.Value)
            {
                Modifier = Modifier.Semantics(semantics =>
                    semantics.ContentDescription(label))
            },
            Body(label, palette)
        };
    }

    private ComposableNode SkillOption(
        NativeChooseOwnOption skill, AndroidVisualPalette palette)
    {
        var selected = Dashboard.ChooseOwn?.SelectedSkillId == skill.Id;
        var label = skill.Title;
        void Choose()
        {
            SelectChooseSkill(skill.Id);
            Publish(() => _chooseSelector.Value = (int)ChooseSelector.None);
        }
        var modifier = Modifier.FillMaxWidth()
                .HeightIn(min: AndroidVisualTheme.ControlHeight)
                .TestTag($"native.dashboard.choose.skill.{skill.Id}")
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(label);
                    semantics.Selected(selected);
                });
        if (selected)
        {
            var button = new AndroidX.Compose.Button(Choose,
                enabled: Dashboard.ChooseOwn is { ErrorKey: null }
                    && !Busy.Value)
            {
                Modifier = modifier
            };
            button.Add(new Text(label));
            return Filled(button);
        }
        var outlined = new OutlinedButton(Choose,
            enabled: Dashboard.ChooseOwn is { ErrorKey: null }
                && !Busy.Value)
        {
            Modifier = modifier
        };
        outlined.Add(Body(label, palette));
        return outlined;
    }
}
