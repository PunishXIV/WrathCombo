using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace WrathCombo.Window;

/// <summary>
///     Reusable, theme-aware building blocks for the redesigned UI.
///     All sizes passed in are unscaled design px; scaling is applied inside.
/// </summary>
internal static class Widgets
{
    #region Card

    /// <summary>
    ///     Begins a filled, rounded, bordered card spanning the available
    ///     width and sizing itself to its content. Dispose the returned scope to
    ///     close it. Built on a child window, so content wraps correctly,
    ///     <c>GetContentRegionAvail</c> is accurate inside it, and cards can
    ///     be nested.
    /// </summary>
    public static CardScope Card(
        string id,
        float padding = Theme.Space.Md,
        Vector4? background = null,
        Vector4? border = null,
        bool raised = true) =>
        new(id, Theme.Px(padding), background ?? Theme.Surface,
            border ?? Theme.Border, raised);

    private static readonly Dictionary<uint, float> CardHeights = [];

    /// <summary>
    ///     Where the last card closed was drawn (screen space), at its real
    ///     height. Use this rather than the last item's rectangle: the card may
    ///     add a spacer after itself (see <see cref="CardScope" />).
    /// </summary>
    public static (Vector2 Min, Vector2 Max) LastCardRect { get; private set; }

    /// <remarks>
    ///     The card's child window can't size itself to its content in this
    ///     bindings version (no AutoResizeY), so it opens at the height measured
    ///     last frame. To keep that one frame of lag from showing, the child is
    ///     transparent and the card itself (shadow, background, border,
    ///     highlight) is drawn behind it after the content, at the height just
    ///     measured, and whatever follows is moved by the difference in the same
    ///     frame. All that is left of the lag is a card that grew having its new
    ///     bottom rows clipped for one frame; nothing jumps.
    /// </remarks>
    internal sealed class CardScope : IDisposable
    {
        private readonly uint _key;
        private readonly float _pad;
        private readonly bool _drawn;
        private readonly bool _raised;
        private readonly Vector4 _bg;
        private readonly Vector4 _border;
        private readonly Vector2 _min;
        private readonly float _width;
        private readonly float _height;

        public CardScope(string id, float pad, Vector4 bg, Vector4 border, bool raised)
        {
            _pad = pad;
            _raised = raised;
            _bg = bg;
            _border = border;
            var label = $"###card{id}";

            _key = ImGui.GetID(label);
            if (!CardHeights.TryGetValue(_key, out _height))
                // Never measured (e.g. below the viewport): guess from the
                // cards measured so far so the scroll range doesn't keep
                // growing as new cards scroll into view.
                _height = CardHeights.Count > 0
                    ? CardHeights.Values.Average()
                    : Theme.Px(96f);

            _min = ImGui.GetCursorScreenPos();
            _width = ImGui.GetContentRegionAvail().X;

            // The child only lays out and clips the content; the card is
            // drawn behind it on close
            ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.Border, Vector4.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, Theme.Px(Theme.Radius.Md));
            ImGui.PushStyleVar(ImGuiStyleVar.ChildBorderSize, 0f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(pad));

            _drawn = ImGui.BeginChild(label, new Vector2(0, _height), true,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse |
                ImGuiWindowFlags.AlwaysUseWindowPadding);

            // Controls inside the card use the stronger frame border, or inputs
            // lose their edge against the card background
            ImGui.PushStyleColor(ImGuiCol.Border, Theme.BorderStrong);
        }

        public void Dispose()
        {
            // When the card is scrolled out of view ImGui skips the child and
            // its contents never run, so the cursor hasn't moved. Measuring
            // then would store a near-zero height and make the page height
            // jump while scrolling. Only record real measurements.
            // Cursor Y sits one ItemSpacing below the last item.
            var height = _height;
            if (_drawn)
            {
                height = ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y + _pad;
                CardHeights[_key] = height;
            }

            ImGui.PopStyleColor(); // inner frame-border override

            // EndChild must always be called, even when the child was skipped.
            ImGui.EndChild();
            ImGui.PopStyleVar(3);
            ImGui.PopStyleColor(2);

            // The card, behind the content (the child window draws over its
            // parent), at the height just measured
            var max = _min + new Vector2(_width, height);
            var rounding = Theme.Px(Theme.Radius.Md);
            var draw = ImGui.GetWindowDrawList();
            if (_raised)
                Shadow(draw, _min, max, rounding);
            draw.AddRectFilled(_min, max, Theme.U32(_bg), rounding);
            draw.AddRect(_min, max, Theme.U32(_border), rounding, ImDrawFlags.None, 1f);
            if (_raised)
                TopHighlight(draw, _min, max, rounding);
            LastCardRect = (_min, max);

            // Lay out what follows from the real height, this frame. (Moved by
            // a cursor shift then an empty item, so ImGui counts the extent:
            // the empty item adds back the item spacing taken off here.)
            var delta = height - _height;
            if (Math.Abs(delta) > 0.5f)
            {
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + delta - ImGui.GetStyle().ItemSpacing.Y);
                ImGui.Dummy(Vector2.Zero);
            }
        }
    }

    #endregion

    #region Collapsible card

    /// <summary>
    ///     A card with a clickable header (chevron + title) that expands and
    ///     collapses its content. Draw the content only when
    ///     <see cref="CollapsibleScope.Open"/> is true, then dispose.
    /// </summary>
    public static CollapsibleScope CollapsibleCard(
        string id, string title, ref bool open)
    {
        var card = Card(id);
        CollapseHeader($"{id}Header", title, ref open);

        if (open)
            ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Xs)));

        return new CollapsibleScope(card, open);
    }

    /// <summary>
    ///     A full-width clickable row with a chevron and title that flips
    ///     <paramref name="open"/> when clicked. Used by
    ///     <see cref="CollapsibleCard"/> and for inline collapsible groups.
    /// </summary>
    /// <returns>True on the frame the header is clicked.</returns>
    public static bool CollapseHeader(string id, string title, ref bool open)
    {
        var height = ImGui.GetFrameHeight();
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;

        var clicked = ImGui.InvisibleButton($"##{id}", new Vector2(width, height));
        if (clicked)
            open = !open;
        var hovered = ImGui.IsItemHovered();
        var focused = HasNavFocus();
        if (hovered)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        var hoverT = Anim.ForItem(Anim.Hover, hovered);

        var draw = ImGui.GetWindowDrawList();
        var iconStr = (open ? FontAwesomeIcon.AngleDown : FontAwesomeIcon.AngleRight)
            .ToIconString();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var iconSize = ImGui.CalcTextSize(iconStr);
            draw.AddText(
                pos + new Vector2(0, (height - iconSize.Y) / 2f),
                Theme.U32(Theme.Lerp(Theme.TextMuted, Theme.Text, hoverT)), iconStr);
        }
        draw.AddText(
            pos + new Vector2(Theme.Px(22f), (height - ImGui.GetTextLineHeight()) / 2f),
            Theme.U32(Theme.Text), title);

        if (focused)
            FocusRing(pos, pos + new Vector2(width, height), Theme.Px(Theme.Radius.Sm));

        return clicked;
    }

    internal sealed class CollapsibleScope(CardScope card, bool open) : IDisposable
    {
        public bool Open { get; } = open;

        public void Dispose() => card.Dispose();
    }

    #endregion

    #region Preset card

    private static int _presetCardFrame = -1;
    private static int _presetCardCounter;

    /// <summary>
    ///     Drop-in replacement for the old top-level <c>InfoBox</c> used around
    ///     each preset: same <c>ContentsAction</c> / <c>Draw()</c> shape.
    /// </summary>
    /// <summary>When (ImGui time) each card last had a feature in it turned on.</summary>
    private static readonly Dictionary<Preset, double> ToggleFlashes = [];

    /// <summary>Sweep, then fade, in seconds.</summary>
    private const float FlashSweep = 0.35f, FlashFade = 0.55f;

    /// <summary>
    ///     A feature was turned on: its card (<paramref name="card" />, the top
    ///     feature of the card it's on) flashes the accent outline.
    /// </summary>
    public static void FlashCard(Preset card)
    {
        if (!Anim.Reduced)
            ToggleFlashes[card] = ImGui.GetTime();
    }

    /// <summary>
    ///     The accent outline sweeping across the current card (a child
    ///     window) from left to right, then fading out.
    /// </summary>
    private static void DrawToggleFlash(Preset card)
    {
        if (!ToggleFlashes.TryGetValue(card, out var start))
            return;
        var t = (float)(ImGui.GetTime() - start);
        if (t >= FlashSweep + FlashFade || Anim.Reduced)
        {
            ToggleFlashes.Remove(card);
            return;
        }

        var min = ImGui.GetWindowPos();
        var max = min + ImGui.GetWindowSize();
        var sweep = 1f - MathF.Pow(1f - Math.Clamp(t / FlashSweep, 0f, 1f), 3f);   // ease out
        var alpha = t <= FlashSweep ? 1f : 1f - (t - FlashSweep) / FlashFade;

        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(min, new Vector2(min.X + (max.X - min.X) * sweep, max.Y), true);
        GradientOutline(min, max, Theme.Px(Theme.Radius.Md), Theme.Px(2f), alpha);
        draw.PopClipRect();
    }

    internal sealed class PresetCard
    {
        public Action ContentsAction { get; set; } = null!;

        /// <summary>
        ///     The feature this card shows, if the onboarding tour may need to
        ///     point at it (<see cref="Tutorial"/>).
        /// </summary>
        public Preset? Preset { get; init; }

        public void Draw()
        {
            // Child IDs must be unique per parent; number cards in draw order.
            var frame = ImGui.GetFrameCount();
            if (frame != _presetCardFrame)
            {
                _presetCardFrame = frame;
                _presetCardCounter = 0;
            }

            // Bring the card into view when the tour is about to point at it
            // (near the top, leaving room below for the tour's card)
            // (scrolls to where this card is about to start: SetScrollHereY
            // would aim at the previous line, i.e. the card above, which lands
            // short when that card is tall)
            if (Preset is { } preset && Tutorial.ShouldScrollTo(preset))
                ImGui.SetScrollFromPosY(
                    ImGui.GetCursorScreenPos().Y - ImGui.GetWindowPos().Y, 0.1f);

            using (Card($"preset{_presetCardCounter++}"))
            {
                ContentsAction();
                if (Preset is { } flashed)
                    DrawToggleFlash(flashed);
            }

            // (where the card really is: see LastCardRect)
            if (Preset is { } shown)
            {
                Tutorial.ReportPreset(shown, LastCardRect.Min, LastCardRect.Max);

                // Where it really is in the scrolling page, so the tour keeps
                // scrolling until it gets there
                Tutorial.ScrollTargetAt(shown, LastCardRect.Min.Y,
                    ImGui.GetWindowPos().Y, ImGui.GetWindowHeight());
            }
        }
    }

    #endregion

    #region Chip

    /// <summary>
    ///     A selectable pill used for filters. Returns true when clicked.
    /// </summary>
    public static bool Chip(string id, string label, bool selected)
    {
        var padX = Theme.Px(Theme.Space.Md);
        var textSize = ImGui.CalcTextSize(label);
        var size = new Vector2(textSize.X + padX * 2f,
            textSize.Y + Theme.Px(10f * Theme.ControlScale));
        var pos = ImGui.GetCursorScreenPos();

        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var focused = HasNavFocus();

        var hoverT = Anim.ForItem(Anim.Hover, hovered);
        var selT = Anim.ForItem(Anim.Selected, selected);
        var bg = Theme.Lerp(Theme.Lerp(Theme.Surface, Theme.SurfaceHover, hoverT),
            Theme.AccentSoft, selT);
        var fg = Theme.Lerp(Theme.Lerp(Theme.TextMuted, Theme.Text, hoverT),
            Theme.Accent, selT);
        var edge = Theme.Lerp(Theme.Border, Theme.WithAlpha(Theme.Accent, 0.5f), selT);

        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + size, Theme.U32(bg), size.Y / 2f);
        draw.AddRect(pos, pos + size, Theme.U32(edge), size.Y / 2f,
            ImDrawFlags.None, 1f);
        draw.AddText(pos + new Vector2(padX, (size.Y - textSize.Y) / 2f),
            Theme.U32(fg), label);

        if (focused)
            FocusRing(pos, pos + size, size.Y / 2f);

        return clicked;
    }

    #endregion

    #region Badge

    /// <summary>
    ///     A small rounded label. Draws inline and advances the cursor, so it
    ///     can be followed by <see cref="ImGui.SameLine()"/>.
    /// </summary>
    public static void Badge(string text, Vector4? color = null)
    {
        var c = color ?? Theme.Accent;
        var padX = Theme.Px(Theme.Space.Sm);
        var padY = Theme.Px(2f);
        var textSize = ImGui.CalcTextSize(text);
        var size = new Vector2(textSize.X + padX * 2f, textSize.Y + padY * 2f);

        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + size,
            Theme.U32(Theme.WithAlpha(c, 0.16f)), size.Y / 2f);
        draw.AddText(pos + new Vector2(padX, padY), Theme.U32(c), text);

        ImGui.Dummy(size);
    }

    #endregion

    #region Toggle switch

    private static readonly Dictionary<uint, float> ToggleAnim = [];

    /// <summary>
    ///     iOS/web-style on/off switch. Returns true on the frame it changes.
    /// </summary>
    /// <summary>
    ///     Track luminance above which a light knob would be under 2:1 contrast
    ///     (1.05 / (L + 0.05) &lt; 2), so the knob is drawn dark instead.
    /// </summary>
    private const float KnobDarkAbove = 0.475f;

    public static bool ToggleSwitch(string id, ref bool value)
    {
        var height = ImGui.GetFrameHeight() * 0.8f;
        var width = height * 1.8f;
        var size = new Vector2(width, height);

        var pos = ImGui.GetCursorScreenPos();
        // Vertically align with surrounding text
        pos.Y += (ImGui.GetFrameHeight() - height) / 2f;
        ImGui.SetCursorScreenPos(pos);

        var changed = false;
        if (ImGui.InvisibleButton(id, size))
        {
            value = !value;
            changed = true;
        }

        var hovered = ImGui.IsItemHovered();
        var focused = HasNavFocus();
        var key = ImGui.GetID(id);
        ToggleAnim.TryGetValue(key, out var t);
        var target = value ? 1f : 0f;
        t = Anim.Reduced
            ? target
            : t + (target - t) * Math.Min(1f, ImGui.GetIO().DeltaTime * 18f);
        if (Math.Abs(target - t) < 0.01f) t = target;
        ToggleAnim[key] = t;

        // The "on" track is the icon's orange -> pink gradient. A rounded rect
        // can't take a gradient, so draw it as two end-cap circles in the end
        // colors with a gradient rect between their centers.
        var off = hovered ? Theme.ButtonActive : Theme.ButtonHover;
        var from = Theme.Lerp(off, Theme.AccentFrom, t);
        var to = Theme.Lerp(off, Theme.AccentTo, t);
        if (hovered && t > 0f)
        {
            from = Theme.Lerp(from, Vector4.One, 0.12f);
            to = Theme.Lerp(to, Vector4.One, 0.12f);
        }

        var draw = ImGui.GetWindowDrawList();
        var radius = height / 2f;
        var cy = pos.Y + radius;
        draw.AddCircleFilled(new Vector2(pos.X + radius, cy), radius, Theme.U32(from));
        draw.AddCircleFilled(new Vector2(pos.X + width - radius, cy), radius, Theme.U32(to));
        draw.AddRectFilledMultiColor(
            new Vector2(pos.X + radius, pos.Y),
            new Vector2(pos.X + width - radius, pos.Y + height),
            Theme.U32(from), Theme.U32(to), Theme.U32(to), Theme.U32(from));

        var knobR = height / 2f - Theme.Px(2f);
        var knobX = pos.X + height / 2f + (width - height) * t;

        // The knob is light, but on a light accent (white against it under
        // 2:1 contrast) it turns dark so it doesn't vanish into the track.
        // Blended with the slide, so it changes as the switch turns on.
        var track = Theme.Lerp(from, to, Math.Clamp((knobX - pos.X) / width, 0f, 1f));
        var lightTrack = Theme.Luminance(track) > KnobDarkAbove ? 1f : 0f;
        draw.AddCircleFilled(new Vector2(knobX, pos.Y + height / 2f), knobR,
            Theme.U32(Theme.Lerp(Theme.Text, Theme.Bg, t * lightTrack)));

        if (focused)
            FocusRing(pos, pos + size, height / 2f);

        return changed;
    }

    #endregion

    /// <summary>
    ///     Drop-in replacement for <c>ImGui.Checkbox(label, ref value)</c>:
    ///     a <see cref="ToggleSwitch"/> followed by the label text. Honors the
    ///     <c>text###id</c> label convention (only the part before <c>##</c> is
    ///     shown) and toggles when the label text is clicked too.
    /// </summary>
    /// <param name="wrap">
    ///     Wrap the label to the available width (the default). Pass false when
    ///     the toggle sits in an auto-sized table column, where a wrapping label
    ///     has no natural width and the column collapses.
    /// </param>
    public static bool ToggleSwitchLabeled(string label, ref bool value, bool wrap = true)
    {
        var split = label.IndexOf("##", StringComparison.Ordinal);
        var text = split >= 0 ? label[..split] : label;
        var id = "##toggle" + (split >= 0 ? label[split..] : label);

        var changed = ToggleSwitch(id, ref value);

        if (text.Length > 0)
        {
            ImGui.SameLine(0, Theme.Px(Theme.Space.Sm));
            ImGui.AlignTextToFramePadding();
            if (wrap)
                ImGui.TextWrapped(text);
            else
                ImGui.TextUnformatted(text);
            if (ImGui.IsItemClicked())
            {
                value = !value;
                changed = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return changed;
    }

    #region Back button

    /// <summary>
    ///     A compact "‹ Back" button for leaving a sub-page. Returns true on
    ///     the frame it is clicked.
    /// </summary>
    public static bool BackButton(string id, string label)
    {
        var height = Theme.Px(28f * Theme.ControlScale);
        var padX = Theme.Px(Theme.Space.Md);
        var gap = Theme.Px(Theme.Space.Xs);

        var iconStr = FontAwesomeIcon.AngleLeft.ToIconString();
        Vector2 iconSize;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            iconSize = ImGui.CalcTextSize(iconStr);
        var textSize = ImGui.CalcTextSize(label);

        var size = new Vector2(padX * 2f + iconSize.X + gap + textSize.X, height);
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##{id}", size);
        var hovered = ImGui.IsItemHovered();
        var focused = HasNavFocus();
        if (hovered)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        var hoverT = Anim.ForItem(Anim.Hover, hovered);

        var draw = ImGui.GetWindowDrawList();
        var rounding = Theme.Px(Theme.Radius.Md);
        draw.AddRectFilled(pos, pos + size,
            Theme.U32(Theme.Lerp(Theme.ButtonBg, Theme.ButtonHover, hoverT)), rounding);
        draw.AddRect(pos, pos + size, Theme.U32(Theme.BorderStrong), rounding,
            ImDrawFlags.None, 1f);

        var fg = Theme.U32(Theme.Lerp(Theme.TextMuted, Theme.Text, hoverT));
        using (ImRaii.PushFont(UiBuilder.IconFont))
            draw.AddText(pos + new Vector2(padX, (height - iconSize.Y) / 2f), fg, iconStr);
        draw.AddText(
            pos + new Vector2(padX + iconSize.X + gap, (height - textSize.Y) / 2f),
            fg, label);

        if (focused)
            FocusRing(pos, pos + size, rounding);

        return clicked;
    }

    #endregion

    #region Icon card

    /// <summary>
    ///     A large landing-page card: an accent icon tile on the left, a title
    ///     and a one-line subtitle. Used for the Settings and Auto-Rotation
    ///     "main menus". The caller handles <c>SameLine</c> for grids.
    /// </summary>
    /// <returns>True on the frame the card is clicked.</returns>
    private const float IconCardTilePadX = 14f;
    private const float IconCardTextPadRight = 12f;
    private const float IconCardTextPadY = 10f;

    private static float IconCardTileSize(float cardHeight) =>
        Math.Min(cardHeight - Theme.Px(24f), Theme.Px(52f));

    /// <summary>
    ///     The height an <see cref="IconCard"/> of the given width needs to fit
    ///     its title and fully wrapped subtitle, never less than
    ///     <paramref name="minHeight"/>.
    /// </summary>
    public static float IconCardHeight(
        string title, string subtitle, float width, float minHeight)
    {
        var tile = IconCardTileSize(minHeight);
        var textWidth = width - Theme.Px(IconCardTilePadX) - tile
                        - Theme.Px(Theme.Space.Md) - Theme.Px(IconCardTextPadRight);
        var subtitleH = ImGui.CalcTextSize(subtitle, false, Math.Max(1f, textWidth)).Y;
        var needed = ImGui.GetTextLineHeight() + Theme.Px(2f) + subtitleH
                     + Theme.Px(IconCardTextPadY) * 2f;
        return Math.Max(minHeight, needed);
    }

    /// <summary>
    ///     Lays out a grid of <see cref="IconCard" />s across the available
    ///     width: as many columns as fit, every card as tall as the tallest
    ///     needs to be so all their descriptions wrap in full and the grid
    ///     stays even.
    /// </summary>
    /// <returns>The size of each card.</returns>
    public static Vector2 IconCardGrid(
        IEnumerable<(string Title, string Subtitle)> cards, out int columns, out float gap)
    {
        gap = Theme.Px(Theme.Space.Md);
        var avail = ImGui.GetContentRegionAvail().X;
        columns = Math.Max(1, (int)((avail + gap) / (Theme.Px(300f) + gap)));
        var width = (avail - gap * (columns - 1)) / columns;

        var height = Theme.Px(76f);
        foreach (var (title, subtitle) in cards)
            height = IconCardHeight(title, subtitle, width, height);
        return new Vector2(width, height);
    }

    /// <summary>A marker after an <see cref="IconCard" />'s title.</summary>
    public enum IconCardBadge { None, New, Done }

    /// <param name="badge">
    ///     A marker after the title: <see cref="IconCardBadge.New" /> draws an
    ///     accent pill with <paramref name="badgeText" />,
    ///     <see cref="IconCardBadge.Done" /> a check mark.
    /// </param>
    /// <param name="badgeScale">Scales the badge about its centre (for a pop-in).</param>
    public static bool IconCard(
        string id, FontAwesomeIcon icon, string title, string subtitle, Vector2 size,
        IconCardBadge badge = IconCardBadge.None, string? badgeText = null, float badgeScale = 1f)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##{id}", size);
        var hovered = ImGui.IsItemHovered();
        var focused = HasNavFocus();

        var hoverT = Anim.ForItem(Anim.Hover, hovered);

        var draw = ImGui.GetWindowDrawList();
        var rounding = Theme.Px(Theme.Radius.Md);

        // The card lifts a little on hover and its shadow deepens. The layout
        // position (origin) stays put; only what is drawn moves.
        var origin = pos;
        pos -= new Vector2(0, Theme.Px(1.5f) * Anim.Lift(hoverT));
        var end = pos + size;

        Shadow(draw, pos, end, rounding, 1f + 0.8f * hoverT);
        draw.AddRectFilled(pos, end,
            Theme.U32(Theme.Lerp(Theme.Surface, Theme.SurfaceHover, hoverT)), rounding);
        draw.AddRect(pos, end,
            Theme.U32(Theme.Lerp(Theme.Border, Theme.BorderStrong, hoverT)),
            rounding, ImDrawFlags.None, 1f);
        TopHighlight(draw, pos, end, rounding);

        // The icon's orange -> pink gradient fades in around the card on hover
        GradientOutline(pos, end, rounding, Theme.Px(1.5f), hoverT);

        // Icon tile (capped so taller, text-wrapped cards don't blow it up)
        var tile = IconCardTileSize(size.Y);
        var tilePos = pos + new Vector2(Theme.Px(IconCardTilePadX), (size.Y - tile) / 2f);
        draw.AddRectFilled(tilePos, tilePos + new Vector2(tile),
            Theme.U32(Theme.AccentSoft), Theme.Px(Theme.Radius.Md));
        var iconStr = icon.ToIconString();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var iconSize = ImGui.CalcTextSize(iconStr);
            draw.AddText(
                tilePos + new Vector2((tile - iconSize.X) / 2f, (tile - iconSize.Y) / 2f),
                Theme.U32(Theme.Accent), iconStr);
        }

        // Title and subtitle, the subtitle wrapping to the card's width
        // (still clipped to the card in case it runs out of height)
        var textX = tilePos.X + tile + Theme.Px(Theme.Space.Md);
        var wrapWidth = Math.Max(1f, end.X - textX - Theme.Px(IconCardTextPadRight));
        var lineH = ImGui.GetTextLineHeight();
        var subtitleH = ImGui.CalcTextSize(subtitle, false, wrapWidth).Y;
        var textTop = pos.Y + Math.Max(Theme.Px(IconCardTextPadY),
            (size.Y - lineH - subtitleH - Theme.Px(2f)) / 2f);
        draw.PushClipRect(pos, end, true);
        draw.AddText(new Vector2(textX, textTop), Theme.U32(Theme.Text), title);
        DrawIconCardBadge(draw, badge, badgeText,
            new Vector2(textX + ImGui.CalcTextSize(title).X + Theme.Px(Theme.Space.Sm), textTop), lineH,
            badgeScale);
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(),
            new Vector2(textX, textTop + lineH + Theme.Px(2f)),
            Theme.U32(Theme.TextMuted), subtitle, wrapWidth);
        draw.PopClipRect();

        if (focused)
            FocusRing(pos, end, rounding);

        // Re-register the card as the last item so SameLine/layout continue from it
        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(size);

        return clicked;
    }

    /// <summary>The badge after a card's title, its left edge at <paramref name="pos" />.</summary>
    private static void DrawIconCardBadge(
        ImDrawListPtr draw, IconCardBadge badge, string? text, Vector2 pos, float lineH,
        float scale = 1f)
    {
        if (scale <= 0.01f)
            return;

        switch (badge)
        {
            case IconCardBadge.New when !string.IsNullOrEmpty(text):
            {
                // A small accent pill, vertically centred on the title
                var textScale = 0.85f * scale;
                var size = ImGui.CalcTextSize(text) * textScale;
                var padX = Theme.Px(Theme.Space.Xs) + Theme.Px(1f);
                var pillH = size.Y + Theme.Px(2f);
                var min = new Vector2(pos.X, pos.Y + (lineH - pillH) / 2f);
                var max = min + new Vector2(size.X + padX * 2f, pillH);
                draw.AddRectFilled(min, max, Theme.U32(Theme.Accent), pillH / 2f);
                draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * textScale,
                    new Vector2(min.X + padX, min.Y + (pillH - size.Y) / 2f),
                    Theme.U32(Theme.Bg), text);
                break;
            }
            case IconCardBadge.Done:
            {
                var check = FontAwesomeIcon.CheckCircle.ToIconString();
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    // Scaled about its centre, so a pop-in grows in place
                    var size = ImGui.CalcTextSize(check);
                    var centre = new Vector2(pos.X + size.X / 2f, pos.Y + lineH / 2f);
                    draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * scale,
                        centre - size * scale / 2f, Theme.U32(Theme.Accent), check);
                }
                break;
            }
        }
    }

    #endregion

    #region Depth

    /// <summary>
    ///     A soft drop shadow under a rounded rectangle. ImGui can't blur, so
    ///     it is a few stacked rectangles that each add a little black and grow
    ///     outward, which reads as a falloff. Kept faint on purpose: on a dark
    ///     theme a heavy shadow just looks like a dirty edge.
    /// </summary>
    /// <param name="strength">1 is the resting shadow; higher deepens it (hover).</param>
    public static void Shadow(
        ImDrawListPtr draw, Vector2 min, Vector2 max, float rounding, float strength = 1f)
    {
        // Skip cards that are scrolled out of view: pages can hold dozens
        var reach = new Vector2(Theme.Px(12f));
        if (!ImGui.IsRectVisible(min - reach, max + reach))
            return;

        const int layers = 5;
        var offsetY = Theme.Px(1.5f + 1.5f * strength);
        var colour = Theme.U32(new Vector4(0f, 0f, 0f, 0.04f * strength));

        for (var i = layers; i >= 1; i--)
        {
            var spread = Theme.Px(1.5f) * i;
            draw.AddRectFilled(
                min + new Vector2(-spread, offsetY - spread),
                max + new Vector2(spread, offsetY + spread),
                colour, rounding + spread);
        }
    }

    /// <summary>
    ///     A 1px light line just inside the top edge of a raised surface, as
    ///     if light were catching it. Barely there by design.
    /// </summary>
    public static void TopHighlight(
        ImDrawListPtr draw, Vector2 min, Vector2 max, float rounding, float alpha = 0.06f)
    {
        var inset = MathF.Max(rounding, Theme.Px(4f));
        draw.AddRectFilled(
            new Vector2(min.X + inset, min.Y + 1f),
            new Vector2(max.X - inset, min.Y + 2f),
            Theme.U32(new Vector4(1f, 1f, 1f, alpha)));
    }

    #endregion

    #region Nav indicator

    private static Vector2 _navTarget;
    private static bool _navHasTarget;
    private static Vector2 _navPos;
    private static bool _navPlaced;

    /// <summary>
    ///     Draws the gradient bar beside the selected nav row. Call once, after
    ///     the nav rows, inside the sidebar. The bar eases to the selected row
    ///     instead of jumping, and is positioned relative to the sidebar so
    ///     moving the window doesn't make it chase.
    /// </summary>
    public static void DrawNavIndicator()
    {
        if (!_navHasTarget)
            return;
        _navHasTarget = false;

        if (!_navPlaced)
        {
            _navPos = _navTarget;
            _navPlaced = true;
        }
        else
        {
            _navPos += (_navTarget - _navPos) * Anim.Step(22f);
            if (Vector2.Distance(_navPos, _navTarget) < 0.3f)
                _navPos = _navTarget;
        }

        var rowHeight = Theme.Px(36f * Theme.ControlScale);
        var barHeight = rowHeight * 0.5f;
        var p = ImGui.GetWindowPos() + _navPos;
        var top = p.Y + (rowHeight - barHeight) / 2f;
        ImGui.GetWindowDrawList().AddRectFilledMultiColor(
            new Vector2(p.X, top),
            new Vector2(p.X + Theme.Px(3f), top + barHeight),
            Theme.U32(Theme.AccentFrom), Theme.U32(Theme.AccentFrom),
            Theme.U32(Theme.AccentTo), Theme.U32(Theme.AccentTo));
    }

    #endregion

    #region Keyboard focus

    /// <summary>
    ///     True when the item just submitted has keyboard or gamepad focus and
    ///     navigation highlighting is showing (so not after a plain mouse click).
    ///     Call it straight after the widget's <c>InvisibleButton</c>.
    /// </summary>
    public static bool HasNavFocus() =>
        ImGui.IsItemFocused() && ImGui.GetIO().NavVisible;

    /// <summary>
    ///     The ring drawn around a custom widget that has keyboard focus. These
    ///     widgets are drawn by hand on top of an <c>InvisibleButton</c>, so
    ///     ImGui's own focus highlight never shows for them. Draw it after the
    ///     widget's content so it sits on top.
    /// </summary>
    public static void FocusRing(Vector2 min, Vector2 max, float rounding)
    {
        var grow = new Vector2(Theme.Px(1f));
        GradientOutline(min - grow, max + grow, rounding + Theme.Px(1f), Theme.Px(2f));
    }

    #endregion

    #region Gradient accents

    private static readonly List<Vector2> OutlinePoints = [];

    /// <summary>
    ///     A rounded outline in the icon's orange -> pink gradient (left to
    ///     right), drawn inside the given bounds. ImGui can't stroke a rounded
    ///     rectangle with a gradient, so the outline is built from short
    ///     segments coloured by position. Draws nothing when
    ///     <paramref name="alpha"/> is near zero, so it is cheap to leave in.
    /// </summary>
    public static void GradientOutline(
        Vector2 min, Vector2 max, float rounding, float thickness, float alpha = 1f)
    {
        if (alpha < 0.01f)
            return;

        var half = thickness / 2f;
        min += new Vector2(half);
        max -= new Vector2(half);
        var width = Math.Max(1f, max.X - min.X);
        // (a rect thinner than the stroke has no room for corners at all)
        var r = Math.Clamp(rounding - half, 0f,
            Math.Max(0f, Math.Min(max.X - min.X, max.Y - min.Y) / 2f));

        // Clockwise perimeter: four corner arcs, straight edges subdivided so
        // the colour can change along them
        var points = OutlinePoints;
        points.Clear();

        void Arc(Vector2 centre, float fromDeg)
        {
            const int steps = 6;
            for (var i = 0; i <= steps; i++)
            {
                var a = (fromDeg + 90f * i / steps) * MathF.PI / 180f;
                points.Add(centre + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r);
            }
        }

        void Edge(Vector2 from, Vector2 to)
        {
            var count = Math.Max(1, (int)(Vector2.Distance(from, to) / Theme.Px(10f)));
            for (var i = 1; i < count; i++)
                points.Add(Vector2.Lerp(from, to, i / (float)count));
        }

        var tl = new Vector2(min.X + r, min.Y + r);
        var tr = new Vector2(max.X - r, min.Y + r);
        var br = new Vector2(max.X - r, max.Y - r);
        var bl = new Vector2(min.X + r, max.Y - r);

        Arc(tl, 180f);
        Edge(new Vector2(tl.X, min.Y), new Vector2(tr.X, min.Y));
        Arc(tr, 270f);
        Edge(new Vector2(max.X, tr.Y), new Vector2(max.X, br.Y));
        Arc(br, 0f);
        Edge(new Vector2(br.X, max.Y), new Vector2(bl.X, max.Y));
        Arc(bl, 90f);
        Edge(new Vector2(min.X, bl.Y), new Vector2(min.X, tl.Y));

        var draw = ImGui.GetWindowDrawList();
        uint ColourAt(float x) => Theme.U32(Theme.WithAlpha(
            Vector4.Lerp(Theme.AccentFrom, Theme.AccentTo,
                Math.Clamp((x - min.X) / width, 0f, 1f)), alpha));

        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            var colour = ColourAt((a.X + b.X) / 2f);

            // No joint caps: at partial alpha (the fade-in) overlapping caps
            // would double-blend into visible beads, and the segments are
            // short and near-collinear, so the seams don't show.
            draw.PathLineTo(a);
            draw.PathLineTo(b);
            draw.PathStroke(colour, ImDrawFlags.None, thickness);
        }
    }

    /// <summary>
    ///     A thin full-width line in the accent gradient that fades toward the
    ///     right. Used under the top bar.
    /// </summary>
    public static void GradientDivider()
    {
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = Theme.Px(1.5f);

        var left = Theme.U32(Theme.WithAlpha(Theme.AccentFrom, 0.85f));
        var right = Theme.U32(Theme.WithAlpha(Theme.AccentTo, 0.2f));
        ImGui.GetWindowDrawList().AddRectFilledMultiColor(
            pos, pos + new Vector2(width, height), left, right, right, left);
        ImGui.Dummy(new Vector2(width, height));
    }

    #endregion

    #region Help marker

    private static int _helpMarkerFrame = -1;
    private static int _helpMarkerCounter;

    /// <summary>
    ///     A "(?)" marker after the previous item, with a tooltip. Replaces
    ///     Dalamud's <c>ImGuiComponents.HelpMarker</c>: the same look, but the
    ///     tooltip also shows when the marker has keyboard focus, so it can be
    ///     read without a mouse.
    /// </summary>
    public static void HelpMarker(string text) =>
        HelpMarker(text, FontAwesomeIcon.QuestionCircle, null);

    /// <param name="color">The icon colour; muted when null.</param>
    public static void HelpMarker(string text, FontAwesomeIcon icon, Vector4? color)
    {
        ImGui.SameLine();

        var glyph = icon.ToIconString();
        Vector2 glyphSize;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            glyphSize = ImGui.CalcTextSize(glyph);

        // Identical help text can appear twice in one window; number the markers
        var frame = ImGui.GetFrameCount();
        if (frame != _helpMarkerFrame)
        {
            _helpMarkerFrame = frame;
            _helpMarkerCounter = 0;
        }
        ImGui.PushID(_helpMarkerCounter++);

        var pos = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##helpMarker", new Vector2(glyphSize.X, ImGui.GetTextLineHeight()));
        var hovered = ImGui.IsItemHovered();
        var focused = HasNavFocus();
        ImGui.PopID();

        var tone = color ?? Theme.TextMuted;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.GetWindowDrawList().AddText(pos,
                Theme.U32(hovered || focused ? Theme.Lerp(tone, Theme.Text, 0.5f) : tone), glyph);

        if (focused)
            FocusRing(pos, pos + new Vector2(glyphSize.X, ImGui.GetTextLineHeight()),
                Theme.Px(Theme.Radius.Sm));

        if (hovered || focused)
        {
            using (ImRaii.Tooltip())
            using (ImRaii.TextWrapPos(ImGui.GetFontSize() * 35f))
                ImGui.TextUnformatted(text);
        }
    }

    #endregion

    #region Search box

    private static bool _searchFocusRequested;

    /// <summary>Ask the next search box drawn to take keyboard focus (Ctrl+F).</summary>
    public static void RequestSearchFocus() => _searchFocusRequested = true;

    /// <summary>Drop an unanswered request, so it can't fire on a later page.</summary>
    public static void ClearSearchFocusRequest() => _searchFocusRequested = false;

    /// <summary>
    ///     A text input with a hint that shows a gradient ring while it has
    ///     focus. Returns true when the text changed.
    /// </summary>
    /// <param name="id">The ImGui id (with a leading <c>##</c>).</param>
    public static bool SearchBox(
        string id, string hint, ref string value, float width, int maxLength = 30,
        bool focus = false)
    {
        // Focus on request: the caller's, or Ctrl+F (which asks the next one drawn)
        if (focus || _searchFocusRequested)
        {
            ImGui.SetKeyboardFocusHere();
            if (!focus)
                _searchFocusRequested = false;
        }

        ImGui.SetNextItemWidth(width);
        var changed = ImGui.InputTextWithHint(id, hint, ref value, maxLength,
            ImGuiInputTextFlags.AutoSelectAll);

        var focusT = Anim.ForItem(Anim.Focus, ImGui.IsItemActive());
        GradientOutline(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(),
            ImGui.GetStyle().FrameRounding, Theme.Px(1.5f), focusT);

        return changed;
    }

    #endregion

    #region Nav item

    /// <summary>
    ///     A sidebar navigation row: icon, optional label, hover/selected
    ///     background and an accent bar on the selected item. When
    ///     <paramref name="showLabel"/> is false only the icon is drawn and the
    ///     label moves to a tooltip.
    /// </summary>
    /// <returns>True on the frame the item is clicked.</returns>
    public static bool NavItem(
        string id, UiIcon icon, string label,
        bool selected, bool showLabel, float width)
    {
        var height = Theme.Px(36f * Theme.ControlScale);
        var size = new Vector2(width, height);
        var pos = ImGui.GetCursorScreenPos();

        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var focused = HasNavFocus();

        var draw = ImGui.GetWindowDrawList();
        var rounding = Theme.Px(Theme.Radius.Md);

        var hoverT = Anim.ForItem(Anim.Hover, hovered);
        var selT = Anim.ForItem(Anim.Selected, selected);

        // Background: hover and selected tints cross-fade
        if (hoverT * (1f - selT) > 0.01f)
            draw.AddRectFilled(pos, pos + size,
                Theme.U32(Theme.WithAlpha(Theme.SurfaceHover, hoverT * (1f - selT))),
                rounding);
        if (selT > 0.01f)
            draw.AddRectFilled(pos, pos + size,
                Theme.U32(Theme.WithAlpha(Theme.AccentSoft, Theme.AccentSoft.W * selT)),
                rounding);

        // The accent bar is drawn once per frame by DrawNavIndicator, sliding
        // to whichever row is selected
        if (selected)
        {
            _navTarget = pos - ImGui.GetWindowPos();
            _navHasTarget = true;
        }

        // Icon, centered in a square the height of the row
        var iconColor = Theme.Lerp(Theme.Lerp(Theme.TextMuted, Theme.Text, hoverT),
            Theme.Accent, selT);
        UiIcons.Draw(icon, pos + new Vector2(height / 2f), Theme.Px(18f), iconColor);

        if (showLabel)
        {
            var labelColor = Theme.Lerp(Theme.TextMuted, Theme.Text,
                MathF.Max(hoverT, selT));
            draw.AddText(
                pos + new Vector2(height + Theme.Px(2f),
                    (height - ImGui.GetTextLineHeight()) / 2f),
                Theme.U32(labelColor), label);
        }
        else if (hovered || focused)
        {
            ImGui.SetTooltip(label);
        }

        if (focused)
            FocusRing(pos, pos + size, rounding);

        return clicked;
    }

    #endregion

    #region Text helpers

    /// <summary>Small muted caption, e.g. for section titles.</summary>
    public static void SectionHeader(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        using var _ = Push(ImGuiCol.Text, Theme.TextMuted);
        ImGui.TextUnformatted(text.ToUpperInvariant());
    }

    public static void MutedText(string text)
    {
        using var _ = Push(ImGuiCol.Text, Theme.TextMuted);
        ImGui.TextWrapped(text);
    }

    /// <summary>Thin horizontal divider using the theme border color.</summary>
    public static void Divider()
    {
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        ImGui.GetWindowDrawList().AddLine(pos, pos with { X = pos.X + w },
            Theme.U32(Theme.Border), 1f);
        ImGui.Dummy(new Vector2(w, 1f));
    }

    #endregion

    /// <summary>Pops a single pushed color when disposed.</summary>
    private readonly struct ColorPop : IDisposable
    {
        public void Dispose() => ImGui.PopStyleColor();
    }

    private static ColorPop Push(ImGuiCol col, Vector4 value)
    {
        ImGui.PushStyleColor(col, value);
        return new ColorPop();
    }
}
