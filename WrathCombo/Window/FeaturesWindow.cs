#region

using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ECommons.DalamudServices;
using ECommons.ExcelServices;
using ECommons.GameHelpers;
using ECommons.ImGuiMethods;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using WrathCombo.Attributes;
using WrathCombo.Core;
using WrathCombo.CustomComboNS.Functions;
using WrathCombo.Extensions;
using WrathCombo.Resources.Localization.UI.Features;
using WrathCombo.Resources.Localization.UI.Misc;
using WrathCombo.Services;
using WrathCombo.Window.Functions;

#endregion

namespace WrathCombo.Window;

internal class FeaturesWindow : ConfigWindow
{
    public enum FeatureTab
    {
        Normal,
        Variant,
        Bozja,
        OccultCrescent,
        BlueDPS,
        BlueTank,
        BlueHealer,
        DeepDungeon,
    }

    private const StringComparison Lower = StringComparison.OrdinalIgnoreCase;

    internal static int ColCount = 1;
    internal static FeatureTab CurrentTab = FeatureTab.Normal;
    internal static int CurrentPreset = 1;

    internal static Job? OpenJob
    {
        get;
        set
        {
            field = value;
            ClearAnySearches();
        }
    }

    internal static Job? OpenPvPJob
    {
        get;
        set
        {
            ClearAnySearches();
            field = value;
        }
    }

    internal static float AvailableWidth => ImGui.GetContentRegionAvail().X;
    internal static float LetterWidth => ImGui.CalcTextSize("W").X.Scale();

    /// <summary>
    ///     Job header: icon + name (+ IPC indicator) on the left and the search
    ///     controls, laid out by <see cref="PlanSearchLayout"/> to fit the width.
    ///     Navigating back is done with the top bar's Back button / breadcrumb.
    /// </summary>
    public static void DrawHeader(Job job, bool pvp = false)
    {
        var name = job.Name();
        var icon = Icons.GetJobIcon(job);
        var rowHeight = 36f.Scale();
        var gap = Theme.Px(Theme.Space.Sm);
        var iconSize = rowHeight - 4f.Scale();
        var ipcWidth = pvp ? 0f : P.UIHelper.IndicatorWidth(job);

        // What the left side needs, including the IPC indicator if the job is
        // controlled (the padding keeps the icon off the tinted banner's left edge)
        var bannerPad = Theme.Px(14f);
        var leftWidth = bannerPad + iconSize + gap + ImGui.CalcTextSize(name).X
                        + (ipcWidth > 0f ? gap + ipcWidth : 0f);

        var showSearch = Service.Configuration.UIShowSearchBar;
        var layout = showSearch
            ? PlanSearchLayout(AvailableWidth, leftWidth, gap)
            : default;
        var height = rowHeight + (layout.OwnRow ? gap + ImGui.GetFrameHeight() : 0f);

        using var header = ImRaii.Child((pvp ? "PvP" : "") + "HeadingTab",
            new Vector2(AvailableWidth, height), false,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (!header)
            return;

        #region Role-tinted banner

        // A soft wash in the job's role colour behind the icon and name,
        // fading out to the right
        var roleColor = groupedPresets.TryGetValue(job, out var jobPresets) && jobPresets.Count > 0
            ? RoleColor(PickerRole(jobPresets[0]))
            : Theme.RoleOther;
        {
            var draw = ImGui.GetWindowDrawList();
            var origin = ImGui.GetWindowPos();
            var bannerEnd = origin + new Vector2(ImGui.GetWindowSize().X, rowHeight);
            var from = Theme.U32(Theme.WithAlpha(roleColor, 0.20f));
            var to = Theme.U32(Theme.WithAlpha(roleColor, 0f));
            draw.AddRectFilledMultiColor(origin, bannerEnd, from, to, to, from);
        }

        #endregion

        #region Job Icon + Name (explicit positions on one row)

        var nameX = bannerPad + iconSize + gap;
        if (icon != null)
        {
            var imgScale = Math.Min(iconSize / icon.Size.X, iconSize / icon.Size.Y);
            var imgSize = new Vector2(icon.Size.X * imgScale, icon.Size.Y * imgScale);
            ImGui.SetCursorPos(new Vector2(bannerPad, (rowHeight - imgSize.Y) / 2f));
            ImGui.Image(icon.Handle, imgSize);
            nameX = bannerPad + imgSize.X + gap;
        }
        else
        {
            ImGui.SetCursorPos(new Vector2(bannerPad, (rowHeight - iconSize) / 2f));
            ImGui.Dummy(new Vector2(iconSize));
        }

        ImGui.SetCursorPos(new Vector2(nameX, (rowHeight - ImGui.GetTextLineHeight()) / 2f));
        ImGui.TextUnformatted(name);

        if (ipcWidth > 0f)
        {
            ImGui.SameLine(0, gap);
            ImGui.SetCursorPosY((rowHeight - Services.IPC.UIHelper.IndicatorHeight) / 2f);
            P.UIHelper.ShowIPCControlledIndicatorIfNeeded(job);
        }

        #endregion

        if (showSearch)
            DrawSearchBar(layout, rowHeight, gap);
    }

    /// <summary>Where and how wide the search controls are for a given width.</summary>
    private readonly record struct SearchLayout(
        bool OwnRow, float InputWidth, bool ShowLabel, float X);

    /// <summary>
    ///     Picks a search layout from the available width:
    ///     <list type="number">
    ///         <item>Same row as the job name, right-aligned, input growing to
    ///         fill all the free space (with the "search descriptions" label if
    ///         it fits, otherwise just the switch).</item>
    ///         <item>Not enough room beside the name: its own row below, full
    ///         width.</item>
    ///     </list>
    /// </summary>
    private static SearchLayout PlanSearchLayout(float avail, float leftWidth, float gap)
    {
        var switchWidth = ImGui.GetFrameHeight() * 0.8f * 1.8f;
        var labelWidth = gap + ImGui.CalcTextSize(FeaturesUI.Checkbox_searchDescriptionText).X;
        var inputMin = Theme.Px(140f);

        // Everything after the input: gap + switch, and optionally + gap + label
        var switchBlock = gap + switchWidth;

        var sameRowSpace = avail - leftWidth - gap * 2f;
        if (sameRowSpace >= inputMin + switchBlock)
        {
            var showLabel = sameRowSpace >= inputMin + switchBlock + labelWidth;
            var extra = switchBlock + (showLabel ? labelWidth : 0f);
            // No upper cap: the input takes all the free space, so it grows with the window
            var input = Math.Max(inputMin, sameRowSpace - extra);
            return new SearchLayout(false, input, showLabel, avail - (input + extra));
        }

        var labelFits = avail >= inputMin + switchBlock + labelWidth;
        var below = switchBlock + (labelFits ? labelWidth : 0f);
        return new SearchLayout(true, Math.Max(Theme.Px(100f), avail - below), labelFits, 0f);
    }

    /// <summary>
    ///     Search box with a "search descriptions" switch, placed per
    ///     <paramref name="layout"/>. Every element is positioned explicitly so
    ///     they share one vertical centre.
    /// </summary>
    private static void DrawSearchBar(SearchLayout layout, float rowHeight, float gap)
    {
        var searchHintText = FeaturesUI.Search_searchHintText;
        var searchDescriptionText = FeaturesUI.Checkbox_searchDescriptionText;

        var frameHeight = ImGui.GetFrameHeight();
        var y = layout.OwnRow ? rowHeight + gap : (rowHeight - frameHeight) / 2f;

        ImGui.SetCursorPos(new Vector2(layout.X, y));
        Widgets.SearchBox("##featureSearch", searchHintText, ref Search, layout.InputWidth);

        var switchX = layout.X + layout.InputWidth + gap;
        ImGui.SetCursorPos(new Vector2(switchX, y));
        Widgets.ToggleSwitch("##searchDescription", ref SearchDescription);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(searchDescriptionText);

        if (layout.ShowLabel)
        {
            var switchWidth = frameHeight * 0.8f * 1.8f;
            ImGui.SetCursorPos(new Vector2(
                switchX + switchWidth + gap,
                y + (frameHeight - ImGui.GetTextLineHeight()) / 2f));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextMuted);
            ImGui.TextUnformatted(searchDescriptionText);
            ImGui.PopStyleColor();
        }
    }

    internal enum RoleFilter { All, Tank, Healer, Dps, Other }

    /// <summary>
    ///     The role the job picker files a job under. "Roles and Content"
    ///     (<see cref="Job.ADV"/>) takes its role from its first preset's icon
    ///     (Tank, for the Global Tank Option), but it isn't a tank job, so it
    ///     is always listed under "Other".
    /// </summary>
    internal static Jobs.JobRole PickerRole(PresetStorage.PresetData data) =>
        data.JobInfo.Job == Job.ADV ? Jobs.JobRole.All : data.JobInfo.Role;

    internal static bool IsSpecialRole(Jobs.JobRole role) =>
        role is Jobs.JobRole.Limited or Jobs.JobRole.All
            or Jobs.JobRole.DoL or Jobs.JobRole.DoH;

    internal static Vector4 RoleColor(Jobs.JobRole role) => role switch
    {
        Jobs.JobRole.Tank => Theme.RoleTank,
        Jobs.JobRole.Healer => Theme.RoleHealer,
        Jobs.JobRole.MeleeDPS or Jobs.JobRole.RangedDPS
            or Jobs.JobRole.MagicalDPS => Theme.RoleDps,
        _ => Theme.RoleOther,
    };

    private static bool MatchesFilter(RoleFilter filter, Jobs.JobRole role) => filter switch
    {
        RoleFilter.All => true,
        RoleFilter.Tank => role == Jobs.JobRole.Tank,
        RoleFilter.Healer => role == Jobs.JobRole.Healer,
        RoleFilter.Dps => role is Jobs.JobRole.MeleeDPS
            or Jobs.JobRole.RangedDPS or Jobs.JobRole.MagicalDPS,
        RoleFilter.Other => IsSpecialRole(role),
        _ => true,
    };

    /// <summary>
    ///     The "main menu" shared by the PvE and PvP tabs: role filter chips
    ///     followed by job cards.
    /// </summary>
    /// <param name="id">Unique prefix for ImGui IDs (per tab).</param>
    /// <param name="allJobs">Every job that should be offered.</param>
    /// <param name="filter">The tab's current role filter.</param>
    /// <param name="isDisabled">Whether a job is disabled due to an update.</param>
    /// <param name="open">Called when a job card is clicked.</param>
    /// <param name="showIpcIndicator">Show the IPC-controlled indicator on cards.</param>
    internal static void DrawJobPicker(string id,
        List<KeyValuePair<Job, List<PresetStorage.PresetData>>> allJobs,
        ref RoleFilter filter, Func<Job, bool> isDisabled, Action<Job> open,
        bool showIpcIndicator)
    {
        (RoleFilter Filter, string Label)[] chips =
        [
            (RoleFilter.All, FeaturesUI.Filter_All),
            (RoleFilter.Tank, MiscUI.Tank),
            (RoleFilter.Healer, MiscUI.Healer),
            (RoleFilter.Dps, MiscUI.DPS),
            (RoleFilter.Other, FeaturesUI.Filter_Other),
        ];
        for (var i = 0; i < chips.Length; i++)
        {
            if (i > 0)
                ImGui.SameLine(0, Theme.Px(Theme.Space.Sm));
            if (Widgets.Chip($"##{id}chip{chips[i].Filter}", chips[i].Label,
                    filter == chips[i].Filter))
                filter = chips[i].Filter;
        }
        ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Sm)));

        var activeFilter = filter;
        var visible = allJobs
            .Where(kvp => MatchesFilter(activeFilter, PickerRole(kvp.Value[0]))).ToList();
        var regularJobs = visible
            .Where(kvp => !IsSpecialRole(PickerRole(kvp.Value[0]))).ToList();
        var specialJobs = visible
            .Where(kvp => IsSpecialRole(PickerRole(kvp.Value[0]))).ToList();

        // Highlight the job the player is currently on
        Job? currentJob = Player.Available ? Player.Job.GetUpgradedJob() : null;

        if (regularJobs.Count > 0)
        {
            if (specialJobs.Count > 0 || filter == RoleFilter.All)
                Widgets.SectionHeader(FeaturesUI.Label_Jobs);
            DrawJobCards($"{id}JobsRegular", regularJobs, currentJob, isDisabled, open, showIpcIndicator);
        }

        if (specialJobs.Count > 0)
        {
            ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Md)));
            Widgets.SectionHeader(FeaturesUI.Label_LimitedJobsAndMisc);
            DrawJobCards($"{id}JobsSpecial", specialJobs, currentJob, isDisabled, open, showIpcIndicator);
        }
    }

    private static void DrawJobCards(string id,
        List<KeyValuePair<Job, List<PresetStorage.PresetData>>> jobs,
        Job? currentJob, Func<Job, bool> isDisabled, Action<Job> open,
        bool showIpcIndicator)
    {
        var gap = Theme.Px(Theme.Space.Sm);
        var avail = ImGui.GetContentRegionAvail().X;
        ColCount = Math.Max(1, (int)((avail + gap) / (Theme.Px(210f) + gap)));
        var cardSize = new Vector2(
            (avail - gap * (ColCount - 1)) / ColCount, Theme.Px(56f));

        ImGui.Dummy(new Vector2(0, Theme.Px(2f)));

        for (var i = 0; i < jobs.Count; i++)
        {
            var (job, presetData) = jobs[i];
            var info = presetData[0].JobInfo;
            var abbreviation = info.JobShorthand;
            var disabled = isDisabled(info.Job);

            if (i % ColCount != 0)
                ImGui.SameLine(0, gap);

            var pos = ImGui.GetCursorScreenPos();
            bool clicked, hovered, focused;
            using (ImRaii.Disabled(disabled))
            {
                clicked = ImGui.InvisibleButton($"##{id}{info.Job}", cardSize);
                hovered = ImGui.IsItemHovered();
                focused = Widgets.HasNavFocus();
            }
            if (clicked)
                open(job);

            var isCurrent = currentJob == job;
            var roleColor = RoleColor(PickerRole(presetData[0]));
            var draw = ImGui.GetWindowDrawList();
            var rounding = Theme.Px(Theme.Radius.Md);

            // Lift on hover: what is drawn moves, the layout position (origin)
            // doesn't, so neighbouring cards stay put
            var hoverT = Anim.ForItem(Anim.Hover, hovered);
            var origin = pos;
            pos -= new Vector2(0, Theme.Px(1.5f) * Anim.Lift(hoverT));
            var end = pos + cardSize;

            Widgets.Shadow(draw, pos, end, rounding, 1f + 0.8f * hoverT);
            draw.AddRectFilled(pos, end,
                Theme.U32(Theme.Lerp(Theme.Surface, Theme.SurfaceHover, hoverT)), rounding);
            draw.AddRect(pos, end,
                Theme.U32(Theme.Lerp(Theme.Border, Theme.BorderStrong, hoverT)),
                rounding, ImDrawFlags.None, 1f);
            Widgets.TopHighlight(draw, pos, end, rounding);

            // The job you're playing gets the accent gradient around its card
            if (isCurrent)
                Widgets.GradientOutline(pos, end, rounding, Theme.Px(1.5f));

            // Role color stripe along the left edge
            var stripeInset = Theme.Px(10f);
            draw.AddRectFilled(
                new Vector2(pos.X + Theme.Px(1f), pos.Y + stripeInset),
                new Vector2(pos.X + Theme.Px(4f), end.Y - stripeInset),
                Theme.U32(disabled ? Theme.TextFaint : roleColor), Theme.Px(2f));

            // Icon
            var iconBox = cardSize.Y - Theme.Px(18f);
            var iconPos = pos + new Vector2(Theme.Px(14f), (cardSize.Y - iconBox) / 2f);
            var icon = Icons.GetJobIcon(info.Job);
            if (icon != null)
                draw.AddImage(icon.Handle, iconPos, iconPos + new Vector2(iconBox));

            // Text (clipped to the card)
            var textX = iconPos.X + iconBox + Theme.Px(Theme.Space.Sm);
            var lineH = ImGui.GetTextLineHeight();
            var textTop = pos.Y + (cardSize.Y - lineH * 2f - Theme.Px(2f)) / 2f;
            draw.PushClipRect(pos, end, true);
            draw.AddText(new Vector2(textX, textTop),
                Theme.U32(disabled ? Theme.TextFaint : Theme.Text), info.JobName);
            var sub = string.IsNullOrEmpty(abbreviation) ? string.Empty : abbreviation;
            if (disabled)
                sub = FeaturesUI.Warning_DisabledDueToUpdate;
            else if (isCurrent)
                sub = string.IsNullOrEmpty(sub)
                    ? FeaturesUI.Label_Current
                    : $"{sub}  \u00B7  {FeaturesUI.Label_Current}";
            draw.AddText(new Vector2(textX, textTop + lineH + Theme.Px(2f)),
                Theme.U32(isCurrent && !disabled ? Theme.Accent : Theme.TextMuted), sub);
            draw.PopClipRect();

            DrawCardBadges(pos, end, cardSize, PickerRole(presetData[0]),
                disabled, hovered, info.Job, id.StartsWith("PvP", StringComparison.Ordinal),
                showIpcIndicator && !string.IsNullOrEmpty(abbreviation));

            if (focused)
                Widgets.FocusRing(pos, end, rounding);

            // Re-register the card as the last item so SameLine/layout continue from it
            ImGui.SetCursorScreenPos(origin);
            ImGui.Dummy(cardSize);
        }
    }

    /// <summary>
    ///     The role glyph (top right, in the role's colour) and the
    ///     enabled-feature count (bottom right) on a job card. The glyph's
    ///     shape repeats what the coloured stripe says, so the role doesn't
    ///     rely on colour alone.
    /// </summary>
    private static void DrawCardBadges(
        Vector2 pos, Vector2 end, Vector2 cardSize, Jobs.JobRole role,
        bool disabled, bool cardHovered, Job job, bool pvp, bool showIpc)
    {
        var draw = ImGui.GetWindowDrawList();
        var tone = disabled ? Theme.TextFaint : Theme.TextMuted;
        var glyphRight = end.X - Theme.Px(14f);
        var glyphTop = pos.Y + Theme.Px(10f);

        // Role glyph
        (FontAwesomeIcon Icon, string Name)? badge = role switch
        {
            Jobs.JobRole.Tank => (FontAwesomeIcon.Shield, MiscUI.Tank),
            Jobs.JobRole.Healer => (FontAwesomeIcon.Heart, MiscUI.Healer),
            Jobs.JobRole.MeleeDPS or Jobs.JobRole.RangedDPS
                or Jobs.JobRole.MagicalDPS => (FontAwesomeIcon.Fire, MiscUI.DPS),
            _ => null,
        };
        if (badge is { } b)
        {
            var glyph = b.Icon.ToIconString();
            Vector2 glyphSize;
            using (ImRaii.PushFont(UiBuilder.IconFont))
                glyphSize = ImGui.CalcTextSize(glyph);

            // In the role's colour, like the card's stripe (faint when disabled)
            var glyphPos = new Vector2(glyphRight - glyphSize.X, glyphTop);
            using (ImRaii.PushFont(UiBuilder.IconFont))
                draw.AddText(glyphPos, Theme.U32(disabled ? tone : RoleColor(role)), glyph);

            if (cardHovered && ImGui.IsMouseHoveringRect(glyphPos - new Vector2(Theme.Px(4f)),
                    glyphPos + glyphSize + new Vector2(Theme.Px(4f))))
                ImGui.SetTooltip(b.Name);
            glyphRight = glyphPos.X - Theme.Px(Theme.Space.Sm);
        }

        // Controlled by another plugin: a plug glyph left of the role glyph
        if (showIpc)
            P.UIHelper.DrawJobCardIndicator(job, new Vector2(glyphRight, glyphTop), cardHovered);

        // Enabled count: a small accent dot and the number
        var count = disabled ? 0 : EnabledCount(job, pvp);
        if (count > 0)
        {
            var text = count.ToString();
            var textSize = ImGui.CalcTextSize(text);
            var lineH = ImGui.GetTextLineHeight();
            var textPos = new Vector2(end.X - Theme.Px(14f) - textSize.X,
                end.Y - Theme.Px(10f) - lineH);
            var dotRadius = Theme.Px(3f);
            var dotCentre = new Vector2(textPos.X - Theme.Px(7f), textPos.Y + lineH / 2f);

            draw.AddCircleFilled(dotCentre, dotRadius, Theme.U32(Theme.Accent));
            draw.AddText(textPos, Theme.U32(Theme.Accent), text);

            var min = new Vector2(dotCentre.X - dotRadius - Theme.Px(4f), textPos.Y);
            var max = new Vector2(end.X - Theme.Px(10f), textPos.Y + lineH);
            if (cardHovered && ImGui.IsMouseHoveringRect(min, max))
                ImGui.SetTooltip(string.Format(FeaturesUI.Label_EnabledCount, count));
        }
    }

    private static long _enabledCountStamp;
    private static readonly Dictionary<(Job, bool), int> EnabledCounts = [];

    /// <summary>
    ///     How many features are switched on for a job, along with every parent
    ///     above them (a switched-on option under a switched-off feature does
    ///     nothing, so it isn't counted). Counted for the whole
    ///     picker at once and cached for a second, so drawing the cards doesn't
    ///     walk every preset every frame.
    /// </summary>
    private static int EnabledCount(Job job, bool pvp)
    {
        var now = Environment.TickCount64;
        if (now - _enabledCountStamp > 1000)
        {
            EnabledCounts.Clear();
            _enabledCountStamp = now;
        }

        if (EnabledCounts.TryGetValue((job, pvp), out var cached))
            return cached;

        var count = PresetStorage.AllPresets.Count(kv =>
            kv.Value.JobInfo?.Job == job &&
            kv.Value.IsPvP == pvp &&
            !kv.Value.ShouldBeHidden &&
            PresetStorage.IsEnabledWithParents(kv.Key));
        EnabledCounts[(job, pvp)] = count;
        return count;
    }

    public static void SetCurrentTab(FeatureTab tab)
    {
        // Reset Search if changing tabs
        if (CurrentTab != tab)
            ClearAnySearches();

        CurrentTab = tab;
        CurrentPreset = 1;
    }

    internal static bool PresetMatchesSearch(Preset preset)
    {
        if (!IsSearching)
            return false;

        var presetData = PresetStorage.AllPresets[preset];

        if (presetData.ShouldBeHidden)
            return false;

        if (UsableSearch == "erp")
            return false;

        // Keyword matching
        if (TryFindKeywordsInSearch(preset, out var matchesKeyWords))
            return matchesKeyWords;

        // ID matching
        if (UsableSearch.Replace(" ", "").All(char.IsDigit) &&
            int.TryParse(UsableSearch.Replace("_", ""), out var searchNum) &&
            (int)preset == searchNum)
            return true;

        // Internal name matching
        if (preset.ToString().Contains(UsableSearch, Lower))
            return true;

        // Internal name matching (without underscores)
        if (preset.ToString().Replace("_", "")
            .Contains(UsableSearch.Replace("_", ""), Lower))
            return true;

        // Title matching
        if (presetData.Name.Contains(UsableSearch, Lower))
            return true;

        // Title matching (without spaces)
        if (presetData.Name.Replace(" ", "")
            .Contains(UsableSearch.Replace(" ", ""), Lower))
            return true;

        // Title matching (without punctuation or spaces)
        if (new string(presetData.Name.Replace(" ", "")
                .Where(c => c == '!' || !char.IsPunctuation(c))
                .ToArray())
            .Contains(new string(UsableSearch.Replace(" ", "")
                .Where(c => c == '!' || !char.IsPunctuation(c))
                .ToArray()), Lower))
            return true;

        if (SearchDescription)
        {
            // Description matching
            if (presetData.Description.Contains(UsableSearch, Lower))
                return true;

            // Description matching (without spaces)
            if (presetData.Description.Replace(" ", "")
                .Contains(UsableSearch.Replace(" ", ""), Lower))
                return true;

            // Description matching (without punctuation or spaces)
            if (new string(presetData.Description.Replace(" ", "")
                    .Where(c => c == '!' || !char.IsPunctuation(c))
                    .ToArray())
                .Contains(new string(UsableSearch.Replace(" ", "")
                    .Where(c => c == '!' || !char.IsPunctuation(c))
                    .ToArray()), Lower))
                return true;
        }

        return false;
    }

    private static bool TryFindKeywordsInSearch
        (Preset preset, out bool matchesKeyWords)
    {
        matchesKeyWords = false;
        var search = new string(UsableSearch
            .Replace(" ", "")
            .Where(c => c == '!' || !char.IsPunctuation(c))
            .ToArray());
        var attributes = preset.Attributes();

        switch (search)
        {
            case "!auto":
            case "!automode":
            case "!autorotation":
            case "!autorot":
                matchesKeyWords = attributes.AutoAction is not null;
                return true;

            case "!secret":
            case "!hidden":
                matchesKeyWords = Service.Configuration.ShowHiddenFeatures &&
                                  attributes.IsHidden;
                return true;

            case "!retargeting":
            case "!retargeted":
                matchesKeyWords = attributes.RetargetedAttribute is not null ||
                                  attributes.PossiblyRetargeted is not null;
                return true;

            case "!maincombo":
            case "!maincombos":
                matchesKeyWords = attributes.ComboType is
                    ComboType.AdvancedDPS or ComboType.SimpleDPS or ComboType.SimpleHealing or ComboType.AdvancedHealing;
                return true;

            case "!combo":
            case "!combos":
                matchesKeyWords = attributes.ComboType is not
                    (ComboType.Feature or ComboType.Option);
                return true;

            case "!feature":
            case "!features":
                matchesKeyWords = attributes.ComboType is ComboType.Feature;
                return true;
        }

        return false;
    }

    internal static void SearchMorePresets
        (Preset[] presetsToSearch, List<Preset>? alreadyShown = null)
    {
        alreadyShown ??= [];

        foreach (var preset in presetsToSearch)
        {
            var attributes = preset.Attributes();

            if (!PresetMatchesSearch(preset))
                continue;

            // Don't show things that were already shown under another preset
            if (alreadyShown.Any(y => y == preset) ||
                alreadyShown.Any(y => y == attributes.Parent) ||
                alreadyShown.Any(y => y == attributes.GrandParent) ||
                alreadyShown.Any(y => y == attributes.GreatGrandParent))
                continue;

            Widgets.PresetCard presetBox = new()
            {
                ContentsAction = () => { Presets.DrawPreset(preset, attributes!); }
            };
            presetBox.Draw();
            ImGuiEx.Spacing(new Vector2(0, 12));
            alreadyShown.Add(preset);
        }
    }

    internal static void ShowSearchErrorIfNoResults()
    {
        if (CurrentPreset > 1 || !IsSearching)
            return;

        if (UsableSearch == "erp")
        {
            ImGuiEx.LineCentered(() => { ImGui.Text("Behave!"); });
            return;
        }

        var error = FeaturesUI.Info_pvpNothing;

        if (UsableSearch.StartsWith('!'))
            error += "\n" + FeaturesUI.Info_InvalidKeyword;

        ImGuiEx.LineCentered(() => { ImGui.Text(error); });
    }
}