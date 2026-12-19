using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

// Takes one still photo of what the AR camera sees and returns the square in
// the middle of the screen (the square the player lined the poster up in).
//
// The photo stays in memory only. It is never written to storage.
//
// Uses the same rotation and crop maths as the person detector
// (DisplayFrameMapper), so the photo is upright and matches the screen.
public static class PosterCapture
{
    // fraction:  side of the square as a share of the screen's shorter side.
    // maxSide:   the photo is shrunk if the square is larger than this many pixels.
    public static Texture2D CaptureSquare(ARCameraManager cameraManager, Rect viewport,
        bool sensorIs270, float fraction, int maxSide, out string error)
    {
        error = null;
        if (cameraManager == null || !cameraManager.enabled)
        {
            error = "The AR camera is not ready.";
            return null;
        }
        if (!cameraManager.TryAcquireLatestCpuImage(out XRCpuImage image))
        {
            error = "No camera picture yet. Wait a second and try again.";
            return null;
        }

        byte[] src = null;
        int srcW = 0, srcH = 0;
        try
        {
            srcW = image.width;
            srcH = image.height;
            var p = new XRCpuImage.ConversionParams
            {
                inputRect = new RectInt(0, 0, srcW, srcH),
                outputDimensions = new Vector2Int(srcW, srcH),
                outputFormat = TextureFormat.RGB24,
                transformation = XRCpuImage.Transformation.None   // rows top-first
            };
            int size = image.GetConvertedDataSize(p);
            var buffer = new NativeArray<byte>(size, Allocator.TempJob);
            try
            {
                image.Convert(p, buffer);
                src = buffer.ToArray();
            }
            finally
            {
                buffer.Dispose();
            }
        }
        catch (Exception e)
        {
            error = "Could not read the camera picture: " + e.Message;
            return null;
        }
        finally
        {
            image.Dispose();
        }

        int rotation = RotationDegrees(sensorIs270);
        DisplayFrameMapper.GetDisplaySize(srcW, srcH, rotation, out int dispW, out int dispH);

        float viewAspect = viewport.width / Mathf.Max(1f, viewport.height);
        DisplayFrameMapper.ComputeVisibleRegion(dispW, dispH, viewAspect,
            out float regionX, out float regionY, out float regionW, out float regionH);

        // Screen pixels -> picture pixels, then the square around the centre of what is visible.
        float scale = (regionW * dispW) / Mathf.Max(1f, viewport.width);
        float shortSide = Mathf.Min(viewport.width, viewport.height);
        float sidePx = Mathf.Clamp(fraction * shortSide * scale, 16f, Mathf.Min(dispW, dispH));
        float centreX = (regionX + regionW * 0.5f) * dispW;
        float centreY = (regionY + regionH * 0.5f) * dispH;
        float x0 = centreX - sidePx * 0.5f;
        float y0 = centreY - sidePx * 0.5f;
        int outSide = Mathf.Clamp(Mathf.RoundToInt(sidePx), 16, Mathf.Max(16, maxSide));

        // Source byte index of display pixel (xd, yd) = baseOffset + xd*dx + yd*dy
        // (same formulas as DisplayFrameMapper.RotateToChw).
        int baseOffset, dx, dy;
        switch (rotation)
        {
            case 0:
                baseOffset = 0; dx = 3; dy = 3 * srcW;
                break;
            case 90:
                baseOffset = (srcH - 1) * srcW * 3; dx = -3 * srcW; dy = 3;
                break;
            case 180:
                baseOffset = (srcW * srcH - 1) * 3; dx = -3; dy = -3 * srcW;
                break;
            default:   // 270
                baseOffset = (srcW - 1) * 3; dx = 3 * srcW; dy = -3;
                break;
        }

        var pixels = new byte[outSide * outSide * 3];
        for (int oy = 0; oy < outSide; oy++)
        {
            int yd = Mathf.Clamp((int)(y0 + (oy + 0.5f) * sidePx / outSide), 0, dispH - 1);
            int dstRow = (outSide - 1 - oy) * outSide * 3;   // Unity textures start at the bottom row
            for (int ox = 0; ox < outSide; ox++)
            {
                int xd = Mathf.Clamp((int)(x0 + (ox + 0.5f) * sidePx / outSide), 0, dispW - 1);
                int si = baseOffset + xd * dx + yd * dy;
                int di = dstRow + ox * 3;
                pixels[di] = src[si];
                pixels[di + 1] = src[si + 1];
                pixels[di + 2] = src[si + 2];
            }
        }

        var tex = new Texture2D(outSide, outSide, TextureFormat.RGB24, false);
        tex.SetPixelData(pixels, 0);
        tex.Apply();
        return tex;
    }

    // Same orientation rule as CameraFrameProvider.
    static int RotationDegrees(bool sensorIs270)
    {
        ScreenOrientation orientation = Screen.orientation;
        if (orientation == ScreenOrientation.AutoRotation)
            orientation = Screen.width >= Screen.height ? ScreenOrientation.LandscapeLeft : ScreenOrientation.Portrait;

        bool portrait = orientation == ScreenOrientation.Portrait ||
                        orientation == ScreenOrientation.PortraitUpsideDown;
        bool flipped = orientation == ScreenOrientation.PortraitUpsideDown ||
                       orientation == ScreenOrientation.LandscapeRight;

        return DisplayFrameMapper.GetRotationDegrees(portrait, flipped, sensorIs270);
    }
}
