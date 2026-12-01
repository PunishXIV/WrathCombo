using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;

namespace WrathCombo.Window;

public static class WarningMarkerComponent
{
    public static void WarningMarker(string warningText) =>
        Widgets.HelpMarker(
            warningText,
            FontAwesomeIcon.ExclamationTriangle,
            Theme.Warning with { W = Theme.Warning.W * 0.85f });
}