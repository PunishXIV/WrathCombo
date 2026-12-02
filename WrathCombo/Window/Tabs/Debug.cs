#region Directives

using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Utility;
using ECommons;
using ECommons.DalamudServices;
using ECommons.ExcelServices;
using ECommons.GameFunctions;
using ECommons.GameHelpers;
using ECommons.ImGuiMethods;
using ECommons.Logging;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Group;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using Newtonsoft.Json;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using WrathCombo.API.Enum;
using WrathCombo.AutoRotation;
using WrathCombo.Combos.PvE;
using WrathCombo.Combos.PvE.ALL;
using WrathCombo.Core;
using WrathCombo.CustomComboNS;
using WrathCombo.Data;
using WrathCombo.Data.BattleData;
using WrathCombo.Extensions;
using WrathCombo.Services;
using WrathCombo.Services.ActionRequestIPC;
using WrathCombo.Services.IPC;
using WrathCombo.Services.IPC_Subscriber;
using WrathCombo.Window.Functions;
using static WrathCombo.Combos.PvE.Content.DeepDungeons.DeepDungeons;
using static WrathCombo.CustomComboNS.Functions.CustomComboFunctions;
using Action = Lumina.Excel.Sheets.Action;
using BattleNpcSubKindCS = FFXIVClientStructs.FFXIV.Client.Game.Object.BattleNpcSubKind;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;
using Status = Dalamud.Game.ClientState.Statuses.IStatus;
#endregion

namespace WrathCombo.Window.Tabs;

internal class Debug : ConfigWindow, IDisposable
{
    public static bool DebugConfig;
    private static int _sheetCustomId = 0;
    private static string _debugError = string.Empty;
    private static string _debugConfig = string.Empty;
    private static Configuration? _previousConfig;

    private static Guid? _wrathLease;
    private static Action? _debugSpell;
    private static SheetType? _sheetType;

    public enum SheetType
    {
        PvE,
        PvP,
        Bozja,
        Occult,
        Custom
    }

    // Constants
    private const int WidthStatusId = 8;
    private const int WidthStatusDuration = 11;
    private const float SpacingSmall = 10f;
    private const float SpacingMedium = 20f;
    private const string UnknownName = "???";
    private const string SymbolDuration = "";
    private const string SymbolParameter = "";
    private const string VariantPresetPrefix = "Variant_";

    private static int CountLeaseJobCombos(Lease lease) =>
        lease.CombosControlled.Keys.Count(p =>
            !p.ToString().StartsWith(VariantPresetPrefix, StringComparison.Ordinal));

    private static string FormatLeaseVariantStatus(Lease lease)
    {
        var variantParents = lease.CombosControlled
            .Where(kvp => kvp.Key is Preset.Variant_Tank or Preset.Variant_Healer
                or Preset.Variant_Melee or Preset.Variant_PhysRanged or Preset.Variant_Magic)
            .ToList();
        var variantOptionCount = lease.OptionsControlled.Keys.Count(p =>
            p.ToString().StartsWith(VariantPresetPrefix, StringComparison.Ordinal));

        var variantControlled = variantParents.Count + variantOptionCount;
        if (variantControlled == 0)
            return "off";

        var parentEnabled = variantParents.Any(kvp => kvp.Value.enabled);
        var status = parentEnabled ? "on" : "partial";
        return $"{status} ({variantControlled})";
    }

    internal new static void Draw()
    {
        ImGui.Text("This is where you can figure out where it all went wrong.");
        if (PingPluginIPC.CanGetPing)
            ImGui.Text($"Current Ping: {PingPluginIPC.LastPing}ms");

        ImGuiEx.Spacing(new Vector2(0f, SpacingMedium));

        if (!ImGui.BeginTabBar("###debugTabs"))
            return;

        if (ImGui.BeginTabItem("General###debugGeneral"))
        {
            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
            DrawGeneral();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Auto-Rotation###debugAutoRotation"))
        {
            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
            DrawAutoRotation();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private static void DrawAutoRotation()
    {
        DebugAutoRotation.Draw();

        if (AutoRotationController.cfg is not null && ImGui.CollapsingHeader("Heal Targets"))
        {
            ImGui.Indent();
            foreach (var t in AutoRotationController.HealerTargeting.HealTargets())
            {
                if (ImGui.CollapsingHeader($"{t.Name} ({t.SafeGameObjectId})###{t.SafeGameObjectId}"))
                    DrawTargetInfo(t);
            }
            ImGui.Unindent();
        }
    }

    private static unsafe void DrawGeneral()
    {
        DebugDiagnostics.Draw();

        #region Debug Walking

        if (DebugConfig)
        {
            ImGuiEx.Text(Theme.Success, "You are now in config debug mode.");
            _debugError = "";
        }

        if (_debugError != "")
            ImGuiEx.Text(Theme.Danger, _debugError);

        ImGui.Text("Debug Config: ");
        ImGui.SameLine();
        if (ImGui.InputText("##debugConfig", ref _debugConfig, 2000000))
        {
            try
            {
                // Trim off anything extra copied from that section of the file
                var stripped = _debugConfig;
                const string startMarker = "START DEBUG CODE";
                const string endMarker = "END DEBUG CODE";
                var startIdx = stripped.IndexOf(startMarker, StringComparison.OrdinalIgnoreCase);
                if (startIdx >= 0)
                {
                    startIdx += startMarker.Length;
                    var endIdx = stripped.IndexOf(endMarker, startIdx, StringComparison.OrdinalIgnoreCase);
                    stripped = endIdx >= 0 ? stripped.Substring(startIdx, endIdx - startIdx) : stripped[startIdx..];
                }
                // Remove all whitespace characters (spaces, tabs, newlines)
                stripped = new string(stripped
                    .Where(c => !char.IsWhiteSpace(c)).ToArray());

                // Try to load the data from the string
                byte[] base64;
                try
                {
                    base64 = Convert.FromBase64String(stripped);
                }
                // Fix when editors don't want to copy the padding at the end
                catch (FormatException)
                {
                    // If there's not a padding issue, re-throw the error
                    if (stripped.Length % 4 == 0)
                        throw;

                    // Try to fix padding issues
                    var paddingNeeded = 4 - (stripped.Length % 4);
                    stripped = stripped
                        .PadRight(stripped.Length + paddingNeeded, '=');
                    base64 = Convert.FromBase64String(stripped);
                }

                // Decompress the data
                byte[] decompressedBytes;
                try
                {
                    // Attempt Brotli decompression (new format)
                    using var compressedStream = new MemoryStream(base64);
                    using var brotliStream = new BrotliStream(compressedStream, CompressionMode.Decompress);
                    using var decompressedStream = new MemoryStream();
                    brotliStream.CopyTo(decompressedStream);
                    decompressedBytes = decompressedStream.ToArray();
                }
                catch (InvalidDataException)
                {
                    // Old format, no compression
                    decompressedBytes = base64;
                }

                // Decode the data
                Configuration? config;
                try
                {
                    var decode = Encoding.UTF8.GetString(decompressedBytes);
                    config = JsonConvert.DeserializeObject<Configuration>(decode);
                }
                // Fallback to decoding the non-decompressed data
                catch (Exception ex)
                {
                    ex.Log();
                    var decode = Encoding.UTF8.GetString(base64);
                    config = JsonConvert.DeserializeObject<Configuration>(decode);
                }
                if (config != null)
                {
                    DebugConfig = true;
                    _wrathLease = null;
                    _previousConfig = Service.Configuration;
                    Service.Configuration = config;
                    P.IPC = Provider.Init();
                    AutoRotationController.cfg = null;
                    UpdateCaches(true, true, false);
                    _debugError = "";
                }
            }
            catch (Exception ex)
            {
                _debugError = "Error decoding configuration. Check Log.";
                PluginLog.Error($"Failed to read debug configuration.\n{ex.Message}\n{ex.StackTrace}");
            }
        }

        Widgets.HelpMarker(
            "Paste a base64 encoded configuration here to load it into the plugin." +
            "\nThis comes from a debug file." +
            "\nThis will overwrite your current configuration temporarily, restoring your own configuration when you disable debug mode." +
            "\nDebug mode will also be disabled if you unload the plugin." +
            "\n\nTip: To make it easier to copy from the file, you can select 'Start Debug Code' thru 'End Debug Code'" +
            "(the extra stuff will be trimmed off)");

        if (DebugConfig)
            if (ImGui.Button("Disable Debug Config Mode"))
                DisableDebugConfig();

        #endregion

        ImGuiEx.Spacing(new Vector2(0f, SpacingMedium));

        var target = CurrentTarget;
        var player = Player.Object;

        if (player is null)
        {
            ImGui.TextUnformatted("Please log into the game to use this tab.");
            return;
        }

        #region Statuses

        ImGui.Text("Status Effects");
        ImGui.Separator();

        if (ImGui.CollapsingHeader("Player Statuses"))
        {
            DrawStatuses(player);
            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
        }

        if (ImGui.CollapsingHeader("Target Statuses"))
        {
            DrawStatuses(target);
            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
        }

        #endregion

        ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

        #region Character

        ImGui.Text("Character");
        ImGui.Separator();

        if (ImGui.CollapsingHeader("Player Data"))
        {
            CustomStyleText("Health:", $"{player.CurrentHp:N0} / {player.MaxHp:N0} ({MathF.Round(PlayerHealthPercentageHp(), 2)}%)");
            CustomStyleText("MP:", $"{player.CurrentMp:N0} / {player.MaxMp:N0}");
            CustomStyleText("Job:", $"{player.ClassJob.Value.NameEnglish} (ID: {player.ClassJob.RowId})");
            CustomStyleText($"Level (synced):", $"{Player.Level} ({Svc.PlayerState.EffectiveLevel})");
            CustomStyleText("Zone:", $"{Svc.Data.GetExcelSheet<TerritoryType>().FirstOrDefault(x => x.RowId == Svc.ClientState.TerritoryType).PlaceName.Value.Name} (ID: {Svc.ClientState.TerritoryType})");
            CustomStyleText("In PvP:", InPvP());
            CustomStyleText("In FATE:", InFATE());
            CustomStyleText("In Combat:", InCombat());
            CustomStyleText("Combat Time:", CombatEngageDuration().ToString("mm\\:ss\\:ff"));
            CustomStyleText("Hitbox Radius:", player.HitboxRadius);
            CustomStyleText("Movement Time:", TimeMoving.ToString("mm\\:ss\\:ff"));
            CustomStyleText($"Dashing:", IsDashing());
            CustomStyleText("In Boss Encounter:", InBossEncounter());
            CustomStyleText("Shield Percentage:", player.ShieldPercentage);
            CustomStyleText("Shield Actual Value:", player.RawShieldValue());

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

            CustomStyleText("Job Specific Data", string.Empty);
            ImGui.Separator();
            switch (Player.Job)
            {
                case Job.PLD:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Paladin);
                    break;
                case Job.MNK:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Monk);
                    break;
                case Job.WAR:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Warrior);
                    break;
                case Job.DRG:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Dragoon);
                    break;
                case Job.BRD:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Bard);
                    break;
                case Job.WHM:
                    Util.ShowStruct(&JobGaugeManager.Instance()->WhiteMage);
                    break;
                case Job.BLM:
                    Util.ShowStruct(&JobGaugeManager.Instance()->BlackMage);
                    break;
                case Job.SMN:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Summoner);
                    break;
                case Job.SCH:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Scholar);
                    break;
                case Job.NIN:
                    CustomStyleText($"In Mudra:", $"{NIN.InMudra}");
                    CustomStyleText($"First Mudra:", $"{NIN.FirstMudra}");
                    CustomStyleText($"Second Mudra:", $"{NIN.SecondMudra}");
                    CustomStyleText($"Third Mudra:", $"{NIN.ThirdMudra}");
                    CustomStyleText($"JutsuFromFlag:", $"{NIN.JutsuFromFlags.ActionName()}");
                    CustomStyleText($"LastUsedMudra:", $"{NIN.LastMudra.ActionName()}");
                    CustomStyleText($"UnusedJutsus:", $"{string.Join(", ", NIN.UnusedJutsus.Select(x => x.ActionName()))}");
                    Util.ShowStruct(&JobGaugeManager.Instance()->Ninja);
                    break;
                case Job.MCH:
                    CustomStyleText($"Max Reassemble Recharges:", $"{GetMaxCharges(MCH.Reassemble)}");
                    CustomStyleText($"Use Both Charges:", $"{MCH.UseBothCharges}");
                    CustomStyleText($"Should Reassemble:", $"{MCH.ShouldReassemble()}");
                    Util.ShowStruct(&JobGaugeManager.Instance()->Machinist);
                    break;
                case Job.DRK:
                    Util.ShowStruct(&JobGaugeManager.Instance()->DarkKnight);
                    break;
                case Job.AST:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Astrologian);
                    break;
                case Job.SAM:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Samurai);
                    break;
                case Job.RDM:
                    Util.ShowStruct(&JobGaugeManager.Instance()->RedMage);
                    break;
                case Job.GNB:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Gunbreaker);
                    break;
                case Job.DNC:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Dancer);
                    break;
                case Job.RPR:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Reaper);
                    break;
                case Job.SGE:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Sage);
                    break;
                case Job.VPR:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Viper);
                    break;
                case Job.PCT:
                    Util.ShowStruct(&JobGaugeManager.Instance()->Pictomancer);
                    break;
                case Job.BST:
                    CustomStyleText($"Trick Type?:", $"{BST.TrickType}");
                    CustomStyleText($"Lowest Rally Type?:", $"{BST.RallyStackFocus}");
                    CustomStyleText($"Target is BST Pet?:", $"{BST.TargetIsBstPet(target)} ({BST.GetPetIdFromModel(target)})");
                    CustomStyleText($"Finisher Ready:", $"{BST.FinisherReady}");

                    CustomStyleText($"Current Pet is BMPet?:", $"{BST.CurrentPetIsBMPet}");
                    CustomStyleText($"Current Pet", $"{BST.CurrentPetSheet?.Name ?? "??"} (ID: {BST.CurrentPetSheet?.RowId ?? 0})");
                    CustomStyleText($"Current Pet Trick Action", $"{BST.CurrentPetTrickAction?.ActionName() ?? "??"} (ID: {BST.CurrentPetTrickAction ?? 0})");

                    Util.ShowStruct(BST._jobGauge);
                    break;
            }

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

            if (ImGui.TreeNode("Content Data"))
            {
                CustomStyleText("Content Name:",
                    $"content:{Content.ContentName ?? "??"}, territory:{Content.TerritoryName ?? "??"}");
                CustomStyleText("Content IDs:",
                    $"territory:{Content.TerritoryID}, cfc:{Content.ContentFinderConditionRow?.RowId.ToString() ?? "??"}, map:{Content.MapID}");
                CustomStyleText("Content Type:", $"{(Content.ContentType.ToString() ?? "??")} {Content.ContentTypeRowId}");
                CustomStyleText("Intended Use:", Content.TerritoryIntendedUse?.ToString() ?? "??");
                CustomStyleText("Difficulty:",
                    $"from name:{Content.ContentDifficultyFromName ?? "??"}, determined:{Content.ContentDifficulty?.ToString() ?? "??"}");
                CustomStyleText("CDF Boss-Only:", ContentCheck.IsInBossOnlyContent());
                CustomStyleText("CDF Halved:",
                    $"bottom:{ContentCheck.IsInBottomHalfContent()}, top:{ContentCheck.IsInTopHalfContent()}");
                CustomStyleText("CDF Casual VS Hard:",
                    $"casual:{ContentCheck.IsInCasualContent()}, hard:{ContentCheck.IsInHardContent()}");
                CustomStyleText("CDF Cored:",
                    $"soft:{ContentCheck.IsInSoftCoreContent()}, mid:{ContentCheck.IsInMidCoreContent()}, hard:{ContentCheck.IsInHardCoreContent()}");

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));



            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
        }

        if (ImGui.CollapsingHeader("Target Data"))
        {
            DrawTargetInfo(target);
        }

        if (ImGui.CollapsingHeader("All Enemies"))
        {
            ImGui.Indent();
            foreach (var e in Svc.Objects.Where(x => x.IsHostile()))
            {
                if (ImGui.CollapsingHeader($"{e.Name} ({e.GameObjectId})"))
                {
                    DrawTargetInfo(e);
                }
            }
            ImGui.Unindent();
        }

        #endregion

        ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

        #region Party

        ImGui.Text("Party");
        ImGui.Separator();

        if (ImGui.CollapsingHeader("Party Data"))
        {
            CustomStyleText("Party ID:", Svc.Party.PartyId);
            CustomStyleText("Party Size:", GetPartyMembers().Count);
            CustomStyleText("Party Avg. Health:", $"{MathF.Round(GetPartyAvgHPPercent(), 2)}%");
            CustomStyleText("Party Combat Time:", PartyEngageDuration().ToString("mm\\:ss\\:ff"));
            CustomStyleText("Alliance Group:", GetAllianceGroup());

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

            // Dumps the data of everyone in the current group manager (reacts dynamically to replays).
            foreach (var p in GroupManager.Instance()->GetGroupWithCheck(true)->PartyMembers)
            {
                if (p.ContentId == 0)
                    continue;

                if (Svc.Objects.TryGetFirst(x => x.EntityId == p.EntityId, out var pt))
                {
                    if (ImGui.TreeNode($"{p.NameString}###GroupManager{p.EntityId}"))
                    {
                        DrawTargetInfo(pt);
                        ImGui.TreePop();
                    }
                }
            }
        }

        if (ImGui.CollapsingHeader("Member Data"))
        {
            foreach (var member in GetPartyMembers())
            {
                if (ImGui.TreeNode($"{member?.BattleChara?.Name}###MemberData{member.GameObjectId}"))
                {
                    CustomStyleText("Health:", $"{GetTargetCurrentHP(member.BattleChara):N0} / {member.BattleChara.MaxHp:N0} ({GetTargetHPPercent(member.BattleChara)}%)");
                    CustomStyleText("Regen Tick:", $"{member.BattleChara.MaxHp / 100}");
                    CustomStyleText("MP:", $"{member.CurrentMP:N0} / {member.BattleChara.MaxMp:N0}");
                    CustomStyleText("Job:", $"{member.RealJob?.NameEnglish} (ID: {member.RealJob?.RowId})");
                    CustomStyleText("Dead Timer:", TimeSpentDead(member.BattleChara.GameObjectId));
                    CustomStyleText("Role:", $"{member?.GetRole()}");
                    CustomStyleText("Out of Party NPC:", member.IsOutOfPartyNPC);

                    if (ImGui.TreeNode("Data Dump"))
                    {
                        Util.ShowObject(member.BattleChara);
                        ImGui.TreePop();
                    }


                    ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

                    DrawVFXTree(member.GameObject);

                    ImGui.TreePop();
                }
            }
        }

        #endregion

        ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

        #region Actions

        ImGui.Text("Action");
        ImGui.Separator();

        // ActionSheet Reference
        var actionSheet = Svc.Data.GetExcelSheet<Action>();

        // PvE Actions
        var actionsPvE = actionSheet
            .Where(x =>
                x.ClassJobLevel > 0 &&
                x.ClassJobCategory.RowId != 1 &&
                x.ClassJobCategory.Value.IsJobInCategory(Player.Job))
            .OrderBy(x => x.ClassJobLevel);

        // PvP Actions
        var actionsPvP = actionSheet
            .Where(x =>
                x.IsPvP &&
                x.Icon != 405 &&
                x.ClassJobCategory.RowId != 1 &&
                x.ClassJobCategory.Value.IsJobInCategory(Player.Job))
            .OrderBy(x => x.RowId);

        // Bozja Actions
        var actionsBozja = actionSheet
            .Where(x =>
                x.ActionCategory.RowId != 5 &&
                x.RowId is (>= 20701 and <= 20733) or (>= 22344 and <= 22356) or (>= 23908 and <= 23921))
            .OrderBy(x => x.RowId);

        // Occult Actions (7.25 / 7.4 / 7.55)
        var actionsOccult = actionSheet
            .Where(x =>
                (x.RowId is (>= 41588 and <= 41651) or (>= 46590 and <= 46620) or (>= 49062 and <= 49102)) &&
                x.RowId is not (41593 or 41632))
            .OrderBy(x => x.RowId);

        if (ImGui.CollapsingHeader("Action Data"))
        {
            CustomStyleText("Time Since Last Action:", $"{ActionWatching.TimeSinceLastAction}");
            CustomStyleText("Last Action:",
                ActionWatching.LastAction == 0
                    ? string.Empty
                    : $"{(string.IsNullOrEmpty(GetActionName(ActionWatching.LastAction))
                        ? "Unknown"
                        : GetActionName(ActionWatching.LastAction))} (ID: {ActionWatching.LastAction})");
            CustomStyleText("Last Action Cost:", GetResourceCost(ActionWatching.LastAction));
            CustomStyleText("Last Action Type:", ActionWatching.GetAttackType(ActionWatching.LastAction));
            CustomStyleText("Last Weaponskill:", GetActionName(ActionWatching.LastWeaponskill));
            CustomStyleText("Last Spell:", GetActionName(ActionWatching.LastSpell));
            CustomStyleText("Last Ability:", GetActionName(ActionWatching.LastAbility));
            CustomStyleText("Weave Actions:", string.Join(", ", ActionWatching.WeaveActions.Select(x => x.ActionName())));
            CustomStyleText("Combo Timer:", $"{ComboTimer:F1}");
            CustomStyleText("Combo Action:",
                ComboAction == 0
                    ? string.Empty
                    : $"{(string.IsNullOrEmpty(GetActionName(ComboAction))
                        ? "Unknown"
                        : GetActionName(ComboAction))} (ID: {ComboAction})");
            CustomStyleText("Cast Time:", $"{player.CurrentCastTime:F2} / {player.TotalCastTime:F2}");
            CustomStyleText("Cast Action:",
                player.CastActionId == 0
                    ? string.Empty
                    : $"{(string.IsNullOrEmpty(GetActionName(player.CastActionId))
                        ? "Unknown"
                        : GetActionName(player.CastActionId))} (ID: {player.CastActionId})");
            CustomStyleText("GCD Total:", GCDTotal);
            CustomStyleText("GCD Remaining:", RemainingGCD);
            CustomStyleText("Queued Action:", ActionManager.Instance()->QueuedActionId.ActionName());
            CustomStyleText("Queued Target ID:", ActionManager.Instance()->QueuedTargetId.Id);
            CustomStyleText("Animation Lock:", $"{ActionManager.Instance()->AnimationLock:F1}");
            CustomStyleText($"Duty Action 1:", $"{Action1.ActionName()}");
            CustomStyleText($"Duty Action 2:", $"{Action2.ActionName()}");
            CustomStyleText($"Duty Action 3:", $"{Action3.ActionName()}");
            CustomStyleText($"Duty Action 4:", $"{Action4.ActionName()}");
            CustomStyleText($"Duty Action 5:", $"{Action5.ActionName()}");
            CustomStyleText($"In Mudra:", NIN.InMudra);

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

            if (ImGui.TreeNode("Opener Data"))
            {
                if (WrathOpener.CurrentOpener is not null)
                {
                    CustomStyleText("Current Opener", WrathOpener.CurrentOpener.GetType().Name);
                    CustomStyleText($"Cache:", WrathOpener.CurrentOpener?.CacheReady);
                    CustomStyleText($"Pre-Checks:", $"Level: {WrathOpener.CurrentOpener?.LevelChecked}({Svc.PlayerState.EffectiveLevel}), CDs: {WrathOpener.CurrentOpener?.HasCooldowns()}");
                    CustomStyleText("Opener State:", WrathOpener.CurrentOpener.CurrentState);
                    CustomStyleText("Current Opener Action:", $"{WrathOpener.CurrentOpener.CurrentOpenerAction.ActionName()} ({WrathOpener.CurrentOpener.CurrentOpenerAction})");
                    CustomStyleText("Current Opener Step:", $"{WrathOpener.CurrentOpener.OpenerStep} / {WrathOpener.CurrentOpener.OpenerActions.Count}");
                    CustomStyleText("Delayed Step:", WrathOpener.CurrentOpener.DelayedStep);
                    CustomStyleText("Delayed Seconds:", WrathOpener.CurrentOpener.DelayedSecs);
                    CustomStyleText("Delay Ending In:", WrathOpener.CurrentOpener.DelayedAt > DateTime.MinValue ? (Math.Max(0, (WrathOpener.CurrentOpener.DelayedAt.AddSeconds(WrathOpener.CurrentOpener?.DelayedSecs ?? 0) - DateTime.Now).TotalSeconds)).ToString("F2") : "N/A");
                    CustomStyleText("Skip Ending In:", WrathOpener.CurrentOpener.StopSkippingAt.HasValue ? (WrathOpener.CurrentOpener.StopSkippingAt.Value - DateTime.Now).TotalSeconds.ToString("F2") : "N/A");

                    if (WrathOpener.CurrentOpener.OpenerActions.Count > 0 &&
                        WrathOpener.CurrentOpener.OpenerStep <
                        WrathOpener.CurrentOpener.OpenerActions.Count)
                    {
                        CustomStyleText("Next Action:", WrathOpener.CurrentOpener.OpenerActions[WrathOpener.CurrentOpener.OpenerStep].Invoke().ActionName());
                        CustomStyleText("Is Delayed Weave:", WrathOpener.CurrentOpener.DelayedWeaveSteps.Any(x => x == WrathOpener.CurrentOpener.OpenerStep));
                        CustomStyleText("Can Delayed Weave:", CanDelayedWeave(weaveEnd: 0.1f));
                    }

                    int stepIndex = 0;
                    if (ImGui.CollapsingHeader("Opener Actions"))
                    {
                        ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                        foreach (var action in WrathOpener.CurrentOpener.OpenerActions)
                        {
                            stepIndex++;
                            var act = action.Invoke();
                            CustomStyleText($"Opener Action {stepIndex}:", $"{act.ActionName()} ({act})");
                        }
                    }
                }

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }

            if (ImGui.TreeNode("Limit Break Data"))
            {
                CustomStyleText("Current Value:", LimitBreakValue);
                CustomStyleText("Current Level:", LimitBreakLevel);
                CustomStyleText("Limit Break Action:", LimitBreakAction.ActionName());
                CustomStyleText("Limit Break Ready:", $"Lv1: {IsLB1Ready}  Lv2: {IsLB2Ready}  Lv3: {IsLB3Ready}");

                ImGui.TreePop();
            }

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
        }

        if (ImGui.CollapsingHeader("ActionReady"))
        {
            if (ImGui.TreeNode("PvE"))
            {
                foreach (var act in actionsPvE.OrderBy(x => x.Name.ToString()))
                {
                    var status = ActionManager.Instance()->GetActionStatus(ActionType.Action, act.RowId, checkRecastActive: false, checkCastingActive: false);
                    CustomStyleText(act.Name.ExtractText(), $"{ActionReady(act.RowId)}, {status} ({Svc.Data.GetExcelSheet<LogMessage>().GetRow(status).Text})");
                }

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }

            if (ImGui.TreeNode("PvP"))
            {
                foreach (var act in actionsPvP)
                {
                    var status = ActionManager.Instance()->GetActionStatus(ActionType.Action, act.RowId, checkRecastActive: false, checkCastingActive: false);
                    CustomStyleText(act.Name.ExtractText(), $"{ActionReady(act.RowId)}, {status} ({Svc.Data.GetExcelSheet<LogMessage>().GetRow(status).Text})");
                }

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }

            if (ImGui.TreeNode("Bozja"))
            {
                foreach (var act in actionsBozja)
                {
                    var status = ActionManager.Instance()->GetActionStatus(ActionType.Action, act.RowId, checkRecastActive: false, checkCastingActive: false);
                    CustomStyleText(act.Name.ExtractText(), $"{ActionReady(act.RowId)}, {status} ({Svc.Data.GetExcelSheet<LogMessage>().GetRow(status).Text})");
                }

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }

            if (ImGui.TreeNode("Occult"))
            {
                foreach (var act in actionsOccult)
                {
                    var status = ActionManager.Instance()->GetActionStatus(ActionType.Action, act.RowId, checkRecastActive: false, checkCastingActive: false);
                    CustomStyleText(act.Name.ExtractText(), $"{ActionReady(act.RowId)}, {status} ({Svc.Data.GetExcelSheet<LogMessage>().GetRow(status).Text})");
                }

                ImGui.TreePop();
            }

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
        }

        if (ImGui.CollapsingHeader("ActionSheet"))
        {
            var prevAction = _debugSpell == null
                ? "Select Action"
                : $"Lv.{_debugSpell.Value.ClassJobLevel} {_debugSpell.Value.Name} ({_debugSpell.Value.RowId})";

            var prevSheet = _sheetType == null
                ? "Select Type"
                : _sheetType.Value.ToString();

            // Type Dropdown Menu
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.3f);
            using (var comboBoxSheet = ImRaii.Combo("###SheetCombo", prevSheet))
            {
                if (comboBoxSheet)
                {
                    if (ImGui.Selectable("", _sheetType == null))
                    {
                        _sheetType = null;
                        _debugSpell = null;
                        _sheetCustomId = 0;
                    }

                    foreach (SheetType sheetType in Enum.GetValues(typeof(SheetType)))
                    {
                        if (ImGui.Selectable($"{sheetType}"))
                        {
                            _sheetType = sheetType;
                            _debugSpell = null;
                            _sheetCustomId = 0;
                        }
                    }
                }
            }

            ImGui.SameLine();

            // Custom Action Input
            if (_sheetType == SheetType.Custom)
            {
                ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
                if (ImGui.InputInt("###CustomActionInput", ref _sheetCustomId))
                {
                    if (actionSheet.TryGetRow(rowId: (uint)_sheetCustomId, out var act))
                    {
                        _debugSpell = act;
                    }
                }
            }
            else
            {
                var currentActions = _sheetType switch
                {
                    SheetType.PvE => actionsPvE,
                    SheetType.PvP => actionsPvP,
                    SheetType.Bozja => actionsBozja,
                    SheetType.Occult => actionsOccult,
                    _ => null,
                };

                // Action Dropdown Menu
                ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
                using var comboBoxAction = ImRaii.Combo("###ActionCombo", prevAction);
                if (comboBoxAction)
                {
                    if (ImGui.Selectable("", _debugSpell == null))
                    {
                        _debugSpell = null;
                    }

                    if (currentActions != null)
                    {
                        foreach (var act in currentActions)
                        {
                            if (ImGui.Selectable($"Lv.{act.ClassJobLevel} {act.Name} ({act.RowId})", _debugSpell?.RowId == act.RowId))
                            {
                                _debugSpell = act;
                            }
                        }
                    }
                }
            }

            // Display Action Info
            if (_debugSpell != null)
            {
                var actionStatus = ActionManager.Instance()->GetActionStatus(ActionType.Action, _debugSpell.Value.RowId);
                var icon = Svc.Texture.GetFromGameIcon(new(_debugSpell.Value.Icon)).GetWrapOrEmpty().Handle;

                ImGui.Image(icon, new Vector2(60).Scale());
                ImGui.SameLine();
                ImGui.Image(icon, new Vector2(30).Scale());

                CustomStyleText("Action Status:", $"{actionStatus} ({Svc.Data.GetExcelSheet<LogMessage>().GetRow(actionStatus).Text})");
                CustomStyleText("Action Type:", _debugSpell.Value.ActionCategory.Value.Name);

                // Quest Check
                if (_debugSpell.Value.UnlockLink.RowId != 0 && Svc.Data.GetExcelSheet<Quest>().TryGetRow(_debugSpell.Value.UnlockLink.RowId, out var unlockQuest))
                    CustomStyleText("Quest:", $"{unlockQuest.Name} ({(UIState.Instance()->IsUnlockLinkUnlockedOrQuestCompleted(_debugSpell.Value.UnlockLink.RowId) ? "Completed" : "Not Completed")})");

                CustomStyleText("Tooltip:", $"{Svc.Data.GetExcelSheet<ActionTransient>().GetRow(_debugSpell.Value.RowId).Description}");
                CustomStyleText("Base Recast:", $"{_debugSpell.Value.Recast100ms / 10f}s");
                CustomStyleText("Base Recast Total:", $"{GetCooldown(_debugSpell.Value.RowId).BaseCooldownTotal}");
                CustomStyleText("Original Hook:", $"{OriginalHook(_debugSpell.Value.RowId).ActionName()} ({OriginalHook(_debugSpell.Value.RowId)})");
                CustomStyleText("Cooldown Total:", $"{GetCooldown(_debugSpell.Value.RowId).CooldownTotal:N2}");
                CustomStyleText("CS CD:", $"{GetCooldown(_debugSpell.Value.RowId).CurrentRecast:N2}");
                CustomStyleText("Remaining Cooldown:", $"{GetCooldown(_debugSpell.Value.RowId).CooldownRemaining:N2}");
                CustomStyleText("Elpased Cooldown:", $"{GetCooldown(_debugSpell.Value.RowId).CooldownElapsed:N2}");
                CustomStyleText("Current Cast Time:", ActionManager.GetAdjustedCastTime(ActionType.Action, _debugSpell.Value.RowId));
                CustomStyleText("Current Charges:", $"{GetCooldown(_debugSpell.Value.RowId).RemainingCharges}");
                CustomStyleText("Max Charges:", $"{_debugSpell.Value.MaxCharges}");
                CustomStyleText("Charges (Level):", $"{GetCooldown(_debugSpell.Value.RowId).MaxCharges}");
                CustomStyleText("Charge CD:", $"{GetCooldown(_debugSpell.Value.RowId).ChargeCooldownRemaining}");
                CustomStyleText("Action Learned", $"{ActionLearned(_debugSpell.Value.RowId)}");
                CustomStyleText("Range:", $"{GetActionRange(_debugSpell.Value.RowId)}");
                CustomStyleText("Effect Range:", $"{_debugSpell.Value.EffectRange}");
                CustomStyleText("In Range:", $"{InActionRange(_debugSpell.Value.RowId)}");
                CustomStyleText("Can Target Hostile:", $"{_debugSpell.Value.CanTargetHostile}");
                CustomStyleText("Can Target Self:", $"{_debugSpell.Value.CanTargetSelf}");
                CustomStyleText("Can Target Friendly:", $"{_debugSpell.Value.CanTargetAlly}");
                CustomStyleText("Can Target Party:", $"{_debugSpell.Value.CanTargetParty}");
                CustomStyleText("Can Target Area:", $"{_debugSpell.Value.TargetArea}");
                CustomStyleText("Can Queue:", $"{ActionWatching.CanQueueCS(_debugSpell.Value.RowId)}");
                CustomStyleText("Cast Type:", $"{_debugSpell.Value.CastType}");
                CustomStyleText("Friendly?:", $"{(_debugSpell.Value.Unknown4 == 1 ? "No" : $"Yes {_debugSpell.Value.Unknown4}")}");

                if (ActionWatching.ActionTimestamps.TryGetValue(_debugSpell.Value.RowId, out long lastUseTimestamp))
                    CustomStyleText("Time Since Last Use:", $"{(Environment.TickCount64 - lastUseTimestamp) / 1000f:F2}");

                if (ActionWatching.LastSuccessfulUseTime.TryGetValue(_debugSpell.Value.RowId, out long lastSuccessfulUseTimestamp))
                    CustomStyleText("Time Since Last Successful Cast:", $"{(Environment.TickCount64 - lastSuccessfulUseTimestamp) / 1000f:F2}");

                var canUseOnSelf = ActionManager.CanUseActionOnTarget(_debugSpell.Value.RowId, Player.GameObject);
                CustomStyleText("Can Use on Self:", canUseOnSelf);

                // Target Required
                if (target is not null)
                {
                    var canUseOnTarget = ActionManager.CanUseActionOnTarget(_debugSpell.Value.RowId, target.GameObject());
                    CustomStyleText("Can Use on Target:", canUseOnTarget);

                    CustomStyleText($"Just Used on Target:", $"{JustUsedOn(_debugSpell.Value.RowId, target)}");

                    var inRange = ActionManager.GetActionInRangeOrLoS(_debugSpell.Value.RowId, (GameObject*)player.Address, (GameObject*)target.Address);
                    CustomStyleText("Target in Range or LoS:",
                        inRange == 0
                            ? "In range and in line of sight"
                            : $"{inRange}: {Svc.Data.GetExcelSheet<LogMessage>().GetRow(inRange).Text}");

                    if (_debugSpell.Value.EffectRange > 0)
                        CustomStyleText("Number of Targets Hit:", $"{NumberOfEnemiesInRange(_debugSpell.Value.RowId, target)}");
                }


                ImGui.Spacing();
                if (ImGui.CollapsingHeader("Enemies in Range"))
                {
                    ImGui.Indent();
                    foreach (var e in EnemiesInRange(_debugSpell.Value.RowId))
                    {
                        if (ImGui.CollapsingHeader($"{e?.Name}###{e?.SafeGameObjectId}"))
                        {
                            DrawTargetInfo(e);
                        }
                    }
                    ImGui.Unindent();
                }


                if (ImGui.TreeNode("Data Dump"))
                {
                    Util.ShowObject(_debugSpell.Value);
                    ImGui.TreePop();
                }
            }

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
        }

        if (ImGui.CollapsingHeader("Action Retargeting"))
        {
            var retargets = P.ActionRetargeting.Retargets;

            CustomStyleText("Current Unique Retargeting entries:",
                $"{retargets.Select(x => x.Value.ID)
                    .Distinct().Count()}");
            CustomStyleText("Current Total Retargeting entries:", $"{retargets.Count}");
            Widgets.HelpMarker("This includes all entries for combos' Replaced Actions as well.");

            if (retargets.Count > 0)
            {
                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

                ImGui.Indent();
                ImGuiEx.TextUnderlined("Retargets:");
                var first = true;
                var distinctRetargets = retargets
                    .OrderBy(x => x.Key);

                foreach (var retarget in distinctRetargets)
                {
                    var val = retarget.Value;
                    if (!first) ImGuiEx.Spacing(new Vector2(0f, SpacingSmall / 2));

                    CustomStyleText($"Action: {val.Action.ActionName()} (Key: {retarget.Key.ActionName()})",
                        $"ID: {val.ID,20}");
                    // Set a set amount of distance to the right of the ID,
                    // so the help mark doesn't move
                    var width = ImGui.CalcTextSize($"ID: {val.ID,20}").X;
                    ImGui.SameLine();
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 110f.Scale() - width);
                    ImGui.Text("");
                    Widgets.HelpMarker("If you see the ID constantly changing, that's a sign that the Retarget is constantly being Partially Overwritten.\n\nThis occurs when two different Retargets keep being registered, which do not fully overwrite each other (they do not share the same Replaced Actions).\nUsually this is when you have a retargeting of an action in Feature and also in a Main Combo, and is a sign that both/all the Retargets will likely work.");

                    ImGui.Indent();

                    ImGui.Indent(10f.Scale());
                    var replacedActionsString = string.Join(", ",
                        val.ReplacedActions.Select(x => x.ActionName()));
                    ImGuiEx.Text("Replaced Actions:");
                    ImGui.SameLine();
                    ImGuiEx.TextWrapped(Theme.TextMuted, replacedActionsString);
                    ImGui.Unindent(10f.Scale());

                    CustomStyleText($"Resolver: {val.ResolverName}",
                        $"Resolved Target: '{val.Resolver()?.Name ?? "Null"}'");
                    Widgets.HelpMarker("Resolvers may only resolve to a fallback target,\nexcept under conditions where the Retargeting would actually be applied.");

                    var createdTimeString = val.Created.ToString(@"HH\:mm\:ss");
                    CustomStyleText($"Created: {createdTimeString}",
                        $"");

                    ImGui.Unindent();

                    first = false;
                }
                ImGui.Unindent();
            }
        }

        if (ImGui.CollapsingHeader("Simple Target Resolvers"))
        {
            if (ImGui.TreeNode("SimpleTarget Stack Data"))
            {
                // MouseOver
                if (ImGui.TreeNode("MouseOver"))
                {
                    CustomStyleText("Current:", SimpleTarget.Stack.MouseOver?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.Stack.MouseOver is ICharacter mc ? $"{mc.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.Stack.MouseOver != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.MouseOver), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.MouseOver, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // OverridesAllies
                if (ImGui.TreeNode("OverridesAllies"))
                {
                    CustomStyleText("Current:", SimpleTarget.Stack.OverridesAllies?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.Stack.OverridesAllies is ICharacter oa ? $"{oa.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.Stack.OverridesAllies != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.OverridesAllies), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.OverridesAllies, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // OverridesSelf
                if (ImGui.TreeNode("OverridesSelf"))
                {
                    CustomStyleText("Current:", SimpleTarget.Stack.OverridesSelf?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.Stack.OverridesSelf is ICharacter os ? $"{os.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.Stack.OverridesSelf != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.OverridesSelf), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.OverridesSelf, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // Allies
                if (ImGui.TreeNode("Allies"))
                {
                    CustomStyleText("Current:", SimpleTarget.Stack.Allies?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.Stack.Allies is ICharacter a ? $"{a.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.Stack.Allies != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.Allies), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.Allies, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // AllyToHeal
                if (ImGui.TreeNode("AllyToHeal"))
                {
                    CustomStyleText("Current:", SimpleTarget.Stack.AllyToHeal?.Name ?? "None");
                    ImGuiEx.InfoMarker("Cycles from Party UI Mouseover → Soft Target → Hard Target → Player.");
                    CustomStyleText("Shield:", SimpleTarget.Stack.AllyToHeal is ICharacter ath ? $"{ath.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.Stack.AllyToHeal != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.AllyToHeal), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.AllyToHeal, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // OneButtonHealLogic
                if (ImGui.TreeNode("OneButtonHealLogic"))
                {
                    CustomStyleText("Current:", SimpleTarget.Stack.OneButtonHealLogic?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.Stack.OneButtonHealLogic is ICharacter obh ? $"{obh.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.Stack.OneButtonHealLogic != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.OneButtonHealLogic), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.OneButtonHealLogic, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // AllyToEsuna
                if (ImGui.TreeNode("AllyToEsuna"))
                {
                    CustomStyleText("Current:", SimpleTarget.Stack.AllyToEsuna?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.Stack.AllyToEsuna is ICharacter ate ? $"{ate.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.Stack.AllyToEsuna != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.AllyToEsuna), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.AllyToEsuna, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // AllyToRaise
                if (ImGui.TreeNode("AllyToRaise"))
                {
                    CustomStyleText("Current:", SimpleTarget.Stack.AllyToRaise?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.Stack.AllyToRaise is ICharacter atr ? $"{atr.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.Stack.AllyToRaise != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.AllyToRaise), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.AllyToRaise, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // AllyToRaiseOccult
                if (ImGui.TreeNode("AllyToRaiseOccult"))
                {
                    CustomStyleText("Current:", SimpleTarget.Stack.AllyToRaiseOccult?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.Stack.AllyToRaiseOccult is ICharacter atro ? $"{atro.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.Stack.AllyToRaiseOccult != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.AllyToRaiseOccult), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.AllyToRaiseOccult, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // AllyToHealPVP
                if (ImGui.TreeNode("AllyToHealPVP"))
                {
                    CustomStyleText("Current:", SimpleTarget.Stack.AllyToHealPVP?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.Stack.AllyToHealPVP is ICharacter ahp ? $"{ahp.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.Stack.AllyToHealPVP != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.AllyToHealPVP), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.Stack.AllyToHealPVP, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }

            if (ImGui.TreeNode("SimpleTarget Core Targets"))
            {
                // Self
                if (ImGui.TreeNode("Self"))
                {
                    CustomStyleText("Current:", SimpleTarget.Self?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.Self is ICharacter self ? $"{self.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.Self != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.Self), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.Self, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // HardTarget
                if (ImGui.TreeNode("HardTarget"))
                {
                    CustomStyleText("Current:", SimpleTarget.HardTarget?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.HardTarget is ICharacter ht ? $"{ht.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.HardTarget != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.HardTarget), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.HardTarget, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // SoftTarget
                if (ImGui.TreeNode("SoftTarget"))
                {
                    CustomStyleText("Current:", SimpleTarget.SoftTarget?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.SoftTarget is ICharacter st ? $"{st.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.SoftTarget != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.SoftTarget), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.SoftTarget, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // SoftTargetIfMissingHP
                if (ImGui.TreeNode("SoftTargetIfMissingHP"))
                {
                    CustomStyleText("Current:", SimpleTarget.SoftTargetIfMissingHP?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.SoftTargetIfMissingHP is ICharacter stmhp ? $"{stmhp.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.SoftTargetIfMissingHP != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.SoftTargetIfMissingHP), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.SoftTargetIfMissingHP, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // FocusTarget
                if (ImGui.TreeNode("FocusTarget"))
                {
                    CustomStyleText("Current:", SimpleTarget.FocusTarget?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.FocusTarget is ICharacter ft ? $"{ft.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.FocusTarget != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.FocusTarget), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.FocusTarget, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // FocusTargetIfMissingHP
                if (ImGui.TreeNode("FocusTargetIfMissingHP"))
                {
                    CustomStyleText("Current:", SimpleTarget.FocusTargetIfMissingHP?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.FocusTargetIfMissingHP is ICharacter ftmhp ? $"{ftmhp.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.FocusTargetIfMissingHP != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.FocusTargetIfMissingHP), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.FocusTargetIfMissingHP, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // TargetsTarget
                if (ImGui.TreeNode("TargetsTarget"))
                {
                    CustomStyleText("Current:", SimpleTarget.TargetsTarget?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.TargetsTarget is ICharacter tt ? $"{tt.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.TargetsTarget != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.TargetsTarget), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.TargetsTarget, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // UIMouseOverTarget
                if (ImGui.TreeNode("UIMouseOverTarget"))
                {
                    CustomStyleText("Current:", SimpleTarget.UIMouseOverTarget?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.UIMouseOverTarget is ICharacter uimt ? $"{uimt.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.UIMouseOverTarget != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.UIMouseOverTarget), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.UIMouseOverTarget, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // ModelMouseOverTarget
                if (ImGui.TreeNode("ModelMouseOverTarget"))
                {
                    CustomStyleText("Current:", SimpleTarget.ModelMouseOverTarget?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.ModelMouseOverTarget is ICharacter mmot ? $"{mmot.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.ModelMouseOverTarget != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.ModelMouseOverTarget), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.ModelMouseOverTarget, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // Chocobo
                if (ImGui.TreeNode("Chocobo"))
                {
                    CustomStyleText("Current:", SimpleTarget.Chocobo?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.Chocobo is ICharacter choco ? $"{choco.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.Chocobo != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.Chocobo), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.Chocobo, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // AnyEnemy
                if (ImGui.TreeNode("AnyEnemy"))
                {
                    CustomStyleText("Current:", SimpleTarget.AnyEnemy?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.AnyEnemy is ICharacter ae ? $"{ae.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.AnyEnemy != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.AnyEnemy), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.AnyEnemy, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }

            if (ImGui.TreeNode("SimpleTarget Enemy Targets"))
            {
                // NearestEnemyTarget
                if (ImGui.TreeNode("NearestEnemyTarget"))
                {
                    CustomStyleText("Current:", SimpleTarget.NearestEnemyTarget?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.NearestEnemyTarget is ICharacter net ? $"{net.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.NearestEnemyTarget != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.NearestEnemyTarget), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.NearestEnemyTarget, true), 2)}% (+Shield)" : "N/A");
                    CustomStyleText("Distance:", SimpleTarget.NearestEnemyTarget != null ? $"{MathF.Round(GetTargetDistance(SimpleTarget.NearestEnemyTarget), 2)}y" : "N/A");
                    ImGui.TreePop();
                }

                // NearestEnemyOver5YalmsAway
                if (ImGui.TreeNode("NearestEnemyOver5YalmsAway"))
                {
                    CustomStyleText("Current:", SimpleTarget.NearestEnemyOver5YalmsAway?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.NearestEnemyOver5YalmsAway is ICharacter neo5ya ? $"{neo5ya.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.NearestEnemyOver5YalmsAway != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.NearestEnemyOver5YalmsAway), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.NearestEnemyOver5YalmsAway, true), 2)}% (+Shield)" : "N/A");
                    CustomStyleText("Distance:", SimpleTarget.NearestEnemyOver5YalmsAway != null ? $"{MathF.Round(GetTargetDistance(SimpleTarget.NearestEnemyOver5YalmsAway), 2)}y" : "N/A");
                    ImGui.TreePop();
                }

                // LowestHPEnemy
                if (ImGui.TreeNode("LowestHPEnemy"))
                {
                    CustomStyleText("Current:", SimpleTarget.LowestHPEnemy?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.LowestHPEnemy is ICharacter lhpe ? $"{lhpe.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.LowestHPEnemy != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPEnemy), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPEnemy, true), 2)}% (+Shield)" : "N/A");
                    CustomStyleText("Distance:", SimpleTarget.LowestHPEnemy != null ? $"{MathF.Round(GetTargetDistance(SimpleTarget.LowestHPEnemy), 2)}y" : "N/A");
                    ImGui.TreePop();
                }

                // LowestHPEnemyIfNotInvuln
                if (ImGui.TreeNode("LowestHPEnemyIfNotInvuln"))
                {
                    CustomStyleText("Current:", SimpleTarget.LowestHPEnemyIfNotInvuln?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.LowestHPEnemyIfNotInvuln is ICharacter lhpeni ? $"{lhpeni.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.LowestHPEnemyIfNotInvuln != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPEnemyIfNotInvuln), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPEnemyIfNotInvuln, true), 2)}% (+Shield)" : "N/A");
                    CustomStyleText("Distance:", SimpleTarget.LowestHPEnemyIfNotInvuln != null ? $"{MathF.Round(GetTargetDistance(SimpleTarget.LowestHPEnemyIfNotInvuln), 2)}y" : "N/A");
                    ImGui.TreePop();
                }

                // LowestHPPEnemy
                if (ImGui.TreeNode("LowestHPPEnemy"))
                {
                    CustomStyleText("Current:", SimpleTarget.LowestHPPEnemy?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.LowestHPPEnemy is ICharacter lhppe ? $"{lhppe.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.LowestHPPEnemy != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPPEnemy), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPPEnemy, true), 2)}% (+Shield)" : "N/A");
                    CustomStyleText("Distance:", SimpleTarget.LowestHPPEnemy != null ? $"{MathF.Round(GetTargetDistance(SimpleTarget.LowestHPPEnemy), 2)}y" : "N/A");
                    ImGui.TreePop();
                }

                // LowestHPPEnemyIfNotInvuln
                if (ImGui.TreeNode("LowestHPPEnemyIfNotInvuln"))
                {
                    CustomStyleText("Current:", SimpleTarget.LowestHPPEnemyIfNotInvuln?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.LowestHPPEnemyIfNotInvuln is ICharacter lhppeni ? $"{lhppeni.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.LowestHPPEnemyIfNotInvuln != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPPEnemyIfNotInvuln), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPPEnemyIfNotInvuln, true), 2)}% (+Shield)" : "N/A");
                    CustomStyleText("Distance:", SimpleTarget.LowestHPPEnemyIfNotInvuln != null ? $"{MathF.Round(GetTargetDistance(SimpleTarget.LowestHPPEnemyIfNotInvuln), 2)}y" : "N/A");
                    ImGui.TreePop();
                }

                // InterruptableEnemy
                if (ImGui.TreeNode("InterruptableEnemy"))
                {
                    CustomStyleText("Current:", SimpleTarget.InterruptableEnemy?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.InterruptableEnemy is ICharacter ie ? $"{ie.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.InterruptableEnemy != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.InterruptableEnemy), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.InterruptableEnemy, true), 2)}% (+Shield)" : "N/A");
                    CustomStyleText("Distance:", SimpleTarget.InterruptableEnemy != null ? $"{MathF.Round(GetTargetDistance(SimpleTarget.InterruptableEnemy), 2)}y" : "N/A");
                    ImGui.TreePop();
                }

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }

            if (ImGui.TreeNode("SimpleTarget Party Targets"))
            {
                // KardionTarget
                if (ImGui.TreeNode("KardionTarget"))
                {
                    CustomStyleText("Current:", SimpleTarget.KardionTarget?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.KardionTarget is ICharacter kt ? $"{kt.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.KardionTarget != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.KardionTarget), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.KardionTarget, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // AnyDeadPartyMember
                if (ImGui.TreeNode("AnyDeadPartyMember"))
                {
                    CustomStyleText("Current:", SimpleTarget.AnyDeadPartyMember?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.AnyDeadPartyMember is ICharacter adpm ? $"{adpm.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.AnyDeadPartyMember != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.AnyDeadPartyMember), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.AnyDeadPartyMember, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // AnyDeadNonPartyMember
                if (ImGui.TreeNode("AnyDeadNonPartyMember"))
                {
                    CustomStyleText("Current:", SimpleTarget.AnyDeadNonPartyMember?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.AnyDeadNonPartyMember is ICharacter adnpm ? $"{adnpm.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.AnyDeadNonPartyMember != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.AnyDeadNonPartyMember), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.AnyDeadNonPartyMember, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // AnyCleansableAlly
                if (ImGui.TreeNode("AnyCleansableAlly"))
                {
                    CustomStyleText("Current:", SimpleTarget.AnyCleansableAlly?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.AnyCleansableAlly is ICharacter aca ? $"{aca.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.AnyCleansableAlly != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.AnyCleansableAlly), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.AnyCleansableAlly, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }

            if (ImGui.TreeNode("SimpleTarget HP-Based Targets"))
            {
                // LowestHPAlly
                if (ImGui.TreeNode("LowestHPAlly"))
                {
                    CustomStyleText("Current:", SimpleTarget.LowestHPAlly?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.LowestHPAlly is ICharacter lhpa ? $"{lhpa.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.LowestHPAlly != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPAlly), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPAlly, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // LowestHPAllyIfMissingHP
                if (ImGui.TreeNode("LowestHPAllyIfMissingHP"))
                {
                    CustomStyleText("Current:", SimpleTarget.LowestHPAllyIfMissingHP?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.LowestHPAllyIfMissingHP is ICharacter lhpaimhp ? $"{lhpaimhp.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.LowestHPAllyIfMissingHP != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPAllyIfMissingHP), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPAllyIfMissingHP, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // LowestHPPAlly
                if (ImGui.TreeNode("LowestHPPAlly"))
                {
                    CustomStyleText("Current:", SimpleTarget.LowestHPPAlly?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.LowestHPPAlly is ICharacter lhppa ? $"{lhppa.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.LowestHPPAlly != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPPAlly), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPPAlly, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // LowestHPPAllyIfMissingHP
                if (ImGui.TreeNode("LowestHPPAllyIfMissingHP"))
                {
                    CustomStyleText("Current:", SimpleTarget.LowestHPPAllyIfMissingHP?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.LowestHPPAllyIfMissingHP is ICharacter lhppaimhp ? $"{lhppaimhp.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.LowestHPPAllyIfMissingHP != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPPAllyIfMissingHP), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPPAllyIfMissingHP, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // LowestHPAllyOutOfParty
                if (ImGui.TreeNode("LowestHPAllyOutOfParty"))
                {
                    CustomStyleText("Current:", SimpleTarget.LowestHPAllyOutOfParty?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.LowestHPAllyOutOfParty is ICharacter lhpaop ? $"{lhpaop.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.LowestHPAllyOutOfParty != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPAllyOutOfParty), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPAllyOutOfParty, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // LowestHPAllyIfMissingHPOutOfParty
                if (ImGui.TreeNode("LowestHPAllyIfMissingHPOutOfParty"))
                {
                    CustomStyleText("Current:", SimpleTarget.LowestHPAllyIfMissingHPOutOfParty?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.LowestHPAllyIfMissingHPOutOfParty is ICharacter lhpaimhpop ? $"{lhpaimhpop.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.LowestHPAllyIfMissingHPOutOfParty != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPAllyIfMissingHPOutOfParty), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPAllyIfMissingHPOutOfParty, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // LowestHPPAllyOutOfParty
                if (ImGui.TreeNode("LowestHPPAllyOutOfParty"))
                {
                    CustomStyleText("Current:", SimpleTarget.LowestHPPAllyOutOfParty?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.LowestHPPAllyOutOfParty is ICharacter lhppop ? $"{lhppop.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.LowestHPPAllyOutOfParty != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPPAllyOutOfParty), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPPAllyOutOfParty, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                // LowestHPPAllyIfMissingHPOutOfParty
                if (ImGui.TreeNode("LowestHPPAllyIfMissingHPOutOfParty"))
                {
                    CustomStyleText("Current:", SimpleTarget.LowestHPPAllyIfMissingHPOutOfParty?.Name ?? "None");
                    CustomStyleText("Shield:", SimpleTarget.LowestHPPAllyIfMissingHPOutOfParty is ICharacter lhppaimhpop ? $"{lhppaimhpop.ShieldPercentage}%" : "N/A");
                    CustomStyleText("Health:", SimpleTarget.LowestHPPAllyIfMissingHPOutOfParty != null ? $"{MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPPAllyIfMissingHPOutOfParty), 2)}% / {MathF.Round(GetTargetHPPercent(SimpleTarget.LowestHPPAllyIfMissingHPOutOfParty, true), 2)}% (+Shield)" : "N/A");
                    ImGui.TreePop();
                }

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }
        }

        #endregion

        ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

        #region Misc

        ImGui.Text("Other");
        ImGui.Separator();

        if (ImGui.CollapsingHeader("Blue Mage Data"))
        {
            if (ImGui.TreeNode("Active Spells"))
            {
                ImGui.TextUnformatted($"{string.Join("\n", Service.Configuration.ActiveBLUSpells.Select(GetActionName).OrderBy(x => x))}");
                ImGui.TreePop();
            }

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
        }

        if (ImGui.CollapsingHeader("Miscellaneous Data"))
        {
            CustomStyleText("Countdown Active:", $"{CountdownActive}");
            CustomStyleText("Countdown Remaining:", $"{CountdownRemaining}");
            CustomStyleText("Raidwide Incoming:", $"{GroupDamageIncoming()} {(GroupDamageIncoming(out var multi) ? $"Multi: {multi}" : "")}");

            ImGui.Indent();
            if (ImGui.CollapsingHeader("Occult Crescent Job Icons"))
            {
                ImGui.Text("Icons in `ui/uld/MKDSupportJob.uld`");
                ImGui.NewLine();
                var counter = 0;
                for (var icon = 0; icon <= 25; icon++)
                {
                    if (!JobIDExtensions.GetActiveFromValue(icon))
                        continue;

                    counter++;
                    ImGui.BeginGroup();

                    ImGui.Text(
                        $"{icon}: " +
                        $"{JobIDExtensions.GetNameFromValue(icon) ?? "Unknown"}");
                    ImGui.NewLine();
                    Presets.DrawOccultJobIcon(icon);
                    ImGui.EndGroup();

                    if (counter >= 7)
                    {
                        ImGui.NewLine();
                        counter = 0;
                    }
                    else
                        ImGui.SameLine();
                }
            }
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("VFX Info"))
        {
            ImGui.Indent();

            CustomStyleText($"Shared Damage Effect On", CheckForSharedDamageEffect(out bool multihit, out var poorsap, 45) ? $"{poorsap?.Name} {GetTargetDistance(poorsap):F1}y Multi-Hit {multihit}" : "");
            CustomStyleText($"Tankbuster Detected On", $"{(TryGetTankBusterTarget(out var tankBusterTarget) ? tankBusterTarget?.Name : "")}");

            if (ImGui.CollapsingHeader("Friendly Target VFX"))
            {
                ImGuiEx.TextWrapped($"Mainly to be used with ARR and real party members since they don't actually get added to the party for some reason.");
                ImGui.Separator();
                foreach (var obj in Svc.Objects.GetBattleCharas().Where(x => x.IsFriendly()))
                {
                    ImGui.Text($"{obj.Name} ({obj.GameObjectId})");
                    DrawVFXTree(obj);
                }
            }
            if (ImGui.CollapsingHeader("Hostile Target VFX"))
            {
                foreach (var obj in Svc.Objects.Where(x => x.IsHostile()))
                {
                    ImGui.Text($"{obj.Name} ({obj.GameObjectId})");
                    DrawVFXTree(obj);
                }
            }
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("Pending HP"))
        {
            ImGui.Indent();
            foreach (var p in SimpleTargetState.TargetStates)
            {
                if (p.GameObjectID.GetObject() is IBattleChara t)
                {
                    if (ImGui.CollapsingHeader($"{t?.Name}###SimpleTarget{p.GameObjectID}"))
                    {
                        CustomStyleText($"ID", $"{p.GameObjectID}");
                        CustomStyleText($"HP", $"{p.CurrentHP} ({GetTargetHPPercent(t, forceUsePending: true):N0}%)");
                        CustomStyleText($"Object HP", $"{t.CurrentHp} ({GetTargetHPPercent(t, forceUsePending: false):N0}%)");

                        if (ImGui.CollapsingHeader($"Action Efftcts###af{t.GameObjectId}"))
                        {
                            foreach (var eff in t.Struct()->ActionEffectHandler.IncomingEffects)
                            {
                                ImGui.Separator();
                                CustomStyleText($"GS:", $"{eff.GlobalSequence}");
                                CustomStyleText($"Action:", $"{eff.ActionId.ActionName()}");
                                CustomStyleText($"Target Confirmed:", $"{eff.TargetConfirmed}");
                                CustomStyleText($"Source Confirmed:", $"{eff.SourceConfirmed}");
                                foreach (var ef in eff.Effects.Effects)
                                {
                                    if (ef.Type == 0)
                                        continue;

                                    CustomStyleText($"{(Data.ActionEffectType)ef.Type}", $"{ef.Value + ((ef.Param4 & 0x40) != 0 ? ef.Param3 * 0x10000 : 0)}");
                                }
                            }
                        }
                    }
                }
            }

            foreach (var pending in ActionWatching.PendingHPChanges)
            {
                ImGui.Text($"{pending.gameObjectId.GetObject()?.Name} {pending.gameObjectId} {pending.globalSequence}");
            }
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("Battle Data"))
        {
            CustomStyleText($"Battle Data Loaded", $"{BattleData.BattleDataLoaded}");
            CustomStyleText($"Pausing Actions:", $"{BattleData.PauseActions()}");
            CustomStyleText($"Tankbusters:", $"{BattleData.TankbusterAIDs.Count}");
            CustomStyleText($"Raidwides:", $"{BattleData.RaidwideAIDs.Count}");
            CustomStyleText($"Ignored Raidwides:", $"{BattleData.IgnoreRaidwideAIDs.Count}");
        }

        if (ImGui.CollapsingHeader("Items"))
        {
            foreach (var pot in Items.AllPots)
            {
                CustomStyleText($"{pot.Name} ({pot.RowId})", Svc.Texture.GetFromGameIcon(new() { IconId = pot.Icon }).GetWrapOrEmpty().Handle);
            }
        }

        if (ImGui.CollapsingHeader("Custom Actions"))
        {
            foreach (var act in P.CustomActions.Manager.Actions)
            {
                CustomStyleText($"{act.Name}", $"{act.Id}");
            }
        }

        if (ImGui.CollapsingHeader("Deep Dungeons"))
        {
            foreach (var pomander in Enum.GetValues<Pomanders>())
            {
                CustomStyleText($"{pomander}", $"{PomanderCount(pomander)} Usable: {GetDDItemInfo(pomander).IsUsable}");
            }
        }

        #endregion

        ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

        #region IPC

        ImGui.Text("IPC");
        ImGui.Separator();

        static void WrathIPCCallback(int cancellationReason, string extraInfo)
        {
            _wrathLease = null;
        }

        if (ImGui.CollapsingHeader("Wrath IPC"))
        {
            CustomStyleText("Wrath Leased:", _wrathLease is not null);
            if (_wrathLease is null)
            {
                ImGui.Indent();
                if (ImGui.Button("Register"))
                {
                    _wrathLease = P.IPC.RegisterForLease("WrathCombo", "WrathCombo", WrathIPCCallback);
                }
                ImGui.Unindent();
            }

            if (_wrathLease is not null)
            {
                var wrathRegistration = P.IPC.Leasing.Registrations[_wrathLease!.Value];
                CustomStyleText("Lease GUID", $"{_wrathLease}");
                CustomStyleText("Configurations: ", $"{wrathRegistration.SetsLeased}");
                CustomStyleText(
                    "Lease combos",
                    $"Combos: {CountLeaseJobCombos(wrathRegistration),-3}; " +
                    $"Variants: {FormatLeaseVariantStatus(wrathRegistration)}");

                ImGuiEx.Spacing(new Vector2(20, 20));

                if (ImGui.Button("Release"))
                {
                    P.IPC.ReleaseControl(_wrathLease.Value);
                    _wrathLease = null;
                }

                ImGui.SameLine();
                if (ImGui.Button("Set Autorot For Job"))
                {
                    P.IPC.SetCurrentJobAutoRotationReady(_wrathLease!.Value);
                }
                ImGui.SameLine();
                if (ImGui.Button("Set Autorot For WHM"))
                {
                    P.IPC.Leasing.AddRegistrationForCurrentJob(_wrathLease!.Value, jobOverride: Job.WHM);
                }

                ImGuiEx.Spacing(new Vector2(10, 10));

                if (ImGui.Button("Set Variant (current job)"))
                {
                    var result = P.IPC.SetVariantReadyForJob(
                        _wrathLease!.Value, (uint)Player.Job.GetUpgradedJob(), true);
                    Svc.Chat.Print($"SetVariantReadyForJob: {result}");
                }

                ImGui.SameLine();
                if (ImGui.Button("Clear Variant (current job)"))
                {
                    var result = P.IPC.SetVariantReadyForJob(
                        _wrathLease!.Value, (uint)Player.Job.GetUpgradedJob(), false);
                    Svc.Chat.Print($"SetVariantReadyForJob: {result}");
                }

                ImGuiEx.Spacing(new Vector2(20, 20));

                if (ImGui.Button("Mimic AutoDuty"))
                {
                    // https://github.com/ffxivcode/AutoDuty/blob/master/AutoDuty/IPC/IPCSubscriber.cs#L460
                    if (!P.IPC.IsCurrentJobAutoRotationReady())
                        P.IPC.SetCurrentJobAutoRotationReady(_wrathLease!.Value);

                    P.IPC.SetAutoRotationState(_wrathLease!.Value);
                    P.IPC.SetAutoRotationConfigState(_wrathLease!.Value, AutoRotationConfigOption.InCombatOnly, false);
                    P.IPC.SetAutoRotationConfigState(_wrathLease!.Value, AutoRotationConfigOption.AutoRez, true);
                    P.IPC.SetAutoRotationConfigState(_wrathLease!.Value, AutoRotationConfigOption.AutoRezDPSJobs, true);
                    P.IPC.SetAutoRotationConfigState(_wrathLease!.Value, AutoRotationConfigOption.IncludeNPCs, true);
                    P.IPC.SetAutoRotationConfigState(_wrathLease!.Value, AutoRotationConfigOption.DPSRotationMode, DPSRotationMode.Lowest_Current);
                    P.IPC.SetAutoRotationConfigState(_wrathLease!.Value, AutoRotationConfigOption.HealerRotationMode, HealerRotationMode.Lowest_Current);
                }
                ImGui.SameLine();
                if (ImGui.Button("Mimic Questionable"))
                {
                    // https://git.carvel.li/liza/Questionable/src/commit/de90882ecbb609c2f79fecc1ec17b751dc8763f2/Questionable/Controller/CombatModules/WrathComboModule.cs#L68
                    P.IPC.SetAutoRotationState(_wrathLease!.Value);
                    P.IPC.SetCurrentJobAutoRotationReady(_wrathLease!.Value);
                }
            }

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

            CustomStyleText("All Leases:", "");

            if (P.IPC.Leasing.Registrations.Count > 0)
            {
                ImGui.SameLine();
                if (ImGui.Button("Release All Leases"))
                {
                    P.IPC.Leasing.SuspendLeases();
                    _wrathLease = null;
                }
            }

            if (P.IPC.Leasing.Registrations.Count > 0)
            {
                foreach (var registration in P.IPC.Leasing.Registrations)
                {
                    var jobs = registration.Value.JobsControlled.Count > 0
                        ? string.Join(",", registration.Value.JobsControlled.Keys)
                        : "0";
                    var combos = CountLeaseJobCombos(registration.Value);
                    var variants = FormatLeaseVariantStatus(registration.Value);

                    CustomStyleText(
                        $"{registration.Value.PluginName}",
                        $"Configurations: {registration.Value.SetsLeased,3}; " +
                        $"Auto-Rotation: {registration.Value.AutoRotationControlled.Count > 0}");

                    ImGui.NewLine();
                    ImGuiEx.Spacing(new Vector2(10, 0));
                    ImGui.SameLine();
                    if (ImGui.Button("Release##releaseFromList" + registration.Key))
                    {
                        P.IPC.ReleaseControl(registration.Key);
                    }
                    ImGui.SameLine();

                    CustomStyleText("",
                        $"Jobs: {jobs,-30} Combos: {combos,-3}; Variants: {variants}");
                    CustomStyleText("", $"Created: {" ",-24} {registration.Value.Created:yyyy-MM-ddTHH:mm:ss}");
                }
            }
            else
            {
                CustomStyleText("No current leases.", "");
            }

            for (uint i = 0; i <= 23; i++)
            {
                var names = P.IPCSearch.TryGetOccultParentComboName(i, out var s);
                if (_wrathLease is { } l)
                    if (ImGui.Button($"Set Phantom Job {s}"))
                    {
                        P.IPC.SetOccultReadyForPhantomJob(l, i, true);
                    }
                if (names)
                {
                    ImGui.Text($"{s}");
                    var p = P.IPCSearch.GetOccultOptionNames(i);
                    foreach (var st in p)
                    {
                        ImGui.Text($"- {st}");
                    }
                }
            }

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
        }

        if (ImGui.CollapsingHeader("Orbwalker IPC"))
        {
            CustomStyleText("Plugin Installed & On:", $"{OrbwalkerIPC.IsEnabled}");
            if (OrbwalkerIPC.IsEnabled)
            {
                CustomStyleText("Version:", $"{OrbwalkerIPC.InstalledVersion}");
                CustomStyleText("Plugin Enabled:", OrbwalkerIPC.PluginEnabled());

                ImGui.Indent();
                if (ImGui.Button("Set Enabled"))
                {
                    OrbwalkerIPC.SetPluginEnabled(!OrbwalkerIPC.PluginEnabled());
                }
                ImGui.Unindent();

                CustomStyleText("Can OrbWalk:", OrbwalkerIPC.CanOrbwalk);
                var jobs = OrbwalkerIPC.EnabledJobs();
                CustomStyleText("Orbwalking Jobs:", string.Join(", ", jobs));

                ImGui.Indent();
                if (ImGui.Button("Toggle Current Job Enabled"))
                {
                    OrbwalkerIPC.SetEnabledJob((uint)Player.Job, jobs.All(x => x != (int)Player.Job));
                }
                ImGui.Unindent();
            }
        }

        if (ImGui.CollapsingHeader("Action Request"))
        {
            ImGui.Indent();
            ActionRequestDebugUI.Draw();
            ImGui.Unindent();
        }

        #endregion

        ImGuiEx.Spacing(new Vector2(0, SpacingMedium));

        #region Hidden Features

        if (ImGui.Checkbox("Show Hidden Features",
                ref Service.Configuration.ShowHiddenFeatures))
            Service.Configuration.Save();

        Widgets.HelpMarker("Some features can be marked as hidden, and will only be shown if this setting is enabled.\nThis is here instead of on the Settings tab while this behavior is still early in its life, and to keep such features more secretive.");

        ImGui.SameLine();
        ImGui.TextColored(Theme.TextMuted, "(Do NOT publicly direct users to this setting!)");
        if (Service.Configuration.ShowHiddenFeatures)
        {
            ImGui.Indent();
            ImGuiEx.TextWrapped(Theme.TextMuted,
                "Hidden Features are minor one-offs that are not priorities for dev time.\n" +
                "Do not request new ones or maintenance for existing ones publicly.\n" +
                "Do not expect Hidden Features to be maintained or even stick around after they cease to be applicable.");
            ImGui.Unindent();
        }

        #endregion
    }

    private static unsafe void DrawTargetInfo(IGameObject? target)
    {
        if (target is not null)
        {
            bool? foundSheet = null;
            BNpcBase? battleNPCRow = null;
            if (ActionWatching.BNPCSheet.TryGetValue(target.BaseId,
                    out var sheetRow))
            {
                battleNPCRow = sheetRow;
                foundSheet = true;
            }
            else
                foundSheet = false;

            CustomStyleText("Name:", target?.Name);
            CustomStyleText("Nameplate:", target?.GetNameplateKind().ToString());
            CustomStyleText("NamePlate Icon ID:", GetNamePlateIconId(target));
            CustomStyleText("Treasure Hunt Order:", GetTreasureHuntOrder(target));
            CustomStyleText("Rank:", $"{battleNPCRow?.Rank.ToString() ?? "null"} (found sheet: {(foundSheet is true ? "yes" : "no")})");
            CustomStyleText("Health:", $"{GetTargetCurrentHP(target, forceUsePending: false):N0} / {GetTargetMaxHP(target):N0} ({MathF.Round(GetTargetHPPercent(target, forceUsePending: false), 2)}%)");
            CustomStyleText("Health (with pending):", $"{GetTargetCurrentHP(target, forceUsePending: true):N0} / {GetTargetMaxHP(target):N0} ({MathF.Round(GetTargetHPPercent(target, forceUsePending: true), 2)}%)");
            CustomStyleText("Distance:", $"{MathF.Round(GetTargetDistance(target), 2)}y");
            CustomStyleText("Hitbox Radius:", target?.HitboxRadius);
            CustomStyleText("In Melee Range:", InMeleeRange());
            CustomStyleText("Height Difference:", $"{MathF.Round(GetTargetHeightDifference(target), 2)}y");
            CustomStyleText("Relative Position:", AngleToTarget(target).ToString());
            CustomStyleText("Requires Positionals:", TargetNeedsPositionals(target));
            CustomStyleText("Is Invincible:", (target as IBattleChara)?.IsInvincible);
            CustomStyleText("Is Hostile:", target?.IsHostile());
            CustomStyleText("Is Friendly:", (target as IBattleChara)?.IsFriendly());
            CustomStyleText("Is Boss:", (target as IBattleChara)?.IsBoss());
            CustomStyleText("In Boss Encounter:", InBossEncounter());

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));

            if (ImGui.TreeNode("Cast Data"))
            {
                if (target is IBattleChara castChara)
                {
                    CustomStyleText("Cast Action:", castChara.CastActionId == 0
                        ? string.Empty
                        : $"{(string.IsNullOrEmpty(GetActionName(castChara.CastActionId))
                            ? "Unknown"
                            : GetActionName(castChara.CastActionId))} (ID: {castChara.CastActionId})");
                    CustomStyleText("Cast Time:", $"{castChara.CurrentCastTime:F2} / {castChara.TotalCastTime:F2}");

                    // Extract Lumina Data
                    var charaSpell = castChara.CastActionId > 0
                        ? Svc.Data.GetExcelSheet<Action>()?.GetRowOrDefault(castChara.CastActionId)
                        : null;

                    CustomStyleText("Cast 100ms:", $"{charaSpell?.Cast100ms * 0.1f ?? 0f:F2} + {charaSpell?.ExtraCastTime100ms * 0.1f ?? 0f:F2}");
                    CustomStyleText("Cast Type:", $"{charaSpell?.CastType ?? 0}");
                    CustomStyleText("Action Type:", $"{castChara.CastActionType}");
                    CustomStyleText("Action Range:", $"{GetActionRange(charaSpell?.RowId ?? 0)}y");
                    CustomStyleText("Effect Range:", $"{charaSpell?.EffectRange ?? 0}y");
                    CustomStyleText("Interruptible:", $"{castChara.IsCastInterruptible}");

                    Util.ShowObject(castChara.Struct()->CastInfo);
                }
                else CustomStyleText("No valid target.", "");

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }

            if (ImGui.TreeNode("Object Data"))
            {
                CustomStyleText("Data/BaseId:", target?.BaseId);

                // Display 'EntityId' only if it differs from 'GameObjectId'
                if (target is not null && target.EntityId != target.GameObjectId)
                {
                    CustomStyleText("EntityId:", target.EntityId);
                    ImGuiEx.InfoMarker("EntityId does not match ObjectId.\nThis object may have special interactivity rules.");
                }

                CustomStyleText("ObjectId:", target?.GameObjectId);
                CustomStyleText("NameId:", target?.GetNameId());
                CustomStyleText("ObjectKind:", target?.ObjectKind);
                CustomStyleText("ObjectSubKind:", target?.SubKind);
                CustomStyleText("ObjectType:", target?.GetType()?.Name);

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }

            if (ImGui.TreeNode("Enmity Data"))
            {
                CustomStyleText($"Highest Enmity DPS:", $"{StrongestDPS()?.Name}");

                if (ImGui.TreeNode("Enmity Table"))
                {
                    foreach (var h in EnmityDictParty)
                    {
                        CustomStyleText($"{Svc.Objects.SearchById(h.Key).Name}:", $"{h.Value}%");
                    }

                    ImGui.TreePop();
                }

                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }



            if (ImGui.TreeNode("Enemies Near Target"))
            {
                var enemies = Svc.Objects
                .OfType<IBattleNpc>()
                .Where(x => x.ObjectKind == ObjectKind.BattleNpc &&
                            x.IsTargetable &&
                            !x.IsDead &&
                            x.Struct()->BattleNpcSubKind is BattleNpcSubKindCS.Combatant or BattleNpcSubKindCS.BNpcPart);

                foreach (var enemy in enemies)
                {
                    if (!enemy.Character()->InCombat) continue;
                    if (enemy.GameObjectId == target?.GameObjectId) continue;

                    var dist = MathF.Round(GetTargetDistance(enemy, target), 2);
                    CustomStyleText($"{enemy.Name} ({enemy.GameObjectId}):", $"{dist}y");
                }

                ImGui.TreePop();
            }

            if (ImGui.TreeNode("Statuses"))
            {
                DrawStatuses(target);
                ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
                ImGui.TreePop();
            }

            DrawVFXTree(target);

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
        }
    }

    private static void DrawVFXTree(IGameObject? obj)
    {
        if (ImGui.TreeNode($"VFX Data###{obj.GameObjectId}"))
        {
            ImGui.Text($"VFX for Target (ObjectId: {obj!.GameObjectId}):");
            if (VfxManager.TryGetVfxFor(obj!.GameObjectId, out var vfxList, true))
            {
                foreach (var vfx in vfxList)
                {
                    CustomStyleText($"Path: {vfx.Path}{(IsTankBusterEffectPath(vfx) ? " (Tank Buster)" : "")}", $"Age: {vfx.AgeSeconds:N1}s");
                    ImGui.SameLine();
                    if (ImGui.Button($"Copy Path###{vfx.Path}{obj.GameObjectId}"))
                    {
                        ImGui.SetClipboardText(vfx.Path);
                        Notify.Success($"{vfx.Path} copied.");
                    }
                }
            }
            else
            {
                ImGui.TextUnformatted("No VFX data tracked for target.");
            }

            ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
            ImGui.TreePop();
        }
    }

    // Custom 2-Column Styling
    internal static void CustomStyleText(string firstColumn, object? secondColumn, bool useMonofont = false, Vector4? optionalColor = null)
    {
        ImGui.Columns(2, border: false);
        if (!string.IsNullOrEmpty(firstColumn))
        {
            ImGui.TextUnformatted(firstColumn);
        }

        ImGui.NextColumn();

        // Optional Color
        Vector4 textColor = optionalColor ?? Theme.TextMuted;
        ImGui.PushStyleColor(ImGuiCol.Text, textColor);

        // Optional Monofont
        if (useMonofont) ImGui.PushFont(UiBuilder.MonoFont);
        if (secondColumn is ImTextureID tex)
            ImGui.Image(tex, new Vector2(28f.Scale()));
        else
            ImGui.TextWrapped(secondColumn?.ToString() ?? string.Empty);
        if (useMonofont) ImGui.PopFont();

        ImGui.PopStyleColor();
        ImGui.Columns(1);
    }

    private unsafe static void DrawStatuses(IGameObject? target)
    {
        if (target is IBattleChara tar)
        {
            CustomStyleText($"Count:", $"{target.SafeStatusList?.Count(x => x.StatusId != 0)}");
            CustomStyleText($"NumValid:", $"{tar.Struct()->StatusManager.NumValidStatuses}");
            CustomStyleText($"StatusCapped:", $"{tar.IsStatusCapped}");
            foreach (Status? status in tar.SafeStatusList)
            {
                // Set Status
                string statusId = status.StatusId.ToString();
                string statusName = status.Name ?? string.Empty;

                // Set Source Name
                string sourceName = status.SourceId != tar.GameObjectId
                    ? status.SourceObject?.Name?.ToString() ?? string.Empty
                    : string.Empty;

                // Set Duration
                float statusDuration = status.RemainingTimeOrZero();
                string formattedDuration = $"{SymbolDuration} {(statusDuration >= 60f
                    ? $"{(int)(statusDuration / 60f)}m"
                    : $"{statusDuration:F1}s")}";

                // Set Parameter
                string formattedParam = status.Param > 0
                    ? $"{SymbolParameter} {status.Param}"
                    : string.Empty;

                // Build First Column
                string firstColumn = (string.IsNullOrEmpty(statusName), string.IsNullOrEmpty(sourceName)) switch
                {
                    (false, false) => $"{sourceName} → {statusName}:", // Both Exist
                    (false, true) => $"{statusName}:",                // Only 'statusName'
                    (true, false) => $"{sourceName} → {UnknownName}", // Only 'sourceName'
                    (true, true) => UnknownName                      // Neither
                };

                // Build Second Column
                var secondColumn = new StringBuilder();
                secondColumn.Append(statusId.PadRight(WidthStatusId));
                secondColumn.Append(formattedDuration.PadRight(WidthStatusDuration));
                secondColumn.Append(formattedParam);

                // Print
                CustomStyleText(firstColumn, secondColumn, useMonofont: true);
            }
        }
        ImGuiEx.Spacing(new Vector2(0f, SpacingSmall));
    }

    private static void DisableDebugConfig()
    {
        _debugConfig = string.Empty;
        DebugConfig = false;
        _wrathLease = null;
        Service.Configuration =
            _previousConfig ??
            Svc.PluginInterface.GetPluginConfig() as Configuration ??
            new Configuration();
        _previousConfig = null;

        P.IPC = Provider.Init();
        AutoRotationController.cfg = null;
        UpdateCaches(true, true, false);
    }

    public new static void Dispose()
    {
        DisableDebugConfig();
    }
}
