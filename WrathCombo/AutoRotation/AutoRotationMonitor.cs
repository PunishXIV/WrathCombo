#region

using Dalamud.Game.ClientState.Objects.Types;
using System;
using System.Collections.Generic;
using WrathCombo.Core;

#endregion

namespace WrathCombo.AutoRotation;

/// <summary>
///     Records what Auto-Rotation decided and why, for the Debug tab's
///     Auto-Rotation section.<br />
///     The action history is always kept (it is a handful of entries a second
///     at most); everything else is only recorded while the section is on screen.
/// </summary>
internal static class AutoRotationMonitor
{
    #region Viewing

    private static long _lastViewed = -10_000;

    /// Whether the Debug section was drawn recently, so traces are worth recording.
    public static bool Active => Environment.TickCount64 - _lastViewed < 1000;

    public static void MarkViewed() => _lastViewed = Environment.TickCount64;

    #endregion

    /// How a target is shown everywhere in the Debug section: its name and GameObjectId.
    public static string? Label(IGameObject? target) =>
        target is null ? null : $"{target.Name} ({target.GameObjectId})";

    #region Runs

    public const string Throttled = "Throttled";

    /// Where the last run (that got past the throttle) stopped, or that it completed.
    public static string Gate = "No run recorded yet";
    public static bool GateBlocked;
    public static long GateTick;

    /// Runs attempted / runs that got as far as processing presets, over the last second.
    public static int RunsPerSecond;
    public static int CompletedPerSecond;

    private static long _windowStart;
    private static int _windowRuns;
    private static int _windowCompleted;

    private static void Count(bool completed)
    {
        var now = Environment.TickCount64;
        if (now - _windowStart >= 1000)
        {
            RunsPerSecond = _windowRuns;
            CompletedPerSecond = _windowCompleted;
            _windowRuns = 0;
            _windowCompleted = 0;
            _windowStart = now;
        }

        _windowRuns++;
        if (completed)
            _windowCompleted++;
    }

    /// A run returned early for <paramref name="reason" />.
    public static void RunStopped(string reason)
    {
        if (!Active)
            return;

        Count(false);

        // Most frames stop at the throttle; that is not worth replacing the real reason with.
        if (ReferenceEquals(reason, Throttled))
            return;

        Gate = reason;
        GateBlocked = true;
        GateTick = Environment.TickCount64;
    }

    /// A run got all the way to processing the job's presets.
    public static void RunCompleted()
    {
        if (!Active)
            return;

        Count(true);
        Gate = "Processed Auto-Mode presets";
        GateBlocked = false;
        GateTick = Environment.TickCount64;
    }

    #endregion

    #region Healing decision

    public record struct HealDecision(
        bool IsHealer,
        string? Target,
        bool AoEHeal,
        bool NeedsHeal,
        bool HealActionReady,
        bool CanHeal,
        double WaitedSeconds,
        long Tick);

    public static HealDecision Heal;

    #endregion

    #region Preset traces

    public sealed class PresetTrace
    {
        public bool IsAoE;
        public bool IsHeal;
        public uint GameAction;
        public uint OutAction;
        public string? Target;
        public string Outcome = "";
        public bool Used;
        public long Tick;
    }

    /// The last outcome for each Auto-Mode preset that was evaluated.
    public static readonly Dictionary<Preset, PresetTrace> Presets = [];

    public static void Trace(Preset preset, PresetStorage.PresetData attributes, uint gameAction,
        uint outAction, IGameObject? target, string outcome, bool used = false)
    {
        if (!Active)
            return;

        if (!Presets.TryGetValue(preset, out var trace))
            Presets[preset] = trace = new PresetTrace();

        trace.IsAoE = attributes.AutoAction?.IsAoE == true;
        trace.IsHeal = attributes.AutoAction?.IsHeal == true;
        trace.GameAction = gameAction;
        trace.OutAction = outAction;
        trace.Target = Label(target);
        trace.Outcome = outcome;
        trace.Used = used;
        trace.Tick = Environment.TickCount64;
    }

    #endregion

    #region Action history

    public const int HistoryCapacity = 200;

    public sealed class UsedAction
    {
        public DateTime Time;
        public string Source = "";
        public Preset? Preset;
        public uint Action;
        public ulong TargetId;
        public string? Target;
        public bool Result;
        public int Count = 1;
    }

    /// Every action Auto-Rotation asked the game to use, oldest first.
    public static readonly List<UsedAction> History = [];

    public static bool HistoryPaused;

    /// <param name="source">Which part of Auto-Rotation used the action.</param>
    /// <param name="result">What the game's UseAction returned.</param>
    public static void Used(string source, uint action, IGameObject? target, bool result, Preset? preset = null)
    {
        if (HistoryPaused)
            return;

        var targetId = target?.GameObjectId ?? 0;

        // A rejected action is retried every run, so fold repeats into one entry
        if (History.Count > 0 && History[^1] is { } last &&
            last.Action == action && last.TargetId == targetId && last.Result == result &&
            last.Preset == preset && last.Source == source &&
            (DateTime.Now - last.Time).TotalSeconds < 2)
        {
            last.Count++;
            last.Time = DateTime.Now;
            return;
        }

        if (History.Count >= HistoryCapacity)
            History.RemoveAt(0);

        History.Add(new UsedAction
        {
            Time = DateTime.Now,
            Source = source,
            Preset = preset,
            Action = action,
            TargetId = targetId,
            Target = Label(target),
            Result = result,
        });
    }

    #endregion
}
