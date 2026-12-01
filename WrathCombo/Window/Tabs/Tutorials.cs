#region

using System;
using System.Linq;
using System.Numerics;
using WrathCombo.Resources.Localization.UI.MainWindow;

#endregion

namespace WrathCombo.Window.Tabs;

/// <summary>
///     The Tutorials tab: one card per tutorial in <see cref="Tutorial.All"/>.
///     Clicking a card starts that tutorial.
/// </summary>
internal static class Tutorials
{
    internal static void Draw()
    {
        Widgets.MutedText(MainWindowUI.Tutorials_Intro);
        ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Sm)));

        var cardSize = Widgets.IconCardGrid(
            Tutorial.All.Select(t => (t.Title, t.Description)), out var columns, out var gap);

        for (var i = 0; i < Tutorial.All.Count; i++)
        {
            var tutorial = Tutorial.All[i];
            if (i % columns != 0)
                ImGui.SameLine(0, gap);

            var badge = Tutorial.IsFinished(tutorial) ? Widgets.IconCardBadge.Done
                : Tutorial.IsNew(tutorial) ? Widgets.IconCardBadge.New
                : Widgets.IconCardBadge.None;

            var clicked = Widgets.IconCard($"tutorial{tutorial.Id}", tutorial.Icon,
                tutorial.Title, tutorial.Description, cardSize,
                badge, MainWindowUI.Tutorials_New, Tutorial.BadgePop(tutorial));
            Tutorial.TutorialCardDrawn(tutorial, ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            if (clicked)
                Tutorial.Start(tutorial);
        }
    }
}
