#region

using System;
using WrathCombo.API.Enum;

#endregion

namespace WrathCombo.AutoRotation;

public class AutoRotationConfigIPCWrapper(AutoRotationConfig? config)
{
    public bool Enabled =>
        P?.UIHelper.AutoRotationStateControlled()?.state ??
        config?.Enabled ??
        false;

    public bool InCombatOnly
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("InCombatOnly");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : config.InCombatOnly;
        }
    }

    public DPSRotationMode DPSRotationMode
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("DPSRotationMode");
            return checkControlled is not null
                ? Enum.Parse<DPSRotationMode>(checkControlled.Value.state.ToString())
                : config.DPSRotationMode;
        }
    }

    public HealerRotationMode HealerRotationMode
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("HealerRotationMode");
            return checkControlled is not null
                ? Enum.Parse<HealerRotationMode>(
                    checkControlled.Value.state.ToString())
                : config.HealerRotationMode;
        }
    }

    private DPSSettingsIPCWrapper? _dpsSettings;
    private HealerSettingsIPCWrapper? _healerSettings;

    // These are read many times a frame, so the wrappers are kept rather than
    // made on every read, and only remade if the settings object is swapped out
    public DPSSettingsIPCWrapper DPSSettings =>
        _dpsSettings is { } dps && ReferenceEquals(dps.Source, config.DPSSettings)
            ? dps
            : _dpsSettings = new(config.DPSSettings);

    public HealerSettingsIPCWrapper HealerSettings =>
        _healerSettings is { } healer && ReferenceEquals(healer.Source, config.HealerSettings)
            ? healer
            : _healerSettings = new(config.HealerSettings);

    public bool OrbwalkerIntegration
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("OrbwalkerIntegration");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : config.OrbwalkerIntegration;
        }
    }

    public bool BypassQuest
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("BypassQuest");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : config.BypassQuest;
        }
    }

    public bool BypassFATE
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("BypassFATE");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : config.BypassFATE;
        }
    }

    #region Direct Pass-Throughs (no IPC check)

    public bool BypassBuffs => config.BypassBuffs;

    public int CombatDelay => config.CombatDelay;

    public int Throttler => config.Throttler;

    public float QueueWindow => config.QueueWindow;

    public bool PauseWhenNoTarget => config.PauseWhenNoTarget;

    #endregion
}

public class DPSSettingsIPCWrapper(DPSSettings settings)
{
    internal DPSSettings Source => settings;

    public bool FATEPriority
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("FATEPriority");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.FATEPriority;
        }
    }

    public bool QuestPriority
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("QuestPriority");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.QuestPriority;
        }
    }

    public bool OnlyAttackInCombat
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("OnlyAttackInCombat");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.OnlyAttackInCombat;
        }
    }

    public int? DPSAoETargets
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("DPSAoETargets");
            return checkControlled?.state ?? settings.DPSAoETargets;
        }
    }


    public bool DPSAlwaysHardTarget
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("DPSAlwaysHardTarget");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.DPSAlwaysHardTarget;
        }
    }

    public bool UnTargetAndDisableForPenalty
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("UnTargetAndDisableForPenalty");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.UnTargetAndDisableForPenalty;
        }
    }

    public bool IgnoreRangeInBoss
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("IgnoreRangeInBoss");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.IgnoreRangeInBoss;
        }
    }

    #region Direct Pass-Throughs (no IPC check)

    public bool PreferNonCombat => settings.PreferNonCombat;

    public bool TreasureHuntPriority => settings.TreasureHuntPriority;

    public float MaxDistance => settings.MaxDistance;

    public bool AoEIgnoreManual => settings.AoEIgnoreManual;

    public bool AoEOnlyWhenTargeting => settings.AoEOnlyWhenTargeting;

    #endregion
}

public class HealerSettingsIPCWrapper(HealerSettings settings)
{
    internal HealerSettings Source => settings;

    public int SingleTargetHPP =>
        P.UIHelper.AutoRotationConfigControlled("SingleTargetHPP")?.state
        ?? settings.SingleTargetHPP;

    public int AoETargetHPP =>
        P.UIHelper.AutoRotationConfigControlled("AoETargetHPP")?.state
        ?? settings.AoETargetHPP;

    public int SingleTargetExcogHPP =>
        P.UIHelper.AutoRotationConfigControlled("SingleTargetExcogHPP")?.state
        ?? settings.SingleTargetExcogHPP;

    public int SingleTargetRegenHPP =>
        P.UIHelper.AutoRotationConfigControlled("SingleTargetRegenHPP")?.state
        ?? settings.SingleTargetRegenHPP;

    public bool ManageKardia
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("ManageKardia");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.ManageKardia;
        }
    }

    public bool AutoRez
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("AutoRez");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.AutoRez;
        }
    }

    public bool AutoRezDPSJobs
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("AutoRezDPSJobs");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.AutoRezDPSJobs;
        }
    }

    public bool AutoRezOutOfParty
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("AutoRezOutOfParty");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.AutoRezOutOfParty;
        }
    }

    public bool AutoCleanse
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("AutoCleanse");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.AutoCleanse;
        }
    }

    public bool IncludeNPCs
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("IncludeNPCs");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.IncludeNPCs;
        }
    }

    public bool HealerAlwaysHardTarget
    {
        get
        {
            var checkControlled =
                P.UIHelper.AutoRotationConfigControlled("HealerAlwaysHardTarget");
            return checkControlled is not null
                ? checkControlled.Value.state == 1
                : settings.HealerAlwaysHardTarget;
        }
    }

    #region Direct Pass-Throughs (no IPC check)

    public bool AutoRezRequireSwift => settings.AutoRezRequireSwift;

    public int? AoEHealTargetCount => settings.AoEHealTargetCount;

    public int HealDelay => settings.HealDelay;

    public bool KardiaTanksOnly => settings.KardiaTanksOnly;

    public bool PreEmptiveHoT => settings.PreEmptiveHoT;

    public bool AutoRezDPSJobsHealersOnly => settings.AutoRezDPSJobsHealersOnly;

    public bool HandleRaidwides => settings.HandleRaidwides;

    public bool HandleTankbusters => settings.HandleTankbusters;

    public bool IncludeShields => settings.IncludeShields;
    #endregion
}