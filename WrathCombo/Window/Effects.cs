#region

using System;
using System.Collections.Generic;
using System.Numerics;

#endregion

namespace WrathCombo.Window;

/// <summary>
///     Little celebratory effects drawn over the config window: a burst of
///     confetti in the accent's colours. Nothing is drawn with Reduce Motion
///     on. Call <see cref="Draw" /> every frame.
/// </summary>
internal static class Effects
{
    private struct Bit
    {
        public Vector2 Pos, Vel, Size;
        public float Rot, Spin, Age, Life;
        public Vector4 Colour;
    }

    private static readonly List<Bit> Bits = [];
    private static readonly Random Rng = new();

    /// <summary>A burst of confetti from <paramref name="origin" /> (screen position).</summary>
    public static void Confetti(Vector2 origin, int count = 80)
    {
        if (Anim.Reduced)
            return;

        Vector4[] colours = [Theme.AccentFrom, Theme.Accent, Theme.AccentTo, Theme.AccentHover, Theme.Text];
        for (var i = 0; i < count; i++)
        {
            // Mostly upwards, fanned out either side
            var angle = -MathF.PI / 2f + (float)(Rng.NextDouble() - 0.5) * 2.2f;
            var speed = Theme.Px(260f + (float)Rng.NextDouble() * 420f);
            Bits.Add(new Bit
            {
                Pos = origin,
                Vel = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * speed,
                Size = new Vector2(Theme.Px(4f + (float)Rng.NextDouble() * 4f),
                    Theme.Px(2.5f + (float)Rng.NextDouble() * 2.5f)),
                Rot = (float)(Rng.NextDouble() * MathF.Tau),
                Spin = (float)(Rng.NextDouble() - 0.5) * 16f,
                Life = 1.1f + (float)Rng.NextDouble() * 0.7f,
                Colour = colours[Rng.Next(colours.Length)],
            });
        }
    }

    /// <summary>Moves and draws the effects, kept within the window's rectangle.</summary>
    public static void Draw(Vector2 windowMin, Vector2 windowMax)
    {
        if (Bits.Count == 0)
            return;
        if (Anim.Reduced)
        {
            Bits.Clear();
            return;
        }

        var dt = Math.Min(ImGui.GetIO().DeltaTime, 0.05f);
        var gravity = Theme.Px(900f);
        var draw = ImGui.GetForegroundDrawList();
        draw.PushClipRect(windowMin, windowMax, false);

        for (var i = Bits.Count - 1; i >= 0; i--)
        {
            var b = Bits[i];
            b.Age += dt;
            if (b.Age >= b.Life)
            {
                Bits.RemoveAt(i);
                continue;
            }

            b.Vel.Y += gravity * dt;
            b.Vel *= MathF.Pow(0.35f, dt);   // air drag, so it flutters down
            b.Pos += b.Vel * dt;
            b.Rot += b.Spin * dt;
            Bits[i] = b;

            // Fades out over the last third of its life; the flip in spin
            // (cos of the rotation) makes the paper look like it's turning
            var alpha = Math.Clamp((b.Life - b.Age) / (b.Life / 3f), 0f, 1f);
            var half = new Vector2(b.Size.X, b.Size.Y * MathF.Abs(MathF.Cos(b.Rot * 0.7f))) / 2f;
            var (sin, cos) = MathF.SinCos(b.Rot);
            Vector2 Corner(float x, float y) => b.Pos + new Vector2(x * cos - y * sin, x * sin + y * cos);
            draw.AddQuadFilled(
                Corner(-half.X, -half.Y), Corner(half.X, -half.Y),
                Corner(half.X, half.Y), Corner(-half.X, half.Y),
                Theme.U32(b.Colour with { W = b.Colour.W * alpha }));
        }

        draw.PopClipRect();
    }
}
