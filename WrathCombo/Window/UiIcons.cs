using Dalamud.Interface.Textures;
using ECommons.DalamudServices;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace WrathCombo.Window;

/// <summary>
///     The icons used by the window's navigation. Each value maps to a PNG named
///     after it (lower-cased) in <c>Resources/Icons/&lt;size&gt;/</c>.
/// </summary>
internal enum UiIcon
{
    PvE,
    PvP,
    AutoRotation,
    CustomActions,
    Settings,
    Tutorials,
    About,
    Debug,

    /// <summary>Double chevron pointing left (collapse the sidebar).</summary>
    CollapseLeft,

    /// <summary>Double chevron pointing right (expand the sidebar).</summary>
    CollapseRight,

    /// <summary>A grid of tiles: the debug-only UI gallery.</summary>
    Gallery,
}

/// <summary>
///     Draws the navigation icons from their PNG files. The files are white on a
///     transparent background and are tinted at draw time, so hover and
///     selected states just take a theme color.
/// </summary>
internal static class UiIcons
{
    /// <summary>The exported sizes in <c>Resources/Icons/&lt;size&gt;</c>, ascending.</summary>
    private static readonly int[] TextureSizes = [24, 32, 48, 64];

    /// <summary>
    ///     The PNGs are exported with the icon filling this fraction of the
    ///     canvas (the rest is margin so strokes aren't clipped), so the image
    ///     is drawn larger than the requested box to give the icon that size.
    /// </summary>
    private const float TextureFill = 0.84f;

    private static readonly Dictionary<(UiIcon, int), ISharedImmediateTexture?> Textures = [];

    private static ISharedImmediateTexture? GetTexture(UiIcon icon, int size)
    {
        if (Textures.TryGetValue((icon, size), out var cached))
            return cached;

        ISharedImmediateTexture? texture = null;
        try
        {
            var path = Path.Combine(
                Svc.PluginInterface.AssemblyLocation.DirectoryName!,
                "Resources", "Icons", size.ToString(),
                icon.ToString().ToLowerInvariant() + ".png");
            if (File.Exists(path))
                texture = Svc.Texture.GetFromFile(path);
            else
                Svc.Log.Warning($"Missing UI icon file: {path}");
        }
        catch (Exception e)
        {
            Svc.Log.Warning($"Could not load UI icon {icon}: {e.Message}");
        }

        Textures[(icon, size)] = texture;
        return texture;
    }

    /// <summary>
    ///     Draws an icon centred on <paramref name="center"/> (screen space),
    ///     filling a square of <paramref name="size"/> pixels, tinted with
    ///     <paramref name="color"/>.
    /// </summary>
    /// <remarks>
    ///     Picks the smallest exported size that is at least as big as the
    ///     target, so the GPU only ever scales down by a little (there are no
    ///     mipmaps, and a big downscale makes thin strokes shimmer), and snaps
    ///     the image to whole pixels so it isn't blurred. Nothing is drawn until
    ///     the texture has finished loading.
    /// </remarks>
    public static void Draw(UiIcon icon, Vector2 center, float size, Vector4 color)
    {
        var box = MathF.Max(1f, MathF.Round(size / TextureFill));
        var textureSize = TextureSizes.FirstOrDefault(s => s >= box, TextureSizes[^1]);

        if (GetTexture(icon, textureSize) is not { } texture ||
            !texture.TryGetWrap(out var wrap, out _))
            return;

        var min = new Vector2(
            MathF.Round(center.X - box / 2f),
            MathF.Round(center.Y - box / 2f));
        ImGui.GetWindowDrawList().AddImage(
            wrap.Handle, min, min + new Vector2(box),
            Vector2.Zero, Vector2.One, Theme.U32(color));
    }
}
