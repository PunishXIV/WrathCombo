#region

using Dalamud.Interface;
using ECommons.ExcelServices;
using ECommons.GameHelpers;
using System.Collections.Generic;
using WrathCombo.Extensions;
using WrathCombo.Resources.Localization.UI.MainWindow;
using WrathCombo.Services;
using WrathCombo.Window.Tabs;

#endregion

namespace WrathCombo.Window;

/// <summary>
///     Custom Actions: the Rotation Buttons (with a demonstration, if the
///     Single Target DPS button is off, of it taking over a feature's
///     "Replaces" icon; users who already have it on are just shown the
///     icon), the icon option and the Utility Buttons.
/// </summary>
internal sealed class CustomActionsTutorial : TutorialDefinition
{
    public static readonly CustomActionsTutorial Instance = new();

    private CustomActionsTutorial() { }

    /// <summary>The job shown when the player's job has no suitable Simple Mode.</summary>
    private const Job FallbackJob = Job.PLD;

    // Anchors reported by the Custom Actions tab (see CustomActions)
    public const string AnchorRotation = "CustomActionsRotation";
    public const string AnchorSingleTargetDPS = "CustomActionsSingleTargetDPS";
    public const string AnchorOptions = "CustomActionsOptions";
    public const string AnchorUtility = "CustomActionsUtility";

    /// <summary>
    ///     Whether this run demonstrates the Single Target DPS button, by
    ///     switching it on and off (only if it was off).
    /// </summary>
    private bool _demo;

    /// <summary>The Single Target DPS button's setting when the tutorial started.</summary>
    private bool _originalSingleTargetDPS;

    public override string Id => "customActions";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.PuzzlePiece;
    public override string Title => MainWindowUI.Tutorials_CustomActions_Title;
    public override string Description => MainWindowUI.Tutorials_CustomActions_Description;

    public override List<TutorialStep> BuildSteps()
    {
        var settings = Service.Configuration.CustomActionSettings;
        // The player's job (its upgraded form) if it has a single-target
        // Simple Mode with a "Replaces" icon; Paladin otherwise
        var job = Player.Available ? Player.Job.GetUpgradedJob() : FallbackJob;
        var feature = AutoRotationTutorial.FindAutoFeature(job, needsReplaceIcon: true);
        if (feature is null)
        {
            job = FallbackJob;
            feature = AutoRotationTutorial.FindAutoFeature(job, needsReplaceIcon: true);
        }

        // (the other Rotation Buttons don't matter: only this one is shown)
        _demo = !settings.SingleTargetDPS && feature is not null;
        _originalSingleTargetDPS = settings.SingleTargetDPS;

        // Every step sets the demonstration's state, so going back and forth
        // always shows the right icons
        System.Action Enter(System.Action open, bool demoOn = false) => () =>
        {
            SetDemo(demoOn);
            open();
        };
        var landing = TutorialActions.OpenCustomActions(null);
        var rotation = TutorialActions.OpenCustomActions(CustomActions.Section.Rotation);
        var utility = TutorialActions.OpenCustomActions(CustomActions.Section.Utility);

        List<TutorialStep> steps =
        [
            new()
            {
                Title = () => MainWindowUI.Tutorial_CA_Intro_Title,
                Body = () => TutorialStrings.CA_Intro_Body,
                OnEnter = Enter(landing),
            },
            new()
            {
                Title = () => MainWindowUI.Tutorial_CA_Rotation_Title,
                Body = () => TutorialStrings.CA_Rotation_Body,
                Targets = [TutorialTarget.Named(AnchorRotation)],
                OnEnter = Enter(rotation),
            },
        ];

        if (_demo && feature is { } preset)
        {
            var openJob = TutorialActions.OpenPvEJob(job);
            steps.Add(new TutorialStep
            {
                Title = () => MainWindowUI.Tutorial_CA_DemoOn_Title,
                Body = () => MainWindowUI.Tutorial_CA_DemoOn_Body,
                Targets = [TutorialTarget.Named(AnchorSingleTargetDPS)],
                OnEnter = Enter(rotation, demoOn: true),
            });
            steps.Add(new TutorialStep
            {
                Title = () => MainWindowUI.Tutorial_CA_DemoReplaced_Title,
                Body = () => TutorialStrings.CA_DemoReplaced_Body(job.Name()),
                Targets = [TutorialTarget.ReplaceIcon(preset)],
                OnEnter = Enter(openJob, demoOn: true),
                SpotlightPadding = 6f,
            });
            steps.Add(new TutorialStep
            {
                Title = () => MainWindowUI.Tutorial_CA_DemoOff_Title,
                Body = () => MainWindowUI.Tutorial_CA_DemoOff_Body,
                Targets = [TutorialTarget.Named(AnchorSingleTargetDPS)],
                OnEnter = Enter(rotation),
            });
            steps.Add(new TutorialStep
            {
                Title = () => MainWindowUI.Tutorial_CA_DemoRestored_Title,
                Body = () => MainWindowUI.Tutorial_CA_DemoRestored_Body,
                Targets = [TutorialTarget.ReplaceIcon(preset)],
                OnEnter = Enter(openJob),
                SpotlightPadding = 6f,
            });
        }
        else if (settings.SingleTargetDPS && feature is { } shown)
        {
            // Already on: nothing to switch, just show what it has done
            steps.Add(new TutorialStep
            {
                Title = () => MainWindowUI.Tutorial_CA_AlreadyOn_Title,
                Body = () => TutorialStrings.CA_AlreadyOn_Body(job.Name()),
                Targets = [TutorialTarget.ReplaceIcon(shown)],
                OnEnter = Enter(TutorialActions.OpenPvEJob(job)),
                SpotlightPadding = 6f,
            });
        }

        steps.Add(new TutorialStep
        {
            Title = () => MainWindowUI.Tutorial_CA_Icons_Title,
            Body = () => TutorialStrings.CA_Icons_Body,
            Targets = [TutorialTarget.Named(AnchorOptions)],
            OnEnter = Enter(rotation),
        });
        steps.Add(new TutorialStep
        {
            Title = () => MainWindowUI.Tutorial_CA_Utility_Title,
            Body = () => TutorialStrings.CA_Utility_Body,
            Targets = [TutorialTarget.Named(AnchorUtility)],
            OnEnter = Enter(utility),
        });
        steps.Add(new TutorialStep
        {
            Title = () => MainWindowUI.Tutorial_CA_Finish_Title,
            Body = () => TutorialStrings.CA_Finish_Body,
            OnEnter = Enter(landing),
        });

        return steps;
    }

    /// <summary>
    ///     Switches the Single Target DPS button on or off for the
    ///     demonstration (in memory only: <see cref="OnStopped"/> puts it back).
    /// </summary>
    private void SetDemo(bool on)
    {
        if (_demo)
            Service.Configuration.CustomActionSettings.SingleTargetDPS = on;
    }

    /// <summary>
    ///     However the tutorial ends, the setting goes back to how it was at
    ///     the start: the tutorial leaves the user's settings as it found them.
    /// </summary>
    public override void OnStopped()
    {
        if (!_demo)
            return;

        Service.Configuration.CustomActionSettings.SingleTargetDPS = _originalSingleTargetDPS;
        Service.Configuration.Save();
        _demo = false;
    }
}
