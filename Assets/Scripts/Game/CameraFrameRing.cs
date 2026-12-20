using System;
using UnityEngine;

// Keeps copies of the last few camera pictures that the detector received
// (640 x 640, upright, RGB). The detector answers a few hundred milliseconds
// after it was given a picture, so to read the colours of a person it found
// we need the SAME picture it looked at, not the newest one.
//
// Pictures stay in memory only and are overwritten by newer ones.
[DisallowMultipleComponent]
public sealed class CameraFrameRing : MonoBehaviour
{
    [SerializeField] private CameraFrameProvider frameProvider;

    const int Slots = 3;
    readonly float[][] buffers = new float[Slots][];
    readonly int[] frameNumbers = new int[Slots];
    readonly Rect[] visible = new Rect[Slots];
    readonly float[] times = new float[Slots];
    int next;
    int latestSlot = -1;

    public int Size { get { return CameraFrameProvider.InputSize; } }

    void Awake()
    {
        if (frameProvider == null) frameProvider = FindAnyObjectByType<CameraFrameProvider>();
    }

    void OnEnable()
    {
        if (frameProvider == null) frameProvider = FindAnyObjectByType<CameraFrameProvider>();
        if (frameProvider != null) frameProvider.FrameInputReady += OnFrame;
    }

    void OnDisable()
    {
        if (frameProvider != null) frameProvider.FrameInputReady -= OnFrame;
    }

    void OnFrame(CameraFrameProvider.CameraFrameInfo info, float[] chw)
    {
        if (chw == null) return;
        if (buffers[next] == null || buffers[next].Length != chw.Length)
            buffers[next] = new float[chw.Length];
        Buffer.BlockCopy(chw, 0, buffers[next], 0, chw.Length * sizeof(float));
        frameNumbers[next] = info.FrameNumber;
        visible[next] = info.VisibleRegion;
        times[next] = Time.realtimeSinceStartup;
        latestSlot = next;
        next = (next + 1) % Slots;
    }

    // frameNumber < 0 means "the newest picture".
    public bool TryGet(int frameNumber, out float[] chw, out Rect visibleRegion, out float age)
    {
        chw = null; visibleRegion = new Rect(0, 0, 1, 1); age = 0f;
        for (int i = 0; i < Slots; i++)
        {
            int slot = frameNumber < 0 ? latestSlot : i;
            if (slot < 0 || buffers[slot] == null) continue;
            if (frameNumber >= 0 && frameNumbers[slot] != frameNumber) continue;
            chw = buffers[slot];
            visibleRegion = visible[slot];
            age = Time.realtimeSinceStartup - times[slot];
            return true;
        }
        return false;
    }

    // Converts a rectangle in screen-viewport coordinates (0..1, origin
    // top-left) to image coordinates of a stored picture.
    public static Rect ViewportToImage(Rect v, Rect visibleRegion)
    {
        return new Rect(
            visibleRegion.x + v.x * visibleRegion.width,
            visibleRegion.y + v.y * visibleRegion.height,
            v.width * visibleRegion.width,
            v.height * visibleRegion.height);
    }
}
