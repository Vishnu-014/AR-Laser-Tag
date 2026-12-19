using System;

/// <summary>
/// Engine-independent geometry for turning an AR camera CPU image into the
/// picture the player actually sees, and for mapping detector output back to
/// the screen.
///
/// Why this exists: ARCore delivers CPU images in SENSOR orientation (landscape,
/// e.g. 640x480), not display orientation, and the AR background is then
/// centre-cropped to fill the screen. Feeding the raw image to the detector
/// means people appear sideways, and treating its normalized boxes as screen
/// coordinates ignores both the rotation and the crop. That is what made
/// multi-person boxes land in the wrong place.
///
/// Conventions used throughout:
///  - "Source" image: rows top-first, x right / y down, RGB24 (3 bytes/pixel).
///  - "Display" image: the source rotated clockwise by <c>rotationDegrees</c>
///    (0, 90, 180 or 270) so that it is upright for the current screen
///    orientation. Normalized coordinates (0..1) have their origin top-left.
///  - "Visible region": the part of the display image that is on screen after
///    the AR background is scaled to fill and centre-cropped, expressed in
///    display-image normalized coordinates.
///  - "Viewport" coordinates: normalized, origin top-left, 0..1 across the
///    camera's pixel rect (what IMGUI and gameplay code want).
/// </summary>
public static class DisplayFrameMapper
{
    /// <summary>
    /// Clockwise rotation (degrees) that makes a sensor-orientation image
    /// upright for the given screen orientation. Assumes the usual Android
    /// rear camera whose sensor is mounted so the raw image is upright in
    /// Unity's LandscapeLeft. Pass <paramref name="sensorIs270"/> for the rare
    /// device that is mounted the other way round.
    /// </summary>
    public static int GetRotationDegrees(bool portrait, bool upsideDownOrRight, bool sensorIs270)
    {
        // portrait=false,upsideDownOrRight=false -> LandscapeLeft  -> 0
        // portrait=true, upsideDownOrRight=false -> Portrait       -> 90
        // portrait=false,upsideDownOrRight=true  -> LandscapeRight -> 180
        // portrait=true, upsideDownOrRight=true  -> PortraitUpsideDown -> 270
        int degrees = portrait
            ? (upsideDownOrRight ? 270 : 90)
            : (upsideDownOrRight ? 180 : 0);

        if (sensorIs270)
            degrees = (degrees + 180) % 360;

        return degrees;
    }

    public static bool IsQuarterTurn(int rotationDegrees)
    {
        return rotationDegrees == 90 || rotationDegrees == 270;
    }

    /// <summary>
    /// Size of the display image for a source of the given size.
    /// </summary>
    public static void GetDisplaySize(int srcWidth, int srcHeight, int rotationDegrees,
        out int displayWidth, out int displayHeight)
    {
        bool quarter = IsQuarterTurn(rotationDegrees);
        displayWidth = quarter ? srcHeight : srcWidth;
        displayHeight = quarter ? srcWidth : srcHeight;
    }

    /// <summary>
    /// Fraction of the display image that is visible on a screen/viewport with
    /// the given aspect ratio (width / height), assuming scale-to-fill with a
    /// centred crop, which is how the AR camera background is drawn.
    /// </summary>
    public static void ComputeVisibleRegion(int displayWidth, int displayHeight, float viewAspect,
        out float x, out float y, out float width, out float height)
    {
        float imageAspect = displayWidth / (float)displayHeight;

        if (viewAspect <= 0f || float.IsNaN(viewAspect) || float.IsInfinity(viewAspect))
            viewAspect = imageAspect;

        if (viewAspect < imageAspect)
        {
            // Screen is narrower than the image: full height, crop the sides.
            width = viewAspect / imageAspect;
            height = 1f;
        }
        else
        {
            // Screen is wider than the image: full width, crop top/bottom.
            width = 1f;
            height = imageAspect / viewAspect;
        }

        x = (1f - width) * 0.5f;
        y = (1f - height) * 0.5f;
    }

    /// <summary>
    /// Rotates the whole source image into display orientation and resamples it
    /// (nearest neighbour) to a square outSize x outSize planar CHW float
    /// buffer, RGB, values 0..1. The square resample is a plain stretch, which
    /// is what the detector was trained with, so normalized coordinates are
    /// preserved. dst must hold at least 3 * outSize * outSize floats;
    /// columnScratch must hold at least outSize ints.
    /// </summary>
    public static void RotateToChw(byte[] src, int srcWidth, int srcHeight, int rotationDegrees,
        int outSize, float[] dst, int[] columnScratch)
    {
        if (src == null) throw new ArgumentNullException(nameof(src));
        if (dst == null) throw new ArgumentNullException(nameof(dst));
        if (columnScratch == null) throw new ArgumentNullException(nameof(columnScratch));
        if (srcWidth <= 0 || srcHeight <= 0) throw new ArgumentOutOfRangeException(nameof(srcWidth));
        if (src.Length < srcWidth * srcHeight * 3) throw new ArgumentException("Source buffer too small.", nameof(src));
        if (dst.Length < 3 * outSize * outSize) throw new ArgumentException("Destination buffer too small.", nameof(dst));
        if (columnScratch.Length < outSize) throw new ArgumentException("Scratch buffer too small.", nameof(columnScratch));

        GetDisplaySize(srcWidth, srcHeight, rotationDegrees, out int displayWidth, out int displayHeight);

        // The source byte index of display pixel (xd, yd) is linear:
        //   index = baseOffset + xd * dx + yd * dy
        // for each of the four clockwise rotations.
        int baseOffset;
        int dx;
        int dy;
        switch (rotationDegrees)
        {
            case 0:
                baseOffset = 0;
                dx = 3;
                dy = 3 * srcWidth;
                break;
            case 90:
                // display(xd, yd) = source(x: yd, y: srcHeight - 1 - xd)
                baseOffset = (srcHeight - 1) * srcWidth * 3;
                dx = -3 * srcWidth;
                dy = 3;
                break;
            case 180:
                // display(xd, yd) = source(x: srcWidth - 1 - xd, y: srcHeight - 1 - yd)
                baseOffset = (srcWidth * srcHeight - 1) * 3;
                dx = -3;
                dy = -3 * srcWidth;
                break;
            case 270:
                // display(xd, yd) = source(x: srcWidth - 1 - yd, y: xd)
                baseOffset = (srcWidth - 1) * 3;
                dx = 3 * srcWidth;
                dy = -3;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(rotationDegrees), "Must be 0, 90, 180 or 270.");
        }

        for (int ox = 0; ox < outSize; ox++)
        {
            int xd = Math.Min(displayWidth - 1, (int)((ox + 0.5f) * displayWidth / outSize));
            columnScratch[ox] = xd * dx;
        }

        const float inv = 1f / 255f;
        int plane = outSize * outSize;

        for (int oy = 0; oy < outSize; oy++)
        {
            int yd = Math.Min(displayHeight - 1, (int)((oy + 0.5f) * displayHeight / outSize));
            int rowBase = baseOffset + yd * dy;
            int outRow = oy * outSize;

            for (int ox = 0; ox < outSize; ox++)
            {
                int index = rowBase + columnScratch[ox];
                int o = outRow + ox;
                dst[o] = src[index] * inv;
                dst[plane + o] = src[index + 1] * inv;
                dst[2 * plane + o] = src[index + 2] * inv;
            }
        }
    }

    /// <summary>
    /// Maps a box in display-image normalized coordinates (what the detector
    /// returns) into viewport-normalized coordinates, clipping to what is
    /// actually visible. Returns false when nothing meaningful is visible.
    /// </summary>
    public static bool TryMapToViewport(
        float boxXMin, float boxYMin, float boxXMax, float boxYMax,
        float visibleX, float visibleY, float visibleWidth, float visibleHeight,
        float minSize,
        out float xMin, out float yMin, out float xMax, out float yMax)
    {
        xMin = Clamp01((boxXMin - visibleX) / visibleWidth);
        yMin = Clamp01((boxYMin - visibleY) / visibleHeight);
        xMax = Clamp01((boxXMax - visibleX) / visibleWidth);
        yMax = Clamp01((boxYMax - visibleY) / visibleHeight);

        return (xMax - xMin) >= minSize && (yMax - yMin) >= minSize;
    }

    private static float Clamp01(float value)
    {
        return value < 0f ? 0f : (value > 1f ? 1f : value);
    }
}
