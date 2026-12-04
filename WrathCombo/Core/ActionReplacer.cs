#region

using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using ECommons;
using ECommons.DalamudServices;
using ECommons.ExcelServices;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using WrathCombo.Combos.PvE;
using WrathCombo.CustomComboNS;
using WrathCombo.CustomComboNS.Functions;
using WrathCombo.Data;
using WrathCombo.Data.BattleData;
using WrathCombo.Extensions;
using WrathCombo.Services;
using static WrathCombo.CustomComboNS.Functions.Jobs;

#endregion

namespace WrathCombo.Core;

/// <summary> This class facilitates action+icon replacement. </summary>
internal sealed class ActionReplacer : IDisposable
{
    public readonly List<CustomCombo> CustomCombos;
    public readonly Hook<ActionManager.Delegates.GetAdjustedActionId> getActionHook;
    public bool ActionReplacingEnabled => getActionHook.IsEnabled;
    private readonly Hook<IsActionReplaceableDelegate> isActionReplaceableHook;
    public readonly Dictionary<uint, uint> LastActionInvokeFor = [];

    private Dictionary<Preset, CustomCombo>? _combosByPreset;

    /// <summary> Gets the combo for a preset, or null if it has none. </summary>
    public CustomCombo? ComboFor(Preset preset)
    {
        if (_combosByPreset is null)
        {
            var lookup = new Dictionary<Preset, CustomCombo>(CustomCombos.Count);
            foreach (var combo in CustomCombos)
                lookup.TryAdd(combo.Preset, combo);
            _combosByPreset = lookup;
        }

        return _combosByPreset.GetValueOrDefault(preset);
    }

    /// <summary> Initializes a new instance of the <see cref="ActionReplacer" /> class. </summary>
    public unsafe ActionReplacer()
    {
        CustomCombos = Assembly.GetAssembly(typeof(CustomCombo))!.GetTypes()
            .Where(t => !t.IsAbstract && t.BaseType == typeof(CustomCombo))
            .Select(Activator.CreateInstance)
            .Cast<CustomCombo>()
            .OrderByDescending(x => x.Preset)
            .ToList();

        getActionHook = Svc.Hook.HookFromAddress<ActionManager.Delegates.GetAdjustedActionId>((nint)ActionManager.Addresses.GetAdjustedActionId.Value, GetAdjustedActionDetour);
        isActionReplaceableHook = Svc.Hook.HookFromAddress<IsActionReplaceableDelegate>(Service.Address.IsActionIdReplaceable, IsActionReplaceableDetour);

        // Always on: the game only asks this when a slot is assigned, so it has to
        // answer correctly even while action replacing is switched off.
        isActionReplaceableHook.Enable();

        if (Service.Configuration.ActionChanging)
            getActionHook.Enable();

        // Slots assigned before the hook existed were never asked.
        Svc.Framework.RunOnFrameworkThread(RefreshHotbarSlots);
    }

    /// <summary>
    ///     Makes the hotbar slots that are already assigned agree with
    ///     <see cref="IsActionReplaceableDetour" />.
    /// </summary>
    /// <remarks>
    ///     The game decides whether a slot's icon follows the adjusted action
    ///     once, when the slot is assigned. A slot assigned while the hook was
    ///     not active, or before a setting the hook reads was changed, keeps
    ///     showing the wrong icon until it is assigned again.<br />
    ///     Must be called on the framework thread.
    /// </remarks>
    public unsafe void RefreshHotbarSlots()
    {
        try
        {
            var module = RaptureHotbarModule.Instance();
            if (module == null)
                return;

            foreach (ref var hotbar in module->Hotbars)
                RefreshHotbar(ref hotbar);
            RefreshHotbar(ref module->PetHotbar);
            RefreshHotbar(ref module->PetCrossHotbar);
        }
        catch (Exception e)
        {
            e.Log();
        }
    }

    private unsafe void RefreshHotbar(ref RaptureHotbarModule.Hotbar hotbar)
    {
        foreach (ref var slot in hotbar.Slots)
        {
            // Macros showing an action's icon count too, hence the apparent type
            if (slot.CommandId == 0 ||
                slot.OriginalApparentSlotType != RaptureHotbarModule.HotbarSlotType.Action)
                continue;

            var follow = IsActionReplaceableDetour(slot.OriginalApparentActionId);

            if (follow && slot.ApparentActionMode == HotbarSlotApparentActionMode.None)
            {
                slot.ApparentActionMode = HotbarSlotApparentActionMode.AdjustedAction;
            }
            else if (!follow && slot.ApparentActionMode == HotbarSlotApparentActionMode.AdjustedAction)
            {
                // The game stops resolving the slot, so put the base icon back
                slot.ApparentActionMode = HotbarSlotApparentActionMode.None;
                slot.ApparentSlotType = slot.OriginalApparentSlotType;
                slot.ApparentActionId = slot.OriginalApparentActionId;
                slot.IsLoaded = true;
            }
        }
    }

    public void Dispose()
    {
        getActionHook.Disable();
        getActionHook.Dispose();
        isActionReplaceableHook.Disable();
        isActionReplaceableHook.Dispose();
    }

    private bool IsActionReplaceableDetour(uint actionID)
    {
        if (actionID >= All.SingleTargetDPS && Service.Configuration.CustomActionSettings.AlwaysShowIcon)
            return false;

        return true;
    }

    /// <summary> Calls the original hook. </summary>
    /// <param name="actionID"> Action ID. </param>
    /// <returns> The result from the hook. </returns>
    internal unsafe uint OriginalHook(uint actionID) =>
        getActionHook.Original(ActionManager.Instance(), actionID);

    public void EnableActionReplacingIfRequired()
    {
        if (Service.Configuration.ActionChanging)
            Service.ActionReplacer.getActionHook.Enable();
    }

    public void DisableActionReplacingIfRequired()
    {
        Service.ActionReplacer.getActionHook.Disable();
    }

#pragma warning disable CS1573
    /// <summary>
    ///     Throttles access to <see cref="GetAdjustedAction(uint)" />.
    /// </summary>
    /// <param name="actionID">The action a combo replaces.</param>
    /// <returns>The action a combo returns.</returns>
    /// <remarks>
    ///     The <see langword="IntPtr" /> parameter is necessary for the hook
    ///     delegate, but is not used in the method.<br />
    ///     Do not remove or modify the <see langword="IntPtr" /> parameter.
    /// </remarks>
    private unsafe uint GetAdjustedActionDetour(ActionManager* actionManager, uint actionID)
    {
        try
        {
            if (FilteredCombos is null)
                UpdateFilteredCombos();

            // Only refresh every so often
            if (!EzThrottler.Throttle("Actions" + actionID,
                    Service.Configuration.Throttle))
                return LastActionInvokeFor[actionID];

            // Actually get the action
            LastActionInvokeFor[actionID] = GetAdjustedAction(actionID);
            return LastActionInvokeFor[actionID];
        }
        catch (Exception e)
        {
            e.Log();
            return actionID;
        }
    }
#pragma warning restore CS1573

    /// <summary>
    ///     Replaces an action with the result from a combo.
    /// </summary>
    /// <param name="actionID">The action a combo replaces.</param>
    /// <returns>The action a combo returns.</returns>
    private unsafe uint GetAdjustedAction(uint actionID)
    {
        try
        {
            if (ClassLocked() ||
                (DisabledJobsPVE.Any(x => x == Player.Job) && !Svc.ClientState.IsPvP) ||
                (DisabledJobsPVP.Any(x => x == Player.Job) && Svc.ClientState.IsPvP))
                return OriginalHook(actionID);

            foreach (CustomCombo? combo in FilteredCombos)
            {
                if (combo.TryInvoke(actionID, out uint newActionID))
                {
                    if ((Service.Configuration.BlockSpellOnMove &&
                        ActionManager.GetAdjustedCastTime(ActionType.Action, newActionID) > 0 &&
                        CustomComboFunctions.TimeMoving.Ticks > 0) || (Service.Configuration.PenaltyPause > 0 && CustomComboFunctions.PlayerHasActionPenalty(false)))
                    {
                        return All.Cease;
                    }

                    return newActionID;
                }
            }

            return OriginalHook(actionID);
        }

        catch (Exception ex)
        {
            Svc.Log.Error(ex, "Preset error");
            return OriginalHook(actionID);
        }
    }

    internal static bool DisableJobCheck = false;

    /// <summary>
    ///     Checks if the player could be on a job instead of a class.
    /// </summary>
    /// <returns>
    ///     <see langword="true" /> if the user could be on a job instead.
    /// </returns>
    public static unsafe bool ClassLocked()
    {
        if (DisableJobCheck) return false;

        if (Player.Object is null) return false;

        if (Player.Level <= 35) return false;

        if (ContentCheck.IsInPOTD)
            return false;

        // DoL and higher except arcanist and rogue
        if (Player.Job is >= Job.MIN and not (Job.ACN or Job.ROG))
            return false;

        if (!UIState.Instance()->IsUnlockLinkUnlockedOrQuestCompleted(66049))
            return false;

        if ((Player.Job is Job.GLA or Job.PGL or Job.MRD or Job.LNC or Job.ARC or Job.CNJ or Job.THM or Job.ACN or Job.ROG) &&
            Svc.Condition[ConditionFlag.BoundByDuty56] && // in an instance duty
            Player.Level > 35) return true;

        return false;
    }

    private delegate bool IsActionReplaceableDelegate(uint actionID);

    #region Restrict combos to current job

    public static IEnumerable<CustomCombo>? FilteredCombos;

    public void UpdateFilteredCombos()
    {
        var playerJob = Player.Job;
        var upgradedJob = playerJob.GetUpgradedJob();

        FilteredCombos = CustomCombos.Where(x =>
        {
            var presetData = x.Preset.Attributes();
            if (presetData is null)
                return false;

            if (presetData.IsPvP != CustomComboFunctions.InPvP()) // Are we in PvP?
                return false;

            return presetData.JobInfo.Job switch
            {
                // Role & Content - Custom Combos for Roles & Content are not top level. Read the role from the Root Parent
                Job.ADV => presetData.RootParent.Attributes().JobInfo.Role.MatchesPlayerJob(),

                // DoL - Check role match for gatherer jobs
                Job.BTN or Job.MIN or Job.FSH => presetData.JobInfo.Role.MatchesPlayerJob(),

                // Job Specific - Match against the upgraded job
                _ => presetData.JobInfo.Job == upgradedJob
            };
        }).ToList();

        Svc.Log.Debug(
            $"Now running {FilteredCombos.Count()} combos\n" +
            string.Join("\n", FilteredCombos.Select(x => x.Preset.Attributes().Name)));
    }

    #endregion
}