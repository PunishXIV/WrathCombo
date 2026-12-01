#region

using ECommons;
using ECommons.ExcelServices;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using WrathCombo.AutoRotation;
using WrathCombo.Combos.PvE;
using WrathCombo.Extensions;
using WrathCombo.Resources.Localization.UI.AutoRotation;
using WrathCombo.Resources.Localization.UI.Features;
using WrathCombo.Services;

#endregion

namespace WrathCombo.Window.Tabs;

/// <summary>
///     Search for the Auto-Rotation tab. Unlike Settings, whose options are
///     data and can each be drawn on their own, these controls are hand-written
///     (with IPC handling on each), so search works from an index of option
///     names: matches are shown as cards naming their section, and clicking one
///     opens that section.
/// </summary>
internal partial class AutoRotationTab
{
    /// <param name="Option">Which option it is (see <see cref="Show"/>).</param>
    /// <param name="Section">The section the option is in.</param>
    /// <param name="Label">The option's label, as the UI shows it.</param>
    /// <param name="Help">The option's help text, searched but not shown.</param>
    private readonly record struct SearchEntry(
        Opt Option, Section Section, Func<string> Label, Func<string?>? Help = null);

    /// <summary>
    ///     One value per option, named after its label's resource key. Each
    ///     option's controls are drawn only when <see cref="Show"/> allows it.
    /// </summary>
    private enum Opt
    {
        Checkbox_OnlyInCombat,
        Checkbox_BypassSelfUse,
        Checkbox_BypassQuestTargets,
        Checkbox_BypassFATETargets,
        Input_AutoRotationDelay,
        Input_QueueWindow,
        Checkbox_UnTargetAndDisableForPenalty,
        PauseNoTarget,
        Checkbox_EnableInstancedEnter,
        Checkbox_DisableInstanceExit,
        Label_DPSTargetingMode,
        Checkbox_EnforceBestAoETarget,
        OnlyAoEManualTargetSet,
        Input_AoETargetCount,
        Label_DPSMaxTargetDistance,
        Label_IgnoreRangeInBoss,
        Checkbox_FATEPriority,
        Checkbox_QuestPriority,
        Checkbox_TreasureHuntPriority,
        Checkbox_PreferNonCombat,
        Checkbox_OnlyAttackInCombat,
        Checkbox_DPSAlwaysHardTarget,
        Label_IgnoredNPCs,
        Label_HealingTargetingMode,
        Slider_SingleTargetHPP,
        Slider_SingleTargetRegenHPP,
        Slider_SingleTargetExcogHPP,
        Slider_AoETargetHPP,
        Include_Shields,
        Input_AoEHealTargetCount,
        Input_HealDelay,
        Checkbox_AutoRez,
        Checkbox_AutoRezOutOfParty,
        Checkbox_AutoRezRequireSwift,
        Checkbox_AutoRezDPSJobs,
        Checkbox_AutoRezDPSJobsHealersOnly,
        Checkbox_AutoCleanse,
        Checkbox_ManageKardia,
        Checkbox_KardiaTanksOnly,
        Checkbox_PreEmptiveHoT,
        Checkbox_IncludeNPCs,
        Checkbox_HealerAlwaysHardTarget,
        Checkbox_HandleRaidwides,
        Checkbox_HandleTankbusters,
        Input_ThrottleDelay,
        Checkbox_Orbwalker,
    }

    /// <summary>
    ///     The options to draw while searching, or null to draw everything (the
    ///     normal pages).
    /// </summary>
    private static HashSet<Opt>? _only;

    private static bool Filtering => _only is not null;

    private static bool Show(Opt option) => _only is null || _only.Contains(option);

    /// <summary>
    ///     The tree marker beside a nested option. Skipped while searching,
    ///     where the option is shown without its siblings.
    /// </summary>
    private static void Pfx(bool last)
    {
        if (!Filtering)
            ImGuiExtensions.Prefix(last);
    }

    /// <summary>Whether search results are showing instead of the normal page.</summary>
    private static bool SearchActive =>
        Service.Configuration.UIShowSearchBar && IsSearching;

    private static readonly Regex Placeholder = new(@"\{\d+\}", RegexOptions.Compiled);

    /// <remarks>
    ///     Labels that the UI formats with job and action names are formatted
    ///     the same way here, so results read like the options themselves. Keep
    ///     these in step with the sections when options are added or changed.
    /// </remarks>
    private static readonly SearchEntry[] SearchIndex =
    [
        // Combat
        new(Opt.Checkbox_OnlyInCombat, Section.Combat, () => AutoRotationUI.Checkbox_OnlyInCombat),
        new(Opt.Checkbox_BypassSelfUse, Section.Combat, () => AutoRotationUI.Checkbox_BypassSelfUse, () => AutoRotationUI.HelpText_BypassSelfUse),
        new(Opt.Checkbox_BypassQuestTargets, Section.Combat, () => AutoRotationUI.Checkbox_BypassQuestTargets, () => AutoRotationUI.HelpText_BypassQuestTargets),
        new(Opt.Checkbox_BypassFATETargets, Section.Combat, () => AutoRotationUI.Checkbox_BypassFATETargets, () => AutoRotationUI.HelpText_BypassFATETargets),
        new(Opt.Input_AutoRotationDelay, Section.Combat, () => AutoRotationUI.Input_AutoRotationDelay),
        new(Opt.Input_QueueWindow, Section.Combat, () => AutoRotationUI.Input_QueueWindow, () => AutoRotationUI.HelpText_QueueWindow),
        new(Opt.Checkbox_UnTargetAndDisableForPenalty, Section.Combat, () => AutoRotationUI.Checkbox_UnTargetAndDisableForPenalty, () => AutoRotationUI.HelpText_UnTargetAndDisableForPenalty),
        new(Opt.PauseNoTarget, Section.Combat, () => AutoRotationUI.PauseNoTarget, () => AutoRotationUI.PauseNoTargetHelp),

        // Automatic activation
        new(Opt.Checkbox_EnableInstancedEnter, Section.Activation, () => AutoRotationUI.Checkbox_EnableInstancedEnter),
        new(Opt.Checkbox_DisableInstanceExit, Section.Activation, () => AutoRotationUI.Checkbox_DisableInstanceExit),

        // Damage
        new(Opt.Label_DPSTargetingMode, Section.Damage, () => AutoRotationUI.Label_DPSTargetingMode, () => AutoRotationUI.HelpText_DPSTargettingMode),
        new(Opt.Checkbox_EnforceBestAoETarget, Section.Damage, () => AutoRotationUI.Checkbox_EnforceBestAoETarget, () => AutoRotationUI.HelpText_EnforceBestAoETarget),
        new(Opt.OnlyAoEManualTargetSet, Section.Damage, () => AutoRotationUI.OnlyAoEManualTargetSet, () => AutoRotationUI.OnlyAoEManualTargetSetHelp),
        new(Opt.Input_AoETargetCount, Section.Damage, () => AutoRotationUI.Input_AoETargetCount, () => AutoRotationUI.HelpText_AoETargetCount),
        new(Opt.Label_DPSMaxTargetDistance, Section.Damage, () => AutoRotationUI.Label_DPSMaxTargetDistance, () => AutoRotationUI.HelpText_DPSMaxTargetDistance),
        new(Opt.Label_IgnoreRangeInBoss, Section.Damage, () => AutoRotationUI.Label_IgnoreRangeInBoss, () => AutoRotationUI.HelpText_IgnoreRangeInBoss),
        new(Opt.Checkbox_FATEPriority, Section.Damage, () => AutoRotationUI.Checkbox_FATEPriority),
        new(Opt.Checkbox_QuestPriority, Section.Damage, () => AutoRotationUI.Checkbox_QuestPriority),
        new(Opt.Checkbox_TreasureHuntPriority, Section.Damage, () => AutoRotationUI.Checkbox_TreasureHuntPriority, () => AutoRotationUI.HelpText_TreasureHuntPriority),
        new(Opt.Checkbox_PreferNonCombat, Section.Damage, () => AutoRotationUI.Checkbox_PreferNonCombat),
        new(Opt.Checkbox_OnlyAttackInCombat, Section.Damage, () => AutoRotationUI.Checkbox_OnlyAttackInCombat),
        new(Opt.Checkbox_DPSAlwaysHardTarget, Section.Damage, () => AutoRotationUI.Checkbox_DPSAlwaysHardTarget, () => AutoRotationUI.HelpText_DPSAlwaysHardTarget),
        new(Opt.Label_IgnoredNPCs, Section.Damage, () => AutoRotationUI.Label_IgnoredNPCs, () => AutoRotationUI.HelpText_IgnoredNPCs),

        // Healing
        new(Opt.Label_HealingTargetingMode, Section.Healing, () => AutoRotationUI.Label_HealingTargetingMode, () => AutoRotationUI.HelpText_HealerTargetingMode),
        new(Opt.Slider_SingleTargetHPP, Section.Healing, () => AutoRotationUI.Slider_SingleTargetHPP),
        new(Opt.Slider_SingleTargetRegenHPP, Section.Healing, () => AutoRotationUI.Slider_SingleTargetRegenHPP, () => AutoRotationUI.HelpText_SingleTargetRegenHPP),
        new(Opt.Slider_SingleTargetExcogHPP, Section.Healing, () => AutoRotationUI.Slider_SingleTargetExcogHPP, () => AutoRotationUI.HelpText_SingleTargetExcogHPP),
        new(Opt.Slider_AoETargetHPP, Section.Healing, () => AutoRotationUI.Slider_AoETargetHPP),
        new(Opt.Include_Shields, Section.Healing, () => AutoRotationUI.Include_Shields, () => AutoRotationUI.Include_Shields_Helptext),
        new(Opt.Input_AoEHealTargetCount, Section.Healing, () => AutoRotationUI.Input_AoEHealTargetCount, () => AutoRotationUI.HelpText_AoEHealTargetCount),
        new(Opt.Input_HealDelay, Section.Healing, () => AutoRotationUI.Input_HealDelay, () => AutoRotationUI.HelpText_HealDelay),
        new(Opt.Checkbox_AutoRez, Section.Healing, () => AutoRotationUI.Checkbox_AutoRez, () => AutoRotationUI.HelpText_AutoRez),
        new(Opt.Checkbox_AutoRezOutOfParty, Section.Healing, () => AutoRotationUI.Checkbox_AutoRezOutOfParty),
        new(Opt.Checkbox_AutoRezRequireSwift, Section.Healing,
            () => Text.FormatAndCache(AutoRotationUI.Checkbox_AutoRezRequireSwift,
                RoleActions.Magic.Swiftcast.ActionName(), RDM.Buffs.Dualcast.StatusName()),
            () => AutoRotationUI.HelpText_AutoRezRequireSwift),
        new(Opt.Checkbox_AutoRezDPSJobs, Section.Healing,
            () => Text.FormatAndCache(AutoRotationUI.Checkbox_AutoRezDPSJobs,
                Job.SMN.Shorthand(), Job.RDM.Shorthand()),
            () => AutoRotationUI.HelpText_AutoRezDPSJobs),
        new(Opt.Checkbox_AutoRezDPSJobsHealersOnly, Section.Healing, () => AutoRotationUI.Checkbox_AutoRezDPSJobsHealersOnly, () => AutoRotationUI.HelpText_AutoRezDPSJobsHealersOnly),
        new(Opt.Checkbox_AutoCleanse, Section.Healing,
            () => Text.FormatAndCache(AutoRotationUI.Checkbox_AutoCleanse,
                RoleActions.Healer.Esuna.ActionName()),
            () => AutoRotationUI.HelpText_AutoCleanse),
        new(Opt.Checkbox_ManageKardia, Section.Healing,
            () => Text.FormatAndCache(AutoRotationUI.Checkbox_ManageKardia,
                Job.SGE.Shorthand(), SGE.Kardia.ActionName()),
            () => AutoRotationUI.HelpText_ManageKardia),
        new(Opt.Checkbox_KardiaTanksOnly, Section.Healing,
            () => Text.FormatAndCache(AutoRotationUI.Checkbox_KardiaTanksOnly,
                SGE.Kardia.ActionName())),
        new(Opt.Checkbox_PreEmptiveHoT, Section.Healing,
            () => Text.FormatAndCache(AutoRotationUI.Checkbox_PreEmptiveHoT,
                Job.WHM.Shorthand(), Job.AST.Shorthand(),
                Job.SCH.Shorthand(), Job.SGE.Shorthand()),
            () => AutoRotationUI.HelpText_PreEmptiveHoT),
        new(Opt.Checkbox_IncludeNPCs, Section.Healing, () => AutoRotationUI.Checkbox_IncludeNPCs, () => AutoRotationUI.HelpText_IncludeNPCs),
        new(Opt.Checkbox_HealerAlwaysHardTarget, Section.Healing, () => AutoRotationUI.Checkbox_HealerAlwaysHardTarget, () => AutoRotationUI.HelpText_HealerAlwaysHardTarget),
        new(Opt.Checkbox_HandleRaidwides, Section.Healing, () => AutoRotationUI.Checkbox_HandleRaidwides, () => AutoRotationUI.HelpText_HandleRaidwides),
        new(Opt.Checkbox_HandleTankbusters, Section.Healing, () => AutoRotationUI.Checkbox_HandleTankbusters, () => AutoRotationUI.HelpText_HandleTankbusters),

        // Advanced
        new(Opt.Input_ThrottleDelay, Section.Advanced, () => AutoRotationUI.Input_ThrottleDelay, () => AutoRotationUI.HelpText_ThrottleDelay),
        new(Opt.Checkbox_Orbwalker, Section.Advanced, () => AutoRotationUI.Checkbox_Orbwalker, () => AutoRotationUI.HelpText_Orbwalker),
    ];

    /// <summary>Every option's label and section, for the command palette.</summary>
    internal static IEnumerable<(string Label, Section Section)> OptionLabels() =>
        SearchIndex.Select(e => (e.Label(), e.Section));

    private static bool MatchesSearch(SearchEntry entry, string query)
    {
        static bool Has(string? text, string query) =>
            !string.IsNullOrEmpty(text) &&
            Placeholder.Replace(text, "").ToLowerInvariant().Contains(query);

        // A match on the section's own name brings in all of its options, as
        // a category name does in Settings.
        return Has(entry.Label(), query) ||
               Has(entry.Help?.Invoke(), query) ||
               Has(SectionTitle(entry.Section), query);
    }

    /// <summary>The search box, drawn above the page. Does nothing if search bars are turned off.</summary>
    private static void DrawSearchBar()
    {
        if (!Service.Configuration.UIShowSearchBar)
            return;

        Widgets.SearchBox("##autoRotationSearch", AutoRotationUI.Info_SearchHint,
            ref Search, Math.Min(ImGui.GetContentRegionAvail().X, Theme.Px(360f)));
        Gap();
    }

    /// <summary>
    ///     Draws the matching options, and only those, grouped under their
    ///     section's name. The controls are the real ones (the same code as the
    ///     section pages, filtered), so they work in place.
    /// </summary>
    /// <returns>True if a setting was changed.</returns>
    private static bool DrawSearchResults(AutoRotationConfig cfg)
    {
        var query = UsableSearch;
        var matches = SearchIndex
            .Where(entry => MatchesSearch(entry, query))
            .ToList();

        if (matches.Count == 0)
        {
            Widgets.MutedText(FeaturesUI.Info_pvpNothing);
            return false;
        }

        var changed = false;
        _only = [.. matches.Select(m => m.Option)];
        try
        {
            foreach (var section in Enum.GetValues<Section>())
            {
                if (matches.All(m => m.Section != section))
                    continue;

                Widgets.SectionHeader(SectionTitle(section));
                changed |= DrawSection(section, cfg);
                Gap();
            }
        }
        finally
        {
            _only = null;
        }

        return changed;
    }
}
