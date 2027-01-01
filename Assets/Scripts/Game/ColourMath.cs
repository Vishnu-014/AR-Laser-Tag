using System;
using UnityEngine;

// Colour helpers for matching clothes. Colours are compared in CIELAB, where
// "how different two colours look to a person" is roughly a straight distance.
// Only numbers are kept (never a photo).
public static class ColourMath
{
    public static Vector3 RgbToLab(float r, float g, float b)
    {
        float R = Lin(r), G = Lin(g), B = Lin(b);
        float x = (0.4124564f * R + 0.3575761f * G + 0.1804375f * B) / 0.95047f;
        float y = (0.2126729f * R + 0.7151522f * G + 0.0721750f * B);
        float z = (0.0193339f * R + 0.1191920f * G + 0.9503041f * B) / 1.08883f;
        float fx = F(x), fy = F(y), fz = F(z);
        return new Vector3(116f * fy - 16f, 500f * (fx - fy), 200f * (fy - fz));
    }

    // For showing a stored colour as a swatch in the lobby.
    public static Color LabToRgb(float l, float a, float b)
    {
        float fy = (l + 16f) / 116f, fx = fy + a / 500f, fz = fy - b / 200f;
        float x = 0.95047f * Finv(fx), y = Finv(fy), z = 1.08883f * Finv(fz);
        float r = 3.2404542f * x - 1.5371385f * y - 0.4985314f * z;
        float g = -0.9692660f * x + 1.8760108f * y + 0.0415560f * z;
        float bl = 0.0556434f * x - 0.2040259f * y + 1.0572252f * z;
        return new Color(Gam(r), Gam(g), Gam(bl), 1f);
    }

    static float Finv(float t)
    {
        float t3 = t * t * t;
        return t3 > 0.008856f ? t3 : (t - 16f / 116f) / 7.787f;
    }

    static float Gam(float c)
    {
        c = Mathf.Clamp01(c);
        return c <= 0.0031308f ? 12.92f * c : 1.055f * Mathf.Pow(c, 1f / 2.4f) - 0.055f;
    }

    static float Lin(float c)
    {
        return c <= 0.04045f ? c / 12.92f : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f);
    }

    static float F(float t)
    {
        return t > 0.008856f ? Mathf.Pow(t, 1f / 3f) : 7.787f * t + 16f / 116f;
    }

    // Lightness counts half as much as colour, because the same shirt looks
    // brighter or darker in sun and shade.
    public static float Distance(Vector3 a, Vector3 b)
    {
        float dl = 0.5f * (a.x - b.x), da = a.y - b.y, db = a.z - b.z;
        return Mathf.Sqrt(dl * dl + da * da + db * db);
    }

    // Signature = shirt Lab (3 numbers) + trousers Lab (3 numbers).
    public static float SigDistance(float[] a, float[] b)
    {
        float d1 = Distance(new Vector3(a[0], a[1], a[2]), new Vector3(b[0], b[1], b[2]));
        float d2 = Distance(new Vector3(a[3], a[4], a[5]), new Vector3(b[3], b[4], b[5]));
        return d1 + d2;
    }

    // Median colour of a grid of pixels inside a rectangle of the CHW image.
    // rect is in 0..1 image coordinates (origin top-left). Returns false if the
    // rectangle is empty.
    public static bool MedianLab(float[] chw, int size, Rect rect, out Vector3 lab)
    {
        return MedianLab(chw, size, rect, Vector3.one, out lab);
    }

    // "Grey world" white balance: scale red, green and blue so the whole
    // picture averages out to grey. This cancels most of a yellow room light or
    // a blue shade, which differs from phone to phone and place to place.
    // strength 0 = off, 1 = full. Gains are limited so a scene that really is
    // mostly green (a field) is not pushed too far.
    public static Vector3 FrameGains(float[] chw, int size, float strength)
    {
        if (chw == null || strength <= 0f) return Vector3.one;
        const int grid = 24;
        int plane = size * size;
        double r = 0, g = 0, b = 0;
        for (int gy = 0; gy < grid; gy++)
        {
            int y = Mathf.Clamp((int)((gy + 0.5f) * size / grid), 0, size - 1);
            for (int gx = 0; gx < grid; gx++)
            {
                int x = Mathf.Clamp((int)((gx + 0.5f) * size / grid), 0, size - 1);
                int i = y * size + x;
                r += chw[i]; g += chw[plane + i]; b += chw[2 * plane + i];
            }
        }
        float n = grid * grid;
        float mr = Mathf.Max(0.02f, (float)(r / n)), mg = Mathf.Max(0.02f, (float)(g / n)), mb = Mathf.Max(0.02f, (float)(b / n));
        float grey = (mr + mg + mb) / 3f;
        Vector3 gain = new Vector3(grey / mr, grey / mg, grey / mb);
        gain.x = Mathf.Clamp(Mathf.Lerp(1f, gain.x, strength), 0.75f, 1.33f);
        gain.y = Mathf.Clamp(Mathf.Lerp(1f, gain.y, strength), 0.75f, 1.33f);
        gain.z = Mathf.Clamp(Mathf.Lerp(1f, gain.z, strength), 0.75f, 1.33f);
        return gain;
    }

    // Median colour of n ready-made RGB samples (0..1), with white-balance gains.
    // Sorts the first n entries of the three arrays.
    public static Vector3 MedianLabOfSamples(float[] rs, float[] gs, float[] bs, int n, Vector3 gain)
    {
        Array.Sort(rs, 0, n); Array.Sort(gs, 0, n); Array.Sort(bs, 0, n);
        return RgbToLab(Mathf.Clamp01(rs[n / 2] * gain.x), Mathf.Clamp01(gs[n / 2] * gain.y), Mathf.Clamp01(bs[n / 2] * gain.z));
    }

    public static bool MedianLab(float[] chw, int size, Rect rect, Vector3 gain, out Vector3 lab)
    {
        lab = Vector3.zero;
        int x0 = Mathf.Clamp(Mathf.RoundToInt(rect.xMin * size), 0, size - 1);
        int x1 = Mathf.Clamp(Mathf.RoundToInt(rect.xMax * size), 0, size - 1);
        int y0 = Mathf.Clamp(Mathf.RoundToInt(rect.yMin * size), 0, size - 1);
        int y1 = Mathf.Clamp(Mathf.RoundToInt(rect.yMax * size), 0, size - 1);
        if (x1 <= x0 || y1 <= y0) return false;

        const int grid = 8;
        int plane = size * size;
        var rs = new float[grid * grid];
        var gs = new float[grid * grid];
        var bs = new float[grid * grid];
        int n = 0;
        for (int gy = 0; gy < grid; gy++)
        {
            int y = y0 + (y1 - y0) * gy / (grid - 1);
            for (int gx = 0; gx < grid; gx++)
            {
                int x = x0 + (x1 - x0) * gx / (grid - 1);
                int i = y * size + x;
                rs[n] = chw[i]; gs[n] = chw[plane + i]; bs[n] = chw[2 * plane + i];
                n++;
            }
        }
        Array.Sort(rs); Array.Sort(gs); Array.Sort(bs);
        lab = RgbToLab(Mathf.Clamp01(rs[n / 2] * gain.x), Mathf.Clamp01(gs[n / 2] * gain.y), Mathf.Clamp01(bs[n / 2] * gain.z));
        return true;
    }
}
