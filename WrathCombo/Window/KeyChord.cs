#region

using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Utility;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;

#endregion

namespace WrathCombo.Window;

/// <summary>
///     A keyboard shortcut: one key plus the modifiers held with it (Ctrl+K,
///     Alt+Shift+F2...). A <see cref="Key"/> of <see cref="VirtualKey.NO_KEY"/>
///     means no shortcut.
/// </summary>
/// <remarks>
///     Treat instances as immutable once stored in the configuration: assign a
///     new one rather than changing fields, so the change is saved.
/// </remarks>
[Serializable]
public sealed class KeyChord : IEquatable<KeyChord>
{
    public VirtualKey Key = VirtualKey.NO_KEY;
    public bool Ctrl;
    public bool Alt;
    public bool Shift;

    public KeyChord() { }

    public KeyChord(VirtualKey key, bool ctrl = false, bool alt = false, bool shift = false)
    {
        Key = key;
        Ctrl = ctrl;
        Alt = alt;
        Shift = shift;
    }

    public static KeyChord None => new();

    [JsonIgnore]
    public bool IsSet => Key != VirtualKey.NO_KEY;

    /// <summary>Whether Ctrl or Alt is part of the shortcut (Shift alone is just typing).</summary>
    [JsonIgnore]
    public bool HasCommandModifier => Ctrl || Alt;

    /// <summary>The ImGui equivalent of <see cref="Key"/>, or None if there isn't one.</summary>
    [JsonIgnore]
    public ImGuiKey ImGuiKey => IsSet ? ImGuiHelpers.VirtualKeyToImGuiKey(Key) : ImGuiKey.None;

    /// <summary>
    ///     Keys that can't be the main key of a shortcut: the modifiers
    ///     themselves, the mouse buttons, and Escape (which cancels recording).
    /// </summary>
    public static readonly HashSet<VirtualKey> Unbindable =
    [
        VirtualKey.NO_KEY,
        VirtualKey.LBUTTON, VirtualKey.RBUTTON, VirtualKey.MBUTTON,
        VirtualKey.XBUTTON1, VirtualKey.XBUTTON2, VirtualKey.CANCEL,
        VirtualKey.SHIFT, VirtualKey.LSHIFT, VirtualKey.RSHIFT,
        VirtualKey.CONTROL, VirtualKey.LCONTROL, VirtualKey.RCONTROL,
        VirtualKey.MENU, VirtualKey.LMENU, VirtualKey.RMENU,
        VirtualKey.LWIN, VirtualKey.RWIN,
        VirtualKey.ESCAPE,
    ];

    /// <summary>"Ctrl+Shift+K", or an empty string if unset.</summary>
    public override string ToString()
    {
        if (!IsSet)
            return string.Empty;

        var parts = new List<string>(4);
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        parts.Add(Key.GetFancyName());
        return string.Join("+", parts);
    }

    public bool Equals(KeyChord? other) =>
        other is not null &&
        Key == other.Key && Ctrl == other.Ctrl && Alt == other.Alt && Shift == other.Shift;

    public override bool Equals(object? obj) => Equals(obj as KeyChord);

    public override int GetHashCode() => HashCode.Combine(Key, Ctrl, Alt, Shift);
}
