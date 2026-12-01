#region

using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using ECommons;
using ECommons.DalamudServices;
using ECommons.ImGuiMethods;
using ECommons.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using WrathCombo.Attributes;
using WrathCombo.Core;
using WrathCombo.Data.Conflicts;
using WrathCombo.Resources.Localization.UI.Misc;
using WrathCombo.Resources.Localization.UI.Settings;
using WrathCombo.Services;
using WrathCombo.Window.Functions;
using Setting = WrathCombo.Window.Functions.Setting;

#endregion

namespace WrathCombo.Window.Tabs;

internal class Settings : ConfigWindow
{
    private static SettingCategory.Category? _currentCategory;
    private static int _settingCount;
    private static string? _longestLabel;
    private static readonly Dictionary<string, bool> UnCollapsedGroup = [];
    private static string[] _drawnCollapseGroups = [];

    /// <summary>
    ///     A set of dictionaries to store the latest value for grouped settings,
    ///     so groups of settings can be disabled based on the value the other group
    ///     in the namespace.
    /// </summary>
    /// <value>
    ///     <c>NameSpace</c>: The namespace that several groups may share.<br />
    ///     then<br />
    ///     <c>GroupName</c>: The name of the group within that namespace.<br />
    ///     then<br />
    ///     <c>Value</c>: The latest boolean value within the group.
    /// </value>
    /// <remarks>Note: Not related to Collapsible Groups.</remarks>
    private static Dictionary<string, Dictionary<string, bool>> _groupValues = [];

    /// <summary>
    ///     Opens the Settings tab at one setting: found with the search bar if
    ///     it's shown, otherwise by opening its category (as the quick-jump
    ///     search does).
    /// </summary>
    internal static void Reveal(string fieldName)
    {
        var setting = SettingsList.FirstOrDefault(s => s.FieldName == fieldName);
        if (setting is null)
            return;

        P.ConfigWindow.IsOpen = true;
        P.ConfigWindow.OpenWindow = OpenWindow.Settings;
        if (Service.Configuration.UIShowSearchBar)
            Search = setting.Name;
        else
            OpenCategory = setting.Category;
    }

    #region Loading Settings

    public static List<Setting> SettingsList
    {
        get
        {
            field ??= new();
            if (field.Count > 0)
                return field;

            return typeof(Configuration)
           .GetFields()
           .Select(rawSetting =>
           {
               try
               {
                   return new Setting(rawSetting.Name);
               }
               catch (Exception e)
               {
                   // Skip raw settings that fail to construct.
                   PluginLog.Verbose(e.Message);
                   return null;
               }
           })
           .Where(setting => setting != null)
           .Select(s => s!)
           .ToList();
        }
    }

    public static void SanitiseSettings()
    {
        foreach (var setting in SettingsList)
        {
            if (setting.Type is Attributes.Setting.Type.Number_Float or Attributes.Setting.Type.Slider_Float)
            {
                var val = (float)setting.Value;
                if (val < setting.MinFLoat)
                    val = setting.MinFLoat ?? val;
                if (val > setting.MaxFloat)
                    val = setting.MaxFloat ?? val;

                setting.Value = Math.Round(val, 1);
            }
            if (setting.Type is Attributes.Setting.Type.Number_Int or Attributes.Setting.Type.Slider_Int)
            {
                if (int.TryParse(setting.Value.ToString(), out var val))
                {
                    if (val < setting.MinInt)
                        val = setting.MinInt ?? val;
                    if (val > setting.MaxInt)
                        val = setting.MaxInt ?? val;

                    setting.Value = val;
                }
            }
        }
    }

    #endregion

    internal new static void Draw()
    {
        using (ImRaii.Child("main", new Vector2(0, 0), false))
        {
            if (OpenCategory is null || IsSearching)
            {
                Widgets.MutedText(SettingsUI.Header_SettingsAbout);
                Gap();
            }

            DrawSearchBar();
            Gap();

            _currentCategory = null;
            _settingCount = 0;
            _drawnCollapseGroups = [];

            var settings = SettingsList;
            const StringComparison lower =
                StringComparison.CurrentCultureIgnoreCase;
            if (IsSearching)
                settings = settings
                    .Where(s =>
                        s.Name.Contains(Search, lower) ||
                        s.FieldName.Contains(Search, lower) ||
                        s.Category.ToString().Contains(Search, lower) ||
                        (s.ExtraText?.ToString().Contains(Search, lower) ?? false))
                    .ToList();

            // Group by theme within each category. OrderBy is stable, so
            // settings keep their declared order within a theme (which keeps
            // child settings directly under their parent).
            settings = settings
                .OrderBy(s => (int)s.Category)
                .ThenBy(s => ThemeOf(s).Index)
                .ToList();

            if (IsSearching)
            {
                // Search results span every category, so show them as one
                // list (a card per category) instead of tabs.
                _tabbed = false;
                DrawSettingsList(settings);
            }
            else if (OpenCategory is { } open && settings.Any(s => s.Category == open))
            {
                DrawCategorySection(open, settings);
            }
            else
            {
                OpenCategory = null;
                DrawCategoryPicker(settings);
            }
        }
    }

    /// <summary>The category whose options are open, or null for the picker.</summary>
    internal static SettingCategory.Category? OpenCategory { get; set; }

    /// <summary>Localized name of <see cref="OpenCategory"/> (for the breadcrumb).</summary>
    internal static string? OpenCategoryName =>
        OpenCategory is { } open && !IsSearching
            ? SettingsList.FirstOrDefault(s => s.Category == open)?.CategoryName
            : null;

    private static (FontAwesomeIcon Icon, string Blurb) CategoryInfo(
        SettingCategory.Category category) => category switch
    {
        SettingCategory.Category.Main_UI_Options =>
            (FontAwesomeIcon.Desktop, SettingsUI.Description_MainUIOptions),
        SettingCategory.Category.Rotation_Behavior_Options =>
            (FontAwesomeIcon.SlidersH, SettingsUI.Description_RotationBehaviorOptions),
        SettingCategory.Category.Targeting_Options =>
            (FontAwesomeIcon.Bullseye, SettingsUI.Description_TargetingOptions),
        SettingCategory.Category.Troubleshooting_Options =>
            (FontAwesomeIcon.Wrench, SettingsUI.Description_TroubleshootingOptions),
        _ => (FontAwesomeIcon.Cog, string.Empty),
    };

    /// <summary>
    ///     The settings "main menu": one card per category with an icon, like
    ///     the job picker in PvE Features.
    /// </summary>
    private static void DrawCategoryPicker(List<Setting> settings)
    {
        var categories = settings
            .Select(s => s.Category).Distinct().OrderBy(c => (int)c).ToList();
        var cardSize = Widgets.IconCardGrid(categories.Select(c =>
                (settings.First(s => s.Category == c).CategoryName ?? c.ToString(), CategoryInfo(c).Blurb)),
            out var columns, out var gap);

        for (var i = 0; i < categories.Count; i++)
        {
            var category = categories[i];
            var inCategory = settings.Where(s => s.Category == category).ToList();
            var (icon, blurb) = CategoryInfo(category);

            if (i % columns != 0)
                ImGui.SameLine(0, gap);

            if (Widgets.IconCard($"settingsCategory{category}", icon,
                    inCategory.First().CategoryName ?? category.ToString(),
                    blurb, cardSize))
                OpenCategory = category;
        }
    }

    /// <summary>One category's options: a card per theme.</summary>
    private static void DrawCategorySection(
        SettingCategory.Category category, List<Setting> settings)
    {
        _tabbed = true;

        DrawSettingsList(settings.Where(s => s.Category == category).ToList());

        if (category == SettingCategory.Category.Troubleshooting_Options)
            DrawDebugFileButton();
    }

    /// <summary>
    ///     Draws settings in order. Settings are placed in cards as they are
    ///     drawn: see <see cref="EnsureCategoryCard"/>.
    /// </summary>
    private static void DrawSettingsList(List<Setting> settings)
    {
        _categoryCard = null;
        _currentCategory = null;
        try
        {
            foreach (var setting in settings)
            {
                // Draw collapsible group only once
                if (setting.CollapsibleGroupName is not null)
                    DrawCollapseGroup(setting.CollapsibleGroupName);

                // Draw normally
                else
                    DrawSetting(setting);
            }
        }
        finally
        {
            CloseCategoryCard();
        }
    }

    private static void DrawDebugFileButton()
    {
        Gap();
        if (ImGui.Button(SettingsUI.Button_CreateDebug))
            Svc.Framework.RunOnTick(ConflictingPluginsChecks.ForceRunChecks)
                .ContinueWith(_ =>
                    Svc.Framework.RunOnTick(() =>
                        DebugFile.MakeDebugFile()));

        Widgets.HelpMarker(
            SettingsUI.HelpText_CreateDebug);
    }

    private static void DrawSetting(Setting setting)
    {
        #region Variables

        _settingCount++;
        bool changed;
        var disabled = false;
        var label = setting.Name;
        float cursorXAfterInput = 0;

        const string stackHelp =
            "The priority goes from top to bottom.\n" +
            "Scroll down to see all of your items.\n" +
            "Click the Up and Down buttons to move items in the list.\n" +
            "Click the X button to remove an item from the list.";

        #endregion

        #region Hiding Child Settings

        if (setting.Parent is not null &&
            !IsSearching)
        {
            var parentValue = false;
            var parentSetting = SettingsList
                .FirstOrDefault(s => s.FieldName == setting.Parent);
            if (parentSetting?.Value is true)
                parentValue = true;

            if (!parentValue)
                return;
        }

        #endregion

        #region Group Value Setup

        if (setting.GroupName is not null)
        {
            _groupValues.TryAdd(setting.GroupNameSpace!, []);
            _groupValues[setting.GroupNameSpace!].TryAdd(setting.GroupName!, false);
        }

        #endregion

        #region Unit Labels

        if (setting.UnitLabel is null)
            _longestLabel = null;
        else
        {
            label = "";

            // Save the label length count
            if (_longestLabel is null ||
                setting.UnitLabel.Length > _longestLabel.Length)
                _longestLabel = setting.UnitLabel;
        }

        #endregion

        #region Category Headings

        EnsureCategoryCard(setting);
        var headingDrawn = EnsureThemeHeading(setting);

        #endregion

        #region Spacer

        // (a theme heading already provides the separation)
        if (setting.ShowSpace == true && !headingDrawn)
            ImGuiEx.Spacing(new Vector2(0, 10));

        #endregion

        #region Or

        if (setting.ShowOr == true)
        {
            ImGuiEx.Spacing(new Vector2(5, 5));
            ImGui.TextUnformatted(MiscUI.Or);
            ImGuiEx.Spacing(new Vector2(0, 5));
        }

        #endregion

        #region Indentation

        if (setting.Parent is not null)
            ImGui.Indent();

        #endregion

        #region Input Labels

        label = $"{label}" +
                $"##{setting.FieldName}{_settingCount}";

        #endregion

        #region Disabled Options

        // If this setting is on the side of a group that should be disabled,
        // check if the other group in the namespace is true.
        if (setting.GroupShouldBeDisabled == true &&
            _groupValues.TryGetValue(setting.GroupNameSpace!, out var nameSpace) &&
            nameSpace.FirstOrNull(x =>
                x.Key != setting.GroupName)?.Value == true)
        {
            disabled = true;
            ImGui.BeginDisabled();
        }

        #endregion

        #region Input

        switch (setting.Type)
        {
            case Attributes.Setting.Type.Toggle:
                {
                    if (setting.FieldName == "AprilFools2026" && !IsAprilFools)
                        return;

                    var value = (bool)setting.Value;

                    // Update group value if applicable
                    if (setting.GroupName is not null)
                        _groupValues[setting.GroupNameSpace!][setting.GroupName!] =
                            value;

                    changed = Widgets.ToggleSwitchLabeled(label, ref value);
                    if (changed)
                    {
                        setting.Value = value;
                        if (setting.FieldName == "ActionChanging")
                            Service.Configuration.SetActionChanging(value);
                    }

                    break;
                }
            case Attributes.Setting.Type.Color:
                {
                    var value = (Vector4)setting.Value;

                    // The accent gets a reset button between the swatch and
                    // its label (greyed out while it's already the default)
                    var isAccent = setting.FieldName == nameof(Configuration.UIAccentColor);
                    var swatchLabel = isAccent ? $"##{setting.FieldName}{_settingCount}" : label;

                    // The accent is always opaque, so its picker has no alpha
                    changed = ImGui.ColorEdit4(swatchLabel, ref value,
                        ImGuiColorEditFlags.NoInputs |
                        (isAccent
                            ? ImGuiColorEditFlags.NoAlpha
                            : ImGuiColorEditFlags.AlphaPreview | ImGuiColorEditFlags.AlphaBar));
                    if (changed)
                        setting.Value = isAccent ? value with { W = 1f } : value;

                    if (isAccent)
                    {
                        ImGui.SameLine(0, Theme.Px(Theme.Space.Xs));
                        using (ImRaii.Disabled(value == Theme.DefaultAccent))
                            if (ImGuiComponents.IconButton($"reset{setting.FieldName}", FontAwesomeIcon.Undo))
                            {
                                setting.Value = Theme.DefaultAccent;
                                changed = true;
                            }
                        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                            ImGui.SetTooltip(SettingsUI.Keybind_Reset);

                        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
                        ImGui.TextUnformatted(setting.Name);

                        // Ready-made accents, one click each
                        ImGui.SameLine(0, Theme.Px(Theme.Space.Md));
                        var swatch = new Vector2(ImGui.GetFrameHeight() * 0.8f);
                        for (var i = 0; i < Theme.AccentPresets.Length; i++)
                        {
                            var preset = Theme.AccentPresets[i];
                            if (i > 0)
                                ImGui.SameLine(0, Theme.Px(Theme.Space.Xs));
                            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (ImGui.GetFrameHeight() - swatch.Y) / 2f);
                            if (ImGui.ColorButton($"##accentPreset{i}", preset,
                                    ImGuiColorEditFlags.NoAlpha | ImGuiColorEditFlags.NoTooltip, swatch))
                            {
                                setting.Value = preset;
                                changed = true;
                            }
                        }

                        // A colour too dark (or light) to read text on/against
                        var current = (Vector4)setting.Value;
                        if (Theme.ContrastWithBg(current) < Theme.MinAccentContrast)
                        {
                            using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudOrange))
                            {
                                using (ImRaii.PushFont(UiBuilder.IconFont))
                                    ImGui.TextUnformatted(FontAwesomeIcon.ExclamationTriangle.ToIconString());
                                ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
                                ImGui.TextWrapped(SettingsUI.Warning_AccentContrast);
                            }
                        }
                    }

                    break;
                }
            case Attributes.Setting.Type.Number_Int:
                {
                    var value = Convert.ToInt32(setting.Value);
                    ImGui.PushItemWidth(75);
                    changed = ImGui.InputInt(label, ref value);
                    if (changed)
                    {
                        if (int.TryParse(value.ToString(), out var val))
                        {
                            if (val < setting.MinInt)
                                val = setting.MinInt ?? val;
                            if (val > setting.MaxInt)
                                val = setting.MaxInt ?? val;

                            setting.Value = val;
                        }
                    }
                    ImGui.SameLine();
                    cursorXAfterInput = ImGui.GetCursorPosX();
                    ImGui.Text(setting.UnitLabel ?? setting.Name);

                    break;
                }
            case Attributes.Setting.Type.Number_Float:
                {
                    var value = (float)setting.Value;
                    ImGui.PushItemWidth(75);
                    changed = ImGui.InputFloat(label, ref value, format: $"{value:N1}");
                    if (changed)
                    {
                        if (value < setting.MinFLoat)
                            value = setting.MinFLoat ?? value;
                        if (value > setting.MaxFloat)
                            value = setting.MaxFloat ?? value;

                        setting.Value = Math.Round(value, 1);
                    }
                    ImGui.SameLine();
                    cursorXAfterInput = ImGui.GetCursorPosX();
                    ImGui.Text(setting.UnitLabel ?? setting.Name);

                    break;
                }
            case Attributes.Setting.Type.Slider_Int:
                {
                    if (int.TryParse(setting.Value.ToString(), out var value))
                    {
                        ImGui.PushItemWidth(75);
                        if (setting.MinInt is null ||
                            setting.MaxInt is null)
                            changed = ImGui.SliderInt(label, ref value);
                        else
                            changed = ImGui.SliderInt(label,
                                ref value,
                                setting.MinInt.Value,
                                setting.MaxInt.Value);

                        if (changed)
                        {
                            if (int.TryParse(value.ToString(), out var val))
                            {
                                if (val < setting.MinInt)
                                    val = setting.MinInt ?? val;
                                if (val > setting.MaxInt)
                                    val = setting.MaxInt ?? val;

                                setting.Value = val;
                            }
                        }
                        ImGui.SameLine();
                        cursorXAfterInput = ImGui.GetCursorPosX();
                        ImGui.Text(setting.UnitLabel ?? setting.Name);
                    }
                    break;
                }
            case Attributes.Setting.Type.Slider_Float:
                {
                    var value = (float)setting.Value;
                    ImGui.PushItemWidth(75);
                    if (setting.MinFLoat is null ||
                        setting.MaxFloat is null)
                        changed = ImGui.SliderFloat(label, ref value, format: $"{value:N1}");
                    else
                        changed = ImGui.SliderFloat(label,
                            ref value,
                            (float)setting.MinFLoat,
                            (float)setting.MaxFloat,
                            $"{value:N1}");

                    if (changed)
                    {
                        if (value < setting.MinFLoat)
                            value = setting.MinFLoat ?? value;
                        if (value > setting.MaxFloat)
                            value = setting.MaxFloat ?? value;

                        setting.Value = Math.Round(value, 1);
                    }
                    ImGui.SameLine();
                    cursorXAfterInput = ImGui.GetCursorPosX();
                    ImGui.Text(setting.UnitLabel ?? setting.Name);

                    break;
                }
            case Attributes.Setting.Type.Stack:
                {
                    ImGui.PushItemWidth(300);
                    // ReSharper disable once SuggestVarOrType_BuiltInTypes
                    ref string[] t = ref Service.Configuration.CustomHealStack;
                    if (setting.Name.Contains(MiscUI.Raise))
                        t = ref Service.Configuration.RaiseStack;
                    ImGui.Text($"{setting.Name}:");
                    if (setting.ExtraText is not null)
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(Theme.TextMuted,
                            setting.ExtraText);
                    }
                    UserConfig.DrawCustomStackManager(
                        setting.Name,
                        ref t,
                        setting.StackStringsToExclude,
                        setting.HelpMark +
                        $"\n\n{SettingsUI.Text_RecommendedValue} {setting.RecommendedValue}\n" +
                        $"{SettingsUI.Text_DefaultValue} {setting.DefaultValue}" +
                        $"\n\n{stackHelp}",
                        setting.Name.Contains(MiscUI.Raise)
                    );

                    break;
                }
            case Attributes.Setting.Type.Keybind:
                {
                    DrawKeybind(setting, label);
                    ImGui.SameLine();
                    ImGui.TextUnformatted(setting.Name);
                    break;
                }
            default:
                PluginLog.Warning(
                    $"Unsupported setting type `{setting.Type}` " +
                    $"for setting `{setting.Name}`.");
                if (disabled)
                    ImGui.EndDisabled();
                if (setting.Parent is not null)
                    ImGui.Unindent();
                return;
        }

        #endregion

        #region Labels after Unit Labels

        if (setting.UnitLabel is not null)
        {
            ImGui.SameLine(
                cursorXAfterInput +
                ImGui.CalcTextSize(_longestLabel!).X
            );
            ImGui.Text($"   -   {setting.Name}");
        }

        #endregion

        #region Un-Disable

        if (disabled)
            ImGui.EndDisabled();

        #endregion

        #region Help Marks

        if (setting.Type != Attributes.Setting.Type.Stack)
            Widgets.HelpMarker(
                setting.HelpMark +
                $"\n\n{SettingsUI.Text_RecommendedValue} {setting.RecommendedValue}\n" +
                $"{SettingsUI.Text_DefaultValue} {setting.DefaultValue}"
            );
        if (setting.ExtraHelpMark is not null)
            Widgets.HelpMarker(setting.ExtraHelpMark);
        if (setting.WarningMark is not null)
            WarningMarkerComponent.WarningMarker(setting.WarningMark);

        #endregion

        #region Extra Symbols

        if (setting.ShowRetarget is not null)
            Presets.DrawRetargetedSymbolForSettingsPage();

        #endregion

        #region Extra Text Label

        if (setting.ExtraText is not null &&
            setting.Type != Attributes.Setting.Type.Stack)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.TextMuted,
                setting.ExtraText);
        }

        #endregion

        #region Indentation

        if (setting.Parent is not null)
            ImGui.Unindent();

        #endregion
    }

    #region Keybinds

    /// <summary>The keybind setting waiting for a key press, if any.</summary>
    private static string? _recordingKeybind;
    private static int _recordingSeenFrame;

    /// <summary>
    ///     True while a keybind setting is waiting for a key press (and still on
    ///     screen), so the window's own shortcuts stay out of the way.
    /// </summary>
    internal static bool RecordingKeybind =>
        _recordingKeybind is not null &&
        ImGui.GetFrameCount() - _recordingSeenFrame <= 1;

    /// <summary>
    ///     A button showing the shortcut; click it, then press the new key
    ///     combination (Esc cancels). Buttons beside it clear the shortcut or
    ///     put the default back.
    /// </summary>
    private static void DrawKeybind(Setting setting, string label)
    {
        var value = setting.Value as KeyChord ?? KeyChord.None;
        var id = label[label.IndexOf("##", StringComparison.Ordinal)..];

        // Stale recording state: the setting went off screen mid-recording
        if (_recordingKeybind is not null && !RecordingKeybind)
            _recordingKeybind = null;

        var recording = _recordingKeybind == setting.FieldName;
        if (recording)
        {
            _recordingSeenFrame = ImGui.GetFrameCount();
            if (TryCaptureChord(out var captured, out var cancelled))
            {
                _recordingKeybind = null;
                recording = false;
                if (!cancelled && !captured.Equals(value))
                {
                    setting.Value = captured;
                    value = captured;
                }
            }
        }

        var text = recording
            ? SettingsUI.Keybind_Waiting
            : value.IsSet ? value.ToString() : SettingsUI.Keybind_None;
        var width = Math.Max(Theme.Px(120f),
            ImGui.CalcTextSize(SettingsUI.Keybind_Waiting).X + ImGui.GetStyle().FramePadding.X * 2);

        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Accent, recording))
            if (ImGui.Button($"{text}{id}", new Vector2(width, 0)))
            {
                _recordingKeybind = recording ? null : setting.FieldName;
                _recordingSeenFrame = ImGui.GetFrameCount();
            }

        if (value.IsSet && !recording)
        {
            ImGui.SameLine(0, Theme.Px(Theme.Space.Xs));
            if (ImGuiComponents.IconButton($"clear{id}", FontAwesomeIcon.Times))
                setting.Value = KeyChord.None;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(SettingsUI.Keybind_Clear);
        }

        var defaultChord = Configuration.DefaultPaletteShortcut;
        if (!value.Equals(defaultChord) && !recording)
        {
            ImGui.SameLine(0, Theme.Px(Theme.Space.Xs));
            if (ImGuiComponents.IconButton($"reset{id}", FontAwesomeIcon.Undo))
                setting.Value = defaultChord;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(SettingsUI.Keybind_Reset);
        }
    }

    /// <summary>
    ///     Looks for a key going down this frame (read from the OS, so keys the
    ///     game has bound still register).
    /// </summary>
    /// <returns>True once a key was pressed or recording was cancelled with Esc.</returns>
    private static bool TryCaptureChord(out KeyChord chord, out bool cancelled)
    {
        chord = KeyChord.None;
        cancelled = false;

        if (!ECommons.Interop.WindowFunctions.ApplicationIsActivated())
            return false;

        if (GenericHelpers.IsKeyPressed((int)VirtualKey.ESCAPE))
        {
            cancelled = true;
            return true;
        }

        foreach (var key in Svc.KeyState.GetValidVirtualKeys())
        {
            if (KeyChord.Unbindable.Contains(key) || !GenericHelpers.IsKeyPressed((int)key))
                continue;

            chord = new KeyChord(key,
                ctrl: GenericHelpers.IsKeyPressed((int)VirtualKey.CONTROL),
                alt: GenericHelpers.IsKeyPressed((int)VirtualKey.MENU),
                shift: GenericHelpers.IsKeyPressed((int)VirtualKey.SHIFT));
            return true;
        }

        return false;
    }

    #endregion

    private static void DrawCollapseGroup(string groupName)
    {
        if (_drawnCollapseGroups.Contains(groupName))
            return;

        // Groups never span categories, so the group's first setting decides
        // which category card it belongs to.
        var firstInGroup = SettingsList
            .FirstOrDefault(x => x.CollapsibleGroupName == groupName);
        if (firstInGroup is not null)
            EnsureCategoryCard(firstInGroup);

        #region Stack Display

        if (groupName.Contains("Stack"))
        {
            if (groupName.Contains("Heal"))
            {
                ImGuiEx.Spacing(new Vector2(0, 10));
                ImGui.TextUnformatted(SettingsUI.Label_HealStack);

                Widgets.HelpMarker(SettingsUI.HelpText_HealStack);

                if (!Service.Configuration.RetargetHealingActionsToStack)
                {
                    WarningMarkerComponent.WarningMarker(SettingsUI.Warning_HealStack);
                }

                ImGuiEx.Spacing(new Vector2(10, 0));
                ImGuiEx.TextWrapped(Theme.TextMuted,
                    Service.Configuration.UseCustomHealStack.DisplayStack());
            }
            if (groupName.Contains("Raise"))
            {
                ImGuiEx.Spacing(new Vector2(0, 10));
                ImGui.TextUnformatted(SettingsUI.Label_RaiseStack);

                Widgets.HelpMarker(
                    SettingsUI.HelpText_RaiseStack);

                ImGuiEx.Spacing(new Vector2(10, 0));
                ImGuiEx.TextWrapped(Theme.TextMuted,
                    Service.Configuration.RaiseStack.StackString(raiseStack: true));
            }
        }

        #endregion

        #region Collapse

        UnCollapsedGroup.TryAdd(groupName,
            Service.Configuration.UIOpenSettingsGroups.Contains(groupName));
        var open = UnCollapsedGroup[groupName];
        if (Widgets.CollapseHeader($"settingsGroup{groupName}", groupName.Trim(), ref open))
        {
            // Remember it, so the group is open next time too
            var openGroups = Service.Configuration.UIOpenSettingsGroups;
            if (open && !openGroups.Contains(groupName))
                openGroups.Add(groupName);
            else if (!open)
                openGroups.Remove(groupName);
            Service.Configuration.Save();
        }
        UnCollapsedGroup[groupName] = open;

        #endregion

        if (open)
        {
            var indent = Theme.Px(22f);
            ImGui.Indent(indent);

            var settings = SettingsList
                .Where(x => x.CollapsibleGroupName == groupName).ToList();

            foreach (var setting in settings)
                DrawSetting(setting);

            ImGui.Unindent(indent);
            Gap();
        }

        _drawnCollapseGroups = _drawnCollapseGroups.Append(groupName).ToArray();
    }

    public static void DrawSearchBar()
    {
        if (!Service.Configuration.UIShowSearchBar)
            return;

        Widgets.SearchBox("##settingsSearch", SettingsUI.Info_searchHintText,
            ref Search, Math.Min(ImGui.GetContentRegionAvail().X, Theme.Px(360f)));
    }

    #region Category cards

    private static Widgets.CardScope? _categoryCard;
    private static string? _currentTheme;
    private static int _themesInCard;
    private static bool _tabbed;
    private static string? _cardTheme;
    private static bool _cardJustOpened;

    #region Themes

    /// <summary>
    ///     Sub-groups ("themes") within a category, in display order. Settings
    ///     not listed here fall under an "Other" theme in categories that have
    ///     a layout, and are left ungrouped in categories that don't.
    /// </summary>
    /// <remarks>
    ///     Theme names are localized, so each is a function resolved when drawn
    ///     (a static array of strings would freeze whatever language was active
    ///     when it was first built). Child settings (<c>SettingParent</c>)
    ///     inherit their parent's theme automatically.
    /// </remarks>
    private static readonly (SettingCategory.Category Category, Func<string> Theme, string[] Fields)[]
        ThemeLayout =
        [
            (SettingCategory.Category.Main_UI_Options, () => SettingsUI.Theme_FeatureList,
            [
                nameof(Configuration.HideChildren),
                nameof(Configuration.HideConflictedCombos),
                nameof(Configuration.UIShowPresetIDs),
                nameof(Configuration.UIShowSearchBar),
                nameof(Configuration.PaletteShortcut),
                nameof(Configuration.AprilFools2026),
            ]),
            (SettingCategory.Category.Main_UI_Options, () => SettingsUI.Theme_OpeningTheWindow,
            [
                nameof(Configuration.OpenToPvE),
                nameof(Configuration.OpenToPvP),
                nameof(Configuration.OpenToCurrentJob),
                nameof(Configuration.OpenToCurrentJobOnSwitch),
            ]),
            (SettingCategory.Category.Main_UI_Options, () => SettingsUI.Theme_ServerInfoBar,
            [
                nameof(Configuration.ShortDTRText),
                nameof(Configuration.ShowOpenerDtr),
            ]),
            (SettingCategory.Category.Main_UI_Options, () => SettingsUI.Theme_ChatAndMessages,
            [
                nameof(Configuration.SuppressSetCommands),
                nameof(Configuration.SuppressAutorotCommand),
                nameof(Configuration.HideMessageOfTheDay),
            ]),
            (SettingCategory.Category.Main_UI_Options, () => SettingsUI.Theme_AlertsAndHighlights,
            [
                nameof(Configuration.ShowTargetHighlight),
                nameof(Configuration.TankbusterTTS),
                nameof(Configuration.AoEDamageTTS),
                nameof(Configuration.TankbusterToast),
                nameof(Configuration.AoEDamageToast),
            ]),
            (SettingCategory.Category.Main_UI_Options, () => SettingsUI.Theme_Appearance,
            [
                nameof(Configuration.UIAccentColor),
            ]),
            (SettingCategory.Category.Main_UI_Options, () => SettingsUI.Theme_Accessibility,
            [
                nameof(Configuration.ReduceMotion),
                nameof(Configuration.HighContrast),
                nameof(Configuration.LargerControls),
            ]),

            (SettingCategory.Category.Rotation_Behavior_Options, () => SettingsUI.Theme_CoreBehavior,
            [
                nameof(Configuration.ActionChanging),
                nameof(Configuration.BlockSpellOnMove),
                nameof(Configuration.UseExperimentalHP),
            ]),
            (SettingCategory.Category.Rotation_Behavior_Options, () => SettingsUI.Theme_QueueingAndWeaving,
            [
                nameof(Configuration.QueueAdjust),
                nameof(Configuration.OverwriteQueue),
                nameof(Configuration.MaximumWeavesPerWindow),
                nameof(Configuration.Throttle),
            ]),
            (SettingCategory.Category.Rotation_Behavior_Options, () => SettingsUI.Theme_TimingAndDistance,
            [
                nameof(Configuration.PenaltyPause),
                nameof(Configuration.MovementLeeway),
                nameof(Configuration.OpenerTimeout),
                nameof(Configuration.InterruptDelay),
                nameof(Configuration.MeleeOffset),
            ]),
        ];

    private static Dictionary<string, int>? _themeIndexByField;

    /// <summary>Setting field name -> index into <see cref="ThemeLayout"/>.</summary>
    private static Dictionary<string, int> ThemeIndexByField =>
        _themeIndexByField ??= BuildThemeLookup();

    private static Dictionary<string, int> BuildThemeLookup()
    {
        var lookup = new Dictionary<string, int>();
        for (var i = 0; i < ThemeLayout.Length; i++)
            foreach (var fieldName in ThemeLayout[i].Fields)
                lookup[fieldName] = i;
        return lookup;
    }

    /// <summary>
    ///     The theme a setting belongs to, and its sort index. <c>Theme</c> is
    ///     null when the setting's category has no themes at all.
    /// </summary>
    private static (int Index, string? Theme) ThemeOf(Setting setting)
    {
        if (ThemeIndexByField.TryGetValue(setting.FieldName, out var own))
            return (own, ThemeLayout[own].Theme());

        // Children sit under their parent
        if (setting.Parent is not null &&
            ThemeIndexByField.TryGetValue(setting.Parent, out var parent))
            return (parent, ThemeLayout[parent].Theme());

        return ThemeLayout.Any(x => x.Category == setting.Category)
            ? (int.MaxValue, SettingsUI.Theme_Other)
            : (0, null);
    }

    /// <summary>
    ///     Draws a heading when the setting starts a new theme within the
    ///     current category card.
    /// </summary>
    /// <returns>True if a heading was drawn.</returns>
    private static bool EnsureThemeHeading(Setting setting)
    {
        // Tabbed mode: the theme is the card's header, drawn when the card
        // opened. Report that, so a leading spacer isn't added at the top.
        var justOpened = _cardJustOpened;
        _cardJustOpened = false;
        if (_tabbed)
            return justOpened;

        var theme = ThemeOf(setting).Theme;
        if (theme is null || theme == _currentTheme)
            return false;

        if (_themesInCard > 0)
        {
            Gap();
            Widgets.Divider();
            Gap();
        }
        else
            Gap();

        ImGui.TextUnformatted(theme);
        ImGui.Spacing();

        _currentTheme = theme;
        _themesInCard++;
        return true;
    }

    #endregion

    private static void Gap() =>
        ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Sm)));

    /// <summary>
    ///     Makes sure a card for the setting's category is open, closing the
    ///     previous category's card first when the category changes.
    /// </summary>
    /// <remarks>
    ///     In tabbed mode the tab already names the category, so each theme
    ///     gets its own card headed by the theme name instead.
    /// </remarks>
    private static void EnsureCategoryCard(Setting setting)
    {
        var cardTheme = _tabbed ? ThemeOf(setting).Theme : null;

        if (_categoryCard is not null &&
            setting.Category == _currentCategory &&
            (!_tabbed || cardTheme == _cardTheme))
            return;

        CloseCategoryCard();
        _categoryCard = Widgets.Card($"settingsCat{setting.Category}{cardTheme}");
        Widgets.SectionHeader(_tabbed ? cardTheme : setting.CategoryName);
        _currentCategory = setting.Category;
        _cardTheme = cardTheme;
        _currentTheme = null;
        _themesInCard = 0;
        _cardJustOpened = true;
    }

    private static void CloseCategoryCard()
    {
        if (_categoryCard is null)
            return;

        _categoryCard.Dispose();
        _categoryCard = null;
        Gap();
    }

    #endregion
}
