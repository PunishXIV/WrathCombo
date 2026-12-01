#region

using Dalamud.Plugin.Services;
using ECommons.DalamudServices;
using ECommons.Logging;
using System;
using System.Linq;
using Dalamud.Game.Config;
using WrathCombo.API.Enum;
using WrathCombo.AutoRotation;
using WrathCombo.Combos.PvE;
using WrathCombo.Core;
using WrathCombo.CustomComboNS.Functions;
using WrathCombo.Extensions;
using WrathCombo.Services;
using WrathCombo.Services.IPC_Subscriber;
using WrathCombo.Window.Functions;
using EZ = ECommons.Throttlers.EzThrottler;
using TS = System.TimeSpan;

#endregion

namespace WrathCombo.Data.Conflicts;

public static class ConflictingPluginsChecks
{
    private static bool _cancelConflictChecks;
    
    /// <summary>
    ///     Runs every check now. The checks already run every frame, so this
    ///     is only for callers that want the results this instant.
    /// </summary>
    internal static readonly Action ForceRunChecks = () => RunChecks();

    /// <summary>Every frame: conflicts are picked up the moment they happen.</summary>
    private static void OnFrameworkUpdate(IFramework framework) => RunChecks();

    private static void RunChecks()
    {
        if (_cancelConflictChecks)
            return;

        try
        {
            BossMod.CheckForConflict();
            BossModReborn.CheckForConflict();
            Redirect.CheckForConflict();
            ReAction.CheckForConflict();
            ReActionEx.CheckForConflict();
            MOAction.CheckForConflict();
            Wrath.CheckForConflict();
            XIV.CheckForConflict();
            Dalamud.CheckForConflict();
        }
        catch
        {
            PluginLog.Warning(
                "[ConflictingPlugins] Check failed (async plugin?)");
        }
    }

    internal static BossModCheck BossMod { get; } = new();
    internal static BossModCheck BossModReborn { get; } = new(true);
    internal static RedirectCheck Redirect { get; } = new();
    internal static ReActionCheck ReAction { get; } = new();
    internal static ReActionCheck ReActionEx { get; } = new(true);
    internal static MOActionCheck MOAction { get; } = new();
    internal static WrathCheck Wrath { get; } = new();
    internal static XIVCheck XIV { get; } = new();
    internal static DalamudCheck Dalamud { get; } = new();

    public static void Begin()
    {
        Svc.Framework.Update += OnFrameworkUpdate;
    }

    public static void Dispose()
    {
        _cancelConflictChecks = true;
        Svc.Framework.Update -= OnFrameworkUpdate;
        BossMod.Dispose();
        BossModReborn.Dispose();
        Redirect.Dispose();
        ReAction.Dispose();
        ReActionEx.Dispose();
        MOAction.Dispose();
        XIV.Dispose();
        Dalamud.Dispose();
    }

    internal sealed class BossModCheck(bool reborn = false)
        : ConflictCheck(!reborn
            ? new BossModIPC("BossMod", new Version(7, 5, 7, 16))
            : new BossModIPC("BossModReborn", new Version(7, 2, 5, 90)))
    {
        private DateTime? _conflictRegistered;

        public bool TargetingSettingConflicted;
        public bool QueueSettingConflicted;
        public bool AutorotationConflicted;
        public bool RetargetingConflicted;
        public bool AiTargetingConflicted;

        protected override BossModIPC IPC => (BossModIPC)_ipc;

        public override void CheckForConflict(bool forceRefresh = false)
        {
            if (!ShouldCheck(enabledCheck: false))
                return;

            var isReborn = IPC.PluginName.Contains("Reborn");

            // Clear the conflict
            if (!IPC.IsEnabled || // disabled
                (_conflictRegistered is not null && // there is a conflict marked
                 IPC.LastModified() > _conflictRegistered)) // bm config changed
            {
                Conflicted = false;
                _conflictRegistered = null;
                return;
            }

            // Check for a targeting conflict
            TargetingSettingConflicted = IPC.IsAutoTargetingEnabled(isReborn) &&
                AutoRotationController.cfg.DPSRotationMode != DPSRotationMode.Manual;

            RetargetingConflicted = IPC.IsSmartTargetEnabled(isReborn);

            // Check for a queue conflict
            QueueSettingConflicted = isReborn ? IPC.IsUsingCustomQueuingReborn() : IPC.IsUsingCustomQueuing();

            AutorotationConflicted = IPC.IsUsingAutorotation(isReborn);

            AiTargetingConflicted = IPC.IsAITargetingEnabled(isReborn);

            // Check for a combo conflict: marked the first time it is seen
            // ReSharper disable once InvertIf
            if (isReborn ? IPC.HasAutomaticActionsQueuedReborn() : IPC.HasAutomaticActionsQueued())
            {
                _conflictRegistered = DateTime.Now;
                MarkConflict();
            }
        }
    }

    internal sealed class MOActionCheck() : ConflictCheck(new MOActionIPC())
    {
        public uint[] ConflictingActions = [];
        protected override MOActionIPC IPC => (MOActionIPC)_ipc;

        public override void CheckForConflict(bool forceRefresh = false)
        {
            if (!ShouldCheck())
                return;

            var moActionRetargeted = IPC.GetRetargetedActions().ToHashSet();

            var wrathRetargeted = PresetStorage.AllRetargetedActions.ToHashSet();
            if (moActionRetargeted.Overlaps(wrathRetargeted))
            {
                ConflictingActions =
                    moActionRetargeted.Intersect(wrathRetargeted).ToArray();
                MarkConflict();
            }
            else
            {
                ConflictingActions = [];
                Conflicted = false;
            }
        }
    }

    internal sealed class RedirectCheck() : ConflictCheck(new RedirectIPC())
    {
        /// <summary>
        ///     The meta actions and actual actions that conflict with Wrath.
        /// </summary>
        /// <remarks>
        ///     <b>Key <c>0</c></b> is Ground Targeting enabled meta action,<br />
        ///     <b>Key <c>1</c></b> is Beneficial Actions enabled meta action,<br />
        ///     <b>Key <c>2</c></b> is Hostile Actions enabled meta action,<br />
        ///     <b>Key <c>3</c>+</b> are all overlapping action retargets.
        /// </remarks>
        public uint[] ConflictingActions = [0, 0];

        public bool BunnyConflict;

        public bool PluginEnabled => IPC.IsEnabled;

        private DateTime _lastBunnyReload = DateTime.Now;

        protected override RedirectIPC IPC => (RedirectIPC)_ipc;

        public override void CheckForConflict(bool forceRefresh = false)
        {
            if (!IPC.IsEnabled)
            {
                BunnyConflict = false;
                _lastBunnyReload = DateTime.Now;
            }
            if (!ShouldCheck())
                return;

            ConflictingActions = [0, 0, 0];

            // Check if the user has bunny recently
            if (CustomComboFunctions.JustUsed(NIN.Rabbit, 45) &&
                DateTime.Now - _lastBunnyReload > TS.FromSeconds(30))
            {
                BunnyConflict = true;
            }
            else
                BunnyConflict = false;

            var conflictedThisCheck = false;
            var wrathRetargeted = PresetStorage.AllRetargetedActions.ToHashSet();

            // Check if all Ground Targeted Actions are redirected
            if (IPC.AreGroundTargetedActionsRedirected() &&
                wrathRetargeted.Any(x => x.IsGroundTargeted()))
            {
                ConflictingActions[0] = 1;
                MarkConflict();
                conflictedThisCheck = true;
            }

            // Check if all Beneficial Actions are redirected
            if (IPC.AreBeneficialActionsRedirected() &&
                wrathRetargeted.Any(x => x.IsFriendlyTargetable()))
            {
                ConflictingActions[1] = 1;
                MarkConflict();
                conflictedThisCheck = true;
            }
            
            // Check if all Hostile Actions are redirected
            if (IPC.AreHostileActionsRedirected() &&
                wrathRetargeted.Any(x => x.IsEnemyTargetable()))
            {
                ConflictingActions[2] = 1;
                MarkConflict();
                conflictedThisCheck = true;
            }

            // Check for individual Actions Retargeted
            var redirectRetargeted = IPC.GetRetargetedActions().ToHashSet();
            if (redirectRetargeted.Overlaps(wrathRetargeted))
            {
                var intersection = redirectRetargeted.Intersect(wrathRetargeted)
                    .ToArray();
                ConflictingActions =
                    ConflictingActions.Concat(intersection).ToArray();
                MarkConflict();
                conflictedThisCheck = true;
            }

            // Remove conflict if none were found this check
            // ReSharper disable once InvertIf
            if (!conflictedThisCheck && Conflicted)
                Conflicted = false;
        }
    }

    internal sealed class ReActionCheck(bool expanded = false)
        : ConflictCheck(!expanded
            ? new ReActionIPC("ReAction", new Version(1, 3, 4, 1))
            : new ReActionIPC("ReActionEx", new Version(1, 0, 0, 8)))
    {
        /// <summary>
        ///     The meta actions and actual actions that conflict with Wrath.
        /// </summary>
        /// <remarks>
        ///     <b>Key <c>0</c></b> is Auto Targeting enabled meta action,<br />
        ///     <b>Key <c>1</c></b> is All Actions enabled meta action,<br />
        ///     <b>Key <c>2</c></b> is Harmful Actions enabled meta action,<br />
        ///     <b>Key <c>3</c></b> is Beneficial Actions enabled meta action,<br />
        ///     <b>Key <c>4</c>+</b> are all overlapping action retargets.
        /// </remarks>
        public (uint Action, string stackName)[] ConflictingActions = [];

        protected override ReActionIPC IPC => (ReActionIPC)_ipc;

        public override void CheckForConflict(bool forceRefresh = false)
        {
            if (!ShouldCheck())
                return;

            ConflictingActions = [(0, "")];
            var conflictedThisCheck = false;
            var wrathRetargeted = PresetStorage.AllRetargetedActions.ToHashSet();
            // ReSharper disable once InlineOutVariableDeclaration
            string stackName;

            #region All Actions Retargeted

            if (IPC.AreAllActionsRetargeted(out stackName) &&
                wrathRetargeted.Count > 0)
            {
                ConflictingActions = ConflictingActions
                    .Concat([(1u, stackName)]).ToArray();
                MarkConflict();
                conflictedThisCheck = true;
            }
            else
                ConflictingActions = ConflictingActions.Concat([(0u, "")]).ToArray();

            #endregion

            #region All Harmful Actions Retargeted

            if (IPC.AreHarmfulActionsRetargeted(out stackName) &&
                wrathRetargeted.Any(x => x.IsEnemyTargetable()))
            {
                ConflictingActions = ConflictingActions
                    .Concat([(1u, stackName)]).ToArray();
                MarkConflict();
                conflictedThisCheck = true;
            }
            else
                ConflictingActions = ConflictingActions.Concat([(0u, "")]).ToArray();

            #endregion

            #region All Beneficial Actions Retargeted

            if (IPC.AreBeneficialActionsRetargeted(out stackName) &&
                wrathRetargeted.Any(x => x.IsFriendlyTargetable()))
            {
                ConflictingActions = ConflictingActions
                    .Concat([(1u, stackName)]).ToArray();
                MarkConflict();
                conflictedThisCheck = true;
            }
            else
                ConflictingActions = ConflictingActions.Concat([(0u, "")]).ToArray();

            #endregion

            #region Individual Retargeted Actions Overlap

            var reactionRetargeted = IPC.GetRetargetedActions();

            var intersection = reactionRetargeted
                .Where(x => wrathRetargeted.Contains(x.Action))
                .ToArray();

            if (intersection.Length > 0)
            {
                ConflictingActions =
                    ConflictingActions.Concat(intersection).ToArray();
                MarkConflict();
                conflictedThisCheck = true;
            }

            #endregion

            // Remove conflict if none were found this check
            // ReSharper disable once InvertIf
            if (!conflictedThisCheck && Conflicted)
                Conflicted = false;
        }
    }

    internal sealed class XIVCheck() : ConflictCheck()
    {
        protected override ReusableIPC IPC => null!;

        public bool GroundTargetingPlacementConflicted;
        public bool AutoFaceTargetConflicted;

        public override void CheckForConflict(bool forceRefresh = false)
        {
            if (!ShouldCheck())
                return;

            #region Ground Targeting Placement Conflict

            bool doublePressGroundActions;
            try
            {
                if (!Svc.GameConfig.TryGet(
                        UiConfigOption.GroundTargetActionExcuteType,
                        out doublePressGroundActions))
                    throw new AccessViolationException();
            }
            catch
            {
                PluginLog.Warning(
                    $"[ConflictingPlugins] [{Name}] " +
                    $"Could not access UIConfig.DoublePressGroundActions");
                doublePressGroundActions = false;
            }
            
            var wrathRetargeted = PresetStorage.AllRetargetedActions.ToHashSet();
            
            GroundTargetingPlacementConflicted =
                doublePressGroundActions &&
                wrathRetargeted.Any(x => x.IsGroundTargeted());

            #endregion

            #region Auto Face Target Conflict

            bool autoFaceEnabled;
            try
            {
                if (!Svc.GameConfig.TryGet(
                        UiControlOption.AutoFaceTargetOnAction,
                        out autoFaceEnabled))
                    throw new AccessViolationException();
            }
            catch
            {
                PluginLog.Warning(
                    $"[ConflictingPlugins] [{Name}] " +
                    $"Could not access UIControl.AutoFace");
                autoFaceEnabled = false;
            }
            
            AutoFaceTargetConflicted = !autoFaceEnabled;

            #endregion

            if (GroundTargetingPlacementConflicted || AutoFaceTargetConflicted)
                MarkConflict();
            else
                Conflicted = false;
        }
    }

    internal sealed class WrathCheck() : ConflictCheck(wrath: true)
    {
        protected override ReusableIPC IPC => null!;

        public bool ActionReplacingOffNoAutos;
        public bool ActionReplacingOffInPvP;

        public override void CheckForConflict(bool forceRefresh = false)
        {
            if (!ShouldCheck())
                return;

            #region Action Replacing Off with no Auto-Mode Combos

            var wrathNumberAutoModePresetsOnJob = Presets.GetJobAutorots
                .Count(x => x.Value);
            
            
            ActionReplacingOffNoAutos =
                !Service.Configuration.ActionChanging &&
                wrathNumberAutoModePresetsOnJob < 1 &&
                !ContentCheck.IsInPVPContent;

            #endregion

            #region Action Replacing Off in PvP with PvP Combos

            var filteredCombos = ActionReplacer.FilteredCombos ?? [];
            var wrathNumberPvPPresetsOnJob = filteredCombos
                .Count(x => x.Preset.Attributes() is not null &&
                            x.Preset.Attributes().IsPvP);
            
            
            ActionReplacingOffInPvP =
                !Service.Configuration.ActionChanging &&
                wrathNumberPvPPresetsOnJob > 0 &&
                ContentCheck.IsInPVPContent;

            #endregion

            if (ActionReplacingOffNoAutos || ActionReplacingOffInPvP)
                MarkConflict();
            else
                Conflicted = false;
        }
    }

    internal sealed class DalamudCheck() : ConflictCheck(dalamud: true)
    {
        protected override ReusableIPC IPC => null!;
        public bool OpenerDTRDisabled;

        public override void CheckForConflict(bool forceRefresh = false)
        {
            if (!ShouldCheck())
                return;

            OpenerDTRDisabled = P.OpenerDtr.UserHidden && Service.Configuration.ShowOpenerDtr;

            if (OpenerDTRDisabled)
                MarkConflict();
            else
                Conflicted = false;
        }
    }

    internal abstract class ConflictCheck : IDisposable
    {
        // ReSharper disable once InconsistentNaming
        protected readonly ReusableIPC _ipc;

        protected ConflictCheck(bool wrath = false, bool dalamud = false)
        {
            _ipc = wrath ? new WrathSettingsIPC() : dalamud ? new DalamudSettingsIPC() : new XIVSettingsIPC();
            PluginLog.Verbose(
                $"[ConflictingPlugins] [{Name}] Setup for Checking");
        }

        protected ConflictCheck(ReusableIPC ipc)
        {
            _ipc = ipc;
            if (_ipc.IsEnabled)
                PluginLog.Verbose(
                    $"[ConflictingPlugins] [{Name}] Setup for Checking " +
                    $"(v{ipc.InstalledVersion})");
        }

        // ReSharper disable once UnusedMemberInSuper.Global
        protected abstract ReusableIPC IPC { get; }

        public bool Conflicted { get; protected set; }

        protected string Name => _ipc.PluginName;

        /// <summary>The checked plugin's name (for the Debug tab).</summary>
        internal string CheckName => _ipc.PluginName;

        /// <summary>Whether the checked plugin is loaded (for the Debug tab).</summary>
        internal bool PluginLoaded => _ipc.IsEnabled;

        // ReSharper disable once MemberHidesStaticFromOuterClass
        public virtual void Dispose() => _ipc.Dispose();

        // ReSharper disable once UnusedMemberInSuper.Global
        public abstract void CheckForConflict(bool forceRefresh = false);

        /// <summary>
        ///     Whether <see cref="CheckForConflict" /> should run: always,
        ///     unless asked to check the plugin is enabled and it isn't (which
        ///     also clears its conflict). Checks run every frame, unthrottled.
        /// </summary>
        /// <param name="enabledCheck">
        ///     Whether to check if the plugin is enabled as well.
        /// </param>
        protected bool ShouldCheck(bool enabledCheck = true)
        {
            if (enabledCheck && !_ipc.IsEnabled)
            {
                Conflicted = false;
                return false;
            }

            return true;
        }

        /// <summary>
        ///     Marks the plugin as conflicted, and logs the event.
        /// </summary>
        protected void MarkConflict()
        {
            if (!Conflicted)
                PluginLog.Information($"[ConflictingPlugins] [{Name}] " +
                                      "Marked Conflict!");
            Conflicted = true;
        }

        private class WrathSettingsIPC() : ReusableIPC("Wrath", new Version(0, 0))
        {
        }

        private class XIVSettingsIPC() : ReusableIPC("XIV", new Version(0, 0))
        {
        }

        private class DalamudSettingsIPC() : ReusableIPC("Dalamud", new Version(0, 0))
        {
        }
    }
}