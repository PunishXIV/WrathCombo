#region

using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using ECommons;
using ECommons.DalamudServices;
using ECommons.ExcelServices;
using ECommons.ImGuiMethods;
using Lumina.Excel.Sheets;
using System;
using System.Linq;
using WrathCombo.AutoRotation;
using System.Numerics;
using WrathCombo.API.Enum;
using WrathCombo.Combos.PvE;
using WrathCombo.Extensions;
using WrathCombo.Resources.Localization.UI.AutoRotation;
using WrathCombo.Services;
using WrathCombo.Services.IPC_Subscriber;
using static WrathCombo.Window.Text.Misc.Strings;

#endregion

namespace WrathCombo.Window.Tabs;

internal partial class AutoRotationTab : ConfigWindow
{
    private static uint _selectedNpc = 0;

    private static void Gap() =>
        ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Sm)));

    /// <summary>
    ///     Reports the rows from <paramref name="start"/> down to the last item
    ///     drawn, across the full width, as a tutorial anchor.
    /// </summary>
    private static void ReportRows(string name, Vector2 start)
    {
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        Tutorial.ReportAnchor(name, start, new Vector2(right, ImGui.GetItemRectMax().Y));

        // The rows are inside a card (a child window), so the page scrolls to
        // them once the card is done (see Draw)
        if (Tutorial.ShouldScrollToAnchor(name))
            _tutorialScrollY = start.Y;
    }

    /// <summary>Where a tutorial step wants the page scrolled to (screen Y), if anywhere.</summary>
    private static float? _tutorialScrollY;

    internal enum Section { Combat, Activation, Damage, Healing, Advanced }

    /// <summary>The section whose options are open, or null for the landing page.</summary>
    internal static Section? OpenSection { get; set; }

    /// <summary>Localized name of <see cref="OpenSection"/> (for the breadcrumb).</summary>
    internal static string? OpenSectionName =>
        // (hidden while searching: results span every section)
        OpenSection is { } open && !SearchActive ? SectionTitle(open) : null;

    private static (FontAwesomeIcon Icon, string Blurb) SectionInfo(Section section) =>
        section switch
        {
            Section.Combat => (FontAwesomeIcon.Bolt, AutoRotationUI.Description_CombatSettings),
            Section.Activation => (FontAwesomeIcon.PlayCircle, AutoRotationUI.Description_AutomaticActivation),
            Section.Damage => (FontAwesomeIcon.Crosshairs, AutoRotationUI.Description_DamageSettings),
            Section.Healing => (FontAwesomeIcon.Heartbeat, AutoRotationUI.Description_HealingSettings),
            Section.Advanced => (FontAwesomeIcon.Cogs, AutoRotationUI.Description_Advanced),
            _ => (FontAwesomeIcon.Cog, string.Empty),
        };

    internal new static void Draw()
    {
        var cfg = Service.Configuration.RotationConfig;
        var changed = false;

        if (SearchActive)
        {
            // Searching replaces the page with just the matching options
            DrawSearchBar();
            changed |= DrawSearchResults(cfg);
        }
        else if (OpenSection is { } section)
        {
            DrawSearchBar();
            changed |= DrawSection(section, cfg);

            // Bring the rows a tutorial step points at into view (near the
            // top, leaving room below for the tutorial's card)
            if (_tutorialScrollY is { } y)
            {
                ImGui.SetScrollFromPosY(y - ImGui.GetWindowPos().Y, 0.1f);
                _tutorialScrollY = null;
            }
        }
        else
            changed |= DrawLanding(cfg);

        if (changed)
            Service.Configuration.Save();
    }

    /// <summary>The landing page: the master switch, then a card per section.</summary>
    private static bool DrawLanding(AutoRotationConfig cfg)
    {
        var changed = false;

        Widgets.MutedText(AutoRotationUI.Info_Header);
        Gap();

        DrawSearchBar();

        // Master switch
        using (Widgets.Card("arEnable"))
        {
            if (P.UIHelper.ShowIPCControlledIndicatorIfNeeded())
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    AutoRotationUI.Checkbox_EnableAutoRotation, ref cfg.Enabled);
            else
                changed |= Widgets.ToggleSwitchLabeled(AutoRotationUI.Checkbox_EnableAutoRotation, ref cfg.Enabled);
        }
        Tutorial.ReportAnchor(AutoRotationTutorial.AnchorEnable,
            Widgets.LastCardRect.Min, Widgets.LastCardRect.Max);
        Gap();

        var sections = Enum.GetValues<Section>();
        var cardSize = Widgets.IconCardGrid(
            sections.Select(s => (SectionTitle(s), SectionInfo(s).Blurb)), out var columns, out var gap);
        for (var i = 0; i < sections.Length; i++)
        {
            var section = sections[i];
            var (icon, blurb) = SectionInfo(section);

            if (i % columns != 0)
                ImGui.SameLine(0, gap);

            if (Widgets.IconCard($"arSection{section}", icon,
                    SectionTitle(section), blurb, cardSize))
                OpenSection = section;
        }

        return changed;
    }

    private static string SectionTitle(Section section) => section switch
    {
        Section.Combat => AutoRotationUI.CombatSettingHeader,
        Section.Activation => AutoRotationUI.AutomaticActivationHeader,
        Section.Damage => AutoRotationUI.Label_DamageSettings,
        Section.Healing => AutoRotationUI.Header_HealingSettings,
        Section.Advanced => AutoRotationUI.Label_Advanced,
        _ => string.Empty,
    };

    private static bool DrawSection(Section section, AutoRotationConfig cfg) =>
        section switch
        {
            Section.Combat => DrawCombat(cfg),
            Section.Activation => DrawActivation(cfg),
            Section.Damage => DrawDamage(cfg),
            Section.Healing => DrawHealing(cfg),
            Section.Advanced => DrawAdvanced(cfg),
            _ => false,
        };

    private static bool DrawCombat(AutoRotationConfig cfg)
    {
        var changed = false;


        using (Widgets.Card("arCombat"))
        {
            if (!Filtering) Widgets.SectionHeader(AutoRotationUI.CombatSettingHeader);

            var inCombatOnly = (bool)P.IPC.GetAutoRotationConfigState(
                Enum.Parse<AutoRotationConfigOption>("InCombatOnly"))!;

            // (each group of rows is reported for the tutorial to point at)
            var group = ImGui.GetCursorScreenPos();
            if (Show(Opt.Checkbox_OnlyInCombat))
            {
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    AutoRotationUI.Checkbox_OnlyInCombat, ref cfg.InCombatOnly, "InCombatOnly");
            }

            if (inCombatOnly || Filtering)
            {
                if (Show(Opt.Checkbox_BypassSelfUse))
                {
                    Pfx(false);
                    changed |= ImGui.Checkbox(AutoRotationUI.Checkbox_BypassSelfUse, ref cfg.BypassBuffs);
                    Widgets.HelpMarker(
                        Text.FormatAndCache(
                            AutoRotationUI.HelpText_BypassSelfUse,
                            RPR.Soulsow.ActionName(),
                            MNK.ForbiddenMeditation.ActionName())
                    );
                }

                if (Show(Opt.Checkbox_BypassQuestTargets))
                {
                    Pfx(false);
                    changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(AutoRotationUI.Checkbox_BypassQuestTargets, ref cfg.BypassQuest, "BypassQuest");
                    Widgets.HelpMarker(AutoRotationUI.HelpText_BypassQuestTargets);
                }

                if (Show(Opt.Checkbox_BypassFATETargets))
                {
                    Pfx(false);
                    changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(AutoRotationUI.Checkbox_BypassFATETargets, ref cfg.BypassFATE, "BypassFATE");
                    Widgets.HelpMarker(AutoRotationUI.HelpText_BypassFATETargets);
                }

                if (Show(Opt.Input_AutoRotationDelay))
                {
                    Pfx(true);
                    ImGuiEx.SetNextItemWidthScaled(100);
                    changed |= ImGui.InputInt(AutoRotationUI.Input_AutoRotationDelay, ref cfg.CombatDelay);

                    if (cfg.CombatDelay < 0)
                        cfg.CombatDelay = 0;
                }
            }

            ReportRows(AutoRotationTutorial.AnchorCombatOnly, group);

            group = ImGui.GetCursorScreenPos();
            if (Show(Opt.Input_QueueWindow))
            {
                ImGuiEx.SetNextItemWidthScaled(100);
                changed |= ImGuiEx.SliderFloat(AutoRotationUI.Input_QueueWindow, ref cfg.QueueWindow, 0f, 0.5f, $"{cfg.QueueWindow:N1}");
                cfg.QueueWindow = (float)Math.Round(cfg.QueueWindow, 1);
                Widgets.HelpMarker(AutoRotationUI.HelpText_QueueWindow);
                if (cfg.QueueWindow > 0.5f)
                    cfg.QueueWindow = 0.5f;
                if (cfg.QueueWindow < 0)
                    cfg.QueueWindow = 0;
            }

            ReportRows(AutoRotationTutorial.AnchorCombatQueue, group);

            group = ImGui.GetCursorScreenPos();
            if (Show(Opt.Checkbox_UnTargetAndDisableForPenalty))
            {
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
            AutoRotationUI.Checkbox_UnTargetAndDisableForPenalty, ref cfg.DPSSettings.UnTargetAndDisableForPenalty,
            "UnTargetAndDisableForPenalty");

                Widgets.HelpMarker(AutoRotationUI.HelpText_UnTargetAndDisableForPenalty);
            }

            if (Show(Opt.PauseNoTarget))
            {
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    AutoRotationUI.PauseNoTarget, ref cfg.PauseWhenNoTarget);

                Widgets.HelpMarker(AutoRotationUI.PauseNoTargetHelp);
            }
            ReportRows(AutoRotationTutorial.AnchorCombatPauses, group);
        }

        return changed;
    }

    private static bool DrawActivation(AutoRotationConfig cfg)
    {
        var changed = false;

        using (Widgets.Card("arActivation"))
        {
            if (!Filtering) Widgets.SectionHeader(AutoRotationUI.AutomaticActivationHeader);

            if (Show(Opt.Checkbox_EnableInstancedEnter))
            {
                changed |= ImGui.Checkbox(AutoRotationUI.Checkbox_EnableInstancedEnter, ref cfg.EnableInInstance);
            }
            if (Show(Opt.Checkbox_DisableInstanceExit))
            {
                changed |= ImGui.Checkbox(AutoRotationUI.Checkbox_DisableInstanceExit, ref cfg.DisableAfterInstance);
            }
        }

        return changed;
    }

    private static bool DrawDamage(AutoRotationConfig cfg)
    {
        var changed = false;

        using (Widgets.Card("arDps"))
        {
            // (each group of rows is reported for the tutorial to point at)
            var group = ImGui.GetCursorScreenPos();
            if (Show(Opt.Label_DPSTargetingMode))
            {
                Widgets.SectionHeader(AutoRotationUI.Label_DPSTargetingMode);

                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("DPSRotationMode");
                changed |= P.UIHelper.ShowIPCControlledComboIfNeeded(
                    "###DPSTargetingMode", true, ref cfg.DPSRotationMode,
                    ref cfg.HealerRotationMode, "DPSRotationMode");

                Widgets.HelpMarker(AutoRotationUI.HelpText_DPSTargettingMode);
                ImGui.Spacing();
            }

            if (cfg.DPSRotationMode is DPSRotationMode.Manual || Filtering)
            {
                if (Show(Opt.Checkbox_EnforceBestAoETarget))
                {
                    Pfx(!cfg.DPSSettings.AoEIgnoreManual);
                    changed |= ImGui.Checkbox(AutoRotationUI.Checkbox_EnforceBestAoETarget, ref cfg.DPSSettings.AoEIgnoreManual);

                    Widgets.HelpMarker(AutoRotationUI.HelpText_EnforceBestAoETarget);
                }

                if (cfg.DPSSettings.AoEIgnoreManual || Filtering)
                {
                    if (Show(Opt.OnlyAoEManualTargetSet))
                    {
                        Pfx(true);
                        changed |= ImGui.Checkbox(AutoRotationUI.OnlyAoEManualTargetSet, ref cfg.DPSSettings.AoEOnlyWhenTargeting);

                        Widgets.HelpMarker(AutoRotationUI.OnlyAoEManualTargetSetHelp);
                    }
                }

            }


            ReportRows(AutoRotationTutorial.AnchorDamageTargeting, group);

            group = ImGui.GetCursorScreenPos();
            if (Show(Opt.Input_AoETargetCount))
            {
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("DPSAoETargets");
                var input = P.UIHelper.ShowIPCControlledNumberInputIfNeeded(
                    AutoRotationUI.Input_AoETargetCount, ref cfg.DPSSettings.DPSAoETargets, "DPSAoETargets");
                if (input)
                {
                    changed |= input;
                    if (cfg.DPSSettings.DPSAoETargets < 0)
                        cfg.DPSSettings.DPSAoETargets = 0;
                }
                Widgets.HelpMarker(AutoRotationUI.HelpText_AoETargetCount);
            }

            if (Show(Opt.Label_DPSMaxTargetDistance))
            {
                ImGuiEx.SetNextItemWidthScaled(100);
                changed |= ImGui.SliderFloat(AutoRotationUI.Label_DPSMaxTargetDistance, ref cfg.DPSSettings.MaxDistance, 1, 30, $"{cfg.DPSSettings.MaxDistance:0}");
                cfg.DPSSettings.MaxDistance =
                    Math.Clamp(cfg.DPSSettings.MaxDistance, 1, 30);

                Widgets.HelpMarker(AutoRotationUI.HelpText_DPSMaxTargetDistance);
            }

            if (Show(Opt.Label_IgnoreRangeInBoss))
            {
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("IgnoreRangeInBoss");
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(AutoRotationUI.Label_IgnoreRangeInBoss, ref cfg.DPSSettings.IgnoreRangeInBoss, "IgnoreRangeInBoss");

                Widgets.HelpMarker(AutoRotationUI.HelpText_IgnoreRangeInBoss);
            }

            ReportRows(AutoRotationTutorial.AnchorDamageRange, group);

            group = ImGui.GetCursorScreenPos();
            if (Show(Opt.Checkbox_FATEPriority))
            {
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("FATEPriority");
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    AutoRotationUI.Checkbox_FATEPriority, ref cfg.DPSSettings.FATEPriority, "FATEPriority");
            }
            if (Show(Opt.Checkbox_QuestPriority))
            {
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("QuestPriority");
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    AutoRotationUI.Checkbox_QuestPriority, ref cfg.DPSSettings.QuestPriority, "QuestPriority");
            }
            if (Show(Opt.Checkbox_TreasureHuntPriority))
            {
                changed |= ImGui.Checkbox(AutoRotationUI.Checkbox_TreasureHuntPriority, ref cfg.DPSSettings.TreasureHuntPriority);
                Widgets.HelpMarker(AutoRotationUI.HelpText_TreasureHuntPriority);
            }
            if (Show(Opt.Checkbox_PreferNonCombat))
            {
                changed |= ImGui.Checkbox(AutoRotationUI.Checkbox_PreferNonCombat, ref cfg.DPSSettings.PreferNonCombat);

                if (cfg.DPSSettings.PreferNonCombat && changed)
                    cfg.DPSSettings.OnlyAttackInCombat = false;
            }

            if (Show(Opt.Checkbox_OnlyAttackInCombat))
            {
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    AutoRotationUI.Checkbox_OnlyAttackInCombat, ref cfg.DPSSettings.OnlyAttackInCombat,
                    "OnlyAttackInCombat");

                if (cfg.DPSSettings.OnlyAttackInCombat && changed)
                    cfg.DPSSettings.PreferNonCombat = false;
            }

            ReportRows(AutoRotationTutorial.AnchorDamagePriority, group);

            group = ImGui.GetCursorScreenPos();
            if (Show(Opt.Checkbox_DPSAlwaysHardTarget))
            {
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(AutoRotationUI.Checkbox_DPSAlwaysHardTarget, ref cfg.DPSSettings.DPSAlwaysHardTarget, "DPSAlwaysHardTarget");

                Widgets.HelpMarker(AutoRotationUI.HelpText_DPSAlwaysHardTarget);
            }

            if (Show(Opt.Label_IgnoredNPCs))
            {
                var npcs = Service.Configuration.IgnoredNPCs.ToList();
                var selected = npcs.FirstOrNull(x => x.Key == _selectedNpc);
                var prev = selected is null ? "" : $"{Svc.Data.Excel.GetSheet<BNpcName>().GetRow(selected.Value.Value).Singular} (ID: {selected.Value.Key})";
                Widgets.SectionHeader(AutoRotationUI.Label_IgnoredNPCs);
                using (var combo = ImRaii.Combo("###Ignore", prev))
                {
                    if (combo)
                    {
                        if (ImGui.Selectable(""))
                        {
                            _selectedNpc = 0;
                        }

                        foreach (var npc in npcs)
                        {
                            var npcData = Svc.Data.Excel
                                .GetSheet<BNpcName>().GetRow(npc.Value);
                            if (ImGui.Selectable($"{npcData.Singular} (ID: {npc.Key})"))
                            {
                                _selectedNpc = npc.Key;
                            }
                        }
                    }
                }
                Widgets.HelpMarker(AutoRotationUI.HelpText_IgnoredNPCs);

                if (_selectedNpc > 0)
                {
                    if (ImGui.Button(AutoRotationUI.Button_DeleteFromIgnored))
                    {
                        Service.Configuration.IgnoredNPCs.Remove(_selectedNpc);
                        Service.Configuration.Save();

                        _selectedNpc = 0;
                    }
                }
            }
            ReportRows(AutoRotationTutorial.AnchorDamageIgnored, group);

        }

        return changed;
    }

    private static bool DrawHealing(AutoRotationConfig cfg)
    {
        var changed = false;

        using (Widgets.Card("arHeal"))
        {
            // (each group of rows is reported for the tutorial to point at)
            var group = ImGui.GetCursorScreenPos();
            if (Show(Opt.Label_HealingTargetingMode))
            {
                Widgets.SectionHeader(AutoRotationUI.Label_HealingTargetingMode);
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("HealerRotationMode");
                changed |= P.UIHelper.ShowIPCControlledComboIfNeeded(
                    "###HealerTargetingMode", false, ref cfg.DPSRotationMode,
                    ref cfg.HealerRotationMode, "HealerRotationMode");
                Widgets.HelpMarker(AutoRotationUI.HelpText_HealerTargetingMode);
            }

            ReportRows(AutoRotationTutorial.AnchorHealingTargeting, group);

            group = ImGui.GetCursorScreenPos();
            if (Show(Opt.Slider_SingleTargetHPP))
            {
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("SingleTargetHPP");
                changed |= P.UIHelper.ShowIPCControlledSliderIfNeeded(
                    AutoRotationUI.Slider_SingleTargetHPP, ref cfg.HealerSettings.SingleTargetHPP, "SingleTargetHPP");
            }

            if (Show(Opt.Slider_SingleTargetRegenHPP))
            {
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("SingleTargetRegenHPP");
                changed |= P.UIHelper.ShowIPCControlledSliderIfNeeded(
                    AutoRotationUI.Slider_SingleTargetRegenHPP, ref cfg.HealerSettings.SingleTargetRegenHPP, "SingleTargetRegenHPP");
                Widgets.HelpMarker(AutoRotationUI.HelpText_SingleTargetRegenHPP);
            }

            if (Show(Opt.Slider_SingleTargetExcogHPP))
            {
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("SingleTargetExcogHPP");
                changed |= P.UIHelper.ShowIPCControlledSliderIfNeeded(
                    AutoRotationUI.Slider_SingleTargetExcogHPP, ref cfg.HealerSettings.SingleTargetExcogHPP, "SingleTargetExcogHPP");
                Widgets.HelpMarker(AutoRotationUI.HelpText_SingleTargetExcogHPP);
            }

            if (Show(Opt.Slider_AoETargetHPP))
            {
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("AoETargetHPP");
                changed |= P.UIHelper.ShowIPCControlledSliderIfNeeded(
                    AutoRotationUI.Slider_AoETargetHPP, ref cfg.HealerSettings.AoETargetHPP, "AoETargetHPP");
            }

            if (Show(Opt.Include_Shields))
            {
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    AutoRotationUI.Include_Shields, ref cfg.HealerSettings.IncludeShields, "IncludeShields");

                Widgets.HelpMarker(AutoRotationUI.Include_Shields_Helptext);
            }

            if (Show(Opt.Input_AoEHealTargetCount))
            {
                var input = ImGuiEx.InputInt(100f.Scale(), AutoRotationUI.Input_AoEHealTargetCount, ref cfg.HealerSettings.AoEHealTargetCount);
                if (input)
                {
                    changed |= input;
                    if (cfg.HealerSettings.AoEHealTargetCount < 0)
                        cfg.HealerSettings.AoEHealTargetCount = 0;
                }
                Widgets.HelpMarker(AutoRotationUI.HelpText_AoEHealTargetCount);
            }
            if (Show(Opt.Input_HealDelay))
            {
                ImGuiEx.SetNextItemWidthScaled(100);
                changed |= ImGui.InputInt(AutoRotationUI.Input_HealDelay, ref cfg.HealerSettings.HealDelay);

                if (cfg.HealerSettings.HealDelay < 0)
                    cfg.HealerSettings.HealDelay = 0;
                Widgets.HelpMarker(AutoRotationUI.HelpText_HealDelay);
            }

            ReportRows(AutoRotationTutorial.AnchorHealingThresholds, group);

            if (!Filtering) ImGui.Spacing();

            group = ImGui.GetCursorScreenPos();
            if (Show(Opt.Checkbox_AutoRez))
            {
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("AutoRez");
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    AutoRotationUI.Checkbox_AutoRez, ref cfg.HealerSettings.AutoRez, "AutoRez");
                Widgets.HelpMarker(
                    Text.FormatAndCache(AutoRotationUI.HelpText_AutoRez,
                        Job.CNJ.Shorthand(),
                        Job.WHM.Shorthand(),
                        Job.SCH.Shorthand(),
                        Job.AST.Shorthand(),
                        Job.SGE.Shorthand(),
                        // Occult Crescent phantom raises
                        Text.Misc.GetString(OccultCrescentContentName),
                        OccultCrescent.Revive.ActionName(),
                        OccultCrescent.OccultRaise.ActionName()
                    )
                );
            }
            var autoRez = (bool)P.IPC.GetAutoRotationConfigState(AutoRotationConfigOption.AutoRez)!;
            if (autoRez || Filtering)
            {
                if (Show(Opt.Checkbox_AutoRezOutOfParty))
                {
                    Pfx(false);
                    P.UIHelper.ShowIPCControlledIndicatorIfNeeded("AutoRezOutOfParty");
                    changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                        AutoRotationUI.Checkbox_AutoRezOutOfParty, ref cfg.HealerSettings.AutoRezOutOfParty, "AutoRezOutOfParty");
                }

                if (Show(Opt.Checkbox_AutoRezRequireSwift))
                {
                    Pfx(false);
                    changed |= ImGui.Checkbox(
                        Text.FormatAndCache(
                                    AutoRotationUI.Checkbox_AutoRezRequireSwift,
                                    RoleActions.Magic.Swiftcast.ActionName(),
                                    RDM.Buffs.Dualcast.StatusName()),
                        ref cfg.HealerSettings.AutoRezRequireSwift);
                    Widgets.HelpMarker(
                        Text.FormatAndCache(
                            AutoRotationUI.HelpText_AutoRezRequireSwift,
                            RoleActions.Magic.Swiftcast.ActionName(), Job.RDM.Shorthand(), RDM.Buffs.Dualcast.StatusName()
                        )
                    );
                }

                if (Show(Opt.Checkbox_AutoRezDPSJobs))
                {
                    Pfx(true);
                    P.UIHelper.ShowIPCControlledIndicatorIfNeeded("AutoRezDPSJobs");
                    changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                        Text.FormatAndCache(
                            AutoRotationUI.Checkbox_AutoRezDPSJobs,
                            Job.SMN.Shorthand(),
                            Job.RDM.Shorthand()
                        ), ref cfg.HealerSettings.AutoRezDPSJobs, "AutoRezDPSJobs");
                    Widgets.HelpMarker(
                        Text.FormatAndCache(
                            AutoRotationUI.HelpText_AutoRezDPSJobs,
                            Job.SMN.Shorthand(),
                            Job.RDM.Shorthand(),
                            Job.RDM.Shorthand(),
                            RoleActions.Magic.Buffs.Swiftcast.StatusName(),
                            RDM.Buffs.Dualcast.StatusName()
                        )
                    );
                }

                if (cfg.HealerSettings.AutoRezDPSJobs || Filtering)
                {
                    if (Show(Opt.Checkbox_AutoRezDPSJobsHealersOnly))
                    {
                        Pfx(true);
                        P.UIHelper.ShowIPCControlledIndicatorIfNeeded("AutoRezDPSJobsHealersOnly");
                        changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                            AutoRotationUI.Checkbox_AutoRezDPSJobsHealersOnly, ref cfg.HealerSettings.AutoRezDPSJobsHealersOnly, "AutoRezDPSJobsHealersOnly");
                        Widgets.HelpMarker(
                            Text.FormatAndCache(
                                AutoRotationUI.HelpText_AutoRezDPSJobsHealersOnly,
                                Job.SMN.Shorthand(),
                                Job.RDM.Shorthand()
                            )
                        );
                    }
                }
            }

            ReportRows(AutoRotationTutorial.AnchorHealingRaise, group);

            group = ImGui.GetCursorScreenPos();
            if (Show(Opt.Checkbox_AutoCleanse))
            {
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("AutoCleanse");
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    Text.FormatAndCache(
                        AutoRotationUI.Checkbox_AutoCleanse,
                        RoleActions.Healer.Esuna.ActionName()),
                    ref cfg.HealerSettings.AutoCleanse, "AutoCleanse");
                Widgets.HelpMarker(
                    Text.FormatAndCache(
                        AutoRotationUI.HelpText_AutoCleanse,
                        RoleActions.Healer.Esuna.ActionName())
                );
            }

            if (Show(Opt.Checkbox_ManageKardia))
            {
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("ManageKardia");
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    Text.FormatAndCache(
                        AutoRotationUI.Checkbox_ManageKardia,
                        Job.SGE.Shorthand(),
                        SGE.Kardia.ActionName()),
                    ref cfg.HealerSettings.ManageKardia, "ManageKardia");
                Widgets.HelpMarker(
                    Text.FormatAndCache(
                        AutoRotationUI.HelpText_ManageKardia,
                        SGE.Kardia.ActionName()));
            }

            if (cfg.HealerSettings.ManageKardia || Filtering)
            {
                if (Show(Opt.Checkbox_KardiaTanksOnly))
                {
                    Pfx(cfg.HealerSettings.ManageKardia);
                    changed |= ImGui.Checkbox(
                        Text.FormatAndCache(
                            AutoRotationUI.Checkbox_KardiaTanksOnly,
                            SGE.Kardia.ActionName()),
                        ref cfg.HealerSettings.KardiaTanksOnly);
                }
            }

            if (Show(Opt.Checkbox_PreEmptiveHoT))
            {
                changed |= ImGui.Checkbox(
                    Text.FormatAndCache(
                        AutoRotationUI.Checkbox_PreEmptiveHoT,
                        Job.WHM.Shorthand(),
                        Job.AST.Shorthand(),
                        Job.SCH.Shorthand(),
                        Job.SGE.Shorthand()),
                    ref cfg.HealerSettings.PreEmptiveHoT);
                Widgets.HelpMarker(
                    Text.FormatAndCache(
                        AutoRotationUI.HelpText_PreEmptiveHoT,
                        WHM.Regen.ActionName(),
                        AST.AspectedBenefic.ActionName(),
                        SGE.EukrasianDiagnosis.ActionName(),
                        SCH.Adloquium.ActionName()));
            }

            if (Show(Opt.Checkbox_IncludeNPCs))
            {
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded("IncludeNPCs");
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    AutoRotationUI.Checkbox_IncludeNPCs,
                    ref cfg.HealerSettings.IncludeNPCs);
                Widgets.HelpMarker(AutoRotationUI.HelpText_IncludeNPCs);
            }

            ReportRows(AutoRotationTutorial.AnchorHealingExtras, group);

            group = ImGui.GetCursorScreenPos();
            if (Show(Opt.Checkbox_HealerAlwaysHardTarget))
            {
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    AutoRotationUI.Checkbox_HealerAlwaysHardTarget,
                    ref cfg.HealerSettings.HealerAlwaysHardTarget,
                    "HealerAlwaysHardTarget");
                Widgets.HelpMarker(AutoRotationUI.HelpText_HealerAlwaysHardTarget);
            }

            if (Show(Opt.Checkbox_HandleRaidwides))
            {
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    AutoRotationUI.Checkbox_HandleRaidwides,
                    ref cfg.HealerSettings.HandleRaidwides);
                Widgets.HelpMarker(Text.FormatAndCache(AutoRotationUI.HelpText_HandleRaidwides, SGE.Eukrasia.ActionName()));
            }

            if (Show(Opt.Checkbox_HandleTankbusters))
            {
                changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                    AutoRotationUI.Checkbox_HandleTankbusters,
                    ref cfg.HealerSettings.HandleTankbusters);
                Widgets.HelpMarker(Text.FormatAndCache(AutoRotationUI.HelpText_HandleTankbusters, SGE.Eukrasia.ActionName()));
            }
            ReportRows(AutoRotationTutorial.AnchorHealingMitigation, group);

        }

        return changed;
    }

    private static bool DrawAdvanced(AutoRotationConfig cfg)
    {
        var changed = false;

        using (Widgets.Card("arAdvanced"))
        {
            if (!Filtering) Widgets.SectionHeader(AutoRotationUI.Label_Advanced);
            if (Show(Opt.Input_ThrottleDelay))
            {
                changed |= ImGui.InputInt(AutoRotationUI.Input_ThrottleDelay, ref cfg.Throttler);
                Widgets.HelpMarker(AutoRotationUI.HelpText_ThrottleDelay);
            }

            if (Show(Opt.Checkbox_Orbwalker))
            {
                var orbwalker = OrbwalkerIPC.IsEnabled && OrbwalkerIPC.PluginEnabled();
                using (ImRaii.Disabled(!orbwalker))
                {
                    P.UIHelper.ShowIPCControlledIndicatorIfNeeded("OrbwalkerIntegration");
                    changed |= P.UIHelper.ShowIPCControlledCheckboxIfNeeded(
                        AutoRotationUI.Checkbox_Orbwalker, ref cfg.OrbwalkerIntegration, "OrbwalkerIntegration");

                    Widgets.HelpMarker(AutoRotationUI.HelpText_Orbwalker);
                }
            }
        }

        return changed;
    }
}
