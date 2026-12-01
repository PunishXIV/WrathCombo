using Dalamud.Interface.Utility.Raii;
using ECommons.ExcelServices;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using WrathCombo.Core;
using WrathCombo.Extensions;
using WrathCombo.Resources.Localization.UI.Features;
using WrathCombo.Resources.Localization.UI.MainWindow;
using WrathCombo.Services;
using WrathCombo.Window.Tabs;

namespace WrathCombo.Window;

/// <summary>
///     A quick-jump palette (Ctrl+K): one search box across the tabs, jobs,
///     settings, Auto-Rotation options and individual features, where picking a
///     result takes you straight to it. Arrow keys and Enter work, so it can be
///     used without the mouse.
/// </summary>
internal static class CommandPalette
{
    private const string PopupId = "##WrathCommandPalette";

    private readonly record struct Result(string Label, string Tag, Action Go);

    private static bool _openRequested;
    private static bool _focusInput;
    private static string _query = string.Empty;
    private static string? _builtFor;
    private static List<Result> _results = [];
    private static int _selected;
    private static bool _scrollToSelected;

    /// <summary>Open the palette on the next draw.</summary>
    public static void Open() => _openRequested = true;

    /// <summary>
    ///     Draw the palette if it is open. Call every frame from inside the
    ///     config window, passing that window's position and size so the palette
    ///     can centre on it.
    /// </summary>
    public static void Draw(Vector2 windowPos, Vector2 windowSize)
    {
        if (_openRequested)
        {
            _openRequested = false;
            _query = string.Empty;
            _builtFor = null;
            _selected = 0;
            _focusInput = true;
            ImGui.OpenPopup(PopupId);
        }

        var width = Math.Min(Theme.Px(560f), windowSize.X - Theme.Px(48f));
        ImGui.SetNextWindowPos(
            new Vector2(windowPos.X + windowSize.X / 2f, windowPos.Y + Theme.Px(90f)),
            ImGuiCond.Always, new Vector2(0.5f, 0f));
        ImGui.SetNextWindowSize(new Vector2(width, 0f));

        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, Theme.Px(Theme.Radius.Lg));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Theme.Px(Theme.Space.Md)));
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.BorderStrong);
        var open = ImGui.BeginPopup(PopupId,
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.AlwaysAutoResize);
        try
        {
            if (open)
                DrawContents();
        }
        finally
        {
            if (open)
                ImGui.EndPopup();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar(2);
        }
    }

    private static void DrawContents()
    {
        Widgets.SearchBox("##paletteInput", MainWindowUI.Palette_Hint, ref _query,
            ImGui.GetContentRegionAvail().X, maxLength: 60, focus: _focusInput);
        _focusInput = false;

        if (_builtFor != _query)
        {
            _builtFor = _query;
            _results = Search(_query.Trim());
            _selected = 0;
        }

        ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Xs)));

        if (_results.Count == 0)
        {
            Widgets.MutedText(FeaturesUI.Info_pvpNothing);
            return;
        }

        // Keyboard: arrows move the selection, Enter picks it
        if (ImGui.IsKeyPressed(ImGuiKey.DownArrow))
        {
            _selected = Math.Min(_results.Count - 1, _selected + 1);
            _scrollToSelected = true;
        }
        if (ImGui.IsKeyPressed(ImGuiKey.UpArrow))
        {
            _selected = Math.Max(0, _selected - 1);
            _scrollToSelected = true;
        }

        Result? picked = null;
        if (ImGui.IsKeyPressed(ImGuiKey.Enter, false) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter, false))
            picked = _results[_selected];

        var rowHeight = Theme.Px(34f);
        var listHeight = Math.Min(_results.Count * rowHeight, Theme.Px(320f));
        using (var list = ImRaii.Child("##paletteResults", new Vector2(0, listHeight), false))
        {
            if (list)
            {
                var draw = ImGui.GetWindowDrawList();
                for (var i = 0; i < _results.Count; i++)
                {
                    var pos = ImGui.GetCursorScreenPos();
                    var size = new Vector2(ImGui.GetContentRegionAvail().X, rowHeight);

                    if (ImGui.InvisibleButton($"##paletteRow{i}", size))
                        picked = _results[i];
                    if (ImGui.IsItemHovered() && ImGui.GetIO().MouseDelta != Vector2.Zero)
                        _selected = i;

                    if (i == _selected)
                    {
                        draw.AddRectFilled(pos, pos + size, Theme.U32(Theme.AccentSoft),
                            Theme.Px(Theme.Radius.Sm));
                        if (_scrollToSelected)
                        {
                            ImGui.SetScrollHereY();
                            _scrollToSelected = false;
                        }
                    }

                    var textY = pos.Y + (rowHeight - ImGui.GetTextLineHeight()) / 2f;
                    draw.AddText(new Vector2(pos.X + Theme.Px(10f), textY),
                        Theme.U32(Theme.Text), _results[i].Label);

                    var tag = _results[i].Tag;
                    var tagWidth = ImGui.CalcTextSize(tag).X;
                    draw.AddText(new Vector2(pos.X + size.X - tagWidth - Theme.Px(10f), textY),
                        Theme.U32(Theme.TextFaint), tag);
                }
            }
        }

        if (picked is { } result)
        {
            result.Go();
            ImGui.CloseCurrentPopup();
        }
    }

    #region Searching

    private static List<Result> Search(string query)
    {
        var window = P.ConfigWindow;
        var results = new List<Result>();

        bool Matches(string text) =>
            query.Length == 0 || text.Contains(query, StringComparison.OrdinalIgnoreCase);

        // Best matches first: names that start with the query
        IEnumerable<T> Ranked<T>(IEnumerable<T> items, Func<T, string> text) => items
            .Where(x => Matches(text(x)))
            .OrderBy(x => text(x).StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 0 : 1);

        // Whether a result should show the search text on its page: only when
        // search bars are on, or the user couldn't clear it
        var canSearch = Service.Configuration.UIShowSearchBar;

        // --- tabs (always offered, so an empty box lists them)
        (OpenWindow Tab, string Name)[] tabs =
        [
            (OpenWindow.PvE, MainWindowUI.Button_PvEFeatures),
            (OpenWindow.PvP, MainWindowUI.Button_PvPFeatures),
            (OpenWindow.AutoRotation, MainWindowUI.Button_AutoRotation),
            (OpenWindow.CustomActions, MainWindowUI.Button_CustomActions),
            (OpenWindow.Settings, MainWindowUI.Button_Settings),
            (OpenWindow.Tutorials, MainWindowUI.Button_Tutorials),
            (OpenWindow.About, MainWindowUI.Button_About),
        ];
        foreach (var (tab, name) in Ranked(tabs, x => x.Name))
            results.Add(new Result(name, MainWindowUI.Palette_Tab, () => window.OpenWindow = tab));

        if (query.Length < 2)
            return results;

        // --- the onboarding tour
        if (Matches(MainWindowUI.Tutorial_TakeTour) || Matches("tutorial"))
            results.Add(new Result(MainWindowUI.Tutorial_TakeTour, MainWindowUI.Palette_Help,
                () => Tutorial.Start(GettingStartedTutorial.Instance)));

        // --- jobs, PvE then PvP
        foreach (var (job, presets) in Ranked(
                         ConfigWindow.groupedPresets.Where(x => x.Value.Count > 0),
                         x => x.Value[0].JobInfo.JobName)
                     .Take(6))
        {
            var jobName = presets[0].JobInfo.JobName;
            results.Add(new Result(jobName, MainWindowUI.Palette_Job, () =>
            {
                window.OpenWindow = OpenWindow.PvE;
                FeaturesWindow.OpenJob = job;
            }));
        }

        foreach (var (job, presets) in Ranked(
                         ConfigWindow.groupedPresets.Where(x =>
                             x.Value.Any(p => p.IsPvP && !p.ShouldBeHidden)),
                         x => x.Value[0].JobInfo.JobName)
                     .Take(4))
        {
            var jobName = $"{presets[0].JobInfo.JobName} (PvP)";
            if (!Matches(jobName))
                continue;
            results.Add(new Result(jobName, MainWindowUI.Palette_Job, () =>
            {
                window.OpenWindow = OpenWindow.PvP;
                FeaturesWindow.OpenPvPJob = job;
            }));
        }

        // --- settings
        foreach (var setting in Ranked(Settings.SettingsList.Where(s => !string.IsNullOrEmpty(s.Name)),
                         s => s.Name).Take(5))
        {
            var captured = setting;
            results.Add(new Result(setting.Name, MainWindowUI.Button_Settings, () =>
            {
                window.OpenWindow = OpenWindow.Settings;
                if (canSearch)
                    ConfigWindow.Search = captured.Name;
                else
                    Settings.OpenCategory = captured.Category;
            }));
        }

        // --- Auto-Rotation options
        foreach (var (label, section) in Ranked(AutoRotationTab.OptionLabels(), x => x.Label).Take(5))
        {
            var captured = (label, section);
            results.Add(new Result(label, MainWindowUI.Button_AutoRotation, () =>
            {
                window.OpenWindow = OpenWindow.AutoRotation;
                if (canSearch)
                    ConfigWindow.Search = captured.label;
                else
                    AutoRotationTab.OpenSection = captured.section;
            }));
        }

        // --- individual features (presets)
        foreach (var (preset, data) in Ranked(
                         PresetStorage.AllPresets.Where(kv =>
                             kv.Value.JobInfo is not null && !kv.Value.ShouldBeHidden),
                         kv => kv.Value.Name).Take(6))
        {
            var job = data.JobInfo.Job;
            var pvp = data.IsPvP;
            var name = data.Name;
            results.Add(new Result(name, $"{MainWindowUI.Palette_Feature} · {data.JobInfo.JobShorthand}", () =>
            {
                window.OpenWindow = pvp ? OpenWindow.PvP : OpenWindow.PvE;
                if (pvp)
                    FeaturesWindow.OpenPvPJob = job;
                else
                    FeaturesWindow.OpenJob = job;

                // The job page filters to the feature when search is on
                if (canSearch)
                    ConfigWindow.Search = name;
            }));
        }

        return results;
    }

    #endregion
}
