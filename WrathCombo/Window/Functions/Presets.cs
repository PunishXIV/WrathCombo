using Dalamud.Game.Config;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using ECommons;
using ECommons.DalamudServices;
using ECommons.ExcelServices;
using ECommons.GameHelpers;
using ECommons.ImGuiMethods;
using ECommons.Logging;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using WrathCombo.Attributes;
using WrathCombo.Combos.PvE;
using WrathCombo.Combos.PvE.Content.DeepDungeons;
using WrathCombo.Combos.PvP;
using WrathCombo.Core;
using WrathCombo.CustomComboNS.Functions;
using WrathCombo.Data;
using WrathCombo.Extensions;
using WrathCombo.Native;
using WrathCombo.Resources.Localization.UI.Features;
using WrathCombo.Resources.Localization.UI.Misc;
using WrathCombo.Resources.Localization.UI.Settings;
using WrathCombo.Services;
using static WrathCombo.Attributes.PossiblyRetargetedAttribute;
using static WrathCombo.Core.PresetStorage;
using static WrathCombo.CustomComboNS.Functions.Jobs;
namespace WrathCombo.Window.Functions;

internal class Presets : ConfigWindow
{
    private static uint? SelectedAction;
    private static bool DragDropMode;
    private static uint HiddenSlots;
    private const UiControlOption HotbarSetting = UiControlOption.HotbarEmptyVisible;
    private static bool _animFrame = false;
    public static bool UpdateDue = true;
    internal static Dictionary<Preset, bool> GetJobAutorots
    {
        get
        {
            field ??= [];

            if (UpdateDue)
            {
                field = P.IPCSearch.AutoActions.Where(kvp =>
                {
                    var preset = kvp.Key;
                    var attrs = preset.Attributes();

                    // PvP check
                    if (attrs.IsPvP != CustomComboFunctions.InPvP())
                        return false;

                    // Job check (including upgraded job)
                    var job = attrs.JobInfo.Job;
                    if (Player.Job != job && Player.Job.GetUpgradedJob() != job)
                        return false;

                    // Enabled & active
                    if (!kvp.Value || !CustomComboFunctions.IsEnabled(preset))
                        return false;

                    // Only top-level presets
                    if (attrs.Parent != null)
                        return false;

                    return true;
                })
                .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

                UpdateDue = false;
            }

            return field;
        }
    }

    internal static void DrawPreset(Preset preset, PresetData presetData)
    {
        bool enabled = PresetStorage.IsEnabled(preset);
        var conflicts = presetData.Conflicts;
        var parent = presetData.Parent;
        var blueAttr = presetData.BlueInactive;
        var presetName = presetData.Name;
        var comboType = presetData.ComboType;

        ImGui.Spacing();

        if (parent?.Attributes().ComboType is ComboType.AdvancedDPS)
            DrawBurstAttribute(presetData);

        if (presetData.AutoAction != null && (!presetData.IsPvP || HiddenFeaturesData.FeaturesEnabled))
        {
            Service.Configuration.AutoActions.TryAdd(preset, false);

            var label = "Auto-Mode";
            var labelSize = ImGui.CalcTextSize(label);

            // Right-aligned: switch, label, help marker. The row's width is
            // measured, not guessed, so it stays aligned at any UI scale.
            var rowGap = Theme.Px(Theme.Space.Sm);
            var switchWidth = ImGui.GetFrameHeight() * 0.8f * 1.8f;
            // (plus the plug glyph that follows the switch while another
            // plugin controls the preset)
            var rowWidth = switchWidth + P.UIHelper.ControlledSuffixWidth(preset) +
                           rowGap + labelSize.X + rowGap + ImGui.GetFrameHeight();
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() +
                                Math.Max(0f, ImGui.GetContentRegionAvail().X - rowWidth));

            bool autoOn = Service.Configuration.AutoActions[preset];
            if (P.UIHelper.ShowIPCControlledCheckboxIfNeeded
                ($"###AutoAction{preset}", ref autoOn, preset, false))
                ToggleAutoModeForPreset(preset);
            ImGui.SameLine(0, rowGap);
            ImGui.AlignTextToFramePadding();
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.TextMuted))
                ImGui.Text(label);
            Widgets.HelpMarker(FeaturesUI.Hover_AutoMode);
            ImGui.Separator();
        }

        var ipcControl = P.UIHelper.PresetControlled(preset);
        if (ipcControl is not null)
            enabled = ipcControl.Value.enabled;

        if (comboType is (ComboType.AdvancedDPS or ComboType.SimpleDPS or ComboType.SimpleHealing or ComboType.AdvancedHealing) || (presetData.IsOccultCrescent && presetData.Parent is null))
            if (ipcControl is not null)
                P.UIHelper.ShowIPCControlledIndicatorIfNeeded(preset);

        if (IsSearching)
            presetName = preset.NameWithFullLineage(presetData.JobInfo.Job);

        if (P.UIHelper.ShowIPCControlledCheckboxIfNeeded
            ($"{presetName}###{preset}", ref enabled, preset, true))
        {
            PresetStorage.TogglePreset(preset);
            // A little feedback: the card flashes
            if (enabled)
                Widgets.FlashCard(presetData.RootParent);
        }

        DrawRetargetedAttribute(presetData);

        var customMode = CustomActionHelper.GetTypeByAttribute(presetData.AutoAction);
        DrawReplaceAttribute(presetData, customMode);

        if (DrawRoleIcon(presetData))
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() - 8f.Scale());

        if (DrawOccultJobIcon(presetData))
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() - 8f.Scale());

        Vector2 length = new();
        using (var styleCol = ImRaii.PushColor(ImGuiCol.Text, Theme.TextMuted))
        {
            if (FeaturesWindow.CurrentPreset != -1)
            {
                string idForShow;
                if (Service.Configuration.UIShowPresetIDs)
                {
                    var idToShow = ((int)preset).ToString();
                    idForShow = $"#{idToShow}:".PadLeft(8);
                }
                else
                {
                    idForShow = " ".PadLeft(10);
                }
                // (the preset id is secondary to the description beside it)
                using (ImRaii.PushColor(ImGuiCol.Text, Theme.TextFaint))
                    ImGui.Text(idForShow);
                length = ImGui.CalcTextSize(idForShow);
                ImGui.SameLine();
                ImGui.PushItemWidth(length.Length());
            }

            ImGui.TextWrapped($"{presetData.Description}");

            if (presetData.HoverText != null)
            {
                if (ImGui.IsItemHovered())
                {
                    ImGui.BeginTooltip();
                    ImGui.TextUnformatted(presetData.HoverText);
                    ImGui.EndTooltip();
                }
            }
        }


        ImGui.Spacing();

        if (conflicts.Length > 0)
        {
            using (Widgets.Card($"conflicts{preset}", Theme.Space.Sm,
                       Theme.WithAlpha(Theme.Danger, 0.10f),
                       Theme.WithAlpha(Theme.Danger, 0.40f), raised: false))
            {
                ImGui.TextColored(Theme.Danger, FeaturesUI.Label_ConflictsWith);
                ImGui.Indent();
                foreach (var conflict in conflicts)
                    ImGuiEx.Text(GradientColor.Get(
                            Theme.Danger,
                            CustomComboFunctions.IsEnabled(conflict)
                                ? Theme.Success
                                : Theme.Danger, 1500),
                        $"- {conflict.NameWithFullLineage(presetData.JobInfo.Job)}");
                ImGui.Unindent();
            }
            ImGui.Spacing();
        }

        if (blueAttr != null)
        {
            blueAttr.GetActions();
            if (blueAttr.Actions.Count > 0)
            {
                var tone = blueAttr.NoneSet ? Theme.Danger : Theme.Warning;
                using (Widgets.Card($"blu{preset}", Theme.Space.Sm,
                           Theme.WithAlpha(tone, 0.10f),
                           Theme.WithAlpha(tone, 0.40f), raised: false))
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, tone);
                    ImGui.Text($"{(blueAttr.NoneSet ? FeaturesUI.Warning_BLUNoSpells : FeaturesUI.Warning_BLUMissingSpells)}");
                    ImGui.PopStyleColor();
                    foreach (var act in blueAttr.Actions)
                    {
                        var name = act.ActionName();
                        var idx = BlueMageService.GetBLUIndex(act);
                        string text = $"#{idx} {name}";
                        using (ImRaii.PushColor(ImGuiCol.Text, !BlueMageService.SpellUnlocked(act) ? Theme.Danger : Theme.Warning))
                        {
                            ImGui.Text($"- {text}");
                        }
                        if (ImGui.IsItemHovered())
                        {
                            ImGui.BeginTooltip();
                            ImGui.TextUnformatted($"{(!BlueMageService.SpellUnlocked(act) ? "Spell Not Learned" : BlueMageService.HasFreeSpellSlot() ? "Click to Assign" : "No Free Spell Slots")}");
                            ImGui.EndTooltip();

                            if (!BlueMageService.SpellUnlocked(act) || !BlueMageService.HasFreeSpellSlot())
                                continue;

                            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                            {
                                BlueMageService.AssignSpell(act);
                                BlueMageService.PopulateBLUSpells();
                            }
                        }

                    }
                }
                ImGui.Spacing();
            }

            else
            {
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Success);
                ImGui.Text(FeaturesUI.Info_BLUAllGoodSpells);
                ImGui.PopStyleColor();
            }
        }

        // Draw UserOpts
        if (enabled)
        {
            if (!presetData.IsPvP)
            {
                switch (presetData.JobInfo.Job)
                {
                    case Job.ADV:
                        {
                            All.Config.Draw(preset);
                            Bozja.Config.Draw(preset);
                            Variant.Config.Draw(preset);
                            OccultCrescent.Config.Draw(preset);
                            DeepDungeons.Config.Draw(preset);
                            break;
                        }
                    case Job.AST: AST.Config.Draw(preset); break;
                    case Job.BLM: BLM.Config.Draw(preset); break;
                    case Job.BLU: BLU.Config.Draw(preset); break;
                    case Job.BRD: BRD.Config.Draw(preset); break;
                    case Job.BST: BST.Config.Draw(preset); break;
                    case Job.DNC: DNC.Config.Draw(preset); break;
                    case Job.MIN: DOL.Config.Draw(preset); break;
                    case Job.DRG: DRG.Config.Draw(preset); break;
                    case Job.DRK: DRK.Config.Draw(preset); break;
                    case Job.GNB: GNB.Config.Draw(preset); break;
                    case Job.MCH: MCH.Config.Draw(preset); break;
                    case Job.MNK: MNK.Config.Draw(preset); break;
                    case Job.NIN: NIN.Config.Draw(preset); break;
                    case Job.PCT: PCT.Config.Draw(preset); break;
                    case Job.PLD: PLD.Config.Draw(preset); break;
                    case Job.RPR: RPR.Config.Draw(preset); break;
                    case Job.RDM: RDM.Config.Draw(preset); break;
                    case Job.SAM: SAM.Config.Draw(preset); break;
                    case Job.SCH: SCH.Config.Draw(preset); break;
                    case Job.SGE: SGE.Config.Draw(preset); break;
                    case Job.SMN: SMN.Config.Draw(preset); break;
                    case Job.VPR: VPR.Config.Draw(preset); break;
                    case Job.WAR: WAR.Config.Draw(preset); break;
                    case Job.WHM: WHM.Config.Draw(preset); break;
                    default:
                        break;
                }
            }
            else
            {
                switch (presetData.JobInfo.Job)
                {
                    case Job.ADV: PvPCommon.Config.Draw(preset); break;
                    case Job.AST: ASTPvP.Config.Draw(preset); break;
                    case Job.BLM: BLMPvP.Config.Draw(preset); break;
                    case Job.BRD: BRDPvP.Config.Draw(preset); break;
                    case Job.DNC: DNCPvP.Config.Draw(preset); break;
                    case Job.DRG: DRGPvP.Config.Draw(preset); break;
                    case Job.DRK: DRKPvP.Config.Draw(preset); break;
                    case Job.GNB: GNBPvP.Config.Draw(preset); break;
                    case Job.MCH: MCHPvP.Config.Draw(preset); break;
                    case Job.MNK: MNKPvP.Config.Draw(preset); break;
                    case Job.NIN: NINPvP.Config.Draw(preset); break;
                    case Job.PCT: PCTPvP.Config.Draw(preset); break;
                    case Job.PLD: PLDPvP.Config.Draw(preset); break;
                    case Job.RPR: RPRPvP.Config.Draw(preset); break;
                    case Job.RDM: RDMPvP.Config.Draw(preset); break;
                    case Job.SAM: SAMPvP.Config.Draw(preset); break;
                    case Job.SCH: SCHPvP.Config.Draw(preset); break;
                    case Job.SGE: SGEPvP.Config.Draw(preset); break;
                    case Job.SMN: SMNPvP.Config.Draw(preset); break;
                    case Job.VPR: VPRPvP.Config.Draw(preset); break;
                    case Job.WAR: WARPvP.Config.Draw(preset); break;
                    case Job.WHM: WHMPvP.Config.Draw(preset); break;
                    default:
                        break;
                }
            }

        }

        ImGui.Spacing();
        FeaturesWindow.CurrentPreset++;

        presetChildren.TryGetValue(preset, out var children);

        // During a tutorial the Advanced Modes show just their cards, not
        // their many options, so the page stays short enough for the tour to
        // point at the cards around them
        var collapsedForTutorial = Tutorial.Active && presetData.Parent is null &&
                                   comboType is ComboType.AdvancedDPS or ComboType.AdvancedHealing;

        if (children != null)
        {
            if ((enabled || !Service.Configuration.HideChildren) && !collapsedForTutorial)
            {
                // A thin guide line down the left of the nested options ties
                // them to their parent
                var guideTop = ImGui.GetCursorScreenPos();
                var guideX = guideTop.X + Theme.Px(5f);

                ImGui.Indent();

                foreach (var (childPreset, childInfo) in children)
                {
                    if (childInfo.ShouldBeHidden) continue;

                    if (presetChildren.TryGetValue(childPreset, out var grandchildren))
                    {
                        Action draw = () => DrawPreset(childPreset, childInfo);

                        // (ignored during a tutorial, so whatever it points at is shown)
                        if (Service.Configuration.HideConflictedCombos && !Tutorial.Active)
                        {
                            var conflictOriginals = childInfo.Conflicts;    // Presets that are contained within a ConflictedAttribute

                            if (!ConflictingCombos.Where(x => x == childPreset || x == preset).Any() || conflictOriginals.Length == 0)
                            {
                                draw();
                                if (grandchildren.Length > 0)
                                    ImGui.Spacing();
                                continue;
                            }

                            if (conflictOriginals.Any(CustomComboFunctions.IsEnabled))
                            {
                                // Keep conflicted items in the counter
                                FeaturesWindow.CurrentPreset += 1 + AllChildren(presetChildren[childPreset].ToArray());
                            }
                            else
                            {
                                draw();
                                if (grandchildren.Length > 0)
                                    ImGui.Spacing();
                            }
                        }
                        else
                        {
                            draw();
                            if (grandchildren.Length > 0)
                                ImGui.Spacing();
                        }
                    }
                }

                ImGui.Unindent();

                var guideBottom = ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().ItemSpacing.Y;
                if (guideBottom - guideTop.Y > Theme.Px(4f))
                    ImGui.GetWindowDrawList().AddRectFilled(
                        new Vector2(guideX, guideTop.Y),
                        new Vector2(guideX + Theme.Px(1.5f), guideBottom),
                        Theme.U32(Theme.Border));
            }
            else
            {
                FeaturesWindow.CurrentPreset += AllChildren(presetChildren[preset].ToArray());

            }
        }
    }

    public static void DrawDragDrop()
    {
        try
        {
            if (!Player.Available)
                return;

            if (SelectedAction is { } act)
            {
                var mousePos = ImGui.GetMousePos();
                mousePos.X -= 5;
                mousePos.Y -= 5;

                ImGui.SetNextWindowPos(mousePos);
                ImGui.SetNextWindowBgAlpha(0.5f);

                ImGui.Begin(
                    $"{act}DragDrops",
                    ImGuiWindowFlags.NoDecoration |
                    ImGuiWindowFlags.AlwaysAutoResize);

                ushort icon = (ushort)(act >= All.SingleTargetDPS ? 1 : Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRow(act).Icon);
                IDalamudTextureWrap? texture;
                if (act >= All.SingleTargetDPS)
                {
                    P.CustomActions.Manager.IconTextures[P.CustomActions.Manager.Actions.First(x => x.Id == act).IconId].TryGetWrap(out texture, out _);
                }
                else
                {
                    texture = Svc.Texture.GetFromGameIcon(new(icon)).GetWrapOrEmpty();
                }

                if (texture is not null)
                    ImGui.Image(texture.Handle, new(50f.Scale()));

                ImGui.End();

                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) || (ImGui.IsMouseReleased(ImGuiMouseButton.Left) && DragDropMode))
                {
                    if (P.CustomActions.HoveredSlot != null)
                    {
                        unsafe
                        {
                            var val = P.CustomActions.HoveredSlot.Value;
                            RaptureHotbarModule.Instance()->Hotbars[val.Hotbar].Slots[val.Slot].Set(RaptureHotbarModule.HotbarSlotType.Action, act);
                            var actualSlot = RaptureHotbarModule.Instance()->Hotbars[val.Hotbar].Slots[val.Slot];
                            RaptureHotbarModule.Instance()->WriteSavedSlot(Player.ClassJob.RowId, (uint)val.Hotbar, (uint)val.Slot, &actualSlot, false, CustomComboFunctions.InPvP());
                        }
                    }
                    SelectedAction = null;
                    DragDropMode = false;
                    Svc.GameConfig.Set(HotbarSetting, HiddenSlots);
                }
            }
        }
        catch (Exception ex)
        {
            ex.Log();
        }
    }

    private static void DrawBurstAttribute(PresetData presetData)
    {

        if (!Service.Configuration.BurstPresets.ContainsKey(presetData.Preset))
        {
            Service.Configuration.BurstPresets.Add(presetData.Preset, true);
            Service.Configuration.Save();
        }

        bool val = Service.Configuration.BurstPresets[presetData.Preset];

        // A square toggle: green with a bolt when included, red with a ban mark
        // when excluded. The glyph differs so it never relies on colour alone.
        var burstId = $"###BurstCustom{presetData.Preset}";
        var squareSize = new Vector2(ImGui.GetFrameHeight());
        var squarePos = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton(burstId, squareSize))
        {
            Service.Configuration.BurstPresets[presetData.Preset] = !val;
            Service.Configuration.Save();
        }

        var burstHover = Anim.ForItem(Anim.Hover, ImGui.IsItemHovered());
        var burstFocused = Widgets.HasNavFocus();
        var tone = val ? Theme.Success : Theme.Danger;
        var burstRounding = Theme.Px(Theme.Radius.Sm);
        var burstDraw = ImGui.GetWindowDrawList();
        burstDraw.AddRectFilled(squarePos, squarePos + squareSize,
            Theme.U32(Theme.Lerp(Theme.WithAlpha(tone, 0.85f), Vector4.One, 0.12f * burstHover)),
            burstRounding);
        var glyph = (val ? FontAwesomeIcon.Bolt : FontAwesomeIcon.Ban).ToIconString();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyphSize = ImGui.CalcTextSize(glyph);
            burstDraw.AddText(squarePos + (squareSize - glyphSize) / 2f,
                Theme.U32(Theme.Bg), glyph);
        }
        if (burstFocused)
            Widgets.FocusRing(squarePos, squarePos + squareSize, burstRounding);

        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.TextUnformatted(FeaturesUI.Hover_BurstToggle);
            ImGui.Text(val ? FeaturesUI.IncludedBurst : FeaturesUI.ExcludedBurst);
            ImGui.EndTooltip();
        }
        ImGui.SameLine();
    }

    private static void DrawReplaceAttribute(PresetData presetData, CustomActionType customActMode)
    {
        if (presetData.ReplaceSkill is ReplaceSkillAttribute att)
        {
            bool customEnabled = CustomActionHelper.CustomActionEnabled(customActMode);
            List<uint> icons = new();
            List<uint> actionIDs = new();
            List<string> actionNames = new();
            if (customEnabled)
            {
                if (P.CustomActions.Manager.Actions.TryGetFirst(x => x.Id == CustomActionHelper.GetActionId(customActMode), out var customAct))
                {
                    icons = new() { customAct.IconId };
                    actionIDs = new() { customAct.Id };
                    actionNames = new() { customAct.Name };
                }
            }
            else
            {
                icons = att.ActionIcons;
                actionIDs = att.ActionIDs;
                actionNames = att.ActionNames;
            }
            float iconSize = icons.Select(x => new Vector2(30f) * ImGui.GetIO().FontGlobalScale).First().X;
            float spacing = 4f.Scale();
            float totalWidth = icons.Count * iconSize
                 + Math.Max(0, icons.Count - 1) * spacing;
            var edge = ImGui.GetWindowContentRegionMax().X - 24f.Scale() - ImGui.CalcTextSize($"{MiscUI.Replaces}:").X;
            float start = edge - totalWidth;

            if (ImGui.GetIO().MouseDownDuration[0] > 0.5f)
                DragDropMode = true;

            ImGui.SameLine(start);
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.TextMuted))
                ImGui.Text($"{MiscUI.Replaces}:");
            ImGui.SameLine(0, spacing);
            foreach (var icon in icons)
            {
                var img = customEnabled ? P.CustomActions.Manager.IconTextures[icon].GetWrapOrDefault() : Svc.Texture.GetFromGameIcon(new(icon)).GetWrapOrEmpty();
                if (img is not null)
                {
                    ImGui.Image(img.Handle, (new Vector2(30f)) * ImGui.GetIO().FontGlobalScale);
                    if (icon == icons[0])
                        Tutorial.ReportReplaceIcon(presetData.Preset,
                            ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
                    DrawIconFrame(ImGui.IsItemHovered());
                }
                var indexOfIcon = icons.IndexOf(icon);
                var skillName = actionNames[indexOfIcon];
                if (ImGui.IsItemHovered())
                {
                    if (Player.Available)
                    {
                        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                        {
                            Svc.GameConfig.TryGet(HotbarSetting, out HiddenSlots);
                            Svc.Log.Debug($"User has slots {(HiddenSlots == 0 ? "hidden" : "shown")}");
                        }
                        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
                        {
                            SelectedAction = actionIDs[indexOfIcon];
                            Svc.GameConfig.Set(HotbarSetting, 1);
                        }
                    }

                    ImGui.BeginTooltip();
                    ImGui.TextUnformatted($"{skillName}");
                    ImGui.EndTooltip();
                }

                if (icon != icons[^1])
                    ImGui.SameLine(0, spacing);

            }
        }
    }


    /// <summary>
    ///     A rounded frame around the icon just drawn, in the accent gradient
    ///     while hovered, so the draggable action icons read as interactive.
    /// </summary>
    private static void DrawIconFrame(bool hovered)
    {
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var rounding = Theme.Px(Theme.Radius.Sm);

        ImGui.GetWindowDrawList().AddRect(min, max, Theme.U32(Theme.Border),
            rounding, ImDrawFlags.None, 1f);
        if (hovered)
            Widgets.GradientOutline(min, max, rounding, Theme.Px(1.5f));
    }

    public static void DrawRetargetedSymbolForSettingsPage() =>
        DrawRetargetedAttribute(
            firstLine: SettingsUI.HelpText_Retargetting1,
            secondLine: SettingsUI.HelpText_Retargetting2,
            thirdLine: SettingsUI.HelpText_Retargetting3);


    private static void DrawRetargetedAttribute
    (PresetData? presetdata = null,
        string? firstLine = null,
        string? secondLine = null,
        string? thirdLine = null)
    {
        // Determine what symbol to show
        var possiblyRetargeted = false;
        bool retargeted;
        if (presetdata is null)
            retargeted = true;
        else
        {
            possiblyRetargeted = presetdata.PossiblyRetargeted != null;
            retargeted = presetdata.RetargetedAttribute != null;
        }

        if (!possiblyRetargeted && !retargeted) return;

        // Resolved the conditions if possibly retargeted
        if (possiblyRetargeted)
            if (IsConditionSatisfied(presetdata.PossiblyRetargeted!.PossibleCondition) == true)
            {
                retargeted = true;
                possiblyRetargeted = false;
            }

        ImGui.SameLine();

        // Color the icon for whether it is possibly or certainly retargeted
        var color = retargeted
            ? Theme.Success
            : Theme.Warning;

        using var col = new ImRaii.ColorDisposable();
        col.Push(ImGuiCol.TextDisabled, color);

        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextDisabled(FontAwesomeIcon.Random.ToIconString());
        }

        if (ImGui.IsItemHovered())
        {
            using (ImRaii.Tooltip())
            {
                using (ImRaii.TextWrapPos(ImGui.GetFontSize() * 35.0f))
                {
                    if (possiblyRetargeted)
                        ImGui.TextUnformatted(
                            FeaturesUI.Hover_Retargetting_MaybeRetargetted);
                    if (retargeted)
                        ImGui.TextUnformatted(
                            firstLine ??
                            FeaturesUI.Hover_Retargetting_IsRetargetted);

                    ImGui.TextUnformatted(
                        secondLine ??
                        FeaturesUI.Hover_Retargetting_Line2);

                    ImGui.TextUnformatted(
                        thirdLine ??
                        FeaturesUI.Hover_Retargetting_Line3);

                    var settingInfo = "";
                    if (presetdata is not null)
                        settingInfo =
                            presetdata.PossiblyRetargeted is not
                                null
                                ? presetdata.PossiblyRetargeted.SettingInfo
                                : "";
                    if (settingInfo != "")
                    {
                        ImGui.NewLine();
                        ImGui.TextUnformatted(
                            $"{FeaturesUI.Hover_Retargetting_ControllingSetting}\n" +
                            settingInfo);
                    }
                }
            }
        }
    }

    private static bool DrawRoleIcon(PresetData presetData)
    {
        if (presetData.JobInfo.RoleForIcon is not JobRole role) return false;
        if (presetData.Parent != null) return false;
        //if (jobID == -1) return false;
        var icon = Icons.Role.GetRoleIcon(role);
        if (icon is null) return false;
        ImGui.SameLine();
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() - 3f.Scale());
        ImGui.Image(icon.Handle, (icon.Size / 2f) * ImGui.GetIO().FontGlobalScale);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 3f.Scale());
        return true;
    }

    private static bool DrawOccultJobIcon(PresetData? presetData, int? jobID = null)
    {
        int baseJobID;
        if (presetData is { } realPresetData)
        {
            if (realPresetData.OccultCrescentJob == null) return false;
            baseJobID = realPresetData.OccultCrescentJob.JobId;
            if (baseJobID == -1) return false;
        }
        else if (jobID is not null)
            baseJobID = jobID.Value;
        else
            return false;

        #region Error Handling
        string? error = null;

        // Flip _animFrame every 400ms via throttler
        if (EzThrottler.Throttle("AnimFrameUpdater", 400))
            _animFrame = !_animFrame;

        if (!Icons.Occult.JobSprites.Value.TryGetValue(baseJobID, out var frames))
            error = "FIND";

        if (frames is null || frames.Length < 2)
            error = "LOAD";

        var icon = (error == null) ? frames[_animFrame ? 1 : 0] : null;

        if (icon is null)
            error = "LOAD";

        if (error is not null)
        {
            PluginLog.Error($"Failed to {error} Occult Crescent job icon for Preset:{presetData.Preset} using JobID:{baseJobID}");
            return false;
        }
        #endregion

        var iconMaxSize = 32f.Scale();
        ImGui.SameLine();
        var scale = Math.Min(iconMaxSize / icon.Size.X, iconMaxSize / icon.Size.Y);
        var imgSize = new Vector2(icon.Size.X * scale, icon.Size.Y * scale);

        if (jobID is not null)
            imgSize *= 3f;

        ImGui.SetCursorPosY(ImGui.GetCursorPosY() - 6f.Scale());
        ImGui.Image(icon.Handle, imgSize);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 6f.Scale());
        return true;
    }

    internal static void DrawOccultJobIcon(int jobID) =>
        DrawOccultJobIcon(null, jobID);

    internal static int AllChildren((Preset preset, PresetData presetData)[] children)
    {
        var output = 0;

        foreach (var (preset, presetData) in children)
        {
            output++;
            output += AllChildren(presetChildren[preset].ToArray());
        }

        return output;
    }
}