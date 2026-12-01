#region

using Dalamud.Interface;
using ECommons.ExcelServices;
using ECommons.GameHelpers;
using System;
using System.Collections.Generic;
using System.Linq;
using WrathCombo.Attributes;
using WrathCombo.Extensions;
using WrathCombo.Resources.Localization.UI.MainWindow;
using WrathCombo.Window.Tabs;

#endregion

namespace WrathCombo.Window;

/// <summary>
///     How to use Auto-Rotation: adding a feature to it with its Auto-Mode
///     switch, turning it on, then the Combat, Damage and Healing settings,
///     a step per group of options (Advanced and Automatic Activation are
///     left out).
/// </summary>
internal sealed class AutoRotationTutorial : TutorialDefinition
{
    public static readonly AutoRotationTutorial Instance = new();

    private AutoRotationTutorial() { }

    /// <summary>The job shown when the player's job has no Auto-Mode-capable Simple Mode.</summary>
    private const Job FallbackJob = Job.PLD;

    // Anchors reported by the Auto-Rotation tab (see AutoRotationTab)
    public const string AnchorEnable = "AutoRotationEnable";
    public const string AnchorCombatOnly = "AutoRotationCombatOnly";
    public const string AnchorCombatQueue = "AutoRotationCombatQueue";
    public const string AnchorCombatPauses = "AutoRotationCombatPauses";
    public const string AnchorDamageTargeting = "AutoRotationDamageTargeting";
    public const string AnchorDamageRange = "AutoRotationDamageRange";
    public const string AnchorDamagePriority = "AutoRotationDamagePriority";
    public const string AnchorDamageIgnored = "AutoRotationDamageIgnored";
    public const string AnchorHealingTargeting = "AutoRotationHealingTargeting";
    public const string AnchorHealingThresholds = "AutoRotationHealingThresholds";
    public const string AnchorHealingRaise = "AutoRotationHealingRaise";
    public const string AnchorHealingExtras = "AutoRotationHealingExtras";
    public const string AnchorHealingMitigation = "AutoRotationHealingMitigation";

    public override string Id => "autoRotation";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Robot;
    public override string Title => MainWindowUI.Tutorials_AutoRotation_Title;
    public override string Description => MainWindowUI.Tutorials_AutoRotation_Description;

    public override List<TutorialStep> BuildSteps()
    {
        // The player's job (its upgraded form) if it has a single-target
        // Simple Mode with an Auto-Mode switch; Paladin otherwise
        var job = Player.Available ? Player.Job.GetUpgradedJob() : FallbackJob;
        var feature = FindAutoFeature(job);
        if (feature is null)
        {
            job = FallbackJob;
            feature = FindAutoFeature(job);
        }

        List<TutorialStep> steps = [];

        if (feature is { } preset)
            steps.Add(new TutorialStep
            {
                Title = () => MainWindowUI.Tutorial_Auto_Feature_Title,
                Body = () => string.Format(MainWindowUI.Tutorial_Auto_Feature_Body, job.Name()),
                Targets = [TutorialTarget.FeatureCard(preset)],
                OnEnter = TutorialActions.OpenPvEJob(job),
            });

        steps.Add(new TutorialStep
        {
            Title = () => MainWindowUI.Tutorial_Auto_Enable_Title,
            Body = () => TutorialStrings.Auto_Enable_Body,
            Targets = [TutorialTarget.Named(AnchorEnable)],
            OnEnter = TutorialActions.OpenAutoRotation(null),
        });
        // A step per group of settings in each section
        void Settings(AutoRotationTab.Section section, string anchor,
            Func<string> title, Func<string> body) =>
            steps.Add(new TutorialStep
            {
                Title = title,
                Body = body,
                Targets = [TutorialTarget.Named(anchor)],
                OnEnter = TutorialActions.OpenAutoRotation(section),
            });

        const AutoRotationTab.Section combat = AutoRotationTab.Section.Combat;
        Settings(combat, AnchorCombatOnly,
            () => MainWindowUI.Tutorial_Auto_Combat_Title,
            () => TutorialStrings.Auto_Combat_Body);
        Settings(combat, AnchorCombatQueue,
            () => MainWindowUI.Tutorial_Auto_Queue_Title,
            () => TutorialStrings.Auto_Queue_Body);
        Settings(combat, AnchorCombatPauses,
            () => MainWindowUI.Tutorial_Auto_Pauses_Title,
            () => TutorialStrings.Auto_Pauses_Body);

        const AutoRotationTab.Section damage = AutoRotationTab.Section.Damage;
        Settings(damage, AnchorDamageTargeting,
            () => MainWindowUI.Tutorial_Auto_Damage_Title,
            () => TutorialStrings.Auto_Damage_Body);
        Settings(damage, AnchorDamageRange,
            () => MainWindowUI.Tutorial_Auto_DamageRange_Title,
            () => TutorialStrings.Auto_DamageRange_Body);
        Settings(damage, AnchorDamagePriority,
            () => MainWindowUI.Tutorial_Auto_DamagePriority_Title,
            () => TutorialStrings.Auto_DamagePriority_Body);
        Settings(damage, AnchorDamageIgnored,
            () => MainWindowUI.Tutorial_Auto_DamageIgnored_Title,
            () => TutorialStrings.Auto_DamageIgnored_Body);

        // (shown whatever the player's job: they may play a healer later)
        const AutoRotationTab.Section healing = AutoRotationTab.Section.Healing;
        Settings(healing, AnchorHealingTargeting,
            () => MainWindowUI.Tutorial_Auto_Healing_Title,
            () => TutorialStrings.Auto_Healing_Body);
        Settings(healing, AnchorHealingThresholds,
            () => MainWindowUI.Tutorial_Auto_HealingThresholds_Title,
            () => TutorialStrings.Auto_HealingThresholds_Body);
        Settings(healing, AnchorHealingRaise,
            () => MainWindowUI.Tutorial_Auto_HealingRaise_Title,
            () => TutorialStrings.Auto_HealingRaise_Body);
        Settings(healing, AnchorHealingExtras,
            () => MainWindowUI.Tutorial_Auto_HealingExtras_Title,
            () => TutorialStrings.Auto_HealingExtras_Body);
        Settings(healing, AnchorHealingMitigation,
            () => MainWindowUI.Tutorial_Auto_HealingMitigation_Title,
            () => TutorialStrings.Auto_HealingMitigation_Body);

        steps.Add(new TutorialStep
        {
            Title = () => MainWindowUI.Tutorial_Auto_Finish_Title,
            Body = () => TutorialStrings.Auto_Finish_Body,
        });

        return steps;
    }

    /// <summary>
    ///     The job's single-target Simple Mode, if it has an Auto-Mode switch
    ///     (and, if asked, a "Replaces" icon).
    /// </summary>
    internal static Preset? FindAutoFeature(Job job, bool needsReplaceIcon = false)
    {
        if (!ConfigWindow.groupedPresets.TryGetValue(job, out var presets))
            return null;

        return presets.FirstOrDefault(p =>
                !p.IsPvP && !p.IsVariant && !p.IsBozja && !p.IsOccultCrescent &&
                !p.IsBlueRole && !p.ShouldBeHidden && p.Parent is null &&
                p.ComboType == ComboType.SimpleDPS &&
                p.AutoAction is { IsAoE: false, IsHeal: false } &&
                (!needsReplaceIcon || p.ReplaceSkill is not null))
            ?.Preset;
    }
}
