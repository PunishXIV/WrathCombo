using Dalamud.Game.Config;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using ECommons.DalamudServices;
using ECommons.GameHelpers;
using ECommons.ImGuiMethods;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using System;
using System.Linq;
using System.Numerics;
using WrathCombo.Combos.PvE;
using WrathCombo.CustomComboNS.Functions;
using WrathCombo.Native;
using WrathCombo.Resources.Localization.UI.MainWindow;
using WrathCombo.Services;

namespace WrathCombo.Window.Tabs
{
    internal class CustomActions : ConfigWindow
    {
        private static CustomAction? SelectedAction;
        private static bool DragDropMode;
        private static uint HiddenSlots;
        private const UiControlOption HotbarSetting = UiControlOption.HotbarEmptyVisible;

        internal enum Section { Rotation, Utility }

        /// <summary>The section that is open, or null for the landing page.</summary>
        internal static Section? OpenSection { get; set; }

        /// <summary>Name of <see cref="OpenSection"/> (for the breadcrumb).</summary>
        internal static string? OpenSectionName => OpenSection is { } s ? SectionTitle(s) : null;

        private static string SectionTitle(Section section) => section switch
        {
            Section.Rotation => MainWindowUI.Label_CustomActionsRotationButtons,
            Section.Utility => MainWindowUI.Label_CustomActionsUtilityButtons,
            _ => string.Empty,
        };

        private static (FontAwesomeIcon Icon, string Blurb) SectionInfo(Section section) => section switch
        {
            Section.Rotation => (FontAwesomeIcon.Gamepad, MainWindowUI.Description_CustomActionsRotationButtons),
            Section.Utility => (FontAwesomeIcon.Toolbox, MainWindowUI.Description_CustomActionsUtilityButtons),
            _ => (FontAwesomeIcon.Cog, string.Empty),
        };

        private static void Gap() =>
            ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Sm)));

        internal unsafe static new void Draw()
        {
            switch (OpenSection)
            {
                case Section.Rotation:
                    DrawRotation();
                    break;
                case Section.Utility:
                    DrawUtility();
                    break;
                default:
                    DrawLanding();
                    break;
            }

            // Runs whatever is open: a button being dragged follows the cursor
            DrawDragDrop();
        }

        /// <summary>The landing page: an intro and a card per section.</summary>
        private static void DrawLanding()
        {
            Widgets.MutedText(MainWindowUI.Info_CustomActionsIntro);
            Gap();

            var sections = Enum.GetValues<Section>();
            var cardSize = Widgets.IconCardGrid(
                sections.Select(s => (SectionTitle(s), SectionInfo(s).Blurb)), out var columns, out var gap);
            for (var i = 0; i < sections.Length; i++)
            {
                var section = sections[i];
                var (icon, blurb) = SectionInfo(section);

                if (i % columns != 0)
                    ImGui.SameLine(0, gap);

                if (Widgets.IconCard($"caSection{section}", icon,
                        SectionTitle(section), blurb, cardSize))
                    OpenSection = section;
            }
        }

        private static void DrawRotation()
        {
            using (Widgets.Card("caRotationInfo"))
                ImGui.TextWrapped(MainWindowUI.Info_CustomActionsRotationButtons);
            Gap();

            using (Widgets.Card("caRotation"))
            {
                // (the card is reported below, once it is done)
                // Description is stretched; the others size to their content
                using (var table = ImRaii.Table("CustomActionsTable", 3))
                {
                    if (table)
                    {
                        ImGui.TableSetupColumn("Setting", ImGuiTableColumnFlags.WidthFixed);
                        ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed);
                        ImGui.TableSetupColumn("Description", ImGuiTableColumnFlags.WidthStretch);

                        foreach (var act in P.CustomActions.Manager.Actions)
                        {
                            if (act.Id > All.AoeHeals)
                                continue;

                            DrawSettingAction(act);
                        }
                    }
                }
            }
            ReportCard(CustomActionsTutorial.AnchorRotation);
            Gap();

            using (Widgets.Card("caRotationOptions"))
            {
                if (Widgets.ToggleSwitchLabeled(
                        MainWindowUI.Checkbox_CustomActionsAlwaysShowIcon,
                        ref Service.Configuration.CustomActionSettings.AlwaysShowIcon))
                {
                    Service.Configuration.Save();
                    Service.ActionReplacer.RefreshHotbarSlots();
                }

                Widgets.HelpMarker(MainWindowUI.HelpText_CustomActionsAlwaysShowIcon);
            }
            ReportCard(CustomActionsTutorial.AnchorOptions);
        }

        /// <summary>
        ///     Reports the card just drawn as a tutorial anchor.
        /// </summary>
        private static void ReportCard(string name) =>
            Tutorial.ReportAnchor(name, Widgets.LastCardRect.Min, Widgets.LastCardRect.Max);

        private static void DrawUtility()
        {
            using (Widgets.Card("caUtilityInfo"))
                ImGui.TextWrapped(MainWindowUI.Info_CustomActionsUtilityButtons);
            Gap();

            using (Widgets.Card("caUtility"))
            {
                var columns = Math.Max(1,
                    (int)(ImGui.GetContentRegionAvail().X / Theme.Px(220f)));

                using (var table = ImRaii.Table("UtilityActionsTable", columns))
                {
                    if (table)
                        foreach (var act in P.CustomActions.Manager.Actions
                                     .Where(a => a.Id is > All.Cease and < All.Items))
                        {
                            ImGui.TableNextColumn();
                            DrawUtilityAction(act);
                            ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Sm)));
                        }
                }
            }
            ReportCard(CustomActionsTutorial.AnchorUtility);
        }

        /// <summary>
        ///     Draws the dragged action under the cursor and, on release over a
        ///     hotbar slot, writes it to that slot.
        /// </summary>
        private static unsafe void DrawDragDrop()
        {
            if (ImGui.GetIO().MouseDownDuration[0] > 0.5f)
                DragDropMode = true;

            if (SelectedAction != null && P.CustomActions.Manager.IconTextures[SelectedAction.IconId].TryGetWrap(out var texture, out _))
            {
                var mousePos = ImGui.GetMousePos();
                mousePos.X -= 5;
                mousePos.Y -= 5;

                ImGui.SetNextWindowPos(mousePos);
                ImGui.SetNextWindowBgAlpha(0.5f);

                ImGui.Begin(
                    $"{SelectedAction.Name}DragDrops",
                    ImGuiWindowFlags.NoDecoration |
                    ImGuiWindowFlags.AlwaysAutoResize);

                ImGui.Image(texture.Handle, new(50f.Scale()));
                ImGui.End();

                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) || (ImGui.IsMouseReleased(ImGuiMouseButton.Left) && DragDropMode))
                {
                    if (P.CustomActions.HoveredSlot != null)
                    {
                        var val = P.CustomActions.HoveredSlot.Value;
                        RaptureHotbarModule.Instance()->Hotbars[val.Hotbar].Slots[val.Slot].Set(RaptureHotbarModule.HotbarSlotType.Action, SelectedAction.Id);
                        var actualSlot = RaptureHotbarModule.Instance()->Hotbars[val.Hotbar].Slots[val.Slot];
                        RaptureHotbarModule.Instance()->WriteSavedSlot(Player.ClassJob.RowId, (uint)val.Hotbar, (uint)val.Slot, &actualSlot, false, CustomComboFunctions.InPvP());
                    }
                    SelectedAction = null;
                    DragDropMode = false;
                    Svc.GameConfig.Set(HotbarSetting, HiddenSlots);
                }

            }
        }

        private static unsafe void DrawSettingAction(CustomAction act)
        {
            using (ImRaii.Disabled(SelectedAction != null))
            {
                if (P.CustomActions.Manager.IconTextures[act.IconId].TryGetWrap(out var texture, out _))
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    var rowStart = ImGui.GetCursorScreenPos();
                    var type = CustomActionHelper.GetCustomActionType(act.Id);
                    bool changed = false;
                    switch (type)
                    {
                        case CustomActionType.SingleTargetDPS:
                            changed |= Widgets.ToggleSwitchLabeled($"{act.Name}##Custom{act.Id}", ref Service.Configuration.CustomActionSettings.SingleTargetDPS, wrap: false);
                            break;
                        case CustomActionType.AoEDPS:
                            changed |= Widgets.ToggleSwitchLabeled($"{act.Name}##Custom{act.Id}", ref Service.Configuration.CustomActionSettings.AoEDPS, wrap: false);
                            break;
                        case CustomActionType.SingleTargetHeals:
                            changed |= Widgets.ToggleSwitchLabeled($"{act.Name}##Custom{act.Id}", ref Service.Configuration.CustomActionSettings.SingleTargetHeals, wrap: false);
                            break;
                        case CustomActionType.AoEHeals:
                            changed |= Widgets.ToggleSwitchLabeled($"{act.Name}##Custom{act.Id}", ref Service.Configuration.CustomActionSettings.AoEHeals, wrap: false);
                            break;

                    }

                    if (changed)
                        Service.Configuration.Save();

                    var btnSize = ImGui.GetFrameHeight() * 2.5f.Scale();
                    ImGui.TableNextColumn();
                    ImGui.ImageButton(texture.Handle, new(btnSize));
                    var iconBottom = ImGui.GetItemRectMax().Y;

                    if (ImGui.IsItemHovered())
                    {
                        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                        {
                            Svc.GameConfig.TryGet(HotbarSetting, out HiddenSlots);
                            Svc.Log.Debug($"User has slots {(HiddenSlots == 0 ? "hidden" : "shown")}");
                        }
                        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
                        {
                            SelectedAction = act;
                            Svc.GameConfig.Set(HotbarSetting, 1);
                        }

                        ImGui.BeginTooltip();
                        ImGui.Image(texture.Handle, new(50));
                        ImGui.SameLine();
                        var pos = ImGui.GetCursorPos();
                        ImGuiEx.Text($"{act.Name}");
                        ImGui.SetCursorPosX(pos.X);
                        ImGui.SetCursorPosY(pos.Y + 20f.Scale());
                        ImGuiEx.Text($"{act.Description}");
                        ImGui.EndTooltip();
                    }


                    ImGui.TableNextColumn();
                    ImGuiEx.TextWrapped($"{act.Description}");

                    // The whole row, for the tutorial's demonstration
                    if (type is CustomActionType.SingleTargetDPS)
                        Tutorial.ReportAnchor(CustomActionsTutorial.AnchorSingleTargetDPS, rowStart,
                            new Vector2(ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X,
                                Math.Max(iconBottom, ImGui.GetItemRectMax().Y)));
                }
            }
        }

        private static unsafe void DrawUtilityAction(CustomAction act)
        {
            using (ImRaii.Disabled(SelectedAction != null))
            {
                if (P.CustomActions.Manager.IconTextures[act.IconId].TryGetWrap(out var texture, out _))
                {
                    ImGuiEx.TextWrapped($"{act.Name}");
                    var btnSize = ImGui.GetFrameHeight() * 2.5f.Scale();
                    ImGui.ImageButton(texture.Handle, new(btnSize));

                    if (ImGui.IsItemHovered())
                    {
                        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                        {
                            Svc.GameConfig.TryGet(HotbarSetting, out HiddenSlots);
                            Svc.Log.Debug($"User has slots {(HiddenSlots == 0 ? "hidden" : "shown")}");
                        }
                        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
                        {
                            SelectedAction = act;
                            Svc.GameConfig.Set(HotbarSetting, 1);
                        }

                        ImGui.BeginTooltip();
                        ImGui.Image(texture.Handle, new(50));
                        ImGui.SameLine();
                        var pos = ImGui.GetCursorPos();
                        ImGuiEx.Text($"{act.Name}");
                        ImGui.SetCursorPosX(pos.X);
                        ImGui.SetCursorPosY(pos.Y + 20f.Scale());
                        ImGuiEx.Text($"{act.Description}");
                        ImGui.EndTooltip();
                    }

                    ImGuiEx.TextWrapped($"{act.Description}");
                }
            }
        }
    }
}
