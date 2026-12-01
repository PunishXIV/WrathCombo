#region

using Dalamud.Game.Config;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;
using ECommons;
using ECommons.DalamudServices;
using ECommons.ImGuiMethods;
using ECommons.Logging;
using System;
using System.Linq;
using System.Numerics;
using System.Text;
using WrathCombo.Attributes;
using WrathCombo.Core;
using WrathCombo.CustomComboNS.Functions;
using WrathCombo.Extensions;
using WrathCombo.Native;
using WrathCombo.Resources.Localization.UI.MainWindow;
using WrathCombo.Resources.Localization.UI.Misc;
using EZ = ECommons.Throttlers.EzThrottler;
using TS = System.TimeSpan;

#endregion

namespace WrathCombo.Data.Conflicts;

public static class ConflictingPlugins
{
    /// <summary>
    ///     Gets all current conflicts.
    /// </summary>
    /// <param name="conflicts">
    ///     The output list of conflicts.
    /// </param>
    /// <returns>
    ///     Whether there are any conflicts at all.
    /// </returns>
    public static bool TryGetConflicts(out Conflicts conflicts)
    {
        // Worked out fresh every time, so the UI never shows stale conflicts
        conflicts = new Conflicts();

        // try/catch blocks are here for issues with the Conflict instantiations

        try
        {
            var hasSimpleConflicts =
                TryGetSimpleComboConflicts(out var simpleCombos);
            var hasComplexConflicts =
                TryGetComplexComboConflicts(out var complexCombos);
            if (hasSimpleConflicts || hasComplexConflicts)
                conflicts[ConflictType.Combo] =
                    simpleCombos.Concat(complexCombos).ToArray();
        }
        catch (Exception e)
        {
            PluginLog.Error(
                "[ConflictingPlugins] Failed to check for combo conflicts: " +
                e.ToStringFull());
        }

        try
        {
            if (TryGetTargetingConflicts(out var targetingConflicts))
                conflicts[ConflictType.Targeting] = targetingConflicts;
        }
        catch (Exception e)
        {
            PluginLog.Error(
                "[ConflictingPlugins] Failed to check for targeting conflicts: " +
                e.ToStringFull());
        }

        try
        {
            if (TryGetSettingConflicts(out var settingConflicts))
                conflicts[ConflictType.Settings] = settingConflicts;
        }
        catch (Exception e)
        {
            PluginLog.Error(
                "[ConflictingPlugins] Failed to check for setting conflicts: " +
                e.ToStringFull());
        }

        try
        {
            if (TryGetGameSettingConflicts(out var gameConflicts))
                conflicts[ConflictType.GameSetting] = gameConflicts;
        }
        catch (Exception e)
        {
            PluginLog.Error(
                "[ConflictingPlugins] Failed to check for game setting conflicts: " +
                e.ToStringFull());
        }

        try
        {
            if (TryGetWrathSettingConflicts(out var wrathConflicts))
                conflicts[ConflictType.WrathSetting] = wrathConflicts;
        }
        catch (Exception e)
        {
            PluginLog.Error(
                "[ConflictingPlugins] Failed to check for wrath setting conflicts:" +
                e.ToStringFull());
        }

        try
        {
            if (TryGetDalamudConflicts(out var dalConflicts))
                conflicts[ConflictType.Dalamud] = dalConflicts;
        }
        catch (Exception e)
        {
            PluginLog.Error(
                "[ConflictingPlugins] Failed to check for Dalamud conflicts:" +
                " " +
                e.ToStringFull());
        }
        return conflicts.ToArray().Length > 0;
    }

    /// <summary>
    ///     Draws all conflicts for the user to see.<br />
    ///     For <see cref="Window.ConfigWindow" />.
    /// </summary>
    /// <param name="compact">
    ///     Draw each conflict as just a coloured warning icon (for the
    ///     collapsed sidebar), with the same tooltip as the full label.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     If a color was not added for a new <see cref="ConflictType" /> value.
    /// </exception>
    public static void Draw(bool compact = false)
    {
        if (!TryGetConflicts(out var conflicts))
            return;

        Conflict[] currentConflicts;
        var hasComboConflicts = conflicts[ConflictType.Combo].Length > 0;
        var hasSettingsConflicts = conflicts[ConflictType.Settings].Length > 0;
        var hasWrathConflicts = conflicts[ConflictType.WrathSetting].Length > 0;
        var hasGameConflicts = conflicts[ConflictType.GameSetting].Length > 0;
        var hasTargetingConflicts = conflicts[ConflictType.Targeting].Length > 0;
        var hasDalamudConflicts = conflicts[ConflictType.Dalamud].Length > 0;

        ImGui.Spacing();
        ImGui.Spacing();

        if (hasComboConflicts)
        {
            currentConflicts = conflicts[ConflictType.Combo];
            var conflictingPluginsText = "- " + string.Join("\n- ",
                conflicts[ConflictType.Combo]
                    .Select(x => $"{x.Name} {x.Version}" +
                                 (string.IsNullOrEmpty(x.Reason)
                                     ? ""
                                     : $" ({x.Reason})")));

            var tooltipText = string.Format(
                MainWindowUI.Tooltip_ConflictingPlugins,
                MainWindowUI.Wrath_Combo,
                conflictingPluginsText
            );

            ShowWarning(ConflictType.Combo, tooltipText, false);
        }

        if (hasSettingsConflicts)
        {
            currentConflicts = conflicts[ConflictType.Settings];
            var conflictingSettingsText = "- " + string.Join("\n- ",
                conflicts[ConflictType.Settings]
                    .Select(x => $"{x.Name} {x.Version} ({MiscUI.Setting}: {x.Reason})"));

            var tooltipText = string.Format(
                MainWindowUI.Tooltip_ConflictingPluginSettings,
                MainWindowUI.Wrath_Combo,
                conflictingSettingsText
            );

            ShowWarning(ConflictType.Settings, tooltipText,
                hasComboConflicts || hasTargetingConflicts);
        }

        if (hasGameConflicts)
        {
            currentConflicts = conflicts[ConflictType.GameSetting];

            var conflictLines = new StringBuilder();

            foreach (var conflict in conflicts[ConflictType.GameSetting])
            {
                var reasonSplit = conflict.Reason.Split("    ");

                conflictLines.AppendLine(string.Format(
                    MainWindowUI.Tooltip_Conflicts_Reason,
                    reasonSplit[0],
                    reasonSplit[1]));
            }

            var tooltipText = string.Format(
                MainWindowUI.Tooltip_GameConflicts,
                MainWindowUI.Wrath_Combo,
                conflictLines.ToString());

            ShowWarning(ConflictType.GameSetting, tooltipText,
                hasComboConflicts || hasTargetingConflicts || hasSettingsConflicts);
        }

        if (hasWrathConflicts)
        {
            currentConflicts = conflicts[ConflictType.WrathSetting];

            var conflictLines = new StringBuilder();

            foreach (var conflict in conflicts[ConflictType.WrathSetting])
            {
                var reasonSplit = conflict.Reason.Split("    ");

                conflictLines.AppendLine(string.Format(
                    MainWindowUI.Tooltip_Conflicts_Reason,
                    reasonSplit[0],
                    reasonSplit[1]));
            }

            var tooltipText = string.Format(
                MainWindowUI.Tooltip_ConflictingWrathSettings,
                P.Name,
                conflictLines.ToString());

            ShowWarning(ConflictType.WrathSetting, tooltipText,
                hasComboConflicts || hasTargetingConflicts ||
                hasSettingsConflicts || hasGameConflicts);
        }

        if (hasTargetingConflicts)
        {
            currentConflicts = conflicts[ConflictType.Targeting];
            var pluginLines = new StringBuilder();

            foreach (var conflict in conflicts[ConflictType.Targeting])
            {
                var actionLines = new StringBuilder();

                foreach (var action in conflict.Reason.Split(','))
                {
                    actionLines.AppendLine(string.Format(
                        MainWindowUI.Tooltip_TargettingConflicts_Action,
                        action));
                }

                pluginLines.AppendLine(string.Format(
                    MainWindowUI.Tooltip_TargettingConflicts_Plugin,
                    conflict.Name,
                    conflict.Version,
                    P.Name,
                    actionLines.ToString()));
            }

            var tooltipText = string.Format(
                MainWindowUI.Tooltip_TargettingConflicts,
                P.Name,
                pluginLines.ToString());

            ShowWarning(ConflictType.Targeting, tooltipText,
                hasComboConflicts || hasTargetingConflicts ||
                hasSettingsConflicts || hasGameConflicts || hasWrathConflicts);
        }

        if (hasDalamudConflicts)
        {
            currentConflicts = conflicts[ConflictType.Dalamud];

            var tooltipText = MainWindowUI.Tooltip_DalamudConfigConflicts;

            foreach (var conflict in conflicts[ConflictType.Dalamud])
            {
                tooltipText += $"{conflict.Name} {conflict.Reason}";
            }

            ShowWarning(ConflictType.Dalamud, tooltipText,
                hasComboConflicts || hasTargetingConflicts ||
                hasSettingsConflicts || hasGameConflicts || hasDalamudConflicts);
        }

        return;

        void ShowWarning(ConflictType type, string tooltipText, bool hasWarningAbove)
        {
            var color = type switch
            {
                ConflictType.Combo        => ImGuiColors.DalamudRed,
                ConflictType.Targeting    => ImGuiColors.DalamudYellow,
                ConflictType.Settings     => ImGuiColors.DalamudOrange,
                ConflictType.WrathSetting => ImGuiColors.DalamudYellow,
                ConflictType.GameSetting  => ImGuiColors.DalamudOrange,
                ConflictType.Dalamud      => ImGuiColors.DalamudYellow,
                _ => throw new ArgumentOutOfRangeException(nameof(type),
                    $"{MainWindowUI.Warning_UnknownConflictType} {type}"),
            };

            if (hasWarningAbove)
                ImGui.Spacing();

            var conflictMessage = currentConflicts.ToArray()[0].ConflictMessageParts;

            if (compact)
            {
                // No room for the message: a warning icon in the same colour,
                // with the same tooltip as the full label
                // (centred by hand, not with LineCentered, so the icon itself
                // is the last item and the hover check sees it)
                var icon = FontAwesomeIcon.ExclamationTriangle.ToIconString();
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    var iconWidth = ImGui.CalcTextSize(icon).X;
                    ImGui.SetCursorPosX((ImGui.GetWindowWidth() - iconWidth) / 2f);
                    ImGui.TextColored(color, icon);
                }
                HoverAndClick(type, tooltipText, currentConflicts);
                return;
            }

            var twoLines = ImGui.GetColumnWidth() <=
                           ImGui.CalcTextSize(conflictMessage[0] + " " +
                                              conflictMessage[1]).X.Scale();

            ImGui.BeginGroup();
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, 2));
            if (twoLines)
            {
                ImGuiEx.LineCentered($"###Conflicting{type}Plugins0", () =>
                    ImGui.TextColored(color, conflictMessage[0])
                );
                ImGuiEx.LineCentered($"###Conflicting{type}Plugins1", () =>
                    ImGui.TextColored(color, conflictMessage[1])
                );
            }
            else
                ImGuiEx.LineCentered($"###Conflicting{type}Plugins0", () =>
                    ImGui.TextColored(color, conflictMessage[0] + " " +
                                             conflictMessage[1])
                );

            ImGui.PopStyleVar();
            ImGui.EndGroup();

            // Tooltip with explanation; clicking opens what to change
            HoverAndClick(type, tooltipText, currentConflicts);
        }
    }

    /// <summary>
    ///     The explanation tooltip on a conflict warning, plus what clicking it
    ///     opens: the plugin installer at the conflicting plugin, the Wrath
    ///     setting, Dalamud's settings, or the game's Character Configuration.
    /// </summary>
    private static void HoverAndClick(ConflictType type, string tooltipText, Conflict[] conflicts)
    {
        var (open, hint) = ClickAction(type, conflicts);

        if (ImGui.IsItemHovered())
        {
            if (open is not null)
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SetTooltip(hint is null ? tooltipText : $"{tooltipText}\n\n{hint}");
        }

        if (open is not null && ImGui.IsItemClicked(ImGuiMouseButton.Left))
            open();
    }

    private static (System.Action? Open, string? Hint) ClickAction(ConflictType type, Conflict[] conflicts) =>
        type switch
        {
            ConflictType.Combo or ConflictType.Settings or ConflictType.Targeting
                when conflicts.Length > 0 =>
                (() => Svc.PluginInterface.OpenPluginInstallerTo(
                        PluginInstallerOpenKind.InstalledPlugins, conflicts[0].Name),
                    MainWindowUI.Conflict_ClickPlugin),
            ConflictType.WrathSetting =>
                (() => Window.Tabs.Settings.Reveal(nameof(Configuration.ActionChanging)),
                    MainWindowUI.Conflict_ClickSetting),
            ConflictType.Dalamud =>
                (() => Svc.PluginInterface.OpenDalamudSettingsTo(SettingsOpenKind.ServerInfoBar),
                    MainWindowUI.Conflict_ClickDalamud),
            ConflictType.GameSetting =>
                (FixGameSettings, MainWindowUI.Conflict_ClickGame),
            _ => (null, null),
        };

    /// <summary>
    ///     Changes the conflicting game settings straight away: turns on
    ///     "Automatically face target when using action", and turns off "Press
    ///     action twice to execute" for ground-targeted actions (only the ones
    ///     currently in conflict).
    /// </summary>
    private static void FixGameSettings()
    {
        var xiv = ConflictingPluginsChecks.XIV;
        if (xiv.AutoFaceTargetConflicted)
            Svc.GameConfig.Set(UiControlOption.AutoFaceTargetOnAction, true);
        if (xiv.GroundTargetingPlacementConflicted)
            Svc.GameConfig.Set(UiConfigOption.GroundTargetActionExcuteType, false);
    }

    #region Targeting Conflicts

    /// <summary>
    ///     Checks for targeting conflicts, which are also more complicated and
    ///     requires checking the settings of the plugins.
    /// </summary>
    /// <param name="conflicts">
    ///     The output list of conflicting plugins.
    /// </param>
    /// <returns>
    ///     Whether there are targeting conflicts.
    /// </returns>
    private static bool TryGetTargetingConflicts(out Conflict[] conflicts)
    {
        conflicts = [];

        #region Redirect

        if (ConflictingPluginsChecks.Redirect.Conflicted &&
            ConflictingPluginsChecks.Redirect.ConflictingActions.Length > 3)
        {
            var actions = ConflictingPluginsChecks.Redirect.ConflictingActions;
            var conflictMessage = actions
                .Where((action, i) => action is not (0 or 1) || i >= 3)
                .Aggregate("",
                    (current, action) => current + action.ActionName() + ",");
            conflictMessage = conflictMessage[..^1]; // remove last comma

            conflicts = conflicts.Append(new Conflict(
                    "Redirect", ConflictType.Targeting,
                    conflictMessage))
                .ToArray();
        }

        #endregion

        #region ReAction

        if (ConflictingPluginsChecks.ReAction.Conflicted &&
            ConflictingPluginsChecks.ReAction.ConflictingActions.Length > 4)
        {
            var actions = ConflictingPluginsChecks.ReAction.ConflictingActions;
            var conflictMessage = actions
                .Where((x, i) => x.Action is not (0 or 1 or 2) || i > 4)
                .Aggregate("",
                    (current, x) => current + $"{x.Action.ActionName()} " +
                                    $"    (stack: {x.stackName}),");
            conflictMessage = conflictMessage[..^1]; // remove last comma

            conflicts = conflicts.Append(new Conflict(
                    "ReAction", ConflictType.Targeting,
                    conflictMessage))
                .ToArray();
        }

        #endregion

        #region ReActionEx

        if (ConflictingPluginsChecks.ReActionEx.Conflicted &&
            ConflictingPluginsChecks.ReActionEx.ConflictingActions.Length > 4)
        {
            var actions = ConflictingPluginsChecks.ReActionEx.ConflictingActions;
            var conflictMessage = actions
                .Where((x, i) => x.Action is not (0 or 1 or 2) || i > 4)
                .Aggregate("",
                    (current, x) => current + $"{x.Action.ActionName()} " +
                                    $"    (stack: {x.stackName}),");
            conflictMessage = conflictMessage[..^1]; // remove last comma

            conflicts = conflicts.Append(new Conflict(
                    "ReActionEx", ConflictType.Targeting,
                    conflictMessage))
                .ToArray();
        }

        #endregion

        #region MOAction

        if (ConflictingPluginsChecks.MOAction.Conflicted)
            conflicts = conflicts.Append(new Conflict(
                    "MOAction", ConflictType.Targeting,
                    string.Join(",",
                        ConflictingPluginsChecks.MOAction.ConflictingActions
                            .Select(x => x.ActionName()))))
                .ToArray();

        #endregion

        return conflicts.Length > 0;
    }

    #endregion

    #region Setting Conflicts

    /// <summary>
    ///     Checks for conflicts from specific settings in other plugins,
    ///     like those that modify action queueing.
    /// </summary>
    /// <param name="conflicts">
    ///     The output list of conflicting plugins.
    /// </param>
    /// <returns>
    ///     Whether there are settings conflicts.
    /// </returns>
    private static bool TryGetSettingConflicts(out Conflict[] conflicts)
    {
        conflicts = [];

        #region BossMod

        if (ConflictingPluginsChecks.BossMod.TargetingSettingConflicted)
        {
            conflicts = conflicts.Append(new Conflict(
                    "BossMod", ConflictType.Settings,
                    "Autorotation Preset is enabled WITH targeting [remove 'Automatic Targeting' from preset or use a non-default preset]"))
                .ToArray();
        }

        if (ConflictingPluginsChecks.BossMod.AiTargetingConflicted)
        {
            conflicts = conflicts.Append(new Conflict(
                    "BossMod", ConflictType.Settings,
                    "AI is enabled without disabling auto-target [check 'Disable auto-target']"))
                .ToArray();
        }

        if (ConflictingPluginsChecks.BossMod.QueueSettingConflicted)
        {
            conflicts = conflicts.Append(new Conflict(
                    "BossMod", ConflictType.Settings,
                    "Manual Queueing is Enabled [uncheck 'Use custom queueing']"))
                .ToArray();
        }

        if (ConflictingPluginsChecks.BossMod.RetargetingConflicted)
        {
            conflicts = conflicts.Append(new Conflict(
                    "BossMod", ConflictType.Settings,
                    "Smart Ability Targeting is Enabled [uncheck 'Smart ability targeting']"))
                .ToArray();
        }

        if (ConflictingPluginsChecks.BossMod.AutorotationConflicted)
        {
            conflicts = conflicts.Append(new Conflict(
                    "BossMod", ConflictType.Settings,
                    "Autorotation Preset is enabled WITH job rotations [remove rotations from preset or use a non-default preset]"))
                .ToArray();
        }

        #endregion

        #region BossModReborn

        if (ConflictingPluginsChecks.BossModReborn.TargetingSettingConflicted)
        {
            conflicts = conflicts.Append(new Conflict(
                    "BossModReborn", ConflictType.Settings,
                    "AI is enabled WITH targeting [check 'Manual targeting']"))
                .ToArray();
        }

        if (ConflictingPluginsChecks.BossModReborn.AiTargetingConflicted)
        {
            conflicts = conflicts.Append(new Conflict(
                    "BossMod", ConflictType.Settings,
                    "AI is enabled without disabling auto-target [check 'Manual Targeting']"))
                .ToArray();
        }

        if (ConflictingPluginsChecks.BossModReborn.RetargetingConflicted)
        {
            conflicts = conflicts.Append(new Conflict(
                    "BossModReborn", ConflictType.Settings,
                    "Smart Ability Targeting is Enabled [uncheck 'Use Smart Ability Targeting']"))
                .ToArray();
        }

        if (ConflictingPluginsChecks.BossModReborn.QueueSettingConflicted)
        {
            conflicts = conflicts.Append(new Conflict(
                    "BossModReborn", ConflictType.Settings,
                    "Manual Queueing is Enabled [uncheck 'Use custom queueing']"))
                .ToArray();
        }

        if (ConflictingPluginsChecks.BossModReborn.AutorotationConflicted)
        {
            conflicts = conflicts.Append(new Conflict(
                    "BossModReborn", ConflictType.Settings,
                    "Autorotation Preset is enabled WITH job rotations [remove rotations from preset or use a non-default preset]"))
                .ToArray();
        }
        #endregion

        #region Redirect

        if (ConflictingPluginsChecks.Redirect.Conflicted)
        {
            if (ConflictingPluginsChecks.Redirect.ConflictingActions[0] is 1)
                conflicts = conflicts.Append(new Conflict(
                        "Redirect", ConflictType.Settings,
                        "Options > Treat all ground-targeted actions as mouseovers"))
                    .ToArray();
            if (ConflictingPluginsChecks.Redirect.ConflictingActions[1] is 1)
                conflicts = conflicts.Append(new Conflict(
                        "Redirect", ConflictType.Settings,
                        "Options > Treat all friendly actions as mouseovers"))
                    .ToArray();
            if (ConflictingPluginsChecks.Redirect.ConflictingActions[2] is 1)
                conflicts = conflicts.Append(new Conflict(
                        "Redirect", ConflictType.Settings,
                        "Options > Treat all hostile actions as mouseovers"))
                    .ToArray();
        }
        if (ConflictingPluginsChecks.Redirect.BunnyConflict)
            conflicts = conflicts.Append(new Conflict(
                    "Redirect", ConflictType.Settings,
                    "Whole Plugin - Could be causing Bunnies [Reload or Disable Redirect]"))
                .ToArray();

        // Check if Redirect is enabled and any DPS or healing custom actions are enabled
        var hasDpsOrHealingCustomActionsEnabled =
            CustomActionHelper.CustomActionEnabled(CustomActionType.SingleTargetDPS) ||
            CustomActionHelper.CustomActionEnabled(CustomActionType.AoEDPS) ||
            CustomActionHelper.CustomActionEnabled(CustomActionType.SingleTargetHeals) ||
            CustomActionHelper.CustomActionEnabled(CustomActionType.AoEHeals);

        if (ConflictingPluginsChecks.Redirect.PluginEnabled && hasDpsOrHealingCustomActionsEnabled)
            conflicts = conflicts.Append(new Conflict(
                    "Redirect", ConflictType.Settings,
                    "DPS or Healing Custom Actions are enabled with Redirect plugin [Disable Redirect or disable custom actions]"))
                .ToArray();

        #endregion

        #region ReAction

        if (ConflictingPluginsChecks.ReAction.Conflicted)
        {
            var reFeedback = ConflictingPluginsChecks.ReAction.ConflictingActions;
            if (reFeedback[1].Action is 1)
                conflicts = conflicts.Append(new Conflict(
                        "ReAction", ConflictType.Settings,
                        "Stacks > " + reFeedback[1].stackName + " > " +
                        "'All Actions' is retargeted"))
                    .ToArray();
            if (reFeedback[2].Action is 1)
                conflicts = conflicts.Append(new Conflict(
                        "ReAction", ConflictType.Settings,
                        "Stacks > " + reFeedback[2].stackName + " > " +
                        "'All Harmful Actions' is retargeted"))
                    .ToArray();
            if (reFeedback[3].Action is 1)
                conflicts = conflicts.Append(new Conflict(
                        "ReAction", ConflictType.Settings,
                        "Stacks > " + reFeedback[3].stackName + " > " +
                        "'All Beneficial Actions' is retargeted"))
                    .ToArray();
        }

        #endregion

        #region ReActionEx

        if (ConflictingPluginsChecks.ReActionEx.Conflicted)
        {
            var reFeedback = ConflictingPluginsChecks.ReActionEx.ConflictingActions;
            if (reFeedback[0].Action is 1)
                conflicts = conflicts.Append(new Conflict(
                        "ReActionEx", ConflictType.Settings,
                        "Other Settings > Enable Auto Target"))
                    .ToArray();
            if (reFeedback[1].Action is 1)
                conflicts = conflicts.Append(new Conflict(
                        "ReActionEx", ConflictType.Settings,
                        "Stacks > " + reFeedback[1].stackName + " > " +
                        "'All Actions' is retargeted"))
                    .ToArray();
            if (reFeedback[2].Action is 1)
                conflicts = conflicts.Append(new Conflict(
                        "ReActionEx", ConflictType.Settings,
                        "Stacks > " + reFeedback[2].stackName + " > " +
                        "'All Harmful Actions' is retargeted"))
                    .ToArray();
            if (reFeedback[3].Action is 1)
                conflicts = conflicts.Append(new Conflict(
                        "ReActionEx", ConflictType.Settings,
                        "Stacks > " + reFeedback[3].stackName + " > " +
                        "'All Beneficial Actions' is retargeted"))
                    .ToArray();
        }

        #endregion

        return conflicts.Length > 0;
    }

    #endregion

    #region Game Setting Conflicts

    /// <summary>
    ///     Checks for conflicts from specific settings in the game,
    ///     like those that modify ground target placement.
    /// </summary>
    /// <param name="conflicts">
    ///     The output list of conflicting game settings.
    /// </param>
    /// <returns>
    ///     Whether there are game settings conflicts.
    /// </returns>
    private static bool TryGetGameSettingConflicts(out Conflict[] conflicts)
    {
        conflicts = [];

        if (ConflictingPluginsChecks.XIV.Conflicted)
        {

            if (ConflictingPluginsChecks.XIV.AutoFaceTargetConflicted)
                conflicts = conflicts.Append(new Conflict(
                        "XIV", ConflictType.GameSetting,
                        "Character Configuration > Control Settings > Target > " +
                        "Target Settings > Automatically face target when using action." +
                        "    " +
                        "You will have to manually face the target, " +
                        "outside of Auto Rotation, for actions to execute."))
                    .ToArray();

            if (ConflictingPluginsChecks.XIV.GroundTargetingPlacementConflicted)
                conflicts = conflicts.Append(new Conflict(
                        "XIV", ConflictType.GameSetting,
                        "Character Configuration > Control Settings > Target > " +
                        "Ground Targeting Settings > Press action twice to execute." +
                        "    " +
                        "Ground Actions cannot be Retargeted without additional click."))
                    .ToArray();
        }

        return conflicts.Length > 0;
    }

    #endregion

    #region Wrath Setting Conflicts

    /// <summary>
    ///     Checks for specific settings within Wrath, that don't make sense in
    ///     the current context, like Action Replacing being off in PvP
    /// </summary>
    /// <param name="conflicts">
    ///     The output list of conflicting wrath settings.
    /// </param>
    /// <returns>
    ///     Whether there are wrath settings conflicts.
    /// </returns>
    private static bool TryGetWrathSettingConflicts(out Conflict[] conflicts)
    {
        conflicts = [];

        if (ConflictingPluginsChecks.Wrath.Conflicted)
        {
            if (ConflictingPluginsChecks.Wrath.ActionReplacingOffNoAutos)
                conflicts = conflicts.Append(new Conflict(
                        "Wrath", ConflictType.WrathSetting,
                        "Action Replacing OFF" +
                        "    " +
                        "Your current job has no Combos enabled in Auto-Mode; " +
                        "Wrath cannot work in this state."))
                    .ToArray();

            if (ConflictingPluginsChecks.Wrath.ActionReplacingOffInPvP)
                conflicts = conflicts.Append(new Conflict(
                        "Wrath", ConflictType.WrathSetting,
                        "Action Replacing OFF" +
                        "    " +
                        "Your current job has PvP Combos on, " +
                        "and you're in a PVP zone; " +
                        "Wrath cannot work in this state."))
                    .ToArray();

#if !DEBUG
            if ((ConflictingPluginsChecks.Wrath.ActionReplacingOffNoAutos ||
                 ConflictingPluginsChecks.Wrath.ActionReplacingOffInPvP) &&
                EZ.Throttle("conflictActionReplacingNotice", TS.FromSeconds(30)) &&
                !CustomComboFunctions.InCombat())
                DuoLog.Debug($"Combos cannot run in this configuration! " +
                             $"Open the UI for Conflict details.");
#endif
        }

        return conflicts.Length > 0;
    }

    private static bool TryGetDalamudConflicts(out Conflict[] conflicts)
    {
        conflicts = [];

        if (ConflictingPluginsChecks.Dalamud.Conflicted)
        {
            if (ConflictingPluginsChecks.Dalamud.OpenerDTRDisabled)
            {
                conflicts = conflicts.Append(new Conflict(
                    "Dalamud", ConflictType.Dalamud,
                    $"Opener DTR Disabled\n\nYou have the Opener DTR hidden in Dalamud settings, this will not show."))
                    .ToArray();
            }
        }

        return conflicts.Length > 0;
    }

    #endregion

    #region Combo Conflicts

    /// <summary>
    ///     List of the most popular conflicting plugins.
    /// </summary>
    /// <remarks>
    ///     The list is not case-sensitive.
    /// </remarks>
    private static readonly string[] ConflictingPluginsNames =
    [
        "XIVCombo",
        "XIVComboExpanded",
        "XIVComboExpandedest",
        "XIVComboVX",
        "XIVSlothCombo",
        "RotationSolver",
    ];

    /// <summary>
    ///     Searches for any enabled conflicting plugins.
    /// </summary>
    /// <param name="conflicts">
    ///     The output list of conflicting plugins.
    /// </param>
    /// <returns>
    ///     Whether there are any simple combo conflicts.
    /// </returns>
    private static bool TryGetSimpleComboConflicts(out Conflict[] conflicts)
    {
        conflicts = Svc.PluginInterface.InstalledPlugins
            .Where(x =>
                x.IsLoaded && // lighter check first
                ConflictingPluginsNames.Any(y => y.Equals(x.InternalName,
                    StringComparison.InvariantCultureIgnoreCase)))
            .Select(x => new Conflict(x.InternalName, ConflictType.Combo))
            .ToArray();

        return conflicts.Length > 0;
    }

    /// <summary>
    ///     Checks for nuanced conflicts, which are only conflicts under
    ///     certain conditions, and as such we actually need to check the settings
    ///     of such plugins.
    /// </summary>
    /// <param name="conflicts">
    ///     The output list of conflicting plugins.
    /// </param>
    /// <returns>
    ///     Whether there are any complex combo conflicts.
    /// </returns>
    private static bool TryGetComplexComboConflicts(out Conflict[] conflicts)
    {
        conflicts = [];

        if (ConflictingPluginsChecks.BossMod.Conflicted)
            conflicts = conflicts.Append(new Conflict(
                    "BossMod", ConflictType.Combo,
                    "Autorotation module is queueing actions"))
                .ToArray();
        if (ConflictingPluginsChecks.BossModReborn.Conflicted)
        {
            conflicts = conflicts.Append(new Conflict(
                    "BossModReborn", ConflictType.Combo,
                    "Autorotation module is queueing actions"))
                .ToArray();
        }

        return conflicts.Length > 0;
    }

    #endregion
}