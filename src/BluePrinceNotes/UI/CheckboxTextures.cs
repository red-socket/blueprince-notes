using System;
using UnityEngine;

namespace BluePrinceNotes.UI;

/// <summary>
/// The check list box and its tick, as pen strokes. White, to be tinted; drawn at the exact size shown and kept until
/// the size changes. Both cover the same square, so the tick is drawn over the box.
/// </summary>
internal static class CheckboxTextures
{
    private static int _size;

    public static Texture2D Box { get; private set; }
    public static Texture2D Tick { get; private set; }

    // Strokes as x0, y0, x1, y1 in parts of the square, y up. The corners overshoot a little, as if drawn by hand.
    private static readonly float[] BoxStrokes =
    {
        0.07f, 0.11f, 0.77f, 0.09f,
        0.75f, 0.07f, 0.76f, 0.79f,
        0.79f, 0.77f, 0.08f, 0.76f,
        0.10f, 0.79f, 0.09f, 0.08f,
    };
    private static readonly float[] TickStrokes =
    {
        0.22f, 0.47f, 0.40f, 0.22f,
        0.40f, 0.22f, 0.92f, 0.94f,
    };

    public static void Prepare(int size)
    {
        if (size == _size && Box != null && Tick != null) return;
        if (Box != null) UnityEngine.Object.Destroy(Box);
        if (Tick != null) UnityEngine.Object.Destroy(Tick);
        Box = Make(size, BoxStrokes, 0.06f);
        Tick = Make(size, TickStrokes, 0.10f);
        _size = size;
    }

    private static Texture2D Make(int size, float[] strokes, float width)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.LoadRawTextureData(Draw(size, strokes, Math.Max(1.5f, width * size)));
        tex.Apply(false, true);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.hideFlags = HideFlags.HideAndDontSave;  // the game unloads unused assets; keep ours
        return tex;
    }

    private static byte[] Draw(int size, float[] strokes, float width)
    {
        var px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = float.MaxValue;
                for (int s = 0; s < strokes.Length; s += 4)
                    d = Math.Min(d, Distance(x + 0.5f, y + 0.5f,
                        strokes[s] * size, strokes[s + 1] * size, strokes[s + 2] * size, strokes[s + 3] * size));
                int o = (y * size + x) * 4;
                px[o] = px[o + 1] = px[o + 2] = 255;
                px[o + 3] = (byte)(255f * Math.Clamp(width / 2f - d + 0.5f, 0f, 1f));
            }
        return px;
    }

    private static float Distance(float x, float y, float x0, float y0, float x1, float y1)
    {
        float dx = x1 - x0, dy = y1 - y0;
        float t = Math.Clamp(((x - x0) * dx + (y - y0) * dy) / (dx * dx + dy * dy), 0f, 1f);
        float ex = x0 + t * dx - x, ey = y0 + t * dy - y;
        return MathF.Sqrt(ex * ex + ey * ey);
    }
}
