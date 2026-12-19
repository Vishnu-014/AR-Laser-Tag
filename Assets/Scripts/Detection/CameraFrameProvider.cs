using System;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

/// <summary>
/// Acquires AR camera CPU-image metadata at a controlled rate.
///
/// This first implementation deliberately does not convert pixels or run
/// inference. It verifies that AR Foundation can provide camera frames and
/// safely releases every acquired XRCpuImage. Image conversion and model
/// preprocessing will be added in a later milestone.
/// </summary>
[DisallowMultipleComponent]
public sealed class CameraFrameProvider : MonoBehaviour
{
    [Header("AR camera")]
    [SerializeField] private ARCameraManager cameraManager;

    [Header("Capture")]
    [SerializeField, Min(1f)] private float targetCaptureFps = 5f;
    [SerializeField] private bool logFrameAcquisition;

    [Header("Diagnostics")]
    [SerializeField] private bool showOnScreenDiagnostics = false;\n    [SerializeField] private bool diagnosticsExpanded;

    private float nextCaptureTime;
    private bool subscribed;

    public int AcquiredFrameCount { get; private set; }
    public int UnavailableFrameCount { get; private set; }
    public int LastFrameWidth { get; private set; }
    public int LastFrameHeight { get; private set; }
    public double LastCaptureTime { get; private set; }

    /// <summary>
    /// Raised after a CPU image was successfully acquired and its metadata read.
    /// The image has already been disposed when subscribers receive this event.
    /// </summary>
    public event Action<CameraFrameInfo> FrameMetadataCaptured;

    public struct CameraFrameInfo
    {
        public int FrameNumber;
        public int Width;
        public int Height;
        public double CaptureTime;
    }

    private void Awake()
    {
        if (cameraManager == null)
            cameraManager = FindFirstObjectByType<ARCameraManager>();
    }

    private void OnEnable()
    {
        Subscribe();
    }

    private void OnDisable()
    {
        Unsubscribe();
    }

    private void OnDestroy()
    {
        Unsubscribe();
    }

    private void Subscribe()
    {
        if (subscribed || cameraManager == null)
        {
            if (cameraManager == null)
                Debug.LogError("[CameraFrameProvider] ARCameraManager reference is missing.", this);
            return;
        }

        cameraManager.frameReceived += OnCameraFrameReceived;
        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed || cameraManager == null)
            return;

        cameraManager.frameReceived -= OnCameraFrameReceived;
        subscribed = false;
    }

    private void OnCameraFrameReceived(ARCameraFrameEventArgs eventArgs)
    {
        if (Time.unscaledTime < nextCaptureTime)
            return;

        float safeFps = Mathf.Max(1f, targetCaptureFps);
        nextCaptureTime = Time.unscaledTime + (1f / safeFps);

        if (cameraManager == null ||
            !cameraManager.TryAcquireLatestCpuImage(out XRCpuImage image))
        {
            UnavailableFrameCount++;
            return;
        }

        CameraFrameInfo frameInfo;

        try
        {
            LastFrameWidth = image.width;
            LastFrameHeight = image.height;
            LastCaptureTime = Time.realtimeSinceStartupAsDouble;
            AcquiredFrameCount++;

            frameInfo = new CameraFrameInfo
            {
                FrameNumber = AcquiredFrameCount,
                Width = LastFrameWidth,
                Height = LastFrameHeight,
                CaptureTime = LastCaptureTime
            };
        }
        finally
        {
            // XRCpuImage owns native resources. Always release them, including
            // when metadata handling throws an exception.
            image.Dispose();
        }

        if (logFrameAcquisition)
        {
            Debug.Log(
                $"[CameraFrameProvider] Frame {frameInfo.FrameNumber}: " +
                $"{frameInfo.Width}x{frameInfo.Height}");
        }

        FrameMetadataCaptured?.Invoke(frameInfo);
    }

    private void OnGUI()
    {
        // Diagnostics are opt-in and tucked into a compact top-right panel.
        // This avoids covering the game's lobby controls during normal play.
        if (!showOnScreenDiagnostics)
            return;

        const float width = 220f;
        const float height = 30f;
        float x = Screen.width - width - 12f;
        const float y = 12f;

        if (GUI.Button(new Rect(x, y, width, height),
            diagnosticsExpanded ? "DEBUG  ▼" : "DEBUG  ▲"))
            diagnosticsExpanded = !diagnosticsExpanded;

        if (!diagnosticsExpanded)
            return;

        GUI.Box(new Rect(x, y + height + 4f, width, 92f), "");
        string managerState = cameraManager == null
            ? "Camera manager: missing"
            : subscribed ? "Camera manager: ready" : "Camera manager: waiting";
        string message =
            managerState + "\\n" +
            $"Frames: {AcquiredFrameCount}   Missing: {UnavailableFrameCount}\\n" +
            $"Image: {LastFrameWidth} x {LastFrameHeight}\\n" +
            $"Capture target: {targetCaptureFps:0.#} FPS";
        GUI.Label(new Rect(x + 10f, y + height + 12f, width - 20f, 74f), message);
    }

    /// <summary>
    /// Allows a scene/controller to change the capture throttle at runtime.
    /// </summary>
    public void SetTargetCaptureFps(float fps)
    {
        targetCaptureFps = Mathf.Max(1f, fps);
    }
}
