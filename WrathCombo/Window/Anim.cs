using System;
using System.Collections.Generic;
using WrathCombo.Services;

namespace WrathCombo.Window;

/// <summary>
///     Tiny immediate-mode animation helper: eases a 0..1 value toward a target
///     each frame, keyed by an ImGui ID. Used for hover, selected and focus
///     transitions so state changes ease instead of snapping.
/// </summary>
internal static class Anim
{
    private static readonly Dictionary<uint, float> Values = [];

    /// <summary>Default speed: about 95% of the way after ~170ms.</summary>
    public const float DefaultRate = 18f;

    /// <summary>
    ///     The user's "reduce motion" setting. When on, everything that eases
    ///     snaps straight to its target and decorative movement (hover lift,
    ///     page slide) is skipped. Colour and state changes still happen, just
    ///     instantly.
    /// </summary>
    public static bool Reduced => Service.Configuration?.ReduceMotion == true;

    /// <summary>How far a card should lift for a hover amount: none when motion is reduced.</summary>
    public static float Lift(float hoverT) => Reduced ? 0f : hoverT;

    /// <summary>
    ///     Moves the value for <paramref name="key"/> toward
    ///     <paramref name="target"/> and returns it. Frame-rate independent.
    ///     A key seen for the first time starts at the target, so something
    ///     already hovered or selected when it first appears doesn't animate in.
    /// </summary>
    public static float Ease(uint key, float target, float rate = DefaultRate)
    {
        if (Reduced || !Values.TryGetValue(key, out var value))
        {
            Values[key] = target;
            return target;
        }

        value += (target - value) * Step(rate);
        if (MathF.Abs(target - value) < 0.005f)
            value = target;

        Values[key] = value;
        return value;
    }

    /// <summary>What a per-item animation is for (so one item can have several).</summary>
    public const int Hover = 1, Selected = 2, Focus = 3;

    /// <summary>
    ///     Eases a flag for the item just submitted, keyed by its ImGui id and a
    ///     channel. Call it straight after the widget's <c>InvisibleButton</c> (or
    ///     whatever item it is), before anything else is submitted. Widgets used
    ///     to build a string for this key every frame; the item id is free.
    /// </summary>
    public static float ForItem(int channel, bool on, float rate = DefaultRate) =>
        Ease(unchecked(ImGuiP.GetItemID() * 31u + (uint)channel), on ? 1f : 0f, rate);

    /// <summary>The fraction of the remaining distance to cover this frame.</summary>
    public static float Step(float rate) =>
        Reduced ? 1f : 1f - MathF.Exp(-rate * Math.Min(ImGui.GetIO().DeltaTime, 0.1f));
}
