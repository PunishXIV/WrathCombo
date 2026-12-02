#region

using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Utility.Raii;
using ECommons.DalamudServices;
using ECommons.GameFunctions;
using ECommons.GameHelpers;
using FFXIVClientStructs.FFXIV.Client.Game;
using System;
using System.Linq;
using System.Numerics;
using WrathCombo.AutoRotation;
using WrathCombo.CustomComboNS;
using WrathCombo.Data;
using WrathCombo.Extensions;
using static WrathCombo.CustomComboNS.Functions.CustomComboFunctions;
using Monitor = WrathCombo.AutoRotation.AutoRotationMonitor;

#endregion

namespace WrathCombo.Window.Tabs;

/// <summary>
///     Debug tab panels for watching Auto-Rotation: whether it is running and
///     what is stopping it, what each Auto-Mode preset last decided, who it
///     would target or heal and why not the others, and what it actually used.
/// </summary>
internal static class DebugAutoRotation
{
    private const ImGuiTableFlags TableFlags =
        ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp;

    /// How old a recorded value can be before it is shown as stale.
    private const long StaleMs = 1000;

    internal static void Draw()
    {
        // Tells the controller someone is watching, so it records its decisions
        Monitor.MarkViewed();

        if (AutoRotationController.cfg is null)
        {
            ImGui.TextColored(Theme.Warning, "Auto-Rotation has not run yet this session.");
            return;
        }

        DrawStatus();
        DrawGateChecks();
        DrawPresetTraces();
        DrawActionLog();
        DrawDpsTargeting();
        DrawHealing();
    }

    #region Status

    private static unsafe void DrawStatus()
    {
        if (!ImGui.CollapsingHeader("Status", ImGuiTreeNodeFlags.DefaultOpen))
            return;

        var cfg = AutoRotationController.cfg!;
        using var _ = ImRaii.PushIndent();

        if (!cfg.Enabled)
            ImGui.TextColored(Theme.Danger, "Auto-Rotation is disabled");
        else
        {
            var stale = Environment.TickCount64 - Monitor.GateTick > StaleMs;
            ImGui.TextColored(
                stale ? Theme.TextFaint : Monitor.GateBlocked ? Theme.Warning : Theme.Success,
                $"{(Monitor.GateBlocked ? "Stopped" : "Running")}: {Monitor.Gate}  ({Age(Monitor.GateTick)})");
        }

        ImGui.Spacing();

        Debug.CustomStyleText("Runs per second:",
            $"{Monitor.RunsPerSecond} attempted, {Monitor.CompletedPerSecond} reached presets (throttle {cfg.Throttler} ms)");
        Debug.CustomStyleText("Job / Role:", $"{Player.Job} / {Player.Object?.Role}");
        Debug.CustomStyleText("DPS mode:", cfg.DPSRotationMode);
        Debug.CustomStyleText("Healer mode:", cfg.HealerRotationMode);
        Debug.CustomStyleText("Hard target:", Name(SimpleTarget.HardTarget));
        Debug.CustomStyleText("Override target:", Name(OverrideTarget));
        Debug.CustomStyleText("Locked ST / AoE:",
            $"{AutoRotationController.LockedST} / {AutoRotationController.LockedAoE}");
        Debug.CustomStyleText("Paused:", AutoRotationController.Paused);
        Debug.CustomStyleText("Wants ground target:", AutoRotationController.WouldLikeToGroundTarget);

        ImGui.Spacing();

        var queued = ActionManager.Instance()->QueuedActionId;
        Debug.CustomStyleText("Queued action:", queued == 0 ? "None" : $"{queued.ActionName()} ({queued})");
        Debug.CustomStyleText("Remaining GCD:", $"{RemainingGCD:F2}s");
        Debug.CustomStyleText("Animation lock:", $"{AnimationLock:F2}s");
        Debug.CustomStyleText("Queue window:", $"{cfg.QueueWindow:F2}s");
        Debug.CustomStyleText("Since last action:", $"{ActionWatching.TimeSinceLastAction.TotalSeconds:F1}s");
        Debug.CustomStyleText("Moving for:", $"{TimeMoving.TotalSeconds:F1}s");
    }

    #endregion

    #region Gate checks

    private static unsafe void DrawGateChecks()
    {
        if (!ImGui.CollapsingHeader("Gate Checks (live)"))
            return;

        var cfg = AutoRotationController.cfg!;
        using var _ = ImRaii.PushIndent();

        ImGui.TextWrapped("Everything that must pass before any preset is looked at, in the order it is checked.");

        using var table = ImRaii.Table("###autorotGates", 3, TableFlags);
        if (!table)
            return;

        ImGui.TableSetupColumn("Check", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("State", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Details");
        ImGui.TableHeadersRow();

        var player = Player.Available ? Player.Object : null;
        var queued = ActionManager.Instance()->QueuedActionId;

        Gate("Enabled", cfg.Enabled);
        Gate("Player available", player is not null);
        Gate("Player alive", player is { IsDead: false });
        Gate("Not occupied", !IsOccupied());
        Gate("Not mounted", !Player.Mounted);
        Gate("No action queued", queued == 0, queued == 0 ? "" : $"{queued.ActionName()} ({queued})");
        Gate("No raise invincibility", player is null || !player.HasRaiseInvincibility);
        Gate("Not paused", !AutoRotationController.Paused);

        if (player is null)
            return;

        var notInCombat = AutoRotationController.NotInCombat;
        if (cfg.InCombatOnly)
        {
            var bypass = notInCombat && AutoRotationController.CombatBypass;
            Gate("In combat", !notInCombat || bypass,
                $"Party in combat for {PartyEngageDuration().TotalSeconds:F1}s, delay {cfg.CombatDelay}s" +
                (bypass ? ", bypassed by a quest/FATE target" : "") +
                (notInCombat && cfg.BypassBuffs ? ", self-buffs still allowed" : ""));
        }
        else
            Gate("In combat", true, "Only in Combat is off");

        // The penalty check untargets and cancels casts when it trips, so it is
        // only reported from the controller's own run rather than re-run here
        if (cfg.DPSSettings.UnTargetAndDisableForPenalty)
            Gate("No action penalty", !Monitor.Gate.StartsWith("Player has an action penalty", StringComparison.Ordinal) ||
                                      Environment.TickCount64 - Monitor.GateTick > StaleMs,
                "As seen by the last run");
    }

    private static void Gate(string name, bool passed, string details = "")
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(name);
        ImGui.TableNextColumn();
        ImGui.TextColored(passed ? Theme.Success : Theme.Danger, passed ? "pass" : "BLOCKING");
        ImGui.TableNextColumn();
        ImGui.TextWrapped(details);
    }

    #endregion

    #region Preset traces

    private static void DrawPresetTraces()
    {
        if (!ImGui.CollapsingHeader("Auto-Mode Presets (last decision)"))
            return;

        using var _ = ImRaii.PushIndent();

        ImGui.TextWrapped("What each of this job's Auto-Mode presets did the last time it was evaluated. " +
                          "Heal presets are only evaluated while a heal is due, and the others only while it is not, " +
                          "so the idle group goes stale (greyed).");

        var presets = AutoRotationController._autoActions.Keys.OrderBy(x => (int)x).ToArray();
        if (presets.Length == 0)
        {
            ImGui.TextColored(Theme.Warning, "No presets are set to Auto-Mode on this job.");
            return;
        }

        // Capped so it stays readable in a wide window; long cells wrap instead of widening it
        var width = MathF.Min(ImGui.GetContentRegionAvail().X, Theme.Px(820));
        using var table = ImRaii.Table("###autorotPresets", 6, TableFlags, new Vector2(width, 0));
        if (!table)
            return;

        ImGui.TableSetupColumn("Preset", ImGuiTableColumnFlags.WidthStretch, 1.3f);
        ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthStretch, 1.1f);
        ImGui.TableSetupColumn("Target", ImGuiTableColumnFlags.WidthStretch, 0.8f);
        ImGui.TableSetupColumn("Outcome", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("Age", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableHeadersRow();

        foreach (var preset in presets)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextWrapped(preset.ToString());

            if (!Monitor.Presets.TryGetValue(preset, out var trace))
            {
                var auto = preset.Attributes().AutoAction;
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(TypeLabel(auto?.IsAoE == true, auto?.IsHeal == true));
                ImGui.TableNextColumn();
                ImGui.TableNextColumn();
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.TextFaint, "Not evaluated yet");
                ImGui.TableNextColumn();
                continue;
            }

            var stale = Environment.TickCount64 - trace.Tick > StaleMs;
            var color = stale ? Theme.TextFaint : trace.Used ? Theme.Success : Theme.Text;
            using var textColor = ImRaii.PushColor(ImGuiCol.Text, color);

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(TypeLabel(trace.IsAoE, trace.IsHeal));
            ImGui.TableNextColumn();
            ImGui.TextWrapped(trace.OutAction == 0
                ? trace.GameAction.ActionName()
                : $"{trace.GameAction.ActionName()} -> {trace.OutAction.ActionName()}");
            if (trace.OutAction != 0 && ImGui.IsItemHovered())
                ImGui.SetTooltip($"{trace.GameAction} -> {trace.OutAction}");
            ImGui.TableNextColumn();
            ImGui.TextWrapped(trace.Target ?? "");
            ImGui.TableNextColumn();
            ImGui.TextWrapped(trace.Outcome);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Age(trace.Tick));
        }
    }

    private static string TypeLabel(bool aoe, bool heal) =>
        (aoe ? "AoE" : "ST") + (heal ? " heal" : "");

    #endregion

    #region Action log

    private static void DrawActionLog()
    {
        if (!ImGui.CollapsingHeader($"Action Log ({Monitor.History.Count})###autorotActionLog"))
            return;

        using var _ = ImRaii.PushIndent();

        ImGui.TextWrapped("Every action Auto-Rotation asked the game to use, newest first. " +
                          "This records all the time, not only while this tab is open.");

        if (ImGui.Button("Clear###autorotLogClear"))
            Monitor.History.Clear();
        ImGui.SameLine();
        ImGui.Checkbox("Pause recording###autorotLogPause", ref Monitor.HistoryPaused);

        using var table = ImRaii.Table("###autorotLog", 6,
            TableFlags | ImGuiTableFlags.ScrollY, new Vector2(0, Theme.Px(260)));
        if (!table)
            return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Source", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Action");
        ImGui.TableSetupColumn("Target");
        ImGui.TableSetupColumn("Game", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Preset");
        ImGui.TableHeadersRow();

        for (var i = Monitor.History.Count - 1; i >= 0; i--)
        {
            var entry = Monitor.History[i];
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(entry.Time.ToString("HH:mm:ss.fff"));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(entry.Source);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{entry.Action.ActionName()} ({entry.Action})" +
                                  (entry.Count > 1 ? $" x{entry.Count}" : ""));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(entry.Target ?? "");
            ImGui.TableNextColumn();
            ImGui.TextColored(entry.Result ? Theme.Success : Theme.Danger, entry.Result ? "accepted" : "rejected");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(entry.Preset?.ToString() ?? "");
        }
    }

    #endregion

    #region DPS targeting

    private static void DrawDpsTargeting()
    {
        if (!ImGui.CollapsingHeader("DPS Targeting"))
            return;

        var cfg = AutoRotationController.cfg!;
        using var _ = ImRaii.PushIndent();

        if (!Player.Available)
            return;

        var selected = AutoRotationController.AutoRotationHelper.GetSingleTarget(cfg.DPSRotationMode);
        Debug.CustomStyleText($"Target for {cfg.DPSRotationMode}:", Name(selected));
        Debug.CustomStyleText("Max distance:", $"{cfg.DPSSettings.MaxDistance}y" +
                                               (cfg.DPSSettings.IgnoreRangeInBoss ? " (ignored in boss encounters)" : ""));

        // Every hostile nearby, valid or not, so a missing target can be explained
        var enemies = Svc.Objects.OfType<IBattleChara>()
            .Where(x => x.IsHostile() && GetTargetDistance(x) <= 60f)
            .Select(x => (Enemy: x, Reason: AutoRotationController.DPSTargeting.WhyNotATarget(x)))
            .OrderBy(x => x.Reason is not null)
            .ThenBy(x => GetTargetDistance(x.Enemy))
            .ToArray();

        if (enemies.Length == 0)
        {
            ImGui.TextColored(Theme.TextFaint, "No hostile enemies within 60y.");
            return;
        }

        using var table = ImRaii.Table("###autorotEnemies", 6, TableFlags);
        if (!table)
            return;

        ImGui.TableSetupColumn("Enemy");
        ImGui.TableSetupColumn("HP", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Pending HP", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Distance", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Priority", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Verdict");
        ImGui.TableHeadersRow();

        foreach (var (enemy, reason) in enemies)
        {
            var isSelected = selected?.GameObjectId == enemy.GameObjectId;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(isSelected ? Theme.Accent : Theme.Text, $"{Monitor.Label(enemy)}{(isSelected ? "  (selected)" : "")}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{GetTargetHPPercent(enemy, forceUsePending: false):F0}%");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{GetTargetHPPercent(enemy, forceUsePending: true):F0}%");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{GetTargetDistance(enemy):F1}y");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(AutoRotationController.DPSTargeting.IsCombatPriority(enemy) ? "yes" : "");
            ImGui.TableNextColumn();
            if (reason is null)
                ImGui.TextColored(Theme.Success, "Valid target");
            else
                ImGui.TextColored(Theme.Warning, reason);
        }
    }

    #endregion

    #region Healing

    private static void DrawHealing()
    {
        if (!ImGui.CollapsingHeader("Healing"))
            return;

        var cfg = AutoRotationController.cfg!;
        var settings = cfg.HealerSettings;
        using var _ = ImRaii.PushIndent();

        var heal = Monitor.Heal;
        if (Environment.TickCount64 - heal.Tick > StaleMs)
            ImGui.TextColored(Theme.TextFaint, "No recent run reached the healing decision.");
        else if (!heal.IsHealer)
            ImGui.TextColored(Theme.TextFaint, "Not on a healer, so healing is not evaluated.");
        else
        {
            Debug.CustomStyleText("Heal target:", heal.Target ?? "None");
            Debug.CustomStyleText("AoE heal wanted:", heal.AoEHeal);
            Debug.CustomStyleText("Needs heal:", heal.NeedsHeal);
            // The heal rotations are only run to answer this once a heal is due
            var healDue = heal.NeedsHeal && heal.WaitedSeconds >= settings.HealDelay;
            Debug.CustomStyleText("A heal action is ready:",
                healDue ? heal.HealActionReady : "Not checked until a heal is due");
            Debug.CustomStyleText("Heal delay:", $"waited {heal.WaitedSeconds:F1}s of {settings.HealDelay}s");
            Debug.CustomStyleText("Healing now:", heal.CanHeal, optionalColor: heal.CanHeal ? Theme.Success : null);
        }

        var throttle = AutoRotationController.HealThrottle - Environment.TickCount64;
        Debug.CustomStyleText("Heal throttle:", throttle > 0 ? $"{throttle} ms left" : "None");
        Debug.CustomStyleText("Thresholds:",
            $"ST {settings.SingleTargetHPP}%, with regen {settings.SingleTargetRegenHPP}%, " +
            $"with Excog {settings.SingleTargetExcogHPP}%, AoE {settings.AoETargetHPP}% " +
            $"on {settings.AoEHealTargetCount?.ToString() ?? "(off)"} members" +
            (settings.IncludeShields ? ", shields count as HP" : ""));
        Debug.CustomStyleText("Raidwide handling:",
            !settings.HandleRaidwides ? "Off"
            : $"{(AutoRotationController.AutorotRaidwiding ? "Raidwide incoming" : "Idle")}, " +
              $"{AutoRotationController.AutorotRaidwides} used" +
              (AutoRotationController.BlacklistedRaidwides.Count > 0
                  ? $", already used: {string.Join(", ", AutoRotationController.BlacklistedRaidwides.Select(x => x.ActionName()))}"
                  : ""));
        Debug.CustomStyleText("Tankbuster handling:",
            !settings.HandleTankbusters ? "Off" : AutoRotationController.TankbusterHandled ? "Handled" : "Idle");

        ImGui.Spacing();

        if (!Player.Available)
            return;

        using var table = ImRaii.Table("###autorotParty", 6, TableFlags);
        if (!table)
            return;

        ImGui.TableSetupColumn("Member");
        ImGui.TableSetupColumn("HP", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Checked HP", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Threshold", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Distance", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Verdict");
        ImGui.TableHeadersRow();

        foreach (var member in GetPartyMembers())
        {
            if (member.BattleChara is not { } chara)
                continue;

            var isTarget = AutoRotationController.AutorotHealTarget?.GameObjectId == chara.GameObjectId &&
                           Environment.TickCount64 - heal.Tick <= StaleMs && heal.Target is not null;
            var reason = AutoRotationController.HealerTargeting.WhyNotAHealTarget(chara);
            var checkedHp = GetTargetHPPercent(chara, settings.IncludeShields);

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(isTarget ? Theme.Accent : Theme.Text,
                $"{Monitor.Label(chara)}{(member.IsOutOfPartyNPC ? " (NPC)" : "")}{(isTarget ? "  (selected)" : "")}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{GetTargetHPPercent(chara, forceUsePending: false):F0}%");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{checkedHp:F0}%");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{AutoRotationController.HealerTargeting.SingleTargetThreshold(chara)}%");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{GetTargetDistance(chara):F1}y");
            ImGui.TableNextColumn();
            if (reason is null)
                ImGui.TextColored(Theme.Success, "Needs a single-target heal");
            else
                ImGui.TextColored(Theme.TextMuted,
                    reason + (checkedHp <= settings.AoETargetHPP && !chara.IsDead ? " (counts toward AoE heal)" : ""));
        }
    }

    #endregion

    #region Helpers

    private static string Name(IGameObject? obj) =>
        Monitor.Label(obj) ?? "None";

    /// Whole seconds only, so the text is not rewritten every frame.
    private static string Age(long tick)
    {
        if (tick == 0)
            return "never";

        var seconds = (Environment.TickCount64 - tick) / 1000;
        return seconds < 1 ? "now"
            : seconds < 60 ? $"{seconds}s ago"
            : $"{seconds / 60}m ago";
    }

    #endregion
}
