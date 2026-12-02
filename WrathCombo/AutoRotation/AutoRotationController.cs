#region

using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Statuses;
using ECommons.DalamudServices;
using ECommons.ExcelServices;
using ECommons.GameFunctions;
using ECommons.GameHelpers;
using ECommons.Logging;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using WrathCombo.API.Enum;
using WrathCombo.Combos.PvE;
using WrathCombo.Combos.PvE.Enums;
using WrathCombo.Core;
using WrathCombo.CustomComboNS;
using WrathCombo.CustomComboNS.Functions;
using WrathCombo.Data;
using WrathCombo.Extensions;
using WrathCombo.Native;
using WrathCombo.Services;
using WrathCombo.Services.IPC_Subscriber;
using WrathCombo.Window.Functions;
using static WrathCombo.CustomComboNS.Functions.CustomComboFunctions;
using static WrathCombo.CustomComboNS.Functions.Jobs;
using static WrathCombo.Data.ActionWatching;
using ActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;
using Content = ECommons.GameHelpers.Content;

#endregion

namespace WrathCombo.AutoRotation;

internal unsafe class AutoRotationController
{
    public static AutoRotationConfigIPCWrapper? cfg;

    public static long HealThrottle = 0;

    static bool _lockedST = false;
    static bool _lockedAoE = false;

    internal static DateTime? TimeToHeal;

    internal const float QueryRange = 30f;

    public static bool WouldLikeToGroundTarget;
    public static bool Paused;
    public static int UnpauseSeconds;

    public static IGameObject? AutorotHealTarget;
    public static bool AutorotRaidwiding;
    public static int AutorotRaidwides = 0;
    public static bool TankbusterHandled = false;

    internal static Dictionary<Preset, bool> _autoActions => Presets.GetJobAutorots;

    public AutoRotationController()
    {
        OnPartyCombatChanged += ResetError;
        Svc.Chat.ChatMessage += ScanForWarnings;
        OnStatusChanged += StatusChanged;
    }

    private void StatusChanged(uint statusId, bool onPlayer)
    {
        Svc.Log.Verbose($"[AutoRotStatusCheck] {((ushort)statusId).StatusName()} {(onPlayer ? "Gained" : "Lost")}");
    }

    private void ScanForWarnings(Dalamud.Game.Chat.IHandleableChatMessage message)
    {
        if (message.LogKind != Dalamud.Game.Text.XivChatType.SystemMessage)
            return;

        bool pauseWarningFound = false;
        bool raidwideWarningFound = false;
        switch (Content.TerritoryID)
        {
            default:
                break;
        }

        if (pauseWarningFound)
        {
            Paused = true;
            Svc.Framework.RunOnTick(() => Paused = false, TimeSpan.FromSeconds(UnpauseSeconds));
        }
    }

    /// <summary>
    ///     Toggles the auto-rotation setting.
    /// </summary>
    /// <param name="value">
    ///     Whether to enable or disable auto-rotation.
    /// </param>
    public static void ToggleAutoRotation(bool value)
    {
        Service.Configuration.RotationConfig.Enabled = value;
        Service.Configuration.Save();

        var stateControlled =
            P.UIHelper.AutoRotationStateControlled() is not null;

        Paused = false;

        if (!Service.Configuration.SuppressAutorotCommand)
            DuoLog.Information(
                "Auto-Rotation set to "
                + (Service.Configuration.RotationConfig.Enabled ? "ON" : "OFF")
                + (stateControlled ? " " + OptionControlledByIPC : "")
            );
    }

    public void Dispose()
    {
        OnPartyCombatChanged -= ResetError;
        Svc.Chat.ChatMessage -= ScanForWarnings;
        OnStatusChanged -= StatusChanged;
    }

    private void ResetError(bool state)
    {
        if (!state)
            Paused = false;
    }

    // BattleChara searches the object table on every read, so it is read once per member
    static bool CheckRezTarget(WrathPartyMember x) =>
        x.BattleChara is { } chara &&
        chara.IsDead &&
        chara.IsTargetable &&
        (cfg.HealerSettings.AutoRezOutOfParty || GetPartyMembers().Any(y => y.GameObjectId == chara.GameObjectId)) &&
        GetTargetDistance(chara) <= QueryRange &&
        !chara.HasRaiseStatus &&
        !chara.HasRaiseInvincibility &&
        TimeSpentDead(chara.GameObjectId).TotalSeconds > 2;

    public static bool LockedST
    {
        get => _lockedST;
        set
        {
            //if (_lockedST != value)
            //    Svc.Log.Debug($"Locked ST updated to {value}");

            _lockedST = value;
        }
    }
    public static bool LockedAoE
    {
        get => _lockedAoE;
        set
        {
            //if (_lockedAoE != value)
            //    Svc.Log.Debug($"Locked AoE updated to {value}");

            _lockedAoE = value;
        }
    }

    #region Per-frame cache

    // One run asks for the same targeting answers many times over (the gates, then
    // once or more per preset), and nothing they depend on changes within a frame.

    private static uint _cacheFrame = uint.MaxValue;
    private static bool? _combatBypass;
    private static bool? _notInCombat;
    private static List<IBattleChara>? _baseSelection;
    private static (DPSRotationMode Mode, IBattleChara? Target)? _dpsTarget;
    private static (HealerRotationMode Mode, IBattleChara? Target)? _healTarget;

    /// Drops everything cached on an earlier frame.
    private static void RefreshFrameCache()
    {
        var frame = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance()->FrameCounter;
        if (frame == _cacheFrame)
            return;

        _cacheFrame = frame;
        _combatBypass = null;
        _notInCombat = null;
        _baseSelection = null;
        _dpsTarget = null;
        _healTarget = null;
    }

    #endregion

    internal static bool CombatBypass
    {
        get
        {
            RefreshFrameCache();
            return _combatBypass ??= DPSTargeting.BaseSelection.Any(x => (cfg.BypassQuest && IsQuestMob(x)) || (cfg.BypassFATE && x.Struct()->FateId != 0 && InFATE()));
        }
    }

    internal static bool NotInCombat
    {
        get
        {
            RefreshFrameCache();
            return _notInCombat ??= !GetPartyMembers().Any(x => x.BattleChara is { } chara && chara.Struct()->InCombat && !x.IsOutOfPartyNPC) || PartyEngageDuration().TotalSeconds < cfg.CombatDelay;
        }
    }

    /// The first condition preventing this run, or null if it should go ahead.
    private static string? SkipReason()
    {
        if (!cfg.Enabled) return "Auto-Rotation is disabled";
        if (!Player.Available) return "Player is not available";
        if (Player.Object.IsDead) return "Player is dead";
        if (IsOccupied()) return "Player is occupied";
        if (Player.Mounted) return "Player is mounted";
        if (!EzThrottler.Throttle("Autorot", cfg.Throttler)) return AutoRotationMonitor.Throttled;
        if (ActionManager.Instance()->QueuedActionId > 0) return "An action is already queued";
        if (Player.Object.HasRaiseInvincibility) return "Player has raise invincibility";
        if (Paused) return "Auto-Rotation is paused";
        return null;
    }

    /// Uses an action outside of the preset pipeline, and records it for the Debug tab.
    private static bool UseLogged(string source, uint action, ulong? targetId = null)
    {
        var ret = targetId is { } id
            ? ActionManager.Instance()->UseAction(ActionType.Action, action, id)
            : ActionManager.Instance()->UseAction(ActionType.Action, action);
        AutoRotationMonitor.Used(source, action, targetId.GetObject(), ret);
        return ret;
    }

    internal static void Run()
    {
        cfg ??= new AutoRotationConfigIPCWrapper(Service.Configuration.RotationConfig);

        if (!cfg.Enabled)
            OverrideTarget = null;

        // Early exit for all conditions that should prevent autorotation
        if (SkipReason() is { } skipReason)
        {
            AutoRotationMonitor.RunStopped(skipReason);
            return;
        }

        uint _ = 0;

        // Pre-emptive HoT/Shield for healers
        if (cfg.HealerSettings.PreEmptiveHoT && Player.Job is Job.CNJ or Job.WHM or Job.AST)
            PreEmptiveHot();

        if (cfg.HealerSettings.PreEmptiveHoT && Player.Job is Job.SGE or Job.SCH)
            PreEmptiveShield();

        // Bypass buffs logic
        if (cfg.BypassBuffs && NotInCombat)
        {
            if (ProcessAutoActions(ref _, false, true))
                return;
        }

        // Only run in combat if required
        if (cfg.InCombatOnly && NotInCombat && !CombatBypass)
        {
            AutoRotationMonitor.RunStopped("Only in Combat is on and the party is not in combat (or the combat delay has not passed)");
            return;
        }

        // Check for Pyretic / Reasons to stop
        if (cfg.DPSSettings.UnTargetAndDisableForPenalty && PlayerHasActionPenalty(true))
        {
            AutoRotationMonitor.RunStopped("Player has an action penalty status (Pyretic, Acceleration Bomb, ...)");
            return;
        }

        // Healer logic
        bool isHealer = Player.Object?.Role is CombatRole.Healer ||
                        (Player.Job is Job.BLU && BLU.HasHealerMimicry);

        if (cfg.HealerSettings.HandleRaidwides)
        {
            if (isHealer && GroupDamageIncoming(out var multi))
            {
                AutorotRaidwiding = true;
                HandleRaidwide(multi);
            }
            else
            {
                if (AutorotRaidwides > 0)
                {
                    Svc.Log.Debug($"Used {AutorotRaidwides} raidwides {string.Join(", ", BlacklistedRaidwides.Select(x => x.ActionName()))}");
                    BlacklistedRaidwides.Clear();
                }
                AutorotRaidwides = 0;
                AutorotRaidwiding = false;
            }
        }

        if (cfg.HealerSettings.HandleTankbusters)
        {
            if (isHealer && TryGetTankBusterTarget(out var tbtarget))
            {
                HandleTankbuster(tbtarget.SafeGameObjectId);
            }
            else
                TankbusterHandled = false;
        }

        var healTarget = isHealer ? AutoRotationHelper.GetSingleTarget(cfg.HealerRotationMode) : null;

        bool aoeheal = isHealer
                       && HealerTargeting.CanAoEHeal()
                       && _autoActions.Any(x => x.Key.Attributes().AutoAction?.IsHeal == true && x.Key.Attributes().AutoAction?.IsAoE == true);

        bool needsHeal = ((healTarget != null
                           && _autoActions.Any(x => x.Key.Attributes().AutoAction?.IsHeal == true && x.Key.Attributes().AutoAction?.IsAoE != true))
                          || aoeheal)
                         && isHealer;

        if (needsHeal && TimeToHeal is null)
            TimeToHeal = DateTime.Now;
        else if (!needsHeal)
            TimeToHeal = null;

        bool healDue = TimeToHeal is not null
                       && (DateTime.Now - TimeToHeal.Value).TotalSeconds >= cfg.HealerSettings.HealDelay;

        // Check if any healing action is ready. This runs every heal rotation, so only once a heal is due
        bool actCheck = healDue && _autoActions.Any(x =>
        {
            var attr = x.Key.Attributes();
            return attr.AutoAction?.IsHeal == true && ActionReady(AutoRotationHelper.InvokeCombo(x.Key, attr, ref _));
        });

        bool canHeal = healDue && actCheck;

        if (AutoRotationMonitor.Active)
            AutoRotationMonitor.Heal = new(isHealer, AutoRotationMonitor.Label(healTarget), aoeheal, needsHeal, actCheck, canHeal,
                TimeToHeal is null ? 0 : (DateTime.Now - TimeToHeal.Value).TotalSeconds, Environment.TickCount64);

        // Healer cleanse/rez logic
        if (isHealer ||
            (Player.Job is Job.SMN or Job.RDM && cfg.HealerSettings.AutoRezDPSJobs) ||
            OccultCrescent.CanPhantomRaise() ||
            Variant.CanRaise())
        {
            if (ActionManager.Instance()->QueuedActionId == RoleActions.Healer.Esuna ||
                ActionManager.Instance()->QueuedActionId == BLU.Exuviation)
                ActionManager.Instance()->QueuedActionId = 0;

            if ((!needsHeal || GetPartyMembers().Any(x => x.BattleChara.HasCleansableDoom)) && WrathOpener.CurrentOpener?.CurrentState is not
                OpenerState.InOpener)
            {
                if (cfg.HealerSettings.AutoCleanse && isHealer)
                    CleanseParty();

                if (cfg.HealerSettings.AutoRez)
                    RezParty();
            }
        }

        // SGE Kardia logic
        if (Player.Job is Job.SGE && cfg.HealerSettings.ManageKardia)
            UpdateKardiaTarget();

        // Reset locks if no action for 3 seconds
        if (TimeSinceLastAction.TotalSeconds >= 3)
        {
            LockedAoE = false;
            LockedST = false;
        }

        ProcessAutoActions(ref _, canHeal, false);
        AutoRotationMonitor.RunCompleted();
    }

    public static IEnumerable<uint> TankbusterActions =
    [
        WHM.Aquaveil,
        WHM.DivineBenison,
        SCH.Protraction,
        SCH.Adloquium,
        SCH.Manifestation,
        AST.Spire,
        AST.Bole,
        AST.CelestialIntersection,
        AST.Exaltation,
        SGE.Taurochole,
        SGE.Eukrasia,
        SGE.EukrasianDiagnosis,
    ];

    private static void HandleTankbuster(ulong? safeGameObjectId)
    {
        if (safeGameObjectId == null)
            return;

        foreach (var spell in TankbusterActions)
        {
            if (TankbusterHandled)
                return;

            if (AbleToCast(spell, safeGameObjectId))
            {
                var act = spell;
                if (act == AST.Bole) act = AST.Play2;
                if (act == AST.Spire) act = AST.Play3;
                WouldLikeToGroundTarget = ActionSheet.TryGetValue(act, out var s) && s.TargetArea;
                UseLogged("Tankbuster", act is SGE.Eukrasia ? act.Retarget(SimpleTarget.Self) : act.Retarget(safeGameObjectId.GetObject()), safeGameObjectId!.Value);
                WouldLikeToGroundTarget = false;
                if (act != SGE.Eukrasia)
                    TankbusterHandled = true;
                return;
            }
        }
    }

    private static bool AbleToCast(uint spell, ulong? safeGameObjectId = null)
    {
        return ActionReady(spell) && (safeGameObjectId != null ? !JustUsedOn(spell, safeGameObjectId.GetObject(), 5) : !JustUsed(spell, 10)) && LocalPlayer.CastActionId != spell && (!IsMoving(true) || ActionManager.GetAdjustedCastTime(ActionType.Action, spell) == 0);
    }

    public static IEnumerable<(uint Action, bool MultiHitOnly)> RaidwideActions =
    [
        (WHM.LiturgyOfTheBell.Retarget(SimpleTarget.Self), true),
        (WHM.PlenaryIndulgence, false),
        (WHM.Temperance, false),
        (WHM.DivineCaress, false),
        (WHM.Asylum.Retarget(SimpleTarget.Self), false),
        (WHM.Medica2, false),
        (WHM.Medica3, false),
        (SCH.Expedient, false),
        (SCH.Seraphism, false),
        (SCH.Succor, false),
        (SCH.Accession, false),
        (SCH.Concitation, false),
        (AST.CollectiveUnconscious, false),
        (AST.SunSign, false),
        (AST.CelestialOpposition, false),
        (AST.AspectedHelios, false),
        (AST.HeliosConjuction, false),
        (SGE.Panhaima, true),
        (SGE.Kerachole, false),
        (SGE.Physis, false),
        (SGE.Physis2, false),
        (SGE.Holos, false),
        (SGE.Eukrasia, false),
        (SGE.EukrasianPrognosis, false),
        (SGE.EukrasianPrognosis2, false),
    ];

    public static List<uint> BlacklistedRaidwides = [];
    private static void HandleRaidwide(bool multihit)
    {
        foreach (var (spell, multihitter) in RaidwideActions)
        {
            int numberOfCasts = GetPartyAvgHPPercent() switch
            {
                <= 30 => 3,
                <= 60 => 2,
                _ => 1
            };

            if (AutorotRaidwides >= numberOfCasts)
                return;

            if (!multihit && multihitter)
                continue;

            if (BlacklistedRaidwides.Contains(spell))
                continue;

            if (AbleToCast(spell))
            {
                WouldLikeToGroundTarget = ActionSheet.TryGetValue(spell, out var s) && s.TargetArea;
                UseLogged("Raidwide", spell);
                WouldLikeToGroundTarget = false;
                return;
            }
        }
    }

    private static bool BluAutoActionAllowed(PresetStorage.PresetData data)
    {
        if (Player.Job is not Job.BLU)
            return true;

        if (data.IsBlueTank)
            return BLU.HasTankMimicry;

        if (data.IsBlueDPS)
            return !BLU.HasTankMimicry;

        if (data.IsBlueHealer)
            return BLU.HasHealerMimicry;

        return true;
    }

    private static Dictionary<Preset, bool>? _orderedAutoActionsSource;
    private static (Preset Preset, PresetStorage.PresetData Attributes)[] _orderedAutoActions = [];

    /// The job's usable Auto-Mode presets with their attributes, AoE first.
    /// Only rebuilt when the job's preset list is.
    private static (Preset Preset, PresetStorage.PresetData Attributes)[] OrderedAutoActions
    {
        get
        {
            var source = _autoActions;
            if (!ReferenceEquals(source, _orderedAutoActionsSource))
            {
                _orderedAutoActions = source
                    .Select(x => (Preset: x.Key, Attributes: x.Key.Attributes()))
                    .Where(x => x.Attributes is { AutoAction: not null, ReplaceSkill: not null })
                    .OrderByDescending(x => x.Attributes!.AutoAction!.IsAoE)
                    .Select(x => (x.Preset, x.Attributes!))
                    .ToArray();
                _orderedAutoActionsSource = source;
            }

            return _orderedAutoActions;
        }
    }

    private static bool ProcessAutoActions(ref uint _, bool canHeal, bool stOnly)
    {
        foreach (var entry in OrderedAutoActions)
        {
            var attributes = entry.Attributes;
            var action = attributes.AutoAction!;

            if (action.IsHeal != canHeal || (stOnly && action.IsAoE) || !BluAutoActionAllowed(attributes))
                continue;

            uint gameAct = attributes.ReplaceSkill!.ActionIDs.First();

            // Skip if locked
            if ((action.IsAoE && LockedST) || (!action.IsAoE && LockedAoE))
            {
                AutoRotationMonitor.Trace(entry.Preset, attributes, gameAct, 0, null,
                    action.IsAoE ? "Skipped: locked to single target" : "Skipped: locked to AoE");
                continue;
            }

            var status = ActionManager.Instance()->GetActionStatus(ActionType.Action, gameAct, checkCastingActive: false, checkRecastActive: false);

            if (!ActionLearned(gameAct) || status == 581)
            {
                AutoRotationMonitor.Trace(entry.Preset, attributes, gameAct, 0, null,
                    status == 581 ? "Skipped: replaced action is unusable here (status 581)" : "Skipped: replaced action is not learned");
                continue;
            }

            if (action.IsHeal)
            {
                AutomateHealing(entry.Preset, attributes, gameAct);
                continue;
            }

            // Tank logic
            if (Player.Object?.GetRole() is CombatRole.Tank ||
                (Player.Job is Job.BLU && BLU.HasTankMimicry))
            {
                AutomateTanking(entry.Preset, attributes, gameAct);
                continue;
            }

            // DPS logic
            if (!action.IsHeal && AutomateDPS(entry.Preset, attributes, gameAct))
                return false;
        }

        return false;
    }

    private static void PreEmptiveHot()
    {
        if (PartyInCombat() || SimpleTarget.FocusTarget is null || (InDuty() && !Svc.DutyState.IsDutyStarted))
            return;

        ushort regenBuff = Player.Job switch
        {
            Job.AST => AST.Buffs.AspectedBenefic,
            Job.CNJ or Job.WHM => WHM.Buffs.Regen,
            _ => 0
        };

        uint regenSpell = Player.Job switch
        {
            Job.AST => AST.AspectedBenefic,
            Job.CNJ or Job.WHM => WHM.Regen,
            _ => 0
        };

        if (regenSpell != 0 && !JustUsed(regenSpell, 4) && SimpleTarget.FocusTarget != null && (!SimpleTarget.FocusTarget.HasStatus(regenBuff, out IStatus? regen) || regen?.RemainingTime <= 5f))
        {
            var query = Svc.Objects.GetBattleCharas().Where(x => !x.IsDead && x.IsTargetable && x.IsHostile());
            if (!query.Any())
                return;

            if (query.Min(x => GetTargetDistance(x, SimpleTarget.FocusTarget)) <= QueryRange)
            {
                var spell = ActionManager.Instance()->GetAdjustedActionId(regenSpell).Retarget(SimpleTarget.FocusTarget);

                if (SimpleTarget.FocusTarget.IsDead)
                    return;

                if (!ActionReady(spell))
                    return;

                if (Player.Object is not null && ActionManager.CanUseActionOnTarget(spell, SimpleTarget.FocusTarget.GameObject()) && !OutOfRange(spell, Player.Object, SimpleTarget.FocusTarget) && ActionManager.Instance()->GetActionStatus(ActionType.Action, spell) == 0)
                {
                    UseLogged("Pre-emptive HoT", regenSpell, SimpleTarget.FocusTarget.GameObjectId);
                    return;
                }
            }
        }
    }

    private static void PreEmptiveShield()
    {
        if (PartyInCombat() || SimpleTarget.FocusTarget is null || (InDuty() && !Svc.DutyState.IsDutyStarted))
            return;

        ushort shieldBuff = Player.Job switch
        {
            Job.SGE => SGE.Buffs.EukrasianDiagnosis,
            Job.SCH => SCH.Buffs.Galvanize,
            _ => 0
        };

        uint shieldSpell = Player.Job switch
        {
            Job.SGE => SGE.EukrasianDiagnosis,
            Job.SCH => SCH.Adloquium,
            _ => 0
        };

        uint prepSpell = Player.Job switch
        {
            Job.SGE => SGE.Eukrasia,
            _ => 0
        };

        if (shieldSpell != 0 && !JustUsed(shieldSpell, 4) && SimpleTarget.FocusTarget != null && (!SimpleTarget.FocusTarget.HasStatus(shieldBuff, out IStatus? shield) || shield?.RemainingTime <= 1f))
        {
            if (prepSpell != 0 && !JustUsed(prepSpell, 4) && !LocalPlayer.HasStatus(SGE.Buffs.Eukrasia))
            {
                var spell = ActionManager.Instance()->GetAdjustedActionId(prepSpell).Retarget(SimpleTarget.FocusTarget);

                if (!ActionReady(prepSpell))
                    return;

                if (ActionManager.Instance()->GetActionStatus(ActionType.Action, spell) == 0)
                {
                    UseLogged("Pre-emptive Shield", prepSpell);
                    return;
                }
            }

            var query = Svc.Objects.GetBattleCharas().Where(x => !x.IsDead && x.IsTargetable && x.IsHostile());
            if (!query.Any())
                return;

            if (query.Min(x => GetTargetDistance(x, SimpleTarget.FocusTarget)) <= QueryRange)
            {
                var spell = ActionManager.Instance()->GetAdjustedActionId(shieldSpell).Retarget(SimpleTarget.FocusTarget);

                if (SimpleTarget.FocusTarget.IsDead)
                    return;

                if (!ActionReady(spell) ||
                    ActionManager.GetAdjustedCastTime(ActionType.Action, spell) > 0 && TimeStoodStill < TimeSpan.FromSeconds(1))
                    return;

                if (Player.Object is not null && ActionManager.CanUseActionOnTarget(spell, SimpleTarget.FocusTarget.GameObject()) && !OutOfRange(spell, Player.Object, SimpleTarget.FocusTarget) && ActionManager.Instance()->GetActionStatus(ActionType.Action, spell) == 0)
                {
                    UseLogged("Pre-emptive Shield", spell, SimpleTarget.FocusTarget.GameObjectId);
                    return;
                }
            }
        }
    }

    // Note: Similar to Kardia, because this has its own set of rules but regarding timings I'm not sure if I want to wire this up to retargeting
    private static void RezParty()
    {
        uint resSpell = 0;

        if (OccultCrescent.IsEnabledAndUsable(Preset.Phantom_Chemist_Revive, OccultCrescent.Revive))
        {
            resSpell = OccultCrescent.Revive;
        }
        else if (OccultCrescent.IsEnabledAndUsable(Preset.Phantom_WhiteMage_OccultRaise, OccultCrescent.OccultRaise))
        {
            resSpell = OccultCrescent.OccultRaise;
        }
        else if (Variant.CanRaise())
        {
            resSpell = Variant.Raise;
        }
        else
        {
            resSpell = Player.Job switch
            {
                Job.CNJ or Job.WHM => WHM.Raise,
                Job.SCH or Job.SMN => SCH.Resurrection,
                Job.AST => AST.Ascend,
                Job.SGE => SGE.Egeiro,
                Job.RDM => RDM.Verraise,
                Job.BLU => IsSpellActive(BLU.AngelWhisper) ? BLU.AngelWhisper : 0,
                _ => 0,
            };
        }

        if (resSpell == 0)
            return;

        IEnumerable<WrathPartyMember> deadPeople = DeadPeople.Where(x => x.BattleChara.CanUseOn(resSpell));

        if (cfg.HealerSettings.AutoRezDPSJobsHealersOnly && (resSpell is RDM.Verraise || (Player.Job is Job.SMN && resSpell is SCH.Resurrection)))
        {
            deadPeople = deadPeople.Where(x => x.GetRole() is CombatRole.Healer || x.RealJob?.GetJob() is Job.SMN or Job.RDM);
        }

        if (ActionManager.Instance()->QueuedActionId == resSpell)
            ActionManager.Instance()->QueuedActionId = 0;

        if (Player.Object.CurrentMp >= GetResourceCost(resSpell) && ActionReady(resSpell))
        {
            var timeSinceLastRez = TimeSinceLastSuccessfulCast(resSpell);
            if ((timeSinceLastRez != -1f && timeSinceLastRez < 4f) || Player.Object.IsCasting())
                return;

            if (deadPeople.Where(CheckRezTarget).FindFirst(x => x is not null, out var member))
            {
                if (resSpell == OccultCrescent.Revive || resSpell == OccultCrescent.OccultRaise)
                {
                    UseLogged("Raise", resSpell, member.BattleChara.GameObjectId);
                    return;
                }

                if (resSpell is Variant.Raise)
                {
                    //Try to Swiftcast if Magic DPS
                    if (GetRoleFromJob(Player.Job) is JobRole.MagicalDPS)
                    {
                        if (ActionReady(RoleActions.Magic.Swiftcast) && !LocalPlayer.HasStatus(RDM.Buffs.Dualcast))
                        {
                            if (ActionManager.Instance()->GetActionStatus(ActionType.Action, RoleActions.Magic.Swiftcast) == 0)
                            {
                                UseLogged("Raise", RoleActions.Magic.Swiftcast);
                                return;
                            }
                        }
                    }

                    if (LocalPlayer.HasStatus(RoleActions.Magic.Buffs.Swiftcast) || LocalPlayer.HasStatus(RDM.Buffs.Dualcast) || !IsMoving())
                    {
                        UseLogged("Raise", resSpell, member.BattleChara.GameObjectId);
                        return;
                    }
                }

                if (Player.Job is Job.RDM)
                {
                    if (ActionReady(RoleActions.Magic.Swiftcast) && !LocalPlayer.HasStatus(RDM.Buffs.Dualcast))
                    {
                        UseLogged("Raise", RoleActions.Magic.Swiftcast);
                        return;
                    }

                    if (ActionManager.GetAdjustedCastTime(ActionType.Action, resSpell) == 0)
                    {
                        UseLogged("Raise", resSpell, member.BattleChara.GameObjectId);
                    }

                }
                else
                {
                    if (ActionReady(RoleActions.Magic.Swiftcast))
                    {
                        if (ActionManager.Instance()->GetActionStatus(ActionType.Action, RoleActions.Magic.Swiftcast) == 0)
                        {
                            UseLogged("Raise", RoleActions.Magic.Swiftcast);
                            return;
                        }
                    }

                    if (!IsMoving() || LocalPlayer.HasStatus(RoleActions.Magic.Buffs.Swiftcast))
                    {

                        if ((cfg is not null) && ((cfg.HealerSettings.AutoRezRequireSwift && ActionManager.GetAdjustedCastTime(ActionType.Action, resSpell) == 0) || !cfg.HealerSettings.AutoRezRequireSwift))
                        {
                            UseLogged("Raise", resSpell, member.BattleChara.GameObjectId);
                        }
                    }
                }
            }
        }
    }

    private static void CleanseParty()
    {
        if (Player.Object is not { } || !EzThrottler.Throttle("CleanseThrottle", 50)) return;

        uint cleanseSpell = Player.Job is Job.BLU ? BLU.Exuviation : RoleActions.Healer.Esuna;
        if (Player.Job is Job.BLU && !IsSpellActive(BLU.Exuviation))
            return;

        if (SimpleTarget.Stack.AllyToEsuna is IBattleChara memberBC)
        {
            var res = ActionManager.GetActionInRangeOrLoS(cleanseSpell, Player.GameObject, memberBC.GameObject());
            if (res is 0 or 565)
            {
                Svc.Log.Debug($"Cleansing {memberBC.Name}");
                UseLogged("Cleanse", cleanseSpell.Retarget(memberBC), memberBC.GameObjectId);
            }
        }
    }

    // Note: Not entirely sure what to do when the Kardia standalone retargeting is on since it doesn't follow this ruleset so this will be untouched for now but
    // it is known if it acts funny with the standalone retarget then that's what causes it.
    private static void UpdateKardiaTarget()
    {
        if (!ActionLearned(SGE.Kardia)) return;
        if (CombatEngageDuration().TotalSeconds < 3) return;

        var tanksOnly = cfg.HealerSettings.KardiaTanksOnly;

        // BattleChara searches the object table on every read, so it is read once per member
        var members = GetPartyMembers()
            .Select(x => x.BattleChara)
            .Where(x => x is not null && !x.IsDead)
            .OrderByDescending(x => x!.GetRole() is CombatRole.Tank);

        foreach (var chara in members)
        {
            if (tanksOnly && chara!.GetRole() is not CombatRole.Tank &&
                !chara.HasStatus(3615, true)) continue; // Duty Support Gosetsu Tank Stance

            var enemiesTargeting = Svc.Objects.GetBattleCharas().Count(x => x.IsTargetable && x.IsHostile() && x.TargetObjectId == chara!.GameObjectId);
            if (enemiesTargeting > 0 && !chara!.HasStatus(SGE.Buffs.Kardion))
            {
                UseLogged("Kardia", SGE.Kardia.Retarget(chara), chara.GameObjectId);
                return;
            }
        }

    }

    private static bool AutomateDPS(Preset preset, PresetStorage.PresetData attributes, uint gameAct)
    {
        var mode = cfg.DPSRotationMode;
        if (attributes.AutoAction!.IsAoE)
        {
            return AutoRotationHelper.ExecuteAoE(mode, preset, attributes, gameAct);
        }
        else
        {
            return AutoRotationHelper.ExecuteST(mode, preset, attributes, gameAct);
        }
    }

    private static bool AutomateTanking(Preset preset, PresetStorage.PresetData attributes, uint gameAct)
    {
        var mode = cfg.DPSRotationMode;
        if (attributes.AutoAction!.IsAoE)
        {
            return AutoRotationHelper.ExecuteAoE(mode, preset, attributes, gameAct);
        }
        else
        {
            return AutoRotationHelper.ExecuteST(mode, preset, attributes, gameAct);
        }
    }

    private static bool AutomateHealing(Preset preset, PresetStorage.PresetData attributes, uint gameAct)
    {
        var mode = cfg.HealerRotationMode;
        if (Player.Object?.IsCasting() is true)
        {
            AutoRotationMonitor.Trace(preset, attributes, gameAct, 0, null, "Waiting: player is casting");
            return false;
        }
        if (Environment.TickCount64 < HealThrottle)
        {
            AutoRotationMonitor.Trace(preset, attributes, gameAct, 0, null, "Waiting: heal throttle");
            return false;
        }

        if (attributes.AutoAction!.IsAoE)
        {
            var ret = AutoRotationHelper.ExecuteAoE(mode, preset, attributes, gameAct);
            return ret;
        }
        else
        {
            var ret = AutoRotationHelper.ExecuteST(mode, preset, attributes, gameAct);
            return ret;
        }
    }

    public static class AutoRotationHelper
    {
        public static IBattleChara? GetSingleTarget(Enum rotationMode)
        {
            RefreshFrameCache();

            if (rotationMode is DPSRotationMode dpsmode)
            {
                if (_dpsTarget is { } cachedDps && cachedDps.Mode == dpsmode)
                    return cachedDps.Target;

                if (Player.Object?.Role is CombatRole.Tank ||
                    (Player.Job is Job.BLU && BLU.HasTankMimicry))
                {
                    IBattleChara? target = dpsmode switch
                    {
                        DPSRotationMode.Manual => SimpleTarget.HardTarget,
                        DPSRotationMode.Highest_Max => TankTargeting.GetHighestMaxTarget(),
                        DPSRotationMode.Lowest_Max => TankTargeting.GetLowestMaxTarget(),
                        DPSRotationMode.Highest_Current => TankTargeting.GetHighestCurrentTarget(),
                        DPSRotationMode.Lowest_Current => TankTargeting.GetLowestCurrentTarget(),
                        DPSRotationMode.Tank_Target => SimpleTarget.HardTarget,
                        DPSRotationMode.Nearest => DPSTargeting.GetNearestTarget(),
                        DPSRotationMode.Furthest => DPSTargeting.GetFurthestTarget(),
                        _ => SimpleTarget.HardTarget,
                    };

                    // The hard target can be changed mid-run, so only the searched-for targets are kept
                    if (IsSearchedMode(dpsmode) && dpsmode is not DPSRotationMode.Tank_Target)
                        _dpsTarget = (dpsmode, target);
                    return target;
                }
                else
                {
                    IBattleChara? target = dpsmode switch
                    {
                        DPSRotationMode.Manual => SimpleTarget.HardTarget,
                        DPSRotationMode.Highest_Max => DPSTargeting.GetHighestMaxTarget(),
                        DPSRotationMode.Lowest_Max => DPSTargeting.GetLowestMaxTarget(),
                        DPSRotationMode.Highest_Current => DPSTargeting.GetHighestCurrentTarget(),
                        DPSRotationMode.Lowest_Current => DPSTargeting.GetLowestCurrentTarget(),
                        DPSRotationMode.Tank_Target => DPSTargeting.GetTankTarget(),
                        DPSRotationMode.Nearest => DPSTargeting.GetNearestTarget(),
                        DPSRotationMode.Furthest => DPSTargeting.GetFurthestTarget(),
                        _ => SimpleTarget.HardTarget,
                    };

                    if (IsSearchedMode(dpsmode))
                        _dpsTarget = (dpsmode, target);
                    return target;
                }
            }
            if (rotationMode is HealerRotationMode healermode)
            {
                if (Player.Object?.Role != CombatRole.Healer &&
                    !(Player.Job is Job.BLU && BLU.HasHealerMimicry)) return null;

                if (_healTarget is { } cachedHeal && cachedHeal.Mode == healermode)
                {
                    AutorotHealTarget = cachedHeal.Target;
                    return cachedHeal.Target;
                }

                IBattleChara? target = healermode switch
                {
                    HealerRotationMode.Manual => HealerTargeting.ManualTarget(),
                    HealerRotationMode.Highest_Current => HealerTargeting.GetHighestCurrent(),
                    HealerRotationMode.Lowest_Current => HealerTargeting.GetLowestCurrent(),
                    _ => HealerTargeting.ManualTarget(),
                };

                if (healermode is HealerRotationMode.Highest_Current or HealerRotationMode.Lowest_Current)
                    _healTarget = (healermode, target);
                AutorotHealTarget = target;
                return target;
            }

            return null;
        }

        /// Modes that search the enemy list for a target, rather than reading the hard target.
        private static bool IsSearchedMode(DPSRotationMode mode) =>
            mode is DPSRotationMode.Highest_Max or DPSRotationMode.Lowest_Max
                or DPSRotationMode.Highest_Current or DPSRotationMode.Lowest_Current
                or DPSRotationMode.Tank_Target or DPSRotationMode.Nearest or DPSRotationMode.Furthest;

        /// Whether the number of enemies an AoE hits changes with who it is aimed at.
        /// It does not for AoEs centred on the player, so there is no best target to search for.
        private static bool AoEHitsDependOnTarget(uint action) =>
            ActionSheet.TryGetValue(action, out var sheet) &&
            (sheet.CastType is 3 or 4 || (sheet.CastType == 2 && !sheet.CanTargetSelf));

        public static bool ExecuteAoE(Enum mode, Preset preset, PresetStorage.PresetData attributes, uint gameAct)
        {
            if (LocalPlayer is not { } player)
                return false;

            if (ActionManager.Instance()->QueuedActionId != 0)
                return Stop(true, "Waiting: an action is already queued");

            // Records why this preset did (not) act, for the Debug tab
            bool Stop(bool result, string outcome, uint outAction = 0, IGameObject? on = null)
            {
                AutoRotationMonitor.Trace(preset, attributes, gameAct, outAction, on, outcome);
                return result;
            }

            var manualTarget = SimpleTarget.HardTarget;
            var hooked = OriginalHook(gameAct);
            var dpsSettings = cfg.DPSSettings;

            // Determine target according to rotation mode and AoE settings
            var useAutoTarget = cfg.DPSRotationMode != DPSRotationMode.Manual || (dpsSettings.AoEIgnoreManual && (!dpsSettings.AoEOnlyWhenTargeting || manualTarget is not null));

            IBattleChara? target;
            if (!useAutoTarget)
                target = manualTarget;
            // A heal only needs to know an enemy exists, and an AoE centred on the player hits
            // the same number whoever it is aimed at, so the first is what the search would return
            else if (attributes.AutoAction!.IsHeal || !AoEHitsDependOnTarget(hooked))
                target = DPSTargeting.BaseSelection.FirstOrDefault();
            else
                target = DPSTargeting.BaseSelection.MaxBy(x => NumberOfEnemiesInRange(hooked, x, true));

            if ((target is not IBattleChara t || (!t.IsHostile() && !t.IsFriendly())) && cfg.PauseWhenNoTarget)
                return Stop(true, "Paused: no target (Pause When No Target)");

            if (attributes.AutoAction!.IsHeal)
            {
                LockedAoE = false;
                LockedST = false;

                uint outAct = OriginalHook(InvokeCombo(preset, attributes, ref gameAct, Player.Object));
                if (!ActionReady(outAct))
                    return Stop(false, "Action not ready", outAct, player);

                var canQueue = outAct.ActionAttackType() is { } type && (type is ActionAttackType.Ability || type is not ActionAttackType.Ability && RemainingGCD <= cfg.QueueWindow);
                if (!canQueue)
                    return Stop(false, "Waiting: outside the queue window", outAct, player);

                if (HealerTargeting.CanAoEHeal(outAct))
                {
                    var castTime = ActionManager.GetAdjustedCastTime(ActionType.Action, outAct);
                    bool orbwalking = cfg.OrbwalkerIntegration && OrbwalkerIPC.CanOrbwalk;
                    if (TimeMoving.TotalMilliseconds > 0 && castTime > 0 && !orbwalking)
                        return Stop(false, "Waiting: moving and the action has a cast time", outAct, player);

                    var targetId = player.GameObjectId;
                    var changed = CheckForChangedTarget(gameAct, ref targetId, out var replacedWith);
                    WouldLikeToGroundTarget = ActionSheet.TryGetValue(outAct, out var s) && s.TargetArea;
                    var ret = ActionManager.Instance()->UseAction(ActionType.Action, Service.Configuration.ActionChanging ? gameAct : outAct, targetId);
                    WouldLikeToGroundTarget = false;
                    AutoRotationMonitor.Used("AoE heal", outAct, targetId.GetObject(), ret, preset);

                    return Stop(true, ret ? "Used" : "Tried, but the game rejected it", outAct, targetId.GetObject());
                }

                Stop(false, "Not enough party members need healing in range", outAct, player);
            }
            else
            {
                if (!LockedAoE)
                {
                    var st = GetSingleTarget(mode);
                    var maxHit = NumberOfEnemiesInRange(DontChangeForAoe(gameAct) ? gameAct : hooked, target, true);
                    var singleTargetModeTarget = NumberOfEnemiesInRange(hooked, st, true);

                    if (singleTargetModeTarget >= maxHit)
                        target = st;

                    var aoeTargets = dpsSettings.DPSAoETargets;
                    if (aoeTargets == null || maxHit < aoeTargets)
                        return Stop(false, AutoRotationMonitor.Active
                            ? $"Not enough enemies: would hit {maxHit}, needs {aoeTargets?.ToString() ?? "(AoE disabled)"}"
                            : "", 0, target);

                }
                ulong targetId = target?.GameObjectId ?? 0;
                var changed = CheckForChangedTarget(gameAct, ref targetId, out var replacedWith) && targetId != target?.GameObjectId;
                if (changed) target = targetId.GetBattleChara();

                OverrideTarget = target ?? OverrideTarget;
                uint outAct = OriginalHook(InvokeCombo(preset, attributes, ref gameAct, OverrideTarget));
                if (outAct is All.Cease) return Stop(true, "Rotation returned Cease (hold everything)", outAct, OverrideTarget);
                if (!ActionReady(outAct))
                    return Stop(false, "Action not ready", outAct, OverrideTarget);

                var canQueue = outAct.ActionAttackType() is { } type && ((type is ActionAttackType.Ability && AnimationLock <= cfg.QueueWindow) || (type is not ActionAttackType.Ability && RemainingGCD <= cfg.QueueWindow));
                if (!canQueue)
                    return Stop(false, "Waiting: outside the queue window", outAct, OverrideTarget);

                var s = ActionSheet.TryGetValue(outAct, out var sheet);
                var targetsHostile = s && sheet.CanTargetHostile;

                var castTime = ActionManager.GetAdjustedCastTime(ActionType.Action, outAct);
                bool orbwalking = cfg.OrbwalkerIntegration && OrbwalkerIPC.CanOrbwalk;

                if (TimeMoving.TotalMilliseconds > 0 && castTime > 0 && !orbwalking)
                    return Stop(false, "Waiting: moving and the action has a cast time", outAct, OverrideTarget);

                if (dpsSettings.DPSAlwaysHardTarget && OverrideTarget is not null)
                    Svc.Targets.Target = OverrideTarget;

                var canUseSelf = s && sheet.CanTargetSelf;
                var areaTargeted = s && sheet.TargetArea;
                var acRangeCheck = ActionManager.GetActionInRangeOrLoS(outAct, player.GameObject(), OverrideTarget is null ? player.GameObject() : OverrideTarget.Struct());
                var inRange = acRangeCheck is 0 or 565 || canUseSelf || areaTargeted;

                if (inRange)
                {
                    // Only turn to face the target when the action is actually going out
                    if (targetsHostile && OverrideTarget is not null)
                    {
                        Svc.GameConfig.TryGet(Dalamud.Game.Config.UiControlOption.AutoFaceTargetOnAction, out uint original);
                        Svc.GameConfig.Set(Dalamud.Game.Config.UiControlOption.AutoFaceTargetOnAction, 1);
                        Vector3 pos = new(Player.Object.Position.X, Player.Object.Position.Y, Player.Object.Position.Z);
                        ActionManager.Instance()->AutoFaceTargetPosition(&pos, OverrideTarget.GameObjectId);
                        Svc.GameConfig.Set(Dalamud.Game.Config.UiControlOption.AutoFaceTargetOnAction, original);
                    }

                    WouldLikeToGroundTarget = areaTargeted;
                    var ret = ActionManager.Instance()->UseAction(ActionType.Action, Service.Configuration.ActionChanging ? gameAct : outAct, targetId);
                    WouldLikeToGroundTarget = false;
                    if (NIN.MudraSigns.Contains(outAct))
                        _lockedAoE = true;
                    else
                        _lockedAoE = false;

                    AutoRotationMonitor.Used("AoE", outAct, targetId.GetObject(), ret, preset);
                    return Stop(true, ret ? "Used" : "Tried, but the game rejected it", outAct, targetId.GetObject());
                }

                Stop(false, AutoRotationMonitor.Active ? $"Out of range or line of sight (game check {acRangeCheck})" : "", outAct, OverrideTarget);

            }
            return false;
        }

        private static bool DontChangeForAoe(uint gameAct)
        {
            return gameAct is DNC.Windmill or DNC.Bladeshower or DNC.RisingWindmill or DNC.Bloodshower;
        }

        public static bool ExecuteST(Enum mode, Preset preset, PresetStorage.PresetData attributes, uint gameAct)
        {
            if (LocalPlayer is not { } player)
                return false;

            if (ActionManager.Instance()->QueuedActionId != 0)
                return Stop(true, "Waiting: an action is already queued");

            // Records why this preset did (not) act, for the Debug tab
            bool Stop(bool result, string outcome, uint outAction = 0, IGameObject? on = null)
            {
                AutoRotationMonitor.Trace(preset, attributes, gameAct, outAction, on, outcome);
                return result;
            }

            var target = GetSingleTarget(mode);

            if ((target is not { } t || (!t.IsHostile() && !t.IsFriendly())) && cfg.PauseWhenNoTarget)
                return Stop(true, "Paused: no target (Pause When No Target)");

            ulong targetId = target?.GameObjectId ?? 0;
            var changed = CheckForChangedTarget(gameAct, ref targetId, out var replacedWith) && targetId != target?.GameObjectId;
            if (changed) target = targetId.GetBattleChara();

            OverrideTarget = target ?? OverrideTarget;
            var outAct = OriginalHook(InvokeCombo(preset, attributes, ref gameAct, target));
            if (outAct >= All.Items)
            {
                Svc.Log.Debug($"Using item {outAct.ActionName()}");
                var usedItem = ActionManager.Instance()->UseAction(ActionType.Action, outAct, extraParam: 0xFFFF);
                AutoRotationMonitor.Used("Item", outAct, null, usedItem, preset);
                return Stop(true, usedItem ? "Used item" : "Tried to use item, but the game rejected it", outAct);
            }

            if (!ActionReady(outAct))
            {
                return Stop(false, "Action not ready", outAct, target);
            }

            if (outAct is DNC.ClosedPosition && DNC.DancePartnerResolver() is IBattleChara dp)
                target = dp;

            var canUseSelf = NIN.MudraSigns.Contains(outAct)
                ? target is not null && target.IsHostile()
                : ActionManager.CanUseActionOnTarget(outAct, Player.GameObject);

            var blockedSelfBuffs = GetCooldown(outAct).CooldownTotal >= 5;

            if (cfg.InCombatOnly && NotInCombat && !CombatBypass && !(canUseSelf && cfg.BypassBuffs && !blockedSelfBuffs))
                return Stop(false, "Not in combat, and not a self-buff allowed out of combat", outAct, target);

            if (target is null && !canUseSelf)
                return Stop(false, "No target, and the action cannot be used on self", outAct);

            var areaTargeted = ActionSheet.TryGetValue(outAct, out var s) && s.TargetArea;
            var canUseTarget = target is not null && ActionManager.CanUseActionOnTarget(outAct, target.GameObject());

            var acRangeCheck = ActionManager.GetActionInRangeOrLoS(outAct, player.GameObject(), target is null ? player.GameObject() : target.GameObject());
            var inRange = acRangeCheck is 0 or 565 || canUseSelf;

            var canUse = (canUseSelf || canUseTarget || areaTargeted) && outAct.ActionAttackType() is { } type && ((type is ActionAttackType.Ability && AnimationLock <= cfg.QueueWindow) || (type is not ActionAttackType.Ability && RemainingGCD <= cfg.QueueWindow));
            var isHeal = attributes.AutoAction!.IsHeal;

            if (target is not null)
            {
                if ((!isHeal && cfg.DPSSettings.DPSAlwaysHardTarget && mode is not DPSRotationMode.Manual) || (isHeal && cfg.HealerSettings.HealerAlwaysHardTarget && mode is not HealerRotationMode.Manual))
                    Svc.Targets.Target = target;
            }

            var castTime = ActionManager.GetAdjustedCastTime(ActionType.Action, outAct);
            bool orbwalking = cfg.OrbwalkerIntegration && OrbwalkerIPC.CanOrbwalk;
            if (TimeMoving.TotalMilliseconds > 0 && castTime > 0 && !orbwalking)
                return Stop(false, "Waiting: moving and the action has a cast time", outAct, target);

            if (canUse && (inRange || areaTargeted))
            {
                WouldLikeToGroundTarget = areaTargeted;
                if (changed)
                    Svc.Log.Debug($"Updated target to {target.Name} for {replacedWith.ActionName()}");
                var ret = ActionManager.Instance()->UseAction(ActionType.Action, Service.Configuration.ActionChanging ? gameAct : outAct, targetId);
                WouldLikeToGroundTarget = false;

                if (NIN.MudraSigns.Contains(outAct))
                    _lockedST = true;
                else
                    _lockedST = false;

                AutoRotationMonitor.Used(isHeal ? "ST heal" : "ST", outAct, targetId.GetObject(), ret, preset);
                return Stop(true, ret ? "Used" : "Tried, but the game rejected it", outAct, targetId.GetObject());
            }

            if (!AutoRotationMonitor.Active)
                return false;

            return Stop(false,
                !(canUseSelf || canUseTarget || areaTargeted) ? "Action cannot be used on this target"
                : !canUse ? "Waiting: outside the queue window"
                : $"Out of range or line of sight (game check {acRangeCheck})",
                outAct, target);
        }

        public static uint InvokeCombo(Preset preset, PresetStorage.PresetData attributes, ref uint originalAct, IGameObject? optionalTarget = null)
        {
            if (attributes.ReplaceSkill is null) return originalAct;
            var outAct = attributes.ReplaceSkill.ActionIDs.FirstOrDefault();
            var customReplaceType = CustomActionHelper.GetTypeByAttribute(attributes.AutoAction!);
            var customReplaced = CustomActionHelper.CustomActionEnabled(customReplaceType);
            var customCombo = Service.ActionReplacer.ComboFor(preset);
            foreach (var act in attributes.ReplaceSkill.ActionIDs)
            {
                var actToCheck = customReplaced ? CustomActionHelper.GetActionId(customReplaceType) : act;

                if (customCombo != null)
                {
                    if (customCombo.TryInvoke(actToCheck, out var changedAct, optionalTarget))
                    {
                        originalAct = actToCheck;
                        outAct = changedAct;
                        Service.ActionReplacer.LastActionInvokeFor[actToCheck] = outAct;
                        break;
                    }
                }
            }

            return outAct;
        }
    }

    public class DPSTargeting
    {
        /// Whether an enemy can be attacked. The limits are the same for every enemy, so the
        /// caller works them out once; the cheapest checks come first.
        private static bool Query(IBattleChara chara, float maxRange, float maxHeight, bool onlyAttackInCombat) =>
            !chara.IsDead &&
            chara.IsTargetable &&
            chara.IsHostile() &&
            GetTargetCurrentHP(chara, true) > 0 &&
            IsInRange(chara, maxRange) &&
            GetTargetHeightDifference(chara) <= maxHeight &&
            !chara.IsInvincible &&
            !Service.Configuration.IgnoredNPCs.ContainsKey(chara.BaseId) &&
            (!onlyAttackInCombat || chara.Struct()->InCombat) &&
            IsInLineOfSight(chara);

        /// For the Debug tab: the first reason <see cref="Query" /> rejects an enemy, or null
        /// if it is a valid target. Keep in step with <see cref="Query" />.
        internal static string? WhyNotATarget(IBattleChara chara)
        {
            var settings = cfg.DPSSettings;
            var maxDistance = settings.MaxDistance;
            var ignoreRange = settings.IgnoreRangeInBoss && InBossEncounter();
            if (chara.IsDead) return "Dead";
            if (!chara.IsTargetable) return "Not targetable";
            if (!chara.IsHostile()) return "Not hostile";
            if (GetTargetCurrentHP(chara, true) <= 0) return "Pending HP is 0 (about to die)";
            if (!IsInRange(chara, ignoreRange ? 50f : maxDistance)) return "Beyond max distance";
            if (GetTargetHeightDifference(chara) > (ignoreRange ? 100f : maxDistance)) return "Height difference too large";
            if (chara.IsInvincible) return "Invincible";
            if (Service.Configuration.IgnoredNPCs.ContainsKey(chara.BaseId)) return "On the ignored NPC list";
            if (settings.OnlyAttackInCombat && !chara.Struct()->InCombat) return "Not in combat (Only Attack in Combat)";
            if (!IsInLineOfSight(chara)) return "Not in line of sight";
            return null;
        }

        /// Every enemy Auto-Rotation may attack. Built once per frame, however often it is asked for.
        public static IEnumerable<IBattleChara> BaseSelection
        {
            get
            {
                RefreshFrameCache();
                return _baseSelection ??= BuildBaseSelection();
            }
        }

        private static List<IBattleChara> BuildBaseSelection()
        {
            var settings = cfg.DPSSettings;
            var maxDistance = settings.MaxDistance;
            var ignoreRange = settings.IgnoreRangeInBoss && InBossEncounter();
            var maxRange = ignoreRange ? 50f : maxDistance;
            var maxHeight = ignoreRange ? 100f : maxDistance;
            var onlyAttackInCombat = settings.OnlyAttackInCombat;

            var validTargets = Svc.Objects.GetBattleCharas()
                .Where(x => Query(x, maxRange, maxHeight, onlyAttackInCombat))
                .ToList();

            var fatePriority = settings.FATEPriority;
            var questPriority = settings.QuestPriority;
            if (fatePriority || questPriority)
            {
                bool playerInFate = fatePriority && InFATE();

                var priorityMatches = validTargets
                    .Where(x =>
                        (playerInFate && x.Struct()->FateId != 0) ||
                        (questPriority && IsQuestMob(x)))
                    .ToList();

                if (priorityMatches.Count > 0)
                    validTargets = priorityMatches;
            }

            if (settings.TreasureHuntPriority)
                validTargets = RestrictToTreasureHuntKillOrder(validTargets);

            return validTargets;
        }

        private static List<IBattleChara> RestrictToTreasureHuntKillOrder(List<IBattleChara> targets)
        {
            var minOrder = 0;
            List<IBattleChara>? atMinOrder = null;

            foreach (var target in targets)
            {
                var order = GetTreasureHuntOrder(target);
                if (order == 0)
                    continue;

                if (minOrder == 0 || order < minOrder)
                {
                    minOrder = order;
                    atMinOrder ??= new List<IBattleChara>(targets.Count);
                    atMinOrder.Clear();
                    atMinOrder.Add(target);
                }
                else if (order == minOrder)
                {
                    atMinOrder!.Add(target);
                }
            }

            return minOrder == 0 ? targets : atMinOrder!;
        }

        public static bool IsCombatPriority(IBattleChara x)
        {
            if (!cfg.DPSSettings.PreferNonCombat) return true;
            bool inCombat = cfg.DPSSettings.PreferNonCombat && !x.Struct()->InCombat;
            return inCombat;
        }

        public static IBattleChara? GetTankTarget()
        {
            var tank = GetPartyMembers().FirstOrDefault(x => x.BattleChara?.GetRole() == CombatRole.Tank ||
                x.BattleChara.HasStatus(1719, true) || // BLU Mighty Guard
                x.BattleChara.HasStatus(3615, true));  // Duty Support Gosetsu Tank Stance
            if (tank == null)
                return null;

            return tank.BattleChara.TargetObject as IBattleChara;
        }

        public static IBattleChara? GetNearestTarget()
        {
            return BaseSelection
                .OrderByDescending(x => IsCombatPriority(x))
                .ThenBy(x => GetTargetDistance(x))
                .FirstOrDefault();
        }

        public static IBattleChara? GetFurthestTarget()
        {
            return BaseSelection
                .OrderByDescending(x => IsCombatPriority(x))
                .ThenByDescending(x => GetTargetDistance(x))
                .FirstOrDefault();
        }

        public static IBattleChara? GetLowestCurrentTarget()
        {
            return BaseSelection
                .OrderByDescending(x => IsCombatPriority(x))
                .ThenBy(x => GetTargetCurrentHP(x))
                .FirstOrDefault();
        }

        public static IBattleChara? GetHighestCurrentTarget()
        {
            return BaseSelection
                .OrderByDescending(x => IsCombatPriority(x))
                .ThenByDescending(x => GetTargetCurrentHP(x))
                .FirstOrDefault();
        }

        public static IBattleChara? GetLowestMaxTarget()
        {

            return BaseSelection
                .OrderByDescending(x => IsCombatPriority(x))
                .ThenBy(x => GetTargetMaxHP(x))
                .ThenBy(x => GetTargetHPPercent(x))
                .ThenBy(x => GetTargetDistance(x))
                .FirstOrDefault();
        }

        public static IBattleChara? GetHighestMaxTarget()
        {
            return BaseSelection
                .OrderByDescending(x => IsCombatPriority(x))
                .ThenByDescending(x => GetTargetMaxHP(x))
                .ThenBy(x => GetTargetHPPercent(x))
                .ThenBy(x => GetTargetDistance(x))
                .FirstOrDefault();
        }
    }

    public static class HealerTargeting
    {
        internal static IBattleChara? ManualTarget()
        {
            if (SimpleTarget.HardTarget is not { } t) return null;
            bool goodToHeal = t.IsFriendly() &&
                              GetTargetHPPercent(t) <=
                              (TargetHasExcog(t) ? cfg.HealerSettings.SingleTargetExcogHPP :
                               TargetHasRegen(t) ? cfg.HealerSettings.SingleTargetRegenHPP :
                               cfg.HealerSettings.SingleTargetHPP);
            if (goodToHeal && !t.IsHostile())
            {
                return t;
            }
            return null;
        }
        internal static IBattleChara? GetHighestCurrent()
        {
            if (GetPartyMembers().Count == 0) return Player.Object;
            return HealTargets().ThenByDescending(x => GetTargetHPPercent(x)).FirstOrDefault();
        }

        internal static IBattleChara? GetLowestCurrent()
        {
            if (GetPartyMembers().Count == 0) return Player.Object;
            return HealTargets().ThenBy(x => GetTargetHPPercent(x)).FirstOrDefault();
        }

        internal static IOrderedEnumerable<IBattleChara?> HealTargets()
        {
            var settings = cfg.HealerSettings;
            var includeShields = settings.IncludeShields;
            var hpp = settings.SingleTargetHPP;
            var regenHpp = settings.SingleTargetRegenHPP;
            var excogHpp = settings.SingleTargetExcogHPP;

            // BattleChara searches the object table on every read, so it is read once per member
            return GetPartyMembers()
                .Select(x => x.BattleChara)
                .Where(x => x is not null &&
                            !x.IsDead &&
                            x.IsTargetable &&
                            GetTargetDistance(x) <= QueryRange &&
                            !TargetHasImmortality(x) &&
                            !StatusCache.HasStatusInCacheList(StatusCache.DoNotHealStatuses, x) &&
                            GetTargetHPPercent(x, includeShields) <=
                            (TargetHasExcog(x) ? excogHpp : TargetHasRegen(x) ? regenHpp : hpp) &&
                            IsInLineOfSight(x))
                .OrderBy(x => TargetHasTrueInvuln(x!));
        }

        /// The HP% at or below which a party member is healed, which is lower if they have a regen or Excogitation.
        internal static int SingleTargetThreshold(IBattleChara target) =>
            TargetHasExcog(target) ? cfg.HealerSettings.SingleTargetExcogHPP :
            TargetHasRegen(target) ? cfg.HealerSettings.SingleTargetRegenHPP :
            cfg.HealerSettings.SingleTargetHPP;

        /// For the Debug tab: the first reason <see cref="HealTargets" /> leaves a party member out,
        /// or null if they are a heal target. Keep in step with <see cref="HealTargets" />.
        internal static string? WhyNotAHealTarget(IBattleChara chara)
        {
            if (chara.IsDead) return "Dead";
            if (!chara.IsTargetable) return "Not targetable";
            if (GetTargetDistance(chara) > QueryRange) return "Out of range";
            if (TargetHasImmortality(chara)) return "Has an immortality buff (Living Dead / Holmgang)";
            if (StatusCache.HasStatusInCacheList(StatusCache.DoNotHealStatuses, chara)) return "Has a do-not-heal status";
            if (GetTargetHPPercent(chara, cfg.HealerSettings.IncludeShields) > SingleTargetThreshold(chara)) return "Above the heal threshold";
            if (!IsInLineOfSight(chara)) return "Not in line of sight";
            return null;
        }

        internal static bool CanAoEHeal(uint outAct = 0)
        {
            var settings = cfg.HealerSettings;
            var includeShields = settings.IncludeShields;
            var aoeHpp = settings.AoETargetHPP;

            // BattleChara searches the object table on every read, so it is read once per member
            int healableCount = GetPartyMembers()
                .Count(x => !x.IsOutOfPartyNPC &&
                            x.BattleChara is { } chara &&
                            !chara.IsDead &&
                            chara.IsTargetable &&
                            !(chara.SafeStatusList?.Any(s => StatusCache.DoNotHealStatuses.Contains(s.StatusId)) ?? false) &&
                            (outAct == 0
                                ? GetTargetDistance(chara) <= 20f
                                : InActionRange(outAct, chara)) &&
                            GetTargetHPPercent(chara, includeShields) <= aoeHpp);

            return healableCount >= settings.AoEHealTargetCount;
        }

        private static bool TargetHasRegen(IBattleChara target)
        {
            return JobID switch
            {
                Job.AST => target.HasStatus(AST.Buffs.AspectedBenefic),
                Job.WHM => target.HasStatus(WHM.Buffs.Regen),
                _ => false,
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TargetHasExcog(IBattleChara target) =>
            target.HasStatus(SCH.Buffs.Excogitation, true);

        /// Used to skip the healing of tanks that are invuln but still receive damage
        private static bool TargetHasImmortality(IBattleChara target)
        {
            //if (target is null) return false;

            return target.Status(DRK.Buffs.LivingDead, true).RemainingTimeOrZero() >= 3 ||
                   target.Status(DRK.Buffs.WalkingDead, true).RemainingTimeOrZero() >= 5 ||
                   target.Status(WAR.Buffs.Holmgang, true).RemainingTimeOrZero() >= 5;
        }
        /// Used to de-prioritize (not skip) the healing of invuln tanks
        private static bool TargetHasTrueInvuln(IBattleChara target)
        {
            //if (target is null) return false;

            return target.Status(GNB.Buffs.Superbolide).RemainingTimeOrZero() >= 5 ||
                   target.Status(PLD.Buffs.HallowedGround).RemainingTimeOrZero() >= 5;
        }
    }

    public static class TankTargeting
    {
        public static IBattleChara? GetLowestCurrentTarget()
        {
            return DPSTargeting.BaseSelection
                .OrderByDescending(x => DPSTargeting.IsCombatPriority(x))
                .ThenByDescending(x => x.TargetObject?.GameObjectId != Player.Object?.GameObjectId)
                .ThenBy(x => GetTargetCurrentHP(x))
                .ThenBy(x => GetTargetHPPercent(x)).FirstOrDefault();
        }

        public static IBattleChara? GetHighestCurrentTarget()
        {
            return DPSTargeting.BaseSelection
                .OrderByDescending(x => DPSTargeting.IsCombatPriority(x))
                .ThenByDescending(x => x.TargetObject?.GameObjectId != Player.Object?.GameObjectId)
                .ThenByDescending(x => GetTargetCurrentHP(x))
                .ThenBy(x => GetTargetHPPercent(x)).FirstOrDefault();
        }

        public static IBattleChara? GetLowestMaxTarget()
        {
            var t = DPSTargeting.BaseSelection
                .OrderByDescending(x => DPSTargeting.IsCombatPriority(x))
                .ThenByDescending(x => x.TargetObject?.GameObjectId != Player.Object?.GameObjectId)
                .ThenBy(x => GetTargetMaxHP(x))
                .ThenBy(x => GetTargetHPPercent(x)).FirstOrDefault();

            return t;
        }

        public static IBattleChara? GetHighestMaxTarget()
        {
            return DPSTargeting.BaseSelection
                .OrderByDescending(x => DPSTargeting.IsCombatPriority(x))
                .ThenByDescending(x => x.TargetObject?.GameObjectId != Player.Object?.GameObjectId)
                .ThenByDescending(x => GetTargetMaxHP(x))
                .ThenBy(x => GetTargetHPPercent(x)).FirstOrDefault();
        }
    }
}