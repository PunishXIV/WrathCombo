#region

using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ECommons.DalamudServices;
using ECommons.ExcelServices;
using ECommons.ImGuiMethods;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using WrathCombo.API.Attribute;
using WrathCombo.API.Enum;
using WrathCombo.Extensions;
using WrathCombo.Resources.Localization.UI.MainWindow;
using WrathCombo.Window;

// ReSharper disable VariableHidesOuterVariable

#endregion

namespace WrathCombo.Services.IPC;

public class UIHelper(Leasing leasing)
{
    private readonly Leasing _leasing = leasing;
    private readonly Search _search = P.IPCSearch;

    #region Checks for the UI

    #region Auto-Rotation

    private DateTime? _autoRotationUpdated;

    private (string controllers, bool state)
        AutoRotationControlled { get; set; } = (string.Empty, false);

    internal (string controllers, bool state)? AutoRotationStateControlled()
    {
        // Return the cached value if it is valid, fastest
        if (string.IsNullOrEmpty(AutoRotationControlled.controllers) &&
            _autoRotationUpdated is not null &&
            _autoRotationUpdated == _leasing.AutoRotationStateUpdated)
            return AutoRotationControlled;

        // Bail if the state is not controlled, fast
        var controlled = _leasing.CheckAutoRotationControlled();
        if (controlled is null)
            return null;

        // Re-populate the cache with the current state, slowest
        var controllers = _leasing.Registrations.Values
            .Where(l => l.AutoRotationControlled.Count != 0)
            .OrderByDescending(l => l.LastUpdated)
            .ToList();
        var controllingLeases = controllers
            .Select(l => l.PluginName);
        var controlledState = controllers
            .First().AutoRotationControlled[0];
        AutoRotationControlled =
            (string.Join(", ", controllingLeases), controlledState);
        _autoRotationUpdated = _leasing.AutoRotationStateUpdated;

        return AutoRotationControlled;
    }

    #endregion

    #region Jobs

    private DateTime? _jobsUpdated;

    private Dictionary<uint, (string controllers, bool state)>
        JobsControlled { get; } = new();

    internal (string controllers, bool state)? JobControlled(Job job)
    {
        uint jobId = (uint)job;

        if (_jobsUpdated != _leasing.JobsUpdated)
            JobsControlled.Clear();

        // Return the cached value if it is valid, fastest
        if (_jobsUpdated is not null &&
            _jobsUpdated == _leasing.JobsUpdated &&
            JobsControlled.TryGetValue(jobId, out var jobControlled))
        {
            if (string.IsNullOrEmpty(jobControlled.controllers))
                return null;
            return jobControlled;
        }

        // Bail if the job is not controlled, fast
        if ((JobsControlled.TryGetValue(jobId, out var jobNotControlled) &&
             string.IsNullOrEmpty(jobNotControlled.controllers)) ||
            _leasing.CheckJobControlled(job) is null)
        {
            if (string.IsNullOrEmpty(jobNotControlled.controllers))
            {
                JobsControlled[jobId] = (string.Empty, false);
                _jobsUpdated = _leasing.JobsUpdated;
            }

            return null;
        }

        // Re-populate the cache with the current set of controlled jobs, slowest
        JobsControlled.Clear();
        foreach (var jobListing in Enum.GetValues<Job>())
            JobsControlled[(uint)jobListing] = (string.Empty, false);
        foreach (var controlledJob in _search.AllJobsControlled)
            JobsControlled[(uint)controlledJob.Key] =
                (string.Join(", ", controlledJob.Value.Keys), true);
        _jobsUpdated = _leasing.JobsUpdated;

        return JobsControlled.ContainsKey(jobId) ? JobsControlled[jobId] : (string.Empty, false);
    }

    #endregion

    #region Presets

    private DateTime? _presetsUpdated;

    private ConcurrentDictionary<string, (string controllers, bool enabled, bool
            autoMode)>
        PresetsControlled { get; } = new();

    internal (string controllers, bool enabled, bool autoMode)?
        PresetControlled(Preset preset)
    {
        var presetName = preset.ToString();

        var presetsUpdated = (DateTime)
            (_leasing.CombosUpdated > _leasing
                .OptionsUpdated
                ? _leasing.CombosUpdated
                : _leasing.OptionsUpdated ?? DateTime.MinValue);

        if (_presetsUpdated != presetsUpdated &&
            _presetsUpdated is not null)
            PresetsControlled.Clear();

        // Return the cached value if it is valid, fastest
        if (_presetsUpdated is not null &&
            _presetsUpdated == presetsUpdated &&
            PresetsControlled.TryGetValue(presetName, out var presetControlled))
        {
            if (string.IsNullOrEmpty(presetControlled.controllers))
                return null;
            return presetControlled;
        }

        // Bail if the preset is not controlled, fast-ish
        if ((PresetsControlled.TryGetValue(presetName,
                 out var presetNotControlled) &&
             string.IsNullOrEmpty(presetNotControlled.controllers)) ||
            (_leasing.CheckComboControlled(presetName) is null &&
             _leasing.CheckComboOptionControlled(presetName) is null))
        {
            if (string.IsNullOrEmpty(presetNotControlled.controllers))
            {
                PresetsControlled[presetName] =
                    (string.Empty, false, false);
                _presetsUpdated = presetsUpdated;
            }

            return null;
        }

        // Re-populate the cache with the current set of controlled presets, slowest
        PresetsControlled.Clear();
        foreach (var controlledPreset in _search.AllPresetsControlled)
            PresetsControlled[controlledPreset.Key.ToString()] =
                (string.Join(", ", controlledPreset.Value.Keys),
                    controlledPreset.Value.Values.First().enabled,
                    controlledPreset.Value.Values.First().autoMode);

        if (!PresetsControlled.ContainsKey(presetName))
            PresetsControlled[presetName] =
                (string.Empty, false, false);
        _presetsUpdated = presetsUpdated;

        return PresetsControlled[presetName];
    }

    #endregion

    #region Auto-Rotation Configs

    private DateTime? _autoRotationConfigsUpdated;

    private Dictionary<string, (string controllers, int state)>
        AutoRotationConfigsControlled { get; } = new();

    internal (string controllers, int state)? AutoRotationConfigControlled(
        string configName)
    {
        if (_autoRotationConfigsUpdated != _leasing.AutoRotationConfigsUpdated)
            AutoRotationConfigsControlled.Clear();

        // Return the cached value if it is valid, fastest
        if (_autoRotationConfigsUpdated is not null &&
            _autoRotationConfigsUpdated == _leasing.AutoRotationConfigsUpdated &&
            AutoRotationConfigsControlled.TryGetValue(configName,
                out var configControlled))
        {
            if (string.IsNullOrEmpty(configControlled.controllers))
                return null;
            return AutoRotationConfigsControlled[configName];
        }

        // Bail if the config is not controlled, fast-ish
        if ((AutoRotationConfigsControlled.TryGetValue(configName,
                 out var configNotControlled) &&
             string.IsNullOrEmpty(configNotControlled.controllers)) ||
            // Parsed only here: this is read many times a frame, and the cache above answers nearly all of them
            _leasing.CheckAutoRotationConfigControlled(Enum.Parse<AutoRotationConfigOption>(configName)) is null)
        {
            if (string.IsNullOrEmpty(configNotControlled.controllers))
            {
                AutoRotationConfigsControlled[configName] = (string.Empty, 0);
                _autoRotationConfigsUpdated = _leasing.AutoRotationConfigsUpdated;
            }

            return null;
        }

        // Re-populate the cache with the current set of controlled configs, slowest
        AutoRotationConfigsControlled.Clear();
        foreach (var controlledConfig in _search.AllAutoRotationConfigsControlled)
        {
            var controllers = string.Join(", ", controlledConfig.Value.Keys);
            var state = controlledConfig.Value.Values.First();
            AutoRotationConfigsControlled[controlledConfig.Key.ToString()] =
                (controllers, state);
        }

        _autoRotationConfigsUpdated = _search.LastCacheUpdateForAutoRotationConfigs;

        return AutoRotationConfigsControlled[configName];
    }

    #endregion

    #endregion

    #region Helper methods for the UI

    internal int ShowNumberOfLeasees() => _leasing.Registrations.Count;

    internal (string pluginName, int configurationsCount)[] ShowLeasees() =>
        _leasing.Registrations.Values
            .Select(l => (l.PluginName, l.SetsLeased))
            .ToArray();

    #region Indicator pill

    /// <summary>
    ///     Resolves who controls the given target (exactly one of the
    ///     arguments should be set), or null if nobody does.
    /// </summary>
    private string? ControllersOf(
        bool? forAutoRotation = null,
        Job? forJob = null,
        Preset? forPreset = null,
        string? forAutoRotationConfig = null)
    {
        try
        {
            if (forAutoRotation is not null)
                return AutoRotationStateControlled()?.controllers;
            if (forJob is { } job)
                return JobControlled(job)?.controllers;
            if (forPreset is { } preset)
                return PresetControlled(preset)?.controllers;
            if (forAutoRotationConfig is not null)
                return AutoRotationConfigControlled(forAutoRotationConfig)?.controllers;
        }
        catch (Exception e)
        {
            Logging.Error("Error in UIHelper.\n" + e);
        }

        return null;
    }

    private static string PillText(string controllers, bool shortDisplay) =>
        shortDisplay
            ? MainWindowUI.Ipc_Controlled
            : string.Format(MainWindowUI.Ipc_ControlledBy, controllers);

    /// <summary>Height of the indicator pill, for vertically centring it.</summary>
    internal static float IndicatorHeight =>
        ImGui.GetTextLineHeight() + Theme.Px(4f) * 2f;

    /// <summary>
    ///     The width the indicator pill will take for a job, so a layout can
    ///     reserve exactly that much room. Zero if the job isn't controlled.
    /// </summary>
    internal float IndicatorWidth(Job job, bool showX = true, bool shortDisplay = false) =>
        ControllersOf(forJob: job) is { Length: > 0 } controllers
            ? MeasurePill(PillText(controllers, shortDisplay), showX).Total
            : 0f;

    private static float PillGap => Theme.Px(Theme.Space.Xs + 2f);

    private static (float Body, float Revoke, float Total) MeasurePill(string text, bool showX)
    {
        var padX = Theme.Px(Theme.Space.Sm);
        Vector2 glyph;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            glyph = ImGui.CalcTextSize(FontAwesomeIcon.Plug.ToIconString());
        var body = padX + glyph.X + PillGap + ImGui.CalcTextSize(text).X + padX;
        var revoke = showX ? IndicatorHeight : 0f;
        return (body, revoke, body + revoke);
    }

    /// <summary>
    ///     A rounded "plug  Controlled by X" pill in the info tone. With
    ///     <paramref name="showX"/>, its right end is a revoke button that
    ///     turns red on hover.
    /// </summary>
    private bool ShowIPCControlledIndicator
    (bool? forAutoRotation = null,
        Job? forJob = null,
        Preset? forPreset = null,
        string? forAutoRotationConfig = null,
        bool showX = true,
        bool shortDisplay = false)
    {
        var controllers = ControllersOf(
            forAutoRotation, forJob, forPreset, forAutoRotationConfig);
        if (string.IsNullOrEmpty(controllers))
            return false;

        var id = "ipcPill" + forAutoRotation + forJob + forPreset + forAutoRotationConfig;
        var text = PillText(controllers, shortDisplay);
        var (bodyWidth, revokeWidth, total) = MeasurePill(text, showX);
        var height = IndicatorHeight;
        var rounding = height / 2f;
        var tone = Theme.Info;

        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();

        ImGui.PushID(id);

        // Body: shows who is in control (hover for the details)
        ImGui.InvisibleButton("##body", new Vector2(bodyWidth, height));
        var bodyHovered = ImGui.IsItemHovered();

        // Revoke segment
        var revokeHovered = false;
        var revokeFocused = false;
        if (showX)
        {
            ImGui.SameLine(0, 0);
            if (ImGui.InvisibleButton("##revoke", new Vector2(revokeWidth, height)))
                RevokeControl(controllers);
            revokeHovered = ImGui.IsItemHovered();
            revokeFocused = Widgets.HasNavFocus();
        }

        var end = pos + new Vector2(total, height);
        draw.AddRectFilled(pos, end, Theme.U32(Theme.WithAlpha(tone, 0.14f)), rounding);
        draw.AddRect(pos, end, Theme.U32(Theme.WithAlpha(tone, 0.40f)), rounding,
            ImDrawFlags.None, 1f);

        var padX = Theme.Px(Theme.Space.Sm);
        var glyph = FontAwesomeIcon.Plug.ToIconString();
        Vector2 glyphSize;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            glyphSize = ImGui.CalcTextSize(glyph);
            draw.AddText(pos + new Vector2(padX, (height - glyphSize.Y) / 2f),
                Theme.U32(tone), glyph);
        }

        var textSize = ImGui.CalcTextSize(text);
        draw.AddText(pos + new Vector2(padX + glyphSize.X + PillGap, (height - textSize.Y) / 2f),
            Theme.U32(Theme.Lerp(tone, Theme.Text, 0.35f)), text);

        if (showX)
        {
            var segMin = pos + new Vector2(bodyWidth, 0);
            var hot = revokeHovered || revokeFocused;
            var hoverT = Anim.ForItem(Anim.Hover, hot);

            // A hairline between the label and the revoke segment
            draw.AddLine(segMin + new Vector2(0, Theme.Px(4f)),
                segMin + new Vector2(0, height - Theme.Px(4f)),
                Theme.U32(Theme.WithAlpha(tone, 0.40f)), 1f);
            if (hoverT > 0f)
                draw.AddRectFilled(segMin, end,
                    Theme.U32(Theme.WithAlpha(Theme.Danger, 0.28f * hoverT)),
                    rounding, ImDrawFlags.RoundCornersRight);

            var x = FontAwesomeIcon.Times.ToIconString();
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var xSize = ImGui.CalcTextSize(x);
                draw.AddText(segMin + (new Vector2(revokeWidth, height) - xSize) / 2f,
                    Theme.U32(Theme.Lerp(tone, Theme.Danger, hoverT)), x);
            }

            if (revokeFocused)
                Widgets.FocusRing(segMin, end, rounding);
            if (hot)
                ImGui.SetTooltip(string.Format(MainWindowUI.Ipc_RevokeTooltip, controllers));
        }

        ImGui.PopID();

        if (bodyHovered)
            ImGui.SetTooltip(string.Format(
                showX ? MainWindowUI.Ipc_IndicatorTooltip : MainWindowUI.Ipc_IndicatorTooltipOpenJob,
                controllers));

        return true;
    }

    /// <summary>
    ///     A small plug glyph on a job card, its top-right corner at
    ///     <paramref name="topRight"/>, with the controllers in a tooltip.
    /// </summary>
    /// <returns>The glyph's width (0 if the job isn't controlled).</returns>
    internal float DrawJobCardIndicator(Job job, Vector2 topRight, bool cardHovered)
    {
        if (ControllersOf(forJob: job) is not { Length: > 0 } controllers)
            return 0f;

        var glyph = FontAwesomeIcon.Plug.ToIconString();
        Vector2 size;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            size = ImGui.CalcTextSize(glyph);
            ImGui.GetWindowDrawList().AddText(topRight - new Vector2(size.X, 0),
                Theme.U32(Theme.Info), glyph);
        }

        var min = topRight - new Vector2(size.X + Theme.Px(4f), Theme.Px(4f));
        var max = topRight + new Vector2(Theme.Px(4f), size.Y + Theme.Px(4f));
        if (cardHovered && ImGui.IsMouseHoveringRect(min, max))
            ImGui.SetTooltip(string.Format(MainWindowUI.Ipc_IndicatorTooltipOpenJob, controllers));

        return size.X;
    }

    #endregion

    #region Controlled inputs

    // A controlled option is drawn as its normal control, disabled and showing
    // the value the other plugin set, followed by a plug glyph. Hovering either
    // explains who is in control and how to take it back.

    /// <summary>
    ///     The width <see cref="ControlledSuffix"/> adds after a preset's
    ///     controls (enable / Auto-Mode) when the preset is controlled, so a
    ///     right-aligned row can allow for it. Zero when it isn't controlled.
    /// </summary>
    internal float ControlledSuffixWidth(Preset preset)
    {
        if (ControllersOf(forPreset: preset) is not { Length: > 0 })
            return 0f;

        using (ImRaii.PushFont(UiBuilder.IconFont))
            return Theme.Px(Theme.Space.Sm) +
                   ImGui.CalcTextSize(FontAwesomeIcon.Plug.ToIconString()).X;
    }

    /// <summary>The plug glyph after a controlled control, and the shared tooltip.</summary>
    private static void ControlledSuffix(string controllers)
    {
        var controlHovered = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);

        ImGui.SameLine(0, Theme.Px(Theme.Space.Sm));
        ImGui.AlignTextToFramePadding();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Info))
            ImGui.TextUnformatted(FontAwesomeIcon.Plug.ToIconString());

        if (controlHovered || ImGui.IsItemHovered())
            ImGui.SetTooltip(string.Format(MainWindowUI.Ipc_OptionTooltip, controllers));
    }

    // Method to display a disabled toggle/checkbox holding the controlled value
    private bool ShowIPCControlledCheckbox
    (string label, ref bool backupVar,
        bool? forAutoRotation = null,
        Job? forJob = null,
        Preset? forPreset = null,
        bool presetShowState = true,
        string? forAutoRotationConfig = null)
    {
        // A preset's controls (enable and Auto-Mode) and the Auto-Rotation
        // master switch are toggle switches; the other options are checkboxes
        var asToggle = forPreset is not null || forAutoRotation is not null;

        bool Control(string label, ref bool value) =>
            asToggle
                ? Widgets.ToggleSwitchLabeled(label, ref value)
                : ImGui.Checkbox(label, ref value);

        (string controllers, bool state)? controlled = null;
        try
        {
            if (forAutoRotation is not null)
                controlled = AutoRotationStateControlled();
            if (forJob is { } job)
                controlled = JobControlled(job);
            if (forPreset is { } preset && PresetControlled(preset) is { } check)
                controlled = (check.controllers,
                    presetShowState ? check.enabled : check.autoMode);
            if (forAutoRotationConfig is not null &&
                AutoRotationConfigControlled(forAutoRotationConfig) is { } config)
                controlled = (config.controllers, config.state == 1);
        }
        catch (Exception e)
        {
            Logging.Error("Error in UIHelper.\n" + e);
            controlled = null;
        }

        if (controlled is not { } c || string.IsNullOrEmpty(c.controllers))
            return Control(label, ref backupVar);

        var shown = c.state;
        using (ImRaii.Disabled())
            Control(label, ref shown);
        ControlledSuffix(c.controllers);

        return false;
    }

    private bool ShowIPCControlledSlider
        (string label, ref int backupVar, string? forAutoRotationConfig = null)
    {
        static bool Control(string label, ref int value)
        {
            ImGuiEx.SetNextItemWidthScaled(200);
            return ImGuiEx.SliderInt(label, ref value, 1, 99, "%d%%");
        }

        if (forAutoRotationConfig is null ||
            !TryGetConfig(forAutoRotationConfig, out var controllers, out var state))
            return Control(label, ref backupVar);

        using (ImRaii.Disabled())
            Control(label, ref state);
        ControlledSuffix(controllers);

        return false;
    }

    private bool ShowIPCControlledCombo
    (string label, bool useDPSVar,
        ref DPSRotationMode dpsVar, ref HealerRotationMode healVar,
        string? forAutoRotationConfig = null)
    {
        if (forAutoRotationConfig is null ||
            !TryGetConfig(forAutoRotationConfig, out var controllers, out var state))
            return useDPSVar
                ? ImGuiEx.EnumCombo(label, ref dpsVar)
                : ImGuiEx.EnumCombo(label, ref healVar);

        using (ImRaii.Disabled())
        {
            if (useDPSVar)
            {
                var shown = (DPSRotationMode)state;
                ImGuiEx.EnumCombo(label, ref shown);
            }
            else
            {
                var shown = (HealerRotationMode)state;
                ImGuiEx.EnumCombo(label, ref shown);
            }
        }
        ControlledSuffix(controllers);

        return false;
    }

    private bool ShowIPCControlledNumberInput
        (string label, ref int? backupVar, string? forAutoRotationConfig = null)
    {
        if (forAutoRotationConfig is null ||
            !TryGetConfig(forAutoRotationConfig, out var controllers, out var state))
            return ImGuiEx.InputInt(100f.Scale(), label, ref backupVar);

        int? shown = state;
        using (ImRaii.Disabled())
            ImGuiEx.InputInt(100f.Scale(), label, ref shown);
        ControlledSuffix(controllers);

        return false;
    }

    /// <summary>The controllers and value of a controlled Auto-Rotation config.</summary>
    private bool TryGetConfig(string configName, out string controllers, out int state)
    {
        controllers = string.Empty;
        state = 0;
        try
        {
            if (AutoRotationConfigControlled(configName) is not { } c ||
                string.IsNullOrEmpty(c.controllers))
                return false;
            (controllers, state) = c;
            return true;
        }
        catch (Exception e)
        {
            Logging.Error("Error in UIHelper.\n" + e.Message);
            return false;
        }
    }

    #endregion

    /// <summary>
    ///     Button click method for Indicator to cancel plugin control.
    /// </summary>
    /// <param name="controllers">The displayed list of plugins to revoke.</param>
    private void RevokeControl(string controllers)
    {
        var controllerNames = controllers.Split(", ");
        var leases = _leasing.Registrations.Values
            .Where(l => controllerNames.Contains(l.PluginName))
            .Select(l => l.ID)
            .ToList();
        foreach (var lease in leases)
            _leasing.RemoveRegistration(
                lease, CancellationReason.WrathUserManuallyCancelled);
    }

    #region Actual UI Method overloads

    #region Indicator

    public bool ShowIPCControlledIndicatorIfNeeded() =>
        ShowIPCControlledIndicator(forAutoRotation: true);

    public bool ShowIPCControlledIndicatorIfNeeded
        (Job job, bool showX = true, bool shortDisplay = false) =>
        ShowIPCControlledIndicator
            (forJob: job, showX: showX, shortDisplay: shortDisplay);

    public bool ShowIPCControlledIndicatorIfNeeded(Preset preset) =>
        ShowIPCControlledIndicator(forPreset: preset);

    public bool ShowIPCControlledIndicatorIfNeeded(string configName) =>
        ShowIPCControlledIndicator(forAutoRotationConfig: configName);

    #endregion

    #region Disabled Inputs

    public bool ShowIPCControlledCheckboxIfNeeded
        (string label, ref bool backupVar) =>
        ShowIPCControlledCheckbox(label, ref backupVar, forAutoRotation: true);

    public bool ShowIPCControlledCheckboxIfNeeded
        (string label, ref bool backupVar, Job job) =>
        ShowIPCControlledCheckbox(label, ref backupVar, forJob: job);

    public bool ShowIPCControlledCheckboxIfNeeded
    (string label, ref bool backupVar, Preset preset,
        bool showState) =>
        ShowIPCControlledCheckbox
            (label, ref backupVar, forPreset: preset, presetShowState: showState);

    public bool ShowIPCControlledCheckboxIfNeeded
        (string label, ref bool backupVar, string configName) =>
        ShowIPCControlledCheckbox(label, ref backupVar,
            forAutoRotationConfig: configName);

    public bool ShowIPCControlledSliderIfNeeded
        (string label, ref int backupVar, string configName) =>
        ShowIPCControlledSlider(
            label, ref backupVar, forAutoRotationConfig: configName);

    public bool ShowIPCControlledComboIfNeeded
    (string label, bool useDPSVar,
        ref DPSRotationMode dpsVar, ref HealerRotationMode healVar,
        string? configName = null) =>
        ShowIPCControlledCombo(
            label, useDPSVar, ref dpsVar, ref healVar,
            forAutoRotationConfig: configName);
    
    public bool ShowIPCControlledNumberInputIfNeeded
    (string label, ref int? backupVar, string configName) =>
        ShowIPCControlledNumberInput(label, ref backupVar,
            forAutoRotationConfig: configName);

    #endregion

    #endregion

    #endregion
}