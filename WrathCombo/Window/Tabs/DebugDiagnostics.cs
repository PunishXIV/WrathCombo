#region

using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;
using System.Linq;
using System.Numerics;
using WrathCombo.Data.Conflicts;
using WrathCombo.Extensions;
using WrathCombo.Services;

#endregion

namespace WrathCombo.Window.Tabs;

/// <summary>
///     Debug tab panels for things that no longer log: the conflict checks'
///     live state, and a check that every tutorial step's spotlight still
///     finds what it points at.
/// </summary>
internal static class DebugDiagnostics
{
    internal static void Draw()
    {
        DrawConflictChecks();
        DrawSpotlightCheck();
    }

    #region Conflicts

    private static void DrawConflictChecks()
    {
        if (!ImGui.CollapsingHeader("Conflict Checks (live)"))
            return;

        using (var table = ImRaii.Table("###conflictChecks", 4,
                   ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            if (table)
            {
                ImGui.TableSetupColumn("Check", ImGuiTableColumnFlags.WidthFixed);
                ImGui.TableSetupColumn("Loaded", ImGuiTableColumnFlags.WidthFixed);
                ImGui.TableSetupColumn("Conflicted", ImGuiTableColumnFlags.WidthFixed);
                ImGui.TableSetupColumn("Details");
                ImGui.TableHeadersRow();

                var c = ConflictingPluginsChecks.BossMod;
                Row(c, $"Queueing: {c.QueueSettingConflicted}, Targeting: {c.TargetingSettingConflicted}, " +
                       $"Autorotation: {c.AutorotationConflicted}, Retargeting: {c.RetargetingConflicted}, " +
                       $"AI targeting: {c.AiTargetingConflicted}");
                c = ConflictingPluginsChecks.BossModReborn;
                Row(c, $"Queueing: {c.QueueSettingConflicted}, Targeting: {c.TargetingSettingConflicted}, " +
                       $"Autorotation: {c.AutorotationConflicted}, Retargeting: {c.RetargetingConflicted}, " +
                       $"AI targeting: {c.AiTargetingConflicted}");

                var r = ConflictingPluginsChecks.Redirect;
                Row(r, $"Bunny: {r.BunnyConflict}, Flags/overlaps: [{string.Join(", ", r.ConflictingActions)}]");

                foreach (var re in new[] { ConflictingPluginsChecks.ReAction, ConflictingPluginsChecks.ReActionEx })
                    Row(re, $"Overlaps: {string.Join(", ", re.ConflictingActions.Select(x =>
                        x.Action <= 2 ? $"flag {x.Action} ({x.stackName})" : $"{x.Action.ActionName()} ({x.stackName})"))}");

                var m = ConflictingPluginsChecks.MOAction;
                Row(m, $"Overlaps: {string.Join(", ", m.ConflictingActions.Select(a => a.ActionName()))}");

                var w = ConflictingPluginsChecks.Wrath;
                Row(w, $"Action Replacing off (no Auto-Mode): {w.ActionReplacingOffNoAutos}, " +
                       $"off in PvP: {w.ActionReplacingOffInPvP}");

                var x = ConflictingPluginsChecks.XIV;
                Row(x, $"Ground target placement: {x.GroundTargetingPlacementConflicted}, " +
                       $"Auto-face: {x.AutoFaceTargetConflicted}");

                var d = ConflictingPluginsChecks.Dalamud;
                Row(d, $"Opener DTR disabled: {d.OpenerDTRDisabled}");
            }
        }

        // What the sidebar shows, from those
        ImGui.Spacing();
        if (!ConflictingPlugins.TryGetConflicts(out var conflicts))
        {
            ImGui.TextColored(ImGuiColors.HealerGreen, "No conflicts shown in the sidebar.");
            return;
        }

        ImGui.TextUnformatted("Shown in the sidebar:");
        foreach (var conflict in conflicts.ToArray())
            ImGui.BulletText($"[{conflict.ConflictType}] {conflict.Name} {conflict.Version} {conflict.Reason}");
    }

    private static void Row(ConflictingPluginsChecks.ConflictCheck check, string details)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(check.CheckName);
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(check.PluginLoaded ? "yes" : "no");
        ImGui.TableNextColumn();
        if (check.Conflicted)
            ImGui.TextColored(ImGuiColors.DalamudRed, "yes");
        else
            ImGui.TextUnformatted("no");
        ImGui.TableNextColumn();
        ImGui.TextWrapped(details);
    }

    #endregion

    #region Tutorial spotlights

    private static void DrawSpotlightCheck()
    {
        if (!ImGui.CollapsingHeader("Tutorial Spotlight Check"))
            return;

        ImGui.TextWrapped("Steps through every tutorial (without showing it) and lists any step " +
                          "whose spotlight target never came into view, e.g. after a UI change.");

        using (ImRaii.Disabled(Tutorial.Active))
            if (ImGui.Button("Check all tutorial spotlights"))
                Tutorial.StartSpotlightCheck(OpenWindow.Debug);

        // Back to a first-time state: every tutorial New, none Done, and the
        // tour offered again on the next load
        ImGui.SameLine();
        if (ImGui.Button("Reset tutorial progress"))
        {
            var config = Service.Configuration;
            config.TutorialsStarted.Clear();
            config.TutorialsFinished.Clear();
            config.TutorialCompleted = false;
            config.TutorialOffered = false;
            config.Save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Clears which tutorials have been started and finished, " +
                             "so they all show as New again, and offers the tour again " +
                             "on the next load.");

        if (Tutorial.SpotlightCheckRunning)
        {
            ImGui.SameLine();
            ImGui.TextUnformatted("Checking...");
            return;
        }

        if (Tutorial.SpotlightProblems is not { } problems)
            return;

        if (problems.Count == 0)
        {
            ImGui.TextColored(ImGuiColors.HealerGreen,
                $"All {Tutorial.SpotlightStepsChecked} spotlighted steps found their targets.");
            return;
        }

        ImGui.TextColored(ImGuiColors.DalamudOrange,
            $"{problems.Count} of {Tutorial.SpotlightStepsChecked} steps are missing targets:");
        var lines = problems
            .Select(p => $"{p.Tutorial}, step {p.Step} ({p.StepTitle}): {string.Join("; ", p.Missing)}")
            .ToArray();
        ImGui.SameLine();
        if (ImGui.SmallButton("Copy results"))
            ImGui.SetClipboardText(string.Join("\n", lines));
        foreach (var line in lines)
            ImGui.BulletText(line);
        ImGui.Dummy(new Vector2(0, 4f));
    }

    #endregion
}
