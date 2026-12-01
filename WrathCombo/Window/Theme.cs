using Dalamud.Interface.Utility;
using System;
using System.Numerics;
using WrathCombo.Services;

namespace WrathCombo.Window;

/// <summary>
///     Design tokens for the redesigned UI: a dark, flat palette with a single
///     accent color, plus spacing and rounding scales.
///     Everything is expressed unscaled; use the <c>Scaled</c> helpers or
///     <see cref="Px"/> when feeding values to ImGui.
/// </summary>
internal static class Theme
{
    #region Palette

    private static Vector4 Hex(uint rgb, float a = 1f) => new(
        ((rgb >> 16) & 0xFF) / 255f,
        ((rgb >> 8) & 0xFF) / 255f,
        (rgb & 0xFF) / 255f,
        a);

    // The palette is sampled from the plugin icon (res/plugin/wrathcombo.png):
    // a neutral #1A1A1A field with an orange -> pink gradient.

    // Surfaces (darkest -> lightest), neutral to match the icon's background
    public static readonly Vector4 Bg = Hex(0x151515);          // window
    public static readonly Vector4 Sidebar = Hex(0x0F0F0F);     // nav rail
    public static readonly Vector4 Surface = Hex(0x1C1C1C);     // cards (icon bg is #1A1A1A)
    public static readonly Vector4 SurfaceHover = Hex(0x242424);
    public static readonly Vector4 SurfaceActive = Hex(0x2C2C2C);
    /// <summary>
    ///     The "high contrast" setting. Only the tokens that fall short of
    ///     WCAG contrast (4.5:1 for text, 3:1 for the edge of a control) change
    ///     with it; they are properties so they follow the setting live.
    /// </summary>
    public static bool HighContrast => Service.Configuration?.HighContrast == true;

    public static Vector4 Border => HighContrast ? Hex(0x707070) : Hex(0x2B2B2B);
    public static Vector4 BorderStrong => HighContrast ? Hex(0x8A8A8A) : Hex(0x404040);

    // Form controls: an inset fill darker than any surface they sit on (cards,
    // window), so text boxes/combos/sliders read as fields; buttons are the
    // opposite, a raised grey. Both get a visible border (see Apply).
    public static readonly Vector4 Input = Hex(0x0F0F0F);
    public static readonly Vector4 InputHover = Hex(0x171717);
    public static readonly Vector4 InputActive = Hex(0x1F1F1F);
    public static readonly Vector4 ButtonBg = Hex(0x2E2E2E);
    public static readonly Vector4 ButtonHover = Hex(0x383838);
    public static readonly Vector4 ButtonActive = Hex(0x424242);

    // Text
    public static readonly Vector4 Text = Hex(0xEDEDED);
    public static Vector4 TextMuted => HighContrast ? Hex(0xC4C4C4) : Hex(0xA3A3A3);
    public static Vector4 TextFaint => HighContrast ? Hex(0x9E9E9E) : Hex(0x6B6B6B);

    // Accent: the icon gradient's midpoint, plus its two ends
    public static Vector4 Accent => AccentSet.Accent;
    public static Vector4 AccentHover => AccentSet.Hover;
    public static Vector4 AccentActive => AccentSet.Active;
    public static Vector4 AccentSoft => AccentSet.Soft;
    public static Vector4 AccentFrom => AccentSet.From;  // gradient start
    public static Vector4 AccentTo => AccentSet.To;      // gradient end

    /// <summary>The icon's coral: the default accent.</summary>
    public static readonly Vector4 DefaultAccent = Hex(0xFF7358);

    /// <summary>
    ///     Ready-made accents offered beside the colour picker: the default,
    ///     then blue, green, purple, gold and pink (all readable on the window).
    /// </summary>
    public static readonly Vector4[] AccentPresets =
    [
        DefaultAccent, Hex(0x4C9AFF), Hex(0x3DD68C), Hex(0xA78BFA), Hex(0xF5B83D), Hex(0xFF6FB5),
    ];

    /// <summary>
    ///     The lowest contrast against the window background an accent should
    ///     have: it is used as text on the background, and the background
    ///     colour is used as text on it (primary buttons).
    /// </summary>
    public const float MinAccentContrast = 4.5f;

    /// <summary>A colour's relative luminance (WCAG): 0 for black to 1 for white.</summary>
    public static float Luminance(Vector4 c)
    {
        static float Channel(float c) =>
            c <= 0.03928f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        return 0.2126f * Channel(c.X) + 0.7152f * Channel(c.Y) + 0.0722f * Channel(c.Z);
    }

    /// <summary>The WCAG contrast ratio (1 to 21) between a colour and <see cref="Bg" />.</summary>
    public static float ContrastWithBg(Vector4 colour)
    {
        var a = Luminance(colour);
        var b = Luminance(Bg);
        return (MathF.Max(a, b) + 0.05f) / (MathF.Min(a, b) + 0.05f);
    }

    private readonly record struct AccentColours(
        Vector4 Accent, Vector4 Hover, Vector4 Active, Vector4 Soft, Vector4 From, Vector4 To);

    private static Vector4 _accentSource = new(-1f);
    private static AccentColours _accentSet;

    /// <summary>
    ///     Every accent colour, worked out from the user's chosen accent. Cached
    ///     (these are read many times a frame) and rebuilt only when the choice
    ///     changes.
    /// </summary>
    private static AccentColours AccentSet
    {
        get
        {
            var source = Service.Configuration?.UIAccentColor ?? DefaultAccent;
            if (source != _accentSource)
            {
                _accentSource = source;
                _accentSet = BuildAccent(source);
            }
            return _accentSet;
        }
    }

    private static AccentColours BuildAccent(Vector4 source)
    {
        var accent = new Vector4(source.X, source.Y, source.Z, 1f);

        // The default uses the icon's own gradient ends, exactly
        var from = Hex(0xFF9543);
        var to = Hex(0xFF516E);

        if (accent != DefaultAccent)
        {
            // Any other colour: shift the hue either side, so the gradient
            // stays analogous (the default's ends are about +17 and -20 degrees)
            ToHsv(accent, out var h, out var s, out var v);
            from = FromHsv(h + 17f, s, v);
            to = FromHsv(h - 20f, s, v);
        }

        return new AccentColours(
            accent,
            Vector4.Lerp(accent, Vector4.One, 0.17f) with { W = 1f },
            Vector4.Lerp(accent, new Vector4(0f, 0f, 0f, 1f), 0.10f),
            accent with { W = 0.16f },
            from, to);
    }

    private static void ToHsv(Vector4 c, out float h, out float s, out float v)
    {
        var max = MathF.Max(c.X, MathF.Max(c.Y, c.Z));
        var min = MathF.Min(c.X, MathF.Min(c.Y, c.Z));
        var d = max - min;
        v = max;
        s = max <= 0f ? 0f : d / max;

        if (d <= 0f)
            h = 0f;
        else if (max == c.X)
            h = 60f * (((c.Y - c.Z) / d) % 6f);
        else if (max == c.Y)
            h = 60f * (((c.Z - c.X) / d) + 2f);
        else
            h = 60f * (((c.X - c.Y) / d) + 4f);
        if (h < 0f) h += 360f;
    }

    private static Vector4 FromHsv(float h, float s, float v)
    {
        h = ((h % 360f) + 360f) % 360f;
        var c = v * s;
        var x = c * (1f - MathF.Abs((h / 60f) % 2f - 1f));
        var m = v - c;
        var (r, g, b) = (int)(h / 60f) switch
        {
            0 => (c, x, 0f),
            1 => (x, c, 0f),
            2 => (0f, c, x),
            3 => (0f, x, c),
            4 => (x, 0f, c),
            _ => (c, 0f, x),
        };
        return new Vector4(r + m, g + m, b + m, 1f);
    }

    /// <summary>
    ///     1 normally; larger with the "Larger Controls" setting. Scales the
    ///     height of rows, buttons and inputs and the space between them.
    /// </summary>
    public static float ControlScale =>
        Service.Configuration?.LargerControls == true ? 1.25f : 1f;

    // Status. Kept distinct from the warm accent so they still read as
    // warning / error rather than "brand".
    public static readonly Vector4 Success = Hex(0x3DD68C);
    public static readonly Vector4 Warning = Hex(0xF5C542);
    public static readonly Vector4 Danger = Hex(0xE5484D);

    /// <summary>Neutral information, e.g. "controlled by another plugin".</summary>
    public static Vector4 Info => HighContrast ? Hex(0x8AB4FF) : Hex(0x6EA2F7);

    // Roles (used sparingly, on job cards only)
    public static readonly Vector4 RoleTank = Hex(0x4D8DF5);
    public static readonly Vector4 RoleHealer = Hex(0x3DD68C);
    public static readonly Vector4 RoleDps = Hex(0xE5484D);
    public static readonly Vector4 RoleOther = Hex(0xA3A3A3);

    public static uint U32(Vector4 c) => ImGui.GetColorU32(c);

    public static Vector4 WithAlpha(Vector4 c, float a) => c with { W = a };

    /// <summary>Linear blend, used for hover/press transitions.</summary>
    public static Vector4 Lerp(Vector4 a, Vector4 b, float t) =>
        Vector4.Lerp(a, b, Math.Clamp(t, 0f, 1f));

    #endregion

    #region Tokens

    /// <summary>Spacing scale (unscaled px).</summary>
    public static class Space
    {
        public const float Xs = 4f;
        public const float Sm = 8f;
        public const float Md = 12f;
        public const float Lg = 16f;
        public const float Xl = 24f;
    }

    /// <summary>Corner radius scale (unscaled px).</summary>
    public static class Radius
    {
        public const float Sm = 4f;
        public const float Md = 8f;
        public const float Lg = 12f;
        public const float Pill = 999f;
    }

    /// <summary>Scales a design-token value by the user's UI scale.</summary>
    public static float Px(float v) => v * ImGuiHelpers.GlobalScale;

    public static Vector2 Px(float x, float y) =>
        new(x * ImGuiHelpers.GlobalScale, y * ImGuiHelpers.GlobalScale);

    #endregion

    #region Style scope

    /// <summary>
    ///     Pushes the theme's colors and style vars for the duration of a
    ///     window's draw. Dispose to restore the previous style.
    /// </summary>
    public static Scope Apply()
    {
        var s = new Scope();

        s.Color(ImGuiCol.WindowBg, Bg);
        s.Color(ImGuiCol.ChildBg, Vector4.Zero);
        s.Color(ImGuiCol.PopupBg, Surface);
        s.Color(ImGuiCol.Border, BorderStrong);
        s.Color(ImGuiCol.Text, Text);
        s.Color(ImGuiCol.TextDisabled, TextFaint);
        s.Color(ImGuiCol.TitleBg, Sidebar);
        s.Color(ImGuiCol.TitleBgActive, Sidebar);
        s.Color(ImGuiCol.TitleBgCollapsed, Sidebar);

        s.Color(ImGuiCol.FrameBg, Input);
        s.Color(ImGuiCol.FrameBgHovered, InputHover);
        s.Color(ImGuiCol.FrameBgActive, InputActive);
        s.Color(ImGuiCol.CheckMark, Accent);
        s.Color(ImGuiCol.SliderGrab, Accent);
        s.Color(ImGuiCol.SliderGrabActive, AccentHover);

        s.Color(ImGuiCol.Button, ButtonBg);
        s.Color(ImGuiCol.ButtonHovered, ButtonHover);
        s.Color(ImGuiCol.ButtonActive, ButtonActive);
        s.Color(ImGuiCol.Header, AccentSoft);
        s.Color(ImGuiCol.HeaderHovered, SurfaceHover);
        s.Color(ImGuiCol.HeaderActive, SurfaceActive);
        s.Color(ImGuiCol.Separator, Border);
        s.Color(ImGuiCol.SeparatorHovered, BorderStrong);
        s.Color(ImGuiCol.SeparatorActive, Accent);

        s.Color(ImGuiCol.Tab, Vector4.Zero);
        s.Color(ImGuiCol.TabHovered, SurfaceHover);
        s.Color(ImGuiCol.TabActive, AccentSoft);
        s.Color(ImGuiCol.TabUnfocused, Vector4.Zero);
        s.Color(ImGuiCol.TabUnfocusedActive, AccentSoft);

        s.Color(ImGuiCol.ScrollbarBg, Vector4.Zero);
        s.Color(ImGuiCol.ScrollbarGrab, BorderStrong);
        s.Color(ImGuiCol.ScrollbarGrabHovered, TextFaint);
        s.Color(ImGuiCol.ScrollbarGrabActive, TextMuted);

        s.Var(ImGuiStyleVar.FrameRounding, Px(Radius.Sm));
        s.Var(ImGuiStyleVar.GrabRounding, Px(Radius.Sm));
        s.Var(ImGuiStyleVar.ChildRounding, Px(Radius.Md));
        s.Var(ImGuiStyleVar.PopupRounding, Px(Radius.Md));
        s.Var(ImGuiStyleVar.ScrollbarRounding, Px(Radius.Pill));
        s.Var(ImGuiStyleVar.TabRounding, Px(Radius.Sm));
        s.Var(ImGuiStyleVar.FramePadding, Px(Space.Sm, 5f * ControlScale));
        s.Var(ImGuiStyleVar.ItemSpacing, Px(Space.Sm, Space.Sm * ControlScale));
        s.Var(ImGuiStyleVar.WindowPadding, Px(Space.Lg, Space.Lg));
        s.Var(ImGuiStyleVar.ScrollbarSize, Px(10f));
        s.Var(ImGuiStyleVar.FrameBorderSize, 1f);

        return s;
    }

    /// <summary>Counts pushes so a single Dispose can unwind them all.</summary>
    internal sealed class Scope : IDisposable
    {
        private int _colors;
        private int _vars;

        public void Color(ImGuiCol col, Vector4 value)
        {
            ImGui.PushStyleColor(col, value);
            _colors++;
        }

        public void Var(ImGuiStyleVar var, float value)
        {
            ImGui.PushStyleVar(var, value);
            _vars++;
        }

        public void Var(ImGuiStyleVar var, Vector2 value)
        {
            ImGui.PushStyleVar(var, value);
            _vars++;
        }

        public void Dispose()
        {
            if (_colors > 0) ImGui.PopStyleColor(_colors);
            if (_vars > 0) ImGui.PopStyleVar(_vars);
        }
    }

    #endregion
}
