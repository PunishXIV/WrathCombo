#region

using Dalamud.Interface;
using ECommons.ExcelServices;
using ECommons.GameHelpers;
using System;
using System.Collections.Generic;
using System.Linq;
using WrathCombo.Attributes;
using WrathCombo.Core;
using WrathCombo.CustomComboNS.Functions;
using WrathCombo.Extensions;
using WrathCombo.Resources.Localization.UI.MainWindow;
using WrathCombo.Services;

#endregion

namespace WrathCombo.Window;

/// <summary>
///     The onboarding tour: Simple and Advanced modes on the player's job page
///     (healing modes too, for healers), the smaller features that condense
///     just part of the kit, and dragging a combo to the hotbar.
///     Offered to newcomers and returning users (see <see cref="Tutorial"/>).
/// </summary>
internal sealed class GettingStartedTutorial : TutorialDefinition
{
    public static readonly GettingStartedTutorial Instance = new();

    private GettingStartedTutorial() { }

    /// <summary>The job shown when the player's job has no Simple/Advanced modes.</summary>
    private const Job FallbackJob = Job.PLD;

    public override string Id => "gettingStarted";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Compass;
    public override string Title => MainWindowUI.Tutorials_GettingStarted_Title;
    public override string Description => MainWindowUI.Tutorials_GettingStarted_Description;

    /// <summary>A single-target / AoE pair of features (either may be missing).</summary>
    private readonly record struct ModePair(Preset? SingleTarget, Preset? AoE)
    {
        public TutorialTarget[] Cards => new[] { SingleTarget, AoE }
            .Where(p => p is not null)
            .Select(p => TutorialTarget.FeatureCard(p!.Value))
            .ToArray();
    }

    /// <param name="SmallFeature">
    ///     A smaller feature on the same page, which condenses just one part of
    ///     the job's kit (null if the job has none to show).
    /// </param>
    private sealed record JobModes(
        ModePair Simple, ModePair Advanced, ModePair Healing, Preset? SmallFeature);

    public override List<TutorialStep> BuildSteps()
    {
        // The player's job (its upgraded form, so Gladiator shows Paladin) if
        // it has single-target Simple and Advanced modes; Paladin otherwise
        var job = Player.Available ? Player.Job.GetUpgradedJob() : FallbackJob;
        var modes = FindModes(job);
        if (modes is null)
        {
            job = FallbackJob;
            modes = FindModes(job);
        }

        var welcome = new TutorialStep
        {
            Title = () => MainWindowUI.Tutorial_Welcome_Title,
            Body = () => MainWindowUI.Tutorial_Welcome_Body,
        };
        var finish = new TutorialStep
        {
            Title = () => MainWindowUI.Tutorial_Finish_Title,
            Body = () => TutorialStrings.Finish_Body,
        };
        if (modes is null)
            return [welcome, finish];

        var openJob = TutorialActions.OpenPvEJob(job);
        List<TutorialStep> steps =
        [
            welcome,
            new()
            {
                Title = () => MainWindowUI.Tutorial_Simple_Title,
                Body = () => string.Format(MainWindowUI.Tutorial_Simple_Body, job.Name()),
                Targets = modes.Simple.Cards,
                OnEnter = openJob,
            },
            new()
            {
                Title = () => MainWindowUI.Tutorial_Advanced_Title,
                Body = () => MainWindowUI.Tutorial_Advanced_Body,
                Targets = modes.Advanced.Cards,
                OnEnter = openJob,
            },
        ];

        if (modes.Healing.Cards.Length > 0)
            steps.Add(new TutorialStep
            {
                Title = () => MainWindowUI.Tutorial_Healing_Title,
                Body = () => MainWindowUI.Tutorial_Healing_Body,
                Targets = modes.Healing.Cards,
                OnEnter = openJob,
            });

        // Smaller features: condense just part of the kit
        if (modes.SmallFeature is { } small)
            steps.Add(new TutorialStep
            {
                Title = () => MainWindowUI.Tutorial_Small_Title,
                Body = () => string.Format(MainWindowUI.Tutorial_Small_Body,
                    small.Attributes()?.Name ?? small.ToString(), job.Name()),
                Targets = [TutorialTarget.FeatureCard(small)],
                OnEnter = openJob,
            });

        // The drag step points at the single-target Simple Mode's "Replaces"
        // icon (or the Advanced Mode's, if Simple has none)
        var drag = new[] { modes.Simple.SingleTarget, modes.Advanced.SingleTarget }
            .FirstOrDefault(p => p is { } preset && preset.Attributes().ReplaceSkill is not null);
        if (drag is { } dragPreset)
            steps.Add(new TutorialStep
            {
                Title = () => MainWindowUI.Tutorial_Drag_Title,
                Body = () => MainWindowUI.Tutorial_Drag_Body,
                Targets = [TutorialTarget.ReplaceIcon(dragPreset)],
                OnEnter = openJob,
                SpotlightPadding = 6f,
            });

        steps.Add(finish);
        return steps;
    }

    /// <summary>Finishing or skipping the tour: either way a newcomer isn't offered it again.</summary>
    public override void OnEnded(bool reachedEnd)
    {
        Service.Configuration.TutorialCompleted = true;
        Service.Configuration.Save();
    }

    /// <summary>
    ///     The job's Simple and Advanced modes (single target and AoE), and for
    ///     a healer its healing modes; null if it doesn't have single-target
    ///     Simple and Advanced modes.
    /// </summary>
    private static JobModes? FindModes(Job job)
    {
        if (!ConfigWindow.groupedPresets.TryGetValue(job, out var presets))
            return null;

        var usable = presets.Where(p =>
                !p.IsPvP && !p.IsVariant && !p.IsBozja && !p.IsOccultCrescent &&
                !p.IsBlueRole && !p.ShouldBeHidden)
            .ToList();

        // Names say which is which: "PLD_AoE_SimpleMode", "WHM_Simple_AoEHeals"...
        static bool IsAoE(PresetStorage.PresetData p) =>
            p.Preset.ToString().Contains("aoe", StringComparison.OrdinalIgnoreCase);

        ModePair Pair(ComboType type) => new(
            usable.FirstOrDefault(p => p.ComboType == type && !IsAoE(p))?.Preset,
            usable.FirstOrDefault(p => p.ComboType == type && IsAoE(p))?.Preset);

        var simple = Pair(ComboType.SimpleDPS);
        var advanced = Pair(ComboType.AdvancedDPS);
        if (simple.SingleTarget is null || advanced.SingleTarget is null)
            return null;

        // Healers: the Simple healing modes (or the Advanced ones, if a job
        // has no Simple healing)
        ModePair healing = default;
        if (usable.FirstOrDefault()?.JobInfo?.Role == Jobs.JobRole.Healer)
        {
            healing = Pair(ComboType.SimpleHealing);
            if (healing.Cards.Length == 0)
                healing = Pair(ComboType.AdvancedHealing);
        }

        // A smaller feature that condenses part of the kit: a basic combo
        // (the single-target one first), or else a feature that replaces an
        // action (not a retargeting one, which changes targets rather than
        // condensing actions)
        static bool Condenses(PresetStorage.PresetData p) =>
            p.Parent is null && p.ReplaceSkill is not null && p.RetargetedAttribute is null &&
            p.PossiblyRetargeted is null;
        var small = usable.FirstOrDefault(p => p.ComboType == ComboType.Basic && Condenses(p) && !IsAoE(p))
                    ?? usable.FirstOrDefault(p => p.ComboType == ComboType.Basic && Condenses(p))
                    ?? usable.FirstOrDefault(p => p.ComboType == ComboType.Feature && Condenses(p));

        return new JobModes(simple, advanced, healing, small?.Preset);
    }
}
