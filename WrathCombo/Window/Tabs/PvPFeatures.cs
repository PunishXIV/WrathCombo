using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using ECommons;
using ECommons.ExcelServices;
using ECommons.ImGuiMethods;
using ECommons.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using WrathCombo.Core;
using WrathCombo.Extensions;
using WrathCombo.Resources.Localization.UI.Features;
using WrathCombo.Resources.Localization.UI.Misc;
using WrathCombo.Services;
using WrathCombo.Window.Functions;

namespace WrathCombo.Window.Tabs;

internal class PvPFeatures : FeaturesWindow
{
    internal static new void Draw()
    {
        using (ImRaii.Child("scrolling", new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetContentRegionAvail().Y), false))
        {
            var openPvPJob = OpenPvPJob; // Cache because back button will set it to null while running

            // The "Main Menu" of PvP features, showing each job to click on
            if (openPvPJob is null)
            {
                DrawPvPNotices();

                var roleFilter = (RoleFilter)Service.Configuration.UIRoleFilterPvP;
                DrawJobPicker("PvP",
                    [.. groupedPresets.Where(x =>
                        x.Value.Any(y => y.IsPvP && !y.ShouldBeHidden))],
                    ref roleFilter,
                    id => DisabledJobsPVP.Any(x => x == id),
                    job => OpenPvPJob = job, showIpcIndicator: false);
                if ((int)roleFilter != Service.Configuration.UIRoleFilterPvP)
                {
                    // Remember the filter between sessions
                    Service.Configuration.UIRoleFilterPvP = (int)roleFilter;
                    Service.Configuration.Save();
                }
            }
            else
            {
                // Draw Presets for a selected Job
                DrawHeader(openPvPJob.Value, true);
                ImGuiEx.Spacing(new Vector2(0, 10));

                using var content = ImRaii.Child("PvPContent", Vector2.Zero);
                if (!content)
                    return;

                CurrentPreset = 1;

                try
                {
                    if (ImGui.BeginTabBar($"subTab{openPvPJob.Value.Name()}", ImGuiTabBarFlags.Reorderable | ImGuiTabBarFlags.AutoSelectNewTabs))
                    {
                        if (ImGui.BeginTabItem(MiscUI.Normal))
                        {
                            DrawHeadingContents(openPvPJob.Value);
                            ImGui.EndTabItem();
                        }

                        ImGui.EndTabBar();
                    }
                }
                catch (Exception e)
                {
                    PluginLog.Error($"Error while drawing {openPvPJob} PvP UI:\n{e.ToStringFull()}");
                }
            }

        }
    }

    /// <summary>A tinted callout card with an icon, used for PvP warnings.</summary>
    private static void DrawCallout(string id, FontAwesomeIcon icon, string text,
        System.Numerics.Vector4 color)
    {
        using (Widgets.Card(id, Theme.Space.Md,
                   Theme.WithAlpha(color, 0.10f), Theme.WithAlpha(color, 0.40f)))
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.PushStyleColor(ImGuiCol.Text, color);
                ImGui.TextUnformatted(icon.ToIconString());
                ImGui.PopStyleColor();
            }
            ImGui.SameLine(0, Theme.Px(Theme.Space.Sm));
            ImGui.TextWrapped(text);
        }
        ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Xs)));
    }

    /// <summary>Warnings and the intro blurb shown above the PvP job list.</summary>
    private static void DrawPvPNotices()
    {
        // Auto-Rotation warning
        if (P.IPC.GetAutoRotationState())
            DrawCallout("pvpWarning", FontAwesomeIcon.ExclamationTriangle,
                FeaturesUI.Info_pvpAutoRotationWarning, Theme.Warning);

        // Action Changing disabled warning
        if (!Service.Configuration.ActionChanging)
            DrawCallout("pvpWarning2", FontAwesomeIcon.ExclamationTriangle,
                FeaturesUI.Info_pvpActionReplacingWarning, Theme.Danger);

        DrawCallout("pvpDesc", FontAwesomeIcon.SkullCrossbones,
            FeaturesUI.Info_pvpDesc, Theme.Accent);

        ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Sm)));
    }

    private static void DrawHeadingContents(Job job)
    {
        foreach (var presetData in groupedPresets[job].Where(x => x.IsPvP))
        {
            Widgets.PresetCard presetBox = new() { ContentsAction = () => { Presets.DrawPreset(presetData.Preset, presetData); }, Preset = presetData.Preset };

            if (IsSearching && !PvEFeatures.PresetMatchesSearch(presetData.Preset))
                continue;

            // (ignored during a tutorial, so whatever it points at is shown)
            if (Service.Configuration.HideConflictedCombos && !IsSearching && !Tutorial.Active)
            {
                var conflictOriginals = presetData.Conflicts;                    // Presets that are contained within a ConflictedAttribute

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
                {
                    presetBox.Draw();
                }
            }

            else
            {
                presetBox.Draw();
                ImGuiEx.Spacing(new Vector2(0, 12));
            }
        }

        // Search for children if nothing was found at the root
        if (CurrentPreset == 1 && IsSearching)
        {
            List<Preset> alreadyShown = [];
            foreach (var preset in PresetStorage.AllPresets!.Where(x =>
                        x.Value.IsPvP &&
                        x.Value.JobInfo.Job == job))
            {
                var attributes = preset.Value;

                if (!PvEFeatures.PresetMatchesSearch(preset.Key))
                    continue;
                // Don't show things that were already shown under another preset
                if (alreadyShown.Any(y => y == attributes.Parent) ||
                    alreadyShown.Any(y => y == attributes.GrandParent) ||
                    alreadyShown.Any(y => y == attributes.GreatGrandParent))
                    continue;

                Widgets.PresetCard presetBox = new() { ContentsAction = () => { Presets.DrawPreset(preset.Key, attributes); }, Preset = preset.Key };
                presetBox.Draw();
                ImGuiEx.Spacing(new Vector2(0, 12));
                alreadyShown.Add(preset.Key);
            }

            // Show error message if still nothing was found
            if (CurrentPreset == 1)
            {
                ImGuiEx.LineCentered(() =>
                {
                    ImGui.TextUnformatted(FeaturesUI.Info_pvpNothing);
                });
            }
        }
    }
}