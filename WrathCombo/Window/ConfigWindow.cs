using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;
using ECommons.DalamudServices;
using ECommons.ExcelServices;
using ECommons.GameHelpers;
using ECommons.ImGuiMethods;
using ECommons.Logging;
using ECommons.Throttlers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using WrathCombo.Core;
using WrathCombo.Data.Conflicts;
using WrathCombo.Extensions;
using WrathCombo.Resources.Localization.UI.Features;
using WrathCombo.Resources.Localization.UI.MainWindow;
using WrathCombo.Services;
using WrathCombo.Window.Functions;
using WrathCombo.Window.Tabs;
using static WrathCombo.Core.PresetStorage;
using static WrathCombo.CustomComboNS.Functions.Jobs;
using Debug = WrathCombo.Window.Tabs.Debug;
using PunishGui = PunishLib.ImGuiMethods;
namespace WrathCombo.Window;

/// <summary> Plugin configuration window. </summary>
internal class ConfigWindow : Dalamud.Interface.Windowing.Window
{
    /// <summary>
    /// Dictionary of top level presets grouped by job, ordered by role and then job order, with their preset data pre-cached for quick access.
    /// </summary>
    internal static readonly Dictionary<Job, List<PresetData>> groupedPresets = GetGroupedPresets();

    /// <summary>
    ///  Dictionary of a preset and an array of it's children, with their preset data pre-cached for quick access.
    /// </summary>
    internal static readonly Dictionary<Preset, (Preset Preset, PresetData Attr)[]> presetChildren = GetPresetChildren();

    #region Search Variables
    internal static string Search = string.Empty;
    internal static string UsableSearch => Search.Trim().ToLowerInvariant();
    internal static bool SearchDescription = true;

    internal static bool IsSearching => !UsableSearch.IsNullOrWhitespace() &&
                                        UsableSearch.Length > 2;
    #endregion

    private static int GetRoleOrder(JobRole role) => role switch
    {
        JobRole.Tank => 0,
        JobRole.Healer => 1,
        JobRole.MeleeDPS => 2,
        JobRole.RangedDPS => 3,
        JobRole.MagicalDPS => 4,
        JobRole.Limited => 5,
        _ => 99
    };

    internal static Dictionary<Job, List<PresetData>> GetGroupedPresets()
    {
        return AllPresets
            .Where(kvp => (int)kvp.Key > 100)
            .Where(kvp => kvp.Value.Parent == null)
            .Where(kvp => kvp.Value.JobInfo != null)
            .OrderBy(kvp => kvp.Value.JobInfo.Job is Job.ADV ? 5 : GetRoleOrder(kvp.Value.JobInfo.Role))
            .ThenByDescending(kvp => kvp.Value.JobInfo.Job is Job.ADV)
            .ThenByDescending(kvp => kvp.Value.JobInfo.Job is Job.MIN)
            .ThenBy(kvp => kvp.Value.JobInfo.Job)
            .ThenBy(kvp => kvp.Value.JobInfo.Order)
            .GroupBy(kvp => kvp.Value.JobInfo.Job)
            .ToDictionary(
                g => g.Key,
                g => g.Select(kvp => kvp.Value).ToList()
            );
    }

    internal static Dictionary<Preset, (Preset Preset, PresetData Info)[]> GetPresetChildren()
    {
        // Initialize dictionary with all presets as keys
        var childCombos = AllPresets.Keys
            .ToDictionary(p => p, _ => new List<Preset>());

        // Build parent → children map using cached Parent
        foreach (var (preset, attrs) in AllPresets)
        {
            if (attrs.Parent is { } parent)
            {
                childCombos[parent].Add(preset);
            }
        }

        // Project to final structure using cached CustomComboInfo
        return childCombos.ToDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value
                .Select(child =>
                {
                    var info = PresetStorage.AllPresets[child]!;
                    return (Preset: child, Info: info);
                })
                .OrderBy(tpl => tpl.Info.JobInfo.Order)
                .ToArray()
        );
    }

    public OpenWindow OpenWindow
    {
        get;
        set
        {
            ClearAnySearches();
            field = value;

            // Remember the tab for next time (the Debug tab only exists in debug builds)
            if (value is not (OpenWindow.None or OpenWindow.Debug or OpenWindow.Gallery) &&
                Service.Configuration.UILastTab != (int)value)
            {
                Service.Configuration.UILastTab = (int)value;
                Service.Configuration.Save();
            }
        }
    } = OpenWindow.PvE;

    /// <summary> Initializes a new instance of the <see cref="ConfigWindow"/> class. </summary>
    public ConfigWindow() : base($"{P.Name} {P.GetType().Assembly.GetName().Version}###WrathCombo")
    {
        RespectCloseHotkey = true;

        // Open on the tab the user was last on (the "always open to PvE/PvP"
        // options are applied when the window is opened, and still win)
        var lastTab = (OpenWindow)Service.Configuration.UILastTab;
        if (Enum.IsDefined(lastTab) &&
            lastTab is not (OpenWindow.None or OpenWindow.Debug or OpenWindow.Gallery))
            OpenWindow = lastTab;

        SetMinSize();

        Svc.PluginInterface.UiBuilder.DefaultFontHandle.ImFontChanged += SetMinSize;
    }

    private void SetMinSize(IFontHandle? fontHandle = null, ILockedImFont? lockedFont = null) =>
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(700, 100),
        };

    private Theme.Scope? _theme;

    public override void PreDraw()
    {
        _theme = Theme.Apply();
        // The shell positions its own padding so the sidebar can be flush
        // with the window edges.
        _theme.Var(ImGuiStyleVar.WindowPadding, Vector2.Zero);
    }

    public override void PostDraw()
    {
        Widgets.ClearSearchFocusRequest();
        _theme?.Dispose();
        _theme = null;
    }

    private const float SidebarWidth = 200f;
    private const float SidebarCollapsedWidth = 60f;

    /// <summary>Below this width the sidebar always shows as the icon rail.</summary>
    private const float AutoCollapseWidth = 820f;

    public override void Draw()
    {
        var avail = ImGui.GetContentRegionAvail();

        // A narrow window gets the icon rail whatever the user chose, and the
        // collapse button is hidden since it couldn't expand it
        var autoCollapsed = ImGui.GetWindowWidth() < Theme.Px(AutoCollapseWidth);
        var collapsed = Service.Configuration.UILeftColumnCollapsed || autoCollapsed;

        HandleShortcuts();

        DrawSidebar(collapsed, !autoCollapsed, avail.Y);
        ImGui.SameLine(0, 0);

        using (var main = ImRaii.Child("###WrathMain", new Vector2(0, avail.Y), false,
                   ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (main)
            {
                DrawTopBar();
                DrawBody();
            }
        }

        CommandPalette.Draw(ImGui.GetWindowPos(), ImGui.GetWindowSize());
        Tutorial.Draw(ImGui.GetWindowPos(), ImGui.GetWindowSize());
        Effects.Draw(ImGui.GetWindowPos(), ImGui.GetWindowPos() + ImGui.GetWindowSize());

        Presets.DrawDragDrop();
    }

    /// <summary>
    ///     Keyboard shortcuts: Backspace or Alt+Left goes back a step (like the
    ///     Back button), Ctrl+F jumps to the search box, and Ctrl+K (or whatever
    ///     <see cref="Configuration.PaletteShortcut"/> is set to) opens the
    ///     command palette. The Ctrl shortcuts work while the window is focused
    ///     or under the mouse; Backspace and Alt+Left need it focused (Backspace
    ///     is also how you delete in game chat). Back and Ctrl+F are ignored
    ///     while typing in a field.
    /// </summary>
    /// <remarks>
    ///     Each shortcut is read two ways: through ImGui, and through the
    ///     operating system's key state. Keys like Ctrl+K and Ctrl+F are common
    ///     game keybinds, and the game (or another plugin) can claim them before
    ///     ImGui sees them; the OS-level state doesn't depend on that.
    /// </remarks>
    private void HandleShortcuts()
    {
        var io = ImGui.GetIO();

        // Read the OS key state every frame (the edge detection needs that),
        // whether or not we end up acting on it
        var palette = Service.Configuration.PaletteShortcut ?? KeyChord.None;
        var osPalette = palette.IsSet &&
                        OsChordPressed("palette", (int)palette.Key, palette.Ctrl, palette.Alt, palette.Shift);
        var osCtrlF = OsChordPressed("ctrl+f", 0x46, ctrl: true);
        var osBack = OsChordPressed("back", 0x08);
        var osAltLeft = OsChordPressed("alt+left", 0x25, alt: true);

        // Recording a new shortcut in Settings, or a tutorial running: the
        // keys pressed are for that (and Esc cancels the recording or ends the
        // tutorial, rather than closing the window)
        RespectCloseHotkey = !Settings.RecordingKeybind && !Tutorial.Active;
        if (Settings.RecordingKeybind || Tutorial.Active)
            return;

        var focused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        var hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows);
        if (!focused && !hovered)
            return;

        // The palette shortcut (Ctrl+K by default) works even while typing in
        // a field, unless it's a plain key (or Shift+key) that would be typing
        if (palette.IsSet && (palette.HasCommandModifier || !io.WantTextInput) &&
            (ImGuiChordPressed(palette) || osPalette))
        {
            CommandPalette.Open();
            return;
        }

        if (io.WantTextInput)
            return;

        if ((io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.F, false)) || osCtrlF)
            Widgets.RequestSearchFocus();

        // Back needs the window itself focused, not just hovered
        if (focused &&
            (ImGui.IsKeyPressed(ImGuiKey.Backspace, false) ||
             (io.KeyAlt && ImGui.IsKeyPressed(ImGuiKey.LeftArrow, false)) ||
             osBack || osAltLeft))
            CurrentSubPage().Back?.Invoke();
    }

    private static readonly Dictionary<string, bool> OsChordWasDown = [];

    /// <summary>
    ///     True on the frame <paramref name="chord"/> is pressed according to
    ///     ImGui, with exactly its modifiers held.
    /// </summary>
    private static bool ImGuiChordPressed(KeyChord chord)
    {
        var key = chord.ImGuiKey;
        if (key == ImGuiKey.None)
            return false;

        var io = ImGui.GetIO();
        return io.KeyCtrl == chord.Ctrl && io.KeyAlt == chord.Alt && io.KeyShift == chord.Shift &&
               ImGui.IsKeyPressed(key, false);
    }

    /// <summary>
    ///     True on the frame a key goes down with exactly the Ctrl/Alt/Shift
    ///     state asked for (so Ctrl+Shift+K doesn't also count as Ctrl+K),
    ///     according to the operating system, and only while the game is the
    ///     foreground window. <paramref name="name"/> keys the edge detection.
    /// </summary>
    internal static bool OsChordPressed(string name, int virtualKey, bool ctrl = false, bool alt = false, bool shift = false)
    {
        const int vkShift = 0x10;
        const int vkControl = 0x11;
        const int vkMenu = 0x12; // Alt

        var down = ECommons.Interop.WindowFunctions.ApplicationIsActivated() &&
                   ECommons.GenericHelpers.IsKeyPressed(virtualKey) &&
                   ECommons.GenericHelpers.IsKeyPressed(vkControl) == ctrl &&
                   ECommons.GenericHelpers.IsKeyPressed(vkMenu) == alt &&
                   ECommons.GenericHelpers.IsKeyPressed(vkShift) == shift;

        OsChordWasDown.TryGetValue(name, out var wasDown);
        OsChordWasDown[name] = down;
        return down && !wasDown;
    }

    public static void ClearAnySearches()
    {
        Search = string.Empty;
        SearchDescription = true;
    }

    public override void OnClose()
    {
        ClearAnySearches();
        Tutorial.OnWindowClosed();

        // Normal close
        base.OnClose();
    }

    private void DrawSidebar(bool collapsed, bool canToggle, float height)
    {
        var sidebarWidth = Theme.Px(collapsed ? SidebarCollapsedWidth : SidebarWidth);
        var pad = Theme.Px(Theme.Space.Sm);
        var itemWidth = sidebarWidth - pad * 2f;

        using var bg = ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Sidebar);
        using var sidebar = ImRaii.Child("###WrathLeftSide",
            new Vector2(sidebarWidth, height), false,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (!sidebar)
            return;

        // Divider along the right edge
        var winPos = ImGui.GetWindowPos();
        ImGui.GetWindowDrawList().AddLine(
            new Vector2(winPos.X + sidebarWidth - 1f, winPos.Y),
            new Vector2(winPos.X + sidebarWidth - 1f, winPos.Y + height),
            Theme.U32(Theme.Border), 1f);

        ImGui.SetCursorPos(new Vector2(pad, pad));
        DrawBrand(collapsed, itemWidth);

        ImGui.SetCursorPosX(pad);
        ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Sm)));

        NavEntry(OpenWindow.PvE, UiIcon.PvE, MainWindowUI.Button_PvEFeatures, collapsed, pad, itemWidth);
        NavEntry(OpenWindow.PvP, UiIcon.PvP, MainWindowUI.Button_PvPFeatures, collapsed, pad, itemWidth);
        NavEntry(OpenWindow.AutoRotation, UiIcon.AutoRotation, MainWindowUI.Button_AutoRotation, collapsed, pad, itemWidth);
        NavEntry(OpenWindow.CustomActions, UiIcon.CustomActions, MainWindowUI.Button_CustomActions, collapsed, pad, itemWidth);

        ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Lg)));

        NavEntry(OpenWindow.Settings, UiIcon.Settings, MainWindowUI.Button_Settings, collapsed, pad, itemWidth);
        NavEntry(OpenWindow.Tutorials, UiIcon.Tutorials, MainWindowUI.Button_Tutorials, collapsed, pad, itemWidth);
        NavEntry(OpenWindow.About, UiIcon.About, MainWindowUI.Button_About, collapsed, pad, itemWidth);

#if DEBUG
        NavEntry(OpenWindow.Debug, UiIcon.Debug, "DEBUG", collapsed, pad, itemWidth);
        NavEntry(OpenWindow.Gallery, UiIcon.Gallery, "UI Gallery", collapsed, pad, itemWidth);
#endif

        Widgets.DrawNavIndicator();

        // (collapsed: just an icon per conflict, explained in its tooltip)
        ImGui.SetCursorPosX(pad);
        ConflictingPlugins.Draw(compact: collapsed);

        if (canToggle)
            DrawCollapseButton(collapsed, height, pad, itemWidth);
    }

    private void NavEntry(OpenWindow target, UiIcon icon, string label,
        bool collapsed, float pad, float width)
    {
        ImGui.SetCursorPosX(pad);
        if (Widgets.NavItem($"###Nav{target}", icon, label,
                OpenWindow == target, !collapsed, width))
            OpenWindow = target;
        Tutorial.ReportAnchor($"Nav{target}", ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        ImGui.Dummy(new Vector2(0, Theme.Px(2f)));
    }

    /// <summary> Logo and plugin name at the top of the sidebar. </summary>
    private static void DrawBrand(bool collapsed, float width)
    {
        string? imagePath;
        try
        {
            // Use the local image over a remote one
            imagePath = Path.Combine(
                Svc.PluginInterface.AssemblyLocation.Directory?.FullName!,
                "images\\wrathcombo.png");
            if (EzThrottler.Throttle("logTypeOfWrathIconUsed", 45000))
                PluginLog.Verbose("Using Local WrathCombo Icon");
        }
        catch (Exception)
        {
            // Fallback to the remote icon if there are any issues
            imagePath = Svc.PluginInterface.Manifest.IconUrl ?? "";
            if (EzThrottler.Throttle("logTypeOfWrathIconUsed", 45000))
                PluginLog.Verbose(
                    "Using Remote WrathCombo Icon\n             " +
                    Svc.PluginInterface.AssemblyLocation.Directory?.FullName! +
                    "images\\wrathcombo.png");
        }

        var logoSize = new Vector2(Theme.Px(36f));
        var start = ImGui.GetCursorPos();

        // Center the logo in the rail when collapsed
        if (collapsed)
            ImGui.SetCursorPosX(start.X + (width - logoSize.X) / 2f);

        // (recoloured to the user's accent)
        if (ThreadLoadImageHandler.TryGetTextureWrap(imagePath, out var logo))
            ImGui.Image(AccentLogo.Get(logo).Handle, logoSize);
        else
            ImGui.Dummy(logoSize);

        if (!collapsed)
        {
            ImGui.SameLine(0, Theme.Px(Theme.Space.Sm));
            ImGui.SetCursorPosY(start.Y + (logoSize.Y - ImGui.GetTextLineHeight()) / 2f);
            ImGui.TextUnformatted(P.Name);
        }
    }

    private static string PageTitle(OpenWindow window) => window switch
    {
        OpenWindow.PvE => MainWindowUI.Button_PvEFeatures,
        OpenWindow.PvP => MainWindowUI.Button_PvPFeatures,
        OpenWindow.AutoRotation => MainWindowUI.Button_AutoRotation,
        OpenWindow.CustomActions => MainWindowUI.Button_CustomActions,
        OpenWindow.Settings => MainWindowUI.Button_Settings,
        OpenWindow.Tutorials => MainWindowUI.Button_Tutorials,
        OpenWindow.About => MainWindowUI.Button_About,
        OpenWindow.Debug => "DEBUG",
        OpenWindow.Gallery => "UI Gallery",
        _ => string.Empty,
    };

    /// <summary>
    ///     Page title with a breadcrumb for the PvE / PvP job views, plus the
    ///     plugin version on the right.
    /// </summary>
    private void DrawTopBar()
    {
        var pad = Theme.Px(Theme.Space.Xl);
        var barHeight = Theme.Px(52f);
        var start = ImGui.GetCursorPos();
        var textY = start.Y + (barHeight - ImGui.GetTextLineHeight()) / 2f;

        ImGui.SetCursorPos(new Vector2(pad, textY));

        var (subPage, goBack) = CurrentSubPage();

        // Every element is placed at explicit coordinates on one shared text
        // baseline. (Chaining SameLine after the taller Back button gave the
        // first label a different baseline from the ones after it.)
        var title = PageTitle(OpenWindow);
        var spacing = ImGui.GetStyle().ItemSpacing.X;

        if (subPage is not null)
        {
            // Back button: an alternative to clicking the breadcrumb
            var buttonHeight = Theme.Px(28f * Theme.ControlScale);
            ImGui.SetCursorPos(new Vector2(pad,
                start.Y + (barHeight - buttonHeight) / 2f));
            if (Widgets.BackButton("topBarBack", FeaturesUI.Button_Back))
                goBack?.Invoke();
            var x = pad + ImGui.GetItemRectSize().X + Theme.Px(Theme.Space.Md);

            // "PvE Features  /  Paladin": the first part returns to the job list
            ImGui.SetCursorPos(new Vector2(x, textY));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextMuted);
            ImGui.TextUnformatted(title);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                ImGui.GetWindowDrawList().AddLine(
                    ImGui.GetItemRectMin() with { Y = ImGui.GetItemRectMax().Y },
                    ImGui.GetItemRectMax(),
                    Theme.U32(Theme.TextMuted), 1f);
            }
            if (ImGui.IsItemClicked())
                goBack?.Invoke();
            ImGui.PopStyleColor();
            x += ImGui.CalcTextSize(title).X + spacing;

            ImGui.SetCursorPos(new Vector2(x, textY));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextFaint);
            ImGui.TextUnformatted("/");
            ImGui.PopStyleColor();
            x += ImGui.CalcTextSize("/").X + spacing;

            ImGui.SetCursorPos(new Vector2(x, textY));
            ImGui.TextUnformatted(subPage);
        }
        else
        {
            ImGui.SetCursorPos(new Vector2(pad, textY));
            ImGui.TextUnformatted(title);
        }

        // Version, right-aligned
        var version = $"v{P.GetType().Assembly.GetName().Version}";
        var versionWidth = ImGui.CalcTextSize(version).X;
        ImGui.SetCursorPos(new Vector2(
            ImGui.GetWindowWidth() - pad - versionWidth, textY));
        var versionX = ImGui.GetCursorPosX();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextFaint);
        ImGui.TextUnformatted(version);
        ImGui.PopStyleColor();

        var paletteLeft = DrawPaletteButton(versionX - Theme.Px(Theme.Space.Md), start.Y, barHeight);
        DrawTourButton(paletteLeft - Theme.Px(Theme.Space.Sm), start.Y, barHeight);

        ImGui.SetCursorPos(new Vector2(0, start.Y + barHeight));
        Widgets.GradientDivider();
    }

    /// <summary>
    ///     The sub-page that is open (a job, or a settings, auto-rotation or
    ///     custom-actions section) and how to leave it; both null on a top-level
    ///     page.
    /// </summary>
    private (string? Name, Action? Back) CurrentSubPage()
    {
        switch (OpenWindow)
        {
            case OpenWindow.PvE when FeaturesWindow.OpenJob is { } pveJob:
                return (pveJob.Name(), () => FeaturesWindow.OpenJob = null);
            case OpenWindow.PvP when FeaturesWindow.OpenPvPJob is { } pvpJob:
                return (pvpJob.Name(), () => FeaturesWindow.OpenPvPJob = null);
            case OpenWindow.CustomActions when CustomActions.OpenSectionName is { } customSection:
                return (customSection, () => CustomActions.OpenSection = null);
            case OpenWindow.AutoRotation when AutoRotationTab.OpenSectionName is { } section:
                return (section, () => AutoRotationTab.OpenSection = null);
            case OpenWindow.Settings when Settings.OpenCategoryName is { } category:
                return (category, () => Settings.OpenCategory = null);
            default:
                return (null, null);
        }
    }

    private string? _pageKey;
    private float _pageFade = 1f;

    /// <summary>
    ///     A "search  Ctrl+K" button in the top bar (showing the configured
    ///     shortcut, if any), so the command palette is discoverable. Right-aligned to end at <paramref name="rightEdge"/>.
    /// </summary>
    /// <returns>The button's left edge, for placing things beside it.</returns>
    private static float DrawPaletteButton(float rightEdge, float barTop, float barHeight)
    {
        var shortcut = Service.Configuration.PaletteShortcut?.ToString() ?? string.Empty;
        var height = Theme.Px(26f);
        var padX = Theme.Px(Theme.Space.Sm);
        var gap = shortcut.Length > 0 ? Theme.Px(Theme.Space.Xs) : 0f;

        var glyph = FontAwesomeIcon.Search.ToIconString();
        Vector2 glyphSize;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            glyphSize = ImGui.CalcTextSize(glyph);
        var textSize = shortcut.Length > 0 ? ImGui.CalcTextSize(shortcut) : Vector2.Zero;
        var width = padX * 2f + glyphSize.X + gap + textSize.X;

        ImGui.SetCursorPos(new Vector2(rightEdge - width, barTop + (barHeight - height) / 2f));
        var pos = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, height);
        if (ImGui.InvisibleButton("###PaletteButton", size))
            CommandPalette.Open();
        var hovered = ImGui.IsItemHovered();
        var focused = Widgets.HasNavFocus();
        var hoverT = Anim.ForItem(Anim.Hover, hovered);
        if (hovered)
            ImGui.SetTooltip(MainWindowUI.Palette_Hint);

        var draw = ImGui.GetWindowDrawList();
        var rounding = Theme.Px(Theme.Radius.Md);
        draw.AddRectFilled(pos, pos + size,
            Theme.U32(Theme.Lerp(Theme.Surface, Theme.SurfaceHover, hoverT)), rounding);
        draw.AddRect(pos, pos + size, Theme.U32(Theme.Border), rounding, ImDrawFlags.None, 1f);

        var tone = Theme.U32(Theme.Lerp(Theme.TextFaint, Theme.TextMuted, hoverT));
        using (ImRaii.PushFont(UiBuilder.IconFont))
            draw.AddText(pos + new Vector2(padX, (height - glyphSize.Y) / 2f), tone, glyph);
        if (shortcut.Length > 0)
            draw.AddText(pos + new Vector2(padX + glyphSize.X + gap, (height - textSize.Y) / 2f), tone, shortcut);

        if (focused)
            Widgets.FocusRing(pos, pos + size, rounding);

        return rightEdge - width;
    }

    /// <summary>
    ///     The tutorial for the tab that's open: Auto-Rotation and Custom
    ///     Actions have their own, everywhere else gets the basic one.
    /// </summary>
    private static TutorialDefinition TutorialForTab(OpenWindow tab) => tab switch
    {
        OpenWindow.AutoRotation => AutoRotationTutorial.Instance,
        OpenWindow.CustomActions => CustomActionsTutorial.Instance,
        _ => GettingStartedTutorial.Instance,
    };

    /// <summary>
    ///     A square "?" button in the top bar that starts the tutorial for the
    ///     open tab (see <see cref="TutorialForTab" />), right-aligned to end at
    ///     <paramref name="rightEdge"/>.
    /// </summary>
    private static void DrawTourButton(float rightEdge, float barTop, float barHeight)
    {
        var tutorial = TutorialForTab(P.ConfigWindow.OpenWindow);

        var size = new Vector2(Theme.Px(26f));
        ImGui.SetCursorPos(new Vector2(rightEdge - size.X, barTop + (barHeight - size.Y) / 2f));
        var pos = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton("###TourButton", size))
            Tutorial.Start(tutorial);
        var hovered = ImGui.IsItemHovered();
        var focused = Widgets.HasNavFocus();
        var hoverT = Anim.ForItem(Anim.Hover, hovered);
        if (hovered)
            ImGui.SetTooltip(tutorial is GettingStartedTutorial
                ? MainWindowUI.Tutorial_TakeTour
                : string.Format(MainWindowUI.Tutorial_TakeNamed, tutorial.Title));

        var draw = ImGui.GetWindowDrawList();
        var rounding = Theme.Px(Theme.Radius.Md);
        draw.AddRectFilled(pos, pos + size,
            Theme.U32(Theme.Lerp(Theme.Surface, Theme.SurfaceHover, hoverT)), rounding);
        draw.AddRect(pos, pos + size, Theme.U32(Theme.Border), rounding, ImDrawFlags.None, 1f);

        var glyph = FontAwesomeIcon.Question.ToIconString();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyphSize = ImGui.CalcTextSize(glyph);
            draw.AddText(pos + (size - glyphSize) / 2f,
                Theme.U32(Theme.Lerp(Theme.TextFaint, Theme.TextMuted, hoverT)), glyph);
        }

        if (focused)
            Widgets.FocusRing(pos, pos + size, rounding);
    }

    private void DrawBody()
    {
        var pad = Theme.Px(Theme.Space.Xl);
        var avail = ImGui.GetContentRegionAvail();

        // Fade the page in (with a small upward slide) whenever it changes:
        // a different tab, or a different job / category / section
        var pageKey = $"{OpenWindow}|{CurrentSubPage().Name}";
        if (pageKey != _pageKey)
        {
            _pageKey = pageKey;
            _pageFade = Anim.Reduced ? 1f : 0f;
        }
        else
        {
            _pageFade += (1f - _pageFade) * Anim.Step(14f);
            if (_pageFade > 0.995f)
                _pageFade = 1f;
        }
        var slide = (1f - _pageFade) * Theme.Px(8f);

        ImGui.SetCursorPos(ImGui.GetCursorPos() + new Vector2(pad, Theme.Px(Theme.Space.Md) + slide));
        using var fade = ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.15f + 0.85f * _pageFade);
        using var rightChild = ImRaii.Child("###WrathRightSide",
            new Vector2(avail.X - pad * 2f,
                avail.Y - Theme.Px(Theme.Space.Md) - Theme.Px(Theme.Space.Sm) - slide),
            false);
        if (!rightChild) return;

        if (OpenWindow == OpenWindow.None)
            OpenWindow = OpenWindow.PvE;

        switch (OpenWindow)
        {
            case OpenWindow.PvE:
                PvEFeatures.Draw();
                break;
            case OpenWindow.PvP:
                PvPFeatures.Draw();
                break;
            case OpenWindow.Settings:
                Settings.Draw();
                break;
            case OpenWindow.Tutorials:
                Tutorials.Draw();
                break;
            case OpenWindow.About:
                // The About content is drawn by a library component, so it can't be
                // restyled directly; a card gives it the same surface as the rest
                // No side padding: PunishLib centres its lines from the window's
                // left edge, ignoring padding, so any padding would put them off
                // centre (and out of line with the button below). The top and
                // bottom space is added by hand instead.
                using (Widgets.Card("about", 0f))
                {
                    ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Lg)));
                    PunishGui.AboutTab.Draw(P.Name);
                    ImGuiEx.LineCentered(() =>
                    {
                        if (ImGuiEx.Button($"Additional custom action icons by alexisoffline"))
                        {
                            Process.Start(new ProcessStartInfo()
                            {
                                FileName = "https://ko-fi.com/alexisoffline/",
                                UseShellExecute = true
                            });
                        }
                    });
                    ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Lg)));
                }
                break;
            case OpenWindow.Debug:
                Debug.Draw();
                break;
#if DEBUG
            case OpenWindow.Gallery:
                UiGallery.Draw();
                break;
#endif
            case OpenWindow.AutoRotation:
                AutoRotationTab.Draw();
                break;
            case OpenWindow.CustomActions:
                CustomActions.Draw();
                break;
        }
    }

    private static void DrawCollapseButton(bool collapsed, float sidebarHeight, float pad, float width)
    {
        ImGui.SetCursorPos(new Vector2(pad,
            sidebarHeight - Theme.Px(36f * Theme.ControlScale) - pad));

        var icon = collapsed ? UiIcon.CollapseRight : UiIcon.CollapseLeft;
        var label = collapsed ? MainWindowUI.Button_ExpandSidebar : MainWindowUI.Button_CollapseSidebar;

        if (Widgets.NavItem("###NavCollapse", icon, label, false, !collapsed, width))
        {
            Service.Configuration.UILeftColumnCollapsed = !collapsed;
            Service.Configuration.Save();
        }
    }


    public void Dispose()
    {
        Svc.PluginInterface.UiBuilder.DefaultFontHandle.ImFontChanged -= SetMinSize;
    }
}

public enum OpenWindow
{
    None = 0,
    PvE = 1,
    PvP = 2,
    Settings = 3,
    AutoRotation = 4,
    About = 5,
    Debug = 6,
    CustomActions = 7,

    /// <summary>The debug-only UI gallery.</summary>
    Gallery = 8,

    Tutorials = 9,
}