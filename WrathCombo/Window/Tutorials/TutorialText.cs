#region

using ECommons.DalamudServices;
using Lumina.Excel.Sheets;
using System.Text.RegularExpressions;

#endregion

namespace WrathCombo.Window;

/// <summary>
///     Helpers for <see cref="TutorialStrings" />: turning a UI label into the
///     name a tutorial quotes, and names the game itself provides.
/// </summary>
internal static partial class TutorialText
{
    /// <summary>Pyretic (a "don't act" debuff), for the pausing step's example.</summary>
    internal const ushort Pyretic = 639;

    /// <summary>Acceleration Bomb, the pausing step's other example.</summary>
    internal const ushort AccelerationBomb = 1072;

    /// <summary>
    ///     The game's own name for its Actions &amp; Traits window, as the main
    ///     menu shows it (in the client's language).
    /// </summary>
    internal static string ActionsAndTraitsWindow =>
        Svc.Data.GetExcelSheet<MainCommand>(Text.LangFromCulture)
            .GetRowOrDefault(3)?.Name.ToString() ?? "Actions & Traits";

    /// <summary>
    ///     A UI label as a tutorial quotes it: without an ImGui ID
    ///     (<c>###id</c>), a leading job tag (<c>[SGE] </c>) or a trailing unit
    ///     in brackets (<c>(seconds)</c>, <c>（秒）</c>).
    /// </summary>
    internal static string L(string label)
    {
        var id = label.IndexOf("###", System.StringComparison.Ordinal);
        if (id >= 0)
            label = label[..id];
        label = LeadingTag().Replace(label, "");
        label = TrailingBrackets().Replace(label, "");
        return label.Trim();
    }

    [GeneratedRegex(@"^\[[^\]]*\]\s*")]
    private static partial Regex LeadingTag();

    [GeneratedRegex(@"\s*[（(][^（）()]*[）)]\s*$")]
    private static partial Regex TrailingBrackets();
}
