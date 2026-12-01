using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using ECommons;
using ECommons.ExcelServices;
using ECommons.GameHelpers;
using ECommons.ImGuiMethods;
using ECommons.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using WrathCombo.Core;
using WrathCombo.CustomComboNS.Functions;
using WrathCombo.Extensions;
using WrathCombo.Resources.Localization.UI.Features;
using WrathCombo.Resources.Localization.UI.Misc;
using WrathCombo.Services;
using WrathCombo.Window.Functions;
using WrathCombo.Window.MessagesNS;

namespace WrathCombo.Window.Tabs;

internal class PvEFeatures : FeaturesWindow
{
    internal static new void Draw()
    {
        //#if !DEBUG
        if (ActionReplacer.ClassLocked())
        {
            ImGui.TextWrapped(FeaturesUI.Warning_EquipJobStone);
            return;
        }
        //#endif

        using (ImRaii.Child("scrolling", new Vector2(AvailableWidth, ImGui.GetContentRegionAvail().Y), false))
        {
            var openJob = OpenJob; // Cache because back button will set it to null while this is running
            if (openJob is null)
            {
                var roleFilter = (RoleFilter)Service.Configuration.UIRoleFilterPvE;
                DrawJobPicker("PvE", groupedPresets.ToList(), ref roleFilter,
                    id => DisabledJobsPVE.Any(x => x == id),
                    job => OpenJob = job, showIpcIndicator: true);
                if ((int)roleFilter != Service.Configuration.UIRoleFilterPvE)
                {
                    // Remember the filter between sessions
                    Service.Configuration.UIRoleFilterPvE = (int)roleFilter;
                    Service.Configuration.Save();
                }
            }
            else
            {
                // Draw Presets for a selected Job
                DrawHeader(openJob.Value);
                if (OpenJob != openJob)
                {
                    ImGuiEx.LineCentered(() =>
                    {
                        if (ImGui.Button($"Wait... this isn't {OpenJob?.Name()}. Get me out of here!"))
                        {
                            Service.Configuration.AprilFools2026 = false;
                            OpenJob = null;
                        }
                    });
                }
                ImGuiEx.Spacing(new Vector2(0, 10));

                using var content = ImRaii.Child(MiscUI.Content, Vector2.Zero);
                if (!content)
                    return;

                CurrentPreset = 1;

                try
                {
                    ImGuiTabBarFlags tabBarFlags = openJob is Job.BLU
                        ? ImGuiTabBarFlags.None
                        : ImGuiTabBarFlags.Reorderable | ImGuiTabBarFlags.AutoSelectNewTabs;
                    string tabBarId = openJob is Job.BLU
                        ? "subTabBLURoles"
                        : $"subTab{openJob.Value.Name()}";
                    if (!ImGui.BeginTabBar(tabBarId, tabBarFlags))
                        return;

                    if (openJob is Job.BLU)
                    {
                        if (groupedPresets[openJob.Value].Any(x => x.IsBlueTank))
                        {
                            if (ImGui.BeginTabItem(MiscUI.Tank))
                            {
                                SetCurrentTab(FeatureTab.BlueTank);
                                DrawBlueContents(FeatureTab.BlueTank);
                                ImGui.EndTabItem();
                            }
                        }

                        if (groupedPresets[openJob.Value].Any(x => x.IsBlueDPS))
                        {
                            if (ImGui.BeginTabItem(MiscUI.DPS))
                            {
                                SetCurrentTab(FeatureTab.BlueDPS);
                                DrawBlueContents(FeatureTab.BlueDPS);
                                ImGui.EndTabItem();
                            }
                        }

                        if (groupedPresets[openJob.Value].Any(x => x.IsBlueHealer))
                        {
                            if (ImGui.BeginTabItem(MiscUI.Healer))
                            {
                                SetCurrentTab(FeatureTab.BlueHealer);
                                DrawBlueContents(FeatureTab.BlueHealer);
                                ImGui.EndTabItem();
                            }
                        }

                        if (ImGui.BeginTabItem(MiscUI.Miscellaneous))
                        {
                            SetCurrentTab(FeatureTab.Normal);
                            DrawHeadingContents(openJob.Value);
                            ImGui.EndTabItem();
                        }
                    }
                    else
                    {
                        string mainTabName = openJob.Value switch
                        {
                            Job.ADV => MiscUI.Job_Roles,
                            _ => MiscUI.Normal,
                        };
                        // (the onboarding tour points at features on this tab)
                        if (ImGui.BeginTabItem(mainTabName, Tutorial.WantsMainFeatureTab
                                ? ImGuiTabItemFlags.SetSelected
                                : ImGuiTabItemFlags.None))
                        {
                            SetCurrentTab(FeatureTab.Normal);
                            DrawHeadingContents(openJob.Value); // This draws all the normal PvE Combos for a job
                            ImGui.EndTabItem();
                        }

                        if (openJob is Job.ADV)
                        {
                            if (groupedPresets[openJob.Value].Any(x => x.IsVariant))
                            {
                                if (ImGui.BeginTabItem(MiscUI.Variant_Dungeons))
                                {
                                    SetCurrentTab(FeatureTab.Variant);
                                    DrawVariantContents(openJob.Value);
                                    ImGui.EndTabItem();
                                }
                            }

                            if (groupedPresets[openJob.Value].Any(x => x.IsBozja))
                            {
                                if (ImGui.BeginTabItem(MiscUI.Bozja))
                                {
                                    SetCurrentTab(FeatureTab.Bozja);
                                    DrawBozjaContents(openJob.Value);
                                    ImGui.EndTabItem();
                                }
                            }

                            if (groupedPresets[openJob.Value].Any(x =>
                                    x.IsOccultCrescent))
                            {
                                if (ImGui.BeginTabItem(MiscUI.Occult_Crescent))
                                {
                                    SetCurrentTab(FeatureTab.OccultCrescent);
                                    DrawOccultContents(openJob.Value);
                                    ImGui.EndTabItem();
                                }
                            }
                        }

                        if (groupedPresets[openJob.Value].Any(x => x.IsDeepDungeon))
                        {
                            if (ImGui.BeginTabItem(MiscUI.Deep_Dungeon))
                            {
                                SetCurrentTab(FeatureTab.DeepDungeon);
                                DrawDeepDungeonContents(openJob.Value);
                                ImGui.EndTabItem();
                            }
                        }
                    }

                    ImGui.EndTabBar();
                }
                catch (Exception e)
                {
                    PluginLog.Error(
                        $"Error while drawing Job's UI:\n{e.ToStringFull()}");
                }
            }

        }
    }

    private static void DrawVariantContents(Job job)
    {
        List<Preset> alreadyShown = [];
        foreach (var presetData in groupedPresets[job].Where(x =>
            x.IsVariant &&
            !x.IsHidden))
        {
            if (IsSearching && !PresetMatchesSearch(presetData.Preset))
                continue;
            alreadyShown.Add(presetData.Preset);

            Widgets.PresetCard presetBox = new() { ContentsAction = () => { Presets.DrawPreset(presetData.Preset, presetData); }, Preset = presetData.Preset };
            presetBox.Draw();
            ImGuiEx.Spacing(new Vector2(0, 12));
        }

        // Search for children if nothing was found at the root
        if (IsSearching)
            SearchMorePresets([.. PresetStorage.AllPresets!
                .Where(kvp =>
                    kvp.Value.IsVariant &&
                    !kvp.Value.ShouldBeHidden &&
                    kvp.Value.JobInfo.Job == job)
                .Select(x => x.Key)],
                alreadyShown);
        ShowSearchErrorIfNoResults();
    }

    private static void DrawBozjaContents(Job job)
    {
        List<Preset> alreadyShown = [];
        foreach (var presetData in groupedPresets[job].Where(x =>
            x.IsBozja &&
            !x.IsHidden))
        {
            if (IsSearching && !PresetMatchesSearch(presetData.Preset))
                continue;
            alreadyShown.Add(presetData.Preset);

            Widgets.PresetCard presetBox = new() { ContentsAction = () => { Presets.DrawPreset(presetData.Preset, presetData); }, Preset = presetData.Preset };
            presetBox.Draw();
            ImGuiEx.Spacing(new Vector2(0, 12));
        }

        // Search for children if nothing was found at the root
        if (IsSearching)
            SearchMorePresets([.. PresetStorage.AllPresets!
                .Where(kvp =>
                    kvp.Value.IsBozja &&
                    !kvp.Value.ShouldBeHidden &&
                    kvp.Value.JobInfo.Job == job)
                .Select(kvp => kvp.Key)],
                alreadyShown);
        ShowSearchErrorIfNoResults();
    }

    private static void DrawOccultContents(Job job)
    {
        List<Preset> alreadyShown = [];
        foreach (var presetData in groupedPresets[job].Where(x =>
            x.IsOccultCrescent &&
            !x.ShouldBeHidden))
        {
            if (IsSearching && !PresetMatchesSearch(presetData.Preset))
                continue;
            alreadyShown.Add(presetData.Preset);

            Widgets.PresetCard presetBox = new() { ContentsAction = () => { Presets.DrawPreset(presetData.Preset, presetData); }, Preset = presetData.Preset };
            presetBox.Draw();
            ImGuiEx.Spacing(new Vector2(0, 12));
        }

        // Search for children if nothing was found at the root
        if (IsSearching)
            SearchMorePresets([.. PresetStorage.AllPresets!
                .Where(kvp =>
                    kvp.Value.IsOccultCrescent &&
                    !kvp.Value.ShouldBeHidden &&
                    kvp.Value.JobInfo.Job == job)
                .Select(kvp => kvp.Key)],
                alreadyShown);
        ShowSearchErrorIfNoResults();
    }

    private static void DrawBlueContents(FeatureTab tab)
    {
        if (!Messages.PrintBLUMessage(Job.BLU)) return;

        List<Preset> alreadyShown = [];
        foreach (var presetData in groupedPresets[Job.BLU].Where(x =>
            MatchesBlueTab(x, tab) &&
            !x.ShouldBeHidden))
        {
            if (IsSearching && !PresetMatchesSearch(presetData.Preset))
                continue;
            alreadyShown.Add(presetData.Preset);

            Widgets.PresetCard presetBox = new() { ContentsAction = () => { Presets.DrawPreset(presetData.Preset, presetData); }, Preset = presetData.Preset };
            presetBox.Draw();
            ImGuiEx.Spacing(new Vector2(0, 12));
        }

        if (IsSearching)
            SearchMorePresets([.. PresetStorage.AllPresets!
                .Where(kvp =>
                    MatchesBlueTab(kvp.Value, tab) &&
                    !kvp.Value.ShouldBeHidden &&
                    kvp.Value.JobInfo.Job == Job.BLU)
                .Select(kvp => kvp.Key)],
                alreadyShown);
        ShowSearchErrorIfNoResults();
    }

    private static void DrawDeepDungeonContents(Job job)
    {
        List<Preset> alreadyShown = [];
        foreach (var presetData in groupedPresets[job].Where(x =>
            x.IsDeepDungeon &&
            !x.ShouldBeHidden))
        {
            if (IsSearching && !PresetMatchesSearch(presetData.Preset))
                continue;
            alreadyShown.Add(presetData.Preset);

            Widgets.PresetCard presetBox = new() { ContentsAction = () => { Presets.DrawPreset(presetData.Preset, presetData); }, Preset = presetData.Preset };
            presetBox.Draw();
            ImGuiEx.Spacing(new Vector2(0, 12));
        }

        // Search for children if nothing was found at the root
        if (IsSearching)
            SearchMorePresets([.. PresetStorage.AllPresets!
                .Where(kvp =>
                    kvp.Value.IsDeepDungeon &&
                    !kvp.Value.ShouldBeHidden &&
                    kvp.Value.JobInfo.Job == job)
                .Select(kvp => kvp.Key)],
                alreadyShown);
        ShowSearchErrorIfNoResults();
    }

    private static bool MatchesBlueTab(PresetStorage.PresetData presetData, FeatureTab tab) => tab switch
    {
        FeatureTab.BlueDPS => presetData.IsBlueDPS,
        FeatureTab.BlueTank => presetData.IsBlueTank,
        FeatureTab.BlueHealer => presetData.IsBlueHealer,
        _ => false,
    };

    // This draws all the normal PvE Combos for a job
    internal static void DrawHeadingContents(Job job)
    {
        if (!Messages.PrintBLUMessage(job)) return;

        static bool IsPvECombo(PresetStorage.PresetData presetData)
        {
            return !presetData.IsPvP &&
                   !presetData.IsVariant &&
                   !presetData.IsBozja &&
                   !presetData.IsOccultCrescent &&
                   !presetData.IsBlueRole &&
                   !presetData.ShouldBeHidden;
        }

        List<Preset> alreadyShown = [];
        foreach (var presetData in groupedPresets[job].Where(IsPvECombo))
        {
            if (IsSearching && !PresetMatchesSearch(presetData.Preset))
                continue;
            alreadyShown.Add(presetData.Preset);

            Widgets.PresetCard presetBox = new()
            {
                ContentsAction = () => { Presets.DrawPreset(presetData.Preset, presetData); },
                Preset = presetData.Preset,
            };

            // (ignored during a tutorial, so whatever it points at is shown)
            if (Service.Configuration.HideConflictedCombos && !IsSearching && !Tutorial.Active)
            {
                var conflictOriginals = presetData.Conflicts; // Presets that are contained within a ConflictedAttribute

                if (PresetStorage.ConflictingCombos.All(x => x != presetData.Preset) || conflictOriginals.Length == 0)
                {
                    presetBox.Draw();
                    ImGuiEx.Spacing(new Vector2(0, 12));
                    continue;
                }

                if (conflictOriginals.Any(PresetStorage.IsEnabled))
                {
                    // Keep conflicted items in the counter
                    var parent = presetData.Parent ?? presetData.Preset;
                    CurrentPreset += 1 + Presets.AllChildren(presetChildren[parent].ToArray());
                }
                else
                    presetBox.Draw();
            }

            else
            {
                presetBox.Draw();
                ImGuiEx.Spacing(new Vector2(0, 12));
            }
        }

        // Search for children if nothing was found at the root
        if (IsSearching)
            SearchMorePresets([.. PresetStorage.AllPresets!
                .Where(kvp =>
                    IsPvECombo(kvp.Value) &&
                    kvp.Value.JobInfo.Job == job)
                .Select(x => x.Key)],
                alreadyShown);
        ShowSearchErrorIfNoResults();
    }

    internal static void OpenToCurrentJob(bool onJobChange)
    {
        if ((!onJobChange || !Service.Configuration.OpenToCurrentJobOnSwitch) &&
            (onJobChange || !Service.Configuration.OpenToCurrentJob ||
             !Player.Available)) return;

        if (onJobChange && !P.ConfigWindow.IsOpen)
            return;

        if (Player.Job.IsDoh())
            return;

        if (Player.Job.IsDol())
        {
            OpenJob = Job.MIN;
            return;
        }

        var job = Player.Job.GetUpgradedJob();
        if (groupedPresets.ContainsKey(job))
            OpenJob = job;
    }
}