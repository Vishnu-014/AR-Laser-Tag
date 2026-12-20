using System;
using System.Collections.Generic;
using UnityEngine;

// Draws the player's sci-fi laser blaster into a texture at start-up
// (angled gunmetal body, twin rails, glowing energy cell and emitter).
// It is an original cartoon design, deliberately not a real weapon shape.
// The picture points straight up; the emitter tip is at (0.5, TipV) of the sprite.
public static class BlasterArt
{
    public const int W = 400, H = 560;
    public const float TipV = 548f / 560f;

    static Sprite cached;

    static readonly Color Dark = new Color(0.06f, 0.08f, 0.12f, 1f);
    static readonly Color Steel = new Color(0.17f, 0.21f, 0.30f, 1f);
    static readonly Color SteelLight = new Color(0.36f, 0.43f, 0.56f, 1f);
    static readonly Color Teal = new Color(0.1f, 0.95f, 0.85f, 1f);
    static readonly Color Pink = new Color(1f, 0.25f, 0.6f, 1f);

    static Color[] px;
    static float[] glowTeal, glowPink;

    public static Sprite Create()
    {
        if (cached != null) return cached;

        px = new Color[W * H];
        glowTeal = new float[W * H];
        glowPink = new float[W * H];

        // --- body, back to front: one sleek tapered silhouette ---
        Poly(new[] { P(95, 0), P(305, 0), P(340, 150), P(318, 262), P(248, 430), P(242, 500), P(200, 552), P(158, 500), P(152, 430), P(82, 262), P(60, 150) },
             (x, y) => Shade(Dark, SteelLight, y / 520f, x));
        // lighter spine down the middle
        Poly(new[] { P(150, 30), P(250, 30), P(266, 250), P(234, 470), P(166, 470), P(134, 250) },
             (x, y) => Shade(Steel, SteelLight, (y - 30f) / 440f, x));
        // darker side panels
        Poly(new[] { P(60, 150), P(95, 0), P(140, 0), P(134, 150), P(130, 250), P(82, 262) }, (x, y) => Shade(Dark, Steel, y / 260f, x));
        Poly(new[] { P(340, 150), P(305, 0), P(260, 0), P(266, 150), P(270, 250), P(318, 262) }, (x, y) => Shade(Dark, Steel, y / 260f, x));

        // emitter head
        Poly(new[] { P(170, 468), P(230, 468), P(242, 506), P(200, 552), P(158, 506) }, (x, y) => Shade(SteelLight, Steel, (y - 468f) / 84f, x));

        // dark ring around the energy cell
        Poly(Octagon(200, 170, 54), (x, y) => Dark);

        // --- glowing parts (these also get a soft halo) ---
        EmitLine(P(84, 262), P(154, 428), 6f, Teal, glowTeal);
        EmitLine(P(316, 262), P(246, 428), 6f, Teal, glowTeal);
        for (int k = 0; k < 3; k++)
        {
            float y = 300f + 50f * k;
            Emit(new[] { P(168, y), P(200, y + 22), P(232, y), P(232, y + 8), P(200, y + 30), P(168, y + 8) }, (x, yy) => Teal, glowTeal);
        }
        Emit(Octagon(200, 170, 40), (x, y) =>
        {
            float d = Mathf.Clamp01(Mathf.Sqrt((x - 200f) * (x - 200f) + (y - 170f) * (y - 170f)) / 40f);
            return Color.Lerp(new Color(0.6f, 1f, 0.97f, 1f), Teal, Mathf.Clamp01(d * 1.3f));
        }, glowTeal);
        Emit(new[] { P(86, 118), P(104, 108), P(112, 190), P(94, 200) }, (x, y) => Teal, glowTeal);
        Emit(new[] { P(314, 118), P(296, 108), P(288, 190), P(306, 200) }, (x, y) => Teal, glowTeal);
        Emit(new[] { P(150, 30), P(250, 30), P(250, 38), P(150, 38) }, (x, y) => Pink, glowPink);
        Emit(Octagon(200, 506, 17), (x, y) => Color.Lerp(new Color(1f, 0.7f, 0.85f, 1f), Pink,
            Mathf.Clamp01(Mathf.Sqrt((x - 200f) * (x - 200f) + (y - 506f) * (y - 506f)) / 17f)), glowPink);

        // --- edge highlights ---
        Color hi = new Color(0.6f, 0.69f, 0.82f, 0.95f);
        Line(P(60, 150), P(95, 0), 3f, hi);
        Line(P(60, 150), P(82, 262), 3f, hi);
        Line(P(82, 262), P(152, 430), 3f, hi);
        Line(P(152, 430), P(158, 500), 3f, hi);
        Line(P(158, 500), P(200, 552), 3f, hi);

        // --- halos: blur the glow layers and add them on top ---
        Blur(glowTeal, 9); Blur(glowTeal, 9);
        Blur(glowPink, 9); Blur(glowPink, 9);
        for (int i = 0; i < px.Length; i++)
        {
            float gt = Mathf.Clamp01(glowTeal[i] * 1.6f), gp = Mathf.Clamp01(glowPink[i] * 1.6f);
            if (gt <= 0.002f && gp <= 0.002f) continue;
            Color c = px[i];
            c.r = Mathf.Clamp01(c.r + Teal.r * gt + Pink.r * gp);
            c.g = Mathf.Clamp01(c.g + Teal.g * gt + Pink.g * gp);
            c.b = Mathf.Clamp01(c.b + Teal.b * gt + Pink.b * gp);
            c.a = Mathf.Max(c.a, Mathf.Clamp01(Mathf.Max(gt, gp) * 0.9f));
            px[i] = c;
        }

        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        tex.SetPixels(px);
        tex.Apply();
        cached = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0f), 100f);
        px = null; glowTeal = null; glowPink = null;
        return cached;
    }

    // ---------- tiny rasteriser ----------

    static Vector2 P(float x, float y) { return new Vector2(x, y); }

    static Color Mix(Color a, Color b, float t) { return Color.Lerp(a, b, Mathf.Clamp01(t)); }

    // vertical gradient, darker toward the left/right edges
    static Color Shade(Color a, Color b, float t, float x)
    {
        Color c = Color.Lerp(a, b, Mathf.Clamp01(t));
        float edge = 1f - 0.28f * Mathf.Clamp01(Mathf.Abs(x - 200f) / 140f);
        return new Color(c.r * edge, c.g * edge, c.b * edge, 1f);
    }

    static Vector2[] Octagon(float cx, float cy, float r)
    {
        var pts = new Vector2[8];
        for (int i = 0; i < 8; i++)
        {
            float a = (i + 0.5f) * Mathf.PI / 4f;
            pts[i] = new Vector2(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r);
        }
        return pts;
    }

    static void Poly(Vector2[] pts, Func<float, float, Color> shade)
    {
        Fill(pts, shade, null);
    }

    static void Emit(Vector2[] pts, Func<float, float, Color> shade, float[] glow)
    {
        Fill(pts, shade, glow);
    }

    static void EmitLine(Vector2 a, Vector2 b, float width, Color c, float[] glow)
    {
        Vector2 d = (b - a).normalized;
        Vector2 n = new Vector2(-d.y, d.x) * (width * 0.5f);
        Fill(new[] { a + n, b + n, b - n, a - n }, (x, y) => c, glow);
    }

    static void Line(Vector2 a, Vector2 b, float width, Color c)
    {
        Vector2 d = (b - a).normalized;
        Vector2 n = new Vector2(-d.y, d.x) * (width * 0.5f);
        Fill(new[] { a + n, b + n, b - n, a - n }, (x, y) => c, null);
    }

    // 3x3 anti-aliased polygon fill (even-odd).
    static void Fill(Vector2[] pts, Func<float, float, Color> shade, float[] glow)
    {
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        foreach (Vector2 p in pts)
        {
            minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
            minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
        }
        int x0 = Mathf.Max(0, Mathf.FloorToInt(minX)), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(maxX));
        int y0 = Mathf.Max(0, Mathf.FloorToInt(minY)), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(maxY));

        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int hits = 0;
                for (int sy = 0; sy < 3; sy++)
                    for (int sx = 0; sx < 3; sx++)
                        if (Inside(pts, x + (sx + 0.5f) / 3f, y + (sy + 0.5f) / 3f)) hits++;
                if (hits == 0) continue;

                float cov = hits / 9f;
                Color src = shade(x + 0.5f, y + 0.5f);
                float a = cov * src.a;
                int i = y * W + x;
                Color dst = px[i];
                float outA = a + dst.a * (1f - a);
                if (outA > 0f)
                {
                    px[i] = new Color(
                        (src.r * a + dst.r * dst.a * (1f - a)) / outA,
                        (src.g * a + dst.g * dst.a * (1f - a)) / outA,
                        (src.b * a + dst.b * dst.a * (1f - a)) / outA,
                        outA);
                }
                if (glow != null) glow[i] = Mathf.Max(glow[i], cov);
            }
    }

    static bool Inside(Vector2[] pts, float x, float y)
    {
        bool inside = false;
        for (int i = 0, j = pts.Length - 1; i < pts.Length; j = i++)
        {
            if ((pts[i].y > y) != (pts[j].y > y) &&
                x < (pts[j].x - pts[i].x) * (y - pts[i].y) / (pts[j].y - pts[i].y) + pts[i].x)
                inside = !inside;
        }
        return inside;
    }

    // box blur, horizontal then vertical
    static void Blur(float[] a, int radius)
    {
        var tmp = new float[a.Length];
        float inv = 1f / (radius * 2 + 1);
        for (int y = 0; y < H; y++)
        {
            float sum = 0f;
            for (int x = -radius; x <= radius; x++) sum += a[y * W + Mathf.Clamp(x, 0, W - 1)];
            for (int x = 0; x < W; x++)
            {
                tmp[y * W + x] = sum * inv;
                sum += a[y * W + Mathf.Min(W - 1, x + radius + 1)] - a[y * W + Mathf.Max(0, x - radius)];
            }
        }
        for (int x = 0; x < W; x++)
        {
            float sum = 0f;
            for (int y = -radius; y <= radius; y++) sum += tmp[Mathf.Clamp(y, 0, H - 1) * W + x];
            for (int y = 0; y < H; y++)
            {
                a[y * W + x] = sum * inv;
                sum += tmp[Mathf.Min(H - 1, y + radius + 1) * W + x] - tmp[Mathf.Max(0, y - radius) * W + x];
            }
        }
    }
}
