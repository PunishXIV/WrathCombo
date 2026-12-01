using Dalamud.Interface.Utility.Raii;
using System;
using System.Numerics;

namespace WrathCombo.Window;

/// <summary>
///     An inset panel drawn around a job-option control (a slider, a priority
///     input): a darker, rounded well with a theme border. The panel is sized
///     to its content, and its background is drawn behind that content using a
///     draw-list channel split, so it can be painted once the size is known.
/// </summary>
/// <remarks>
///     Panels cannot be nested: a channel split can't be started inside
///     another one on the same draw list.
/// </remarks>
internal class InfoBox
{
    /// <summary>The border colour; the theme's border when not set.</summary>
    public Vector4? Color { get; set; }

    public Action ContentsAction { get; set; } = null!;
    public Func<bool> ContentsFunc { get; set; } = null!;
    public bool FuncRes { get; private set; }

    /// <summary>Shrink the panel to its content's width instead of filling the row.</summary>
    public bool HasMaxWidth { get; set; }

    public void Draw()
    {
        var draw = ImGui.GetWindowDrawList();
        var pad = Theme.Px(5f);
        var start = ImGui.GetCursorScreenPos();

        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);

        // Contents, inset by the padding
        ImGui.SetCursorScreenPos(start + new Vector2(pad));
        ImGui.PushTextWrapPos(0f);
        using (ImRaii.Group())
        {
            ImGui.PushID(" ");
            if (ContentsAction is not null)
                ContentsAction();
            else if (ContentsFunc is not null)
                FuncRes = ContentsFunc();
            ImGui.PopID();
        }
        ImGui.PopTextWrapPos();

        // The panel takes the contents' height, and the row's width (or the
        // contents' width when asked to shrink)
        var contentMin = ImGui.GetItemRectMin();
        var contentMax = ImGui.GetItemRectMax();
        var size = new Vector2(
            ImGui.GetContentRegionAvail().X,
            contentMax.Y - contentMin.Y + pad * 2f);

        if (HasMaxWidth)
        {
            var wanted = contentMax.X - contentMin.X + pad * 3f;
            if (wanted < ImGui.GetWindowSize().X - Theme.Px(60f))
                size.X = wanted;
        }

        // Background and border go behind the contents
        draw.ChannelsSetCurrent(0);
        var rounding = Theme.Px(Theme.Radius.Sm);
        draw.AddRectFilled(start, start + size, Theme.U32(Theme.Bg), rounding);
        draw.AddRect(start, start + size, Theme.U32(Color ?? Theme.Border),
            rounding, ImDrawFlags.None, 1f);
        draw.ChannelsMerge();
    }
}
