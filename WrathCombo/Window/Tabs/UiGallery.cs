#if DEBUG
using System;
using System.Linq;
using System.Numerics;
using Dalamud.Interface.Utility.Raii;
using WrathCombo.Services;

namespace WrathCombo.Window.Tabs;

/// <summary>
///     A debug-only page that shows every themed widget in one place: colours,
///     text, controls, cards, callouts, icons and effects. Open it to check a
///     visual change in each mode (the switches at the top change the real
///     Reduce Motion, High Contrast, Larger Controls and Accent settings).
/// </summary>
/// <remarks>Compiled in debug builds only; release builds don't carry it.</remarks>
internal static class UiGallery
{
    private static bool _on = true;
    private static bool _off;
    private static bool _check = true;
    private static bool _open = true;
    private static int _radio = 1;
    private static float _slider = 0.4f;
    private static string _text = "Some text";
    private static string _search = string.Empty;
    private static int _chip;

    public static void Draw()
    {
        DrawModes();
        Gap();
        DrawColours();
        Gap();
        DrawText();
        Gap();
        DrawControls();
        Gap();
        DrawCards();
        Gap();
        DrawIcons();
        Gap();
        DrawEffects();
    }

    private static void Gap() =>
        ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Sm)));

    #region Modes

    private static void DrawModes()
    {
        var cfg = Service.Configuration;
        using (Widgets.Card("galModes"))
        {
            Widgets.SectionHeader("Display modes - these change your real settings");

            var changed = false;
            changed |= Widgets.ToggleSwitchLabeled("Reduce motion##gal", ref cfg.ReduceMotion);
            changed |= Widgets.ToggleSwitchLabeled("High contrast##gal", ref cfg.HighContrast);
            changed |= Widgets.ToggleSwitchLabeled("Larger controls##gal", ref cfg.LargerControls);

            var accent = cfg.UIAccentColor;
            if (ImGui.ColorEdit4("Accent colour##gal", ref accent,
                    ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha))
            {
                cfg.UIAccentColor = accent with { W = 1f };
                changed = true;
            }
            ImGui.SameLine();
            if (ImGui.Button("Reset accent##gal"))
            {
                cfg.UIAccentColor = Theme.DefaultAccent;
                changed = true;
            }

            if (changed)
                cfg.Save();
        }
    }

    #endregion

    #region Colours

    private static void DrawColours()
    {
        using (Widgets.Card("galColours"))
        {
            Widgets.SectionHeader("Theme colours");

            (string Name, Vector4 Colour)[] tokens =
            [
                ("Bg", Theme.Bg), ("Sidebar", Theme.Sidebar), ("Surface", Theme.Surface),
                ("SurfaceHover", Theme.SurfaceHover), ("SurfaceActive", Theme.SurfaceActive),
                ("Border", Theme.Border), ("BorderStrong", Theme.BorderStrong),
                ("Input", Theme.Input), ("ButtonBg", Theme.ButtonBg),
                ("Text", Theme.Text), ("TextMuted", Theme.TextMuted), ("TextFaint", Theme.TextFaint),
                ("Accent", Theme.Accent), ("AccentHover", Theme.AccentHover),
                ("AccentActive", Theme.AccentActive), ("AccentFrom", Theme.AccentFrom),
                ("AccentTo", Theme.AccentTo),
                ("Success", Theme.Success), ("Warning", Theme.Warning), ("Danger", Theme.Danger),
                ("RoleTank", Theme.RoleTank), ("RoleHealer", Theme.RoleHealer),
                ("RoleDps", Theme.RoleDps), ("RoleOther", Theme.RoleOther),
            ];

            var swatch = new Vector2(Theme.Px(132f), Theme.Px(40f));
            var gap = Theme.Px(Theme.Space.Sm);
            var perRow = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + gap) / (swatch.X + gap)));
            var draw = ImGui.GetWindowDrawList();

            for (var i = 0; i < tokens.Length; i++)
            {
                if (i % perRow != 0)
                    ImGui.SameLine(0, gap);

                var pos = ImGui.GetCursorScreenPos();
                ImGui.Dummy(swatch);
                draw.AddRectFilled(pos, pos + swatch, Theme.U32(tokens[i].Colour),
                    Theme.Px(Theme.Radius.Sm));
                draw.AddRect(pos, pos + swatch, Theme.U32(Theme.BorderStrong),
                    Theme.Px(Theme.Radius.Sm), ImDrawFlags.None, 1f);

                // Pick a label colour that reads on the swatch
                var c = tokens[i].Colour;
                var dark = (c.X * 0.299f + c.Y * 0.587f + c.Z * 0.114f) < 0.5f;
                draw.AddText(pos + new Vector2(Theme.Px(8f), (swatch.Y - ImGui.GetTextLineHeight()) / 2f),
                    Theme.U32(dark ? Theme.Text : Theme.Bg), tokens[i].Name);
            }
        }
    }

    #endregion

    #region Text

    private static void DrawText()
    {
        using (Widgets.Card("galText"))
        {
            Widgets.SectionHeader("Text");
            ImGui.TextUnformatted("Text: the main colour for readable content");
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.TextMuted))
                ImGui.TextUnformatted("TextMuted: descriptions and secondary labels");
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.TextFaint))
                ImGui.TextUnformatted("TextFaint: hints, ids and separators");
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Accent))
                ImGui.TextUnformatted("Accent: selected items and links");
            Widgets.MutedText(
                "A long paragraph, to check wrapping inside a card: the quick brown fox jumps over the " +
                "lazy dog, and then does it again, and again, until the line has to break somewhere " +
                "sensible without touching the card's padding or running off the right edge.");
        }
    }

    #endregion

    #region Controls

    private static void DrawControls()
    {
        using (Widgets.Card("galControls"))
        {
            Widgets.SectionHeader("Controls");

            Widgets.ToggleSwitchLabeled("A toggle switch, on##gal", ref _on);
            Widgets.ToggleSwitchLabeled("A toggle switch, off##gal", ref _off);
            ImGui.Checkbox("A checkbox", ref _check);
            ImGui.RadioButton("Radio one", ref _radio, 0);
            ImGui.SameLine();
            ImGui.RadioButton("Radio two", ref _radio, 1);

            ImGui.SetNextItemWidth(Theme.Px(220f));
            ImGui.SliderFloat("A slider", ref _slider, 0f, 1f);
            ImGui.SetNextItemWidth(Theme.Px(220f));
            ImGui.InputText("A text input", ref _text, 64);
            Widgets.SearchBox("##galSearch", "A search box (focus it)", ref _search, Theme.Px(260f));

            if (ImGui.Button("A button"))
            {
            }
            ImGui.SameLine();
            Widgets.Badge("A badge");
            ImGui.SameLine();
            Widgets.Badge("Success", Theme.Success);
            ImGui.SameLine();
            Widgets.Badge("Danger", Theme.Danger);

            for (var i = 0; i < 3; i++)
            {
                if (i > 0)
                    ImGui.SameLine();
                if (Widgets.Chip($"##galChip{i}", $"Chip {i + 1}", _chip == i))
                    _chip = i;
            }

            Widgets.BackButton("galBack", "Back");
            ImGui.SameLine();
            ImGui.TextUnformatted("A help marker:");
            Widgets.HelpMarker("This is what a help marker's tooltip looks like. It also shows on keyboard focus.");
            ImGui.SameLine();
            ImGui.TextUnformatted("and a warning:");
            WarningMarkerComponent.WarningMarker("This is a warning marker.");
        }
    }

    #endregion

    #region Cards

    private static void DrawCards()
    {
        using (Widgets.Card("galCards"))
        {
            Widgets.SectionHeader("Cards and callouts");

            ImGui.TextWrapped("This is a card. Callouts nest inside it:");
            Gap();

            foreach (var (name, tone) in new[]
                     {
                         ("Danger", Theme.Danger), ("Warning", Theme.Warning), ("Accent", Theme.Accent),
                     })
            {
                using (Widgets.Card($"galCallout{name}", Theme.Space.Sm,
                           Theme.WithAlpha(tone, 0.10f), Theme.WithAlpha(tone, 0.40f), raised: false))
                    ImGui.TextColored(tone, $"{name} callout");
                Gap();
            }

            var box = new InfoBox
            {
                ContentsAction = () =>
                {
                    ImGui.TextUnformatted("An inset panel (InfoBox), as used by job option sliders");
                },
            };
            box.Draw();
        }
        Gap();

        using (var collapsible = Widgets.CollapsibleCard("galCollapsible", "A collapsible card", ref _open))
        {
            if (collapsible.Open)
                ImGui.TextWrapped("Click the header to collapse this card.");
        }
    }

    #endregion

    #region Icons

    private static void DrawIcons()
    {
        using (Widgets.Card("galIcons"))
        {
            Widgets.SectionHeader("Icons (muted, then accent)");

            var cell = new Vector2(Theme.Px(76f), Theme.Px(64f));
            var perRow = Math.Max(1, (int)(ImGui.GetContentRegionAvail().X / cell.X));
            var draw = ImGui.GetWindowDrawList();
            var icons = Enum.GetValues<UiIcon>();

            for (var i = 0; i < icons.Length; i++)
            {
                if (i % perRow != 0)
                    ImGui.SameLine(0, 0);

                var pos = ImGui.GetCursorScreenPos();
                ImGui.Dummy(cell);
                UiIcons.Draw(icons[i], pos + new Vector2(cell.X / 2f - Theme.Px(14f), Theme.Px(16f)),
                    Theme.Px(18f), Theme.TextMuted);
                UiIcons.Draw(icons[i], pos + new Vector2(cell.X / 2f + Theme.Px(14f), Theme.Px(16f)),
                    Theme.Px(18f), Theme.Accent);

                var name = icons[i].ToString();
                var width = ImGui.CalcTextSize(name).X;
                draw.AddText(pos + new Vector2((cell.X - width) / 2f, Theme.Px(38f)),
                    Theme.U32(Theme.TextFaint), name);
            }
        }
    }

    #endregion

    #region Effects

    private static void DrawEffects()
    {
        using (Widgets.Card("galEffects"))
        {
            Widgets.SectionHeader("Effects");

            var draw = ImGui.GetWindowDrawList();
            var size = new Vector2(Theme.Px(140f), Theme.Px(56f));
            var rounding = Theme.Px(Theme.Radius.Md);
            var gap = Theme.Px(Theme.Space.Lg);

            // Gradient outline
            var pos = ImGui.GetCursorScreenPos() + new Vector2(0, Theme.Px(4f));
            ImGui.Dummy(size + new Vector2(0, Theme.Px(8f)));
            draw.AddRectFilled(pos, pos + size, Theme.U32(Theme.Surface), rounding);
            Widgets.GradientOutline(pos, pos + size, rounding, Theme.Px(1.5f));
            draw.AddText(pos + new Vector2(Theme.Px(10f), Theme.Px(8f)), Theme.U32(Theme.Text), "Gradient outline");

            // Shadow + highlight
            ImGui.SameLine(0, gap);
            var shadowPos = ImGui.GetCursorScreenPos() + new Vector2(0, Theme.Px(4f));
            ImGui.Dummy(size + new Vector2(0, Theme.Px(8f)));
            Widgets.Shadow(draw, shadowPos, shadowPos + size, rounding);
            draw.AddRectFilled(shadowPos, shadowPos + size, Theme.U32(Theme.Surface), rounding);
            draw.AddRect(shadowPos, shadowPos + size, Theme.U32(Theme.Border), rounding, ImDrawFlags.None, 1f);
            Widgets.TopHighlight(draw, shadowPos, shadowPos + size, rounding);
            draw.AddText(shadowPos + new Vector2(Theme.Px(10f), Theme.Px(8f)), Theme.U32(Theme.Text), "Shadow + highlight");

            // Focus ring
            ImGui.SameLine(0, gap);
            var ringPos = ImGui.GetCursorScreenPos() + new Vector2(Theme.Px(2f), Theme.Px(4f));
            ImGui.Dummy(size + new Vector2(0, Theme.Px(8f)));
            draw.AddRectFilled(ringPos, ringPos + size, Theme.U32(Theme.Surface), rounding);
            Widgets.FocusRing(ringPos, ringPos + size, rounding);
            draw.AddText(ringPos + new Vector2(Theme.Px(10f), Theme.Px(8f)), Theme.U32(Theme.Text), "Keyboard focus ring");

            ImGui.TextUnformatted("Gradient divider:");
            Widgets.GradientDivider();
        }
    }

    #endregion
}
#endif
