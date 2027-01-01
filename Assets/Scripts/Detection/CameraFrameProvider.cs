using System;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using Unity.Collections;

/// <summary>
/// Throttles AR camera CPU-image acquisition and asynchronously converts frames
/// for on-device inference. The native CPU image is disposed immediately after
/// the async conversion request is created.
///
/// ARCore CPU images are in SENSOR orientation (landscape), while the player
/// sees a rotated, centre-cropped version of the same picture. This component
/// rotates each frame into display orientation (see <see cref="DisplayFrameMapper"/>)
/// and reports which part of that rotated image is actually visible, so
/// detections can be mapped back onto the screen correctly.
/// </summary>
[DisallowMultipleComponent]
public sealed class CameraFrameProvider : MonoBehaviour
{
    /// <summary>Side length of the square detector input.</summary>
    public const int InputSize = 640;

    [Header("AR camera")]
    [SerializeField] private ARCameraManager cameraManager;
    [Tooltip("Camera whose pixel rect the AR background fills. Defaults to the camera on the ARCameraManager, then Camera.main.")]
    [SerializeField] private Camera viewportCamera;

    [Header("Capture")]
    [SerializeField, Min(1f)] private float targetCaptureFps = 2f;
    [Tooltip("Only enable if the frame preview shows people upside down in every orientation (rare rear sensors mounted at 270 degrees).")]
    [SerializeField] private bool sensorOrientationIs270;
    [SerializeField] private bool logFrameAcquisition;

    [Header("Diagnostics")]
    [SerializeField] private bool showOnScreenDiagnostics;

    private float nextCaptureTime;
    private bool conversionPending;
    private CameraFrameInfo pendingFrameInfo;
    // Reused buffers: avoid per-frame allocations (~0.9 MB bytes, ~4.9 MB floats).
    private byte[] pixelBuffer;
    private float[] inputBuffer;
    private int[] columnScratch;
    private int conversionFailureCount;

    public int AcquiredFrameCount { get; private set; }
    public int UnavailableFrameCount { get; private set; }
    public int ConversionFailureCount => conversionFailureCount;
    public int LastFrameWidth { get; private set; }
    public int LastFrameHeight { get; private set; }
    public int LastRotationDegrees { get; private set; }
    public double LastCaptureTime { get; private set; }
    public bool IsConversionPending => conversionPending;

    public event Action<CameraFrameInfo> FrameMetadataCaptured;

    /// <summary>
    /// Raised with a planar CHW RGB float buffer (values 0..1, length
    /// 3 * InputSize * InputSize) of the display-oriented camera image. The
    /// buffer is REUSED for the next frame: copy it before returning.
    /// </summary>
    public event Action<CameraFrameInfo, float[]> FrameInputReady;

    public struct CameraFrameInfo
    {
        public int FrameNumber;
        /// <summary>Source (sensor-orientation) image size.</summary>
        public int Width;
        public int Height;
        public double CaptureTime;
        /// <summary>Clockwise rotation applied to reach display orientation.</summary>
        public int RotationDegrees;
        /// <summary>
        /// Part of the rotated image that is visible on screen, in normalized
        /// image coordinates (origin top-left).
        /// </summary>
        public Rect VisibleRegion;
    }

    private void Awake()
    {
        if (!Debug.isDebugBuild) showOnScreenDiagnostics = false;   // release builds draw no debug panel
        if (cameraManager == null)
            cameraManager = FindAnyObjectByType<ARCameraManager>();
    }

    private void Update()
    {
        TryAcquireLatestFrame();
    }

    // Poll the AR camera manager at a controlled rate instead of relying only
    // on frameReceived. Some device/provider combinations do not deliver that
    // callback reliably even while the AR camera background is rendering.
    private void TryAcquireLatestFrame()
    {
        if (conversionPending || Time.unscaledTime < nextCaptureTime)
            return;

        nextCaptureTime = Time.unscaledTime + 1f / Mathf.Max(1f, targetCaptureFps);

        if (cameraManager == null)
            cameraManager = FindAnyObjectByType<ARCameraManager>();

        if (cameraManager == null || !cameraManager.enabled ||
            !cameraManager.TryAcquireLatestCpuImage(out XRCpuImage image))
        {
            UnavailableFrameCount++;
            return;
        }

        try
        {
            LastFrameWidth = image.width;
            LastFrameHeight = image.height;
            LastCaptureTime = Time.realtimeSinceStartupAsDouble;
            AcquiredFrameCount++;

            int rotation = CurrentRotationDegrees();
            DisplayFrameMapper.GetDisplaySize(image.width, image.height, rotation,
                out int displayWidth, out int displayHeight);
            Rect viewport = GetViewportPixelRect();
            DisplayFrameMapper.ComputeVisibleRegion(displayWidth, displayHeight,
                viewport.width / Mathf.Max(1f, viewport.height),
                out float regionX, out float regionY, out float regionWidth, out float regionHeight);

            LastRotationDegrees = rotation;
            pendingFrameInfo = new CameraFrameInfo
            {
                FrameNumber = AcquiredFrameCount,
                Width = image.width,
                Height = image.height,
                CaptureTime = LastCaptureTime,
                RotationDegrees = rotation,
                VisibleRegion = new Rect(regionX, regionY, regionWidth, regionHeight)
            };

            FrameMetadataCaptured?.Invoke(pendingFrameInfo);

            // XRCpuImage cannot upscale: output must fit inside the source.
            // Downscale large streams but KEEP the source aspect ratio, because
            // the visible-region maths depends on it. The rotation and the
            // stretch to the square model input happen in DisplayFrameMapper.
            float scale = Mathf.Min(1f, InputSize / (float)Mathf.Max(image.width, image.height));
            int outputWidth = Mathf.Max(1, Mathf.RoundToInt(image.width * scale));
            int outputHeight = Mathf.Max(1, Mathf.RoundToInt(image.height * scale));

            var conversionParams = new XRCpuImage.ConversionParams
            {
                inputRect = new RectInt(0, 0, image.width, image.height),
                outputDimensions = new Vector2Int(outputWidth, outputHeight),
                outputFormat = TextureFormat.RGB24,
                // Rows stay top-first so DisplayFrameMapper can treat the data
                // as a normal y-down image.
                transformation = XRCpuImage.Transformation.None
            };

            conversionPending = true;
            image.ConvertAsync(conversionParams, OnImageConversionComplete);
        }
        catch (Exception exception)
        {
            conversionPending = false;
            conversionFailureCount++;
            Debug.LogWarning($"[CameraFrameProvider] Could not start image conversion: {exception}", this);
        }
        finally
        {
            image.Dispose();
        }

        if (logFrameAcquisition)
            Debug.Log($"[CameraFrameProvider] Acquired frame {pendingFrameInfo.FrameNumber}: {pendingFrameInfo.Width}x{pendingFrameInfo.Height}, rotate {pendingFrameInfo.RotationDegrees}", this);
    }

    private int CurrentRotationDegrees()
    {
        ScreenOrientation orientation = Screen.orientation;
        if (orientation == ScreenOrientation.AutoRotation)
            orientation = Screen.width >= Screen.height ? ScreenOrientation.LandscapeLeft : ScreenOrientation.Portrait;

        bool portrait = orientation == ScreenOrientation.Portrait ||
                        orientation == ScreenOrientation.PortraitUpsideDown;
        bool flipped = orientation == ScreenOrientation.PortraitUpsideDown ||
                       orientation == ScreenOrientation.LandscapeRight;

        return DisplayFrameMapper.GetRotationDegrees(portrait, flipped, sensorOrientationIs270);
    }

    private Rect GetViewportPixelRect()
    {
        if (viewportCamera == null && cameraManager != null)
            viewportCamera = cameraManager.GetComponent<Camera>();

        if (viewportCamera == null)
            viewportCamera = Camera.main;

        return viewportCamera != null
            ? viewportCamera.pixelRect
            : new Rect(0f, 0f, Screen.width, Screen.height);
    }

    // The callback overload avoids polling AsyncConversion.status. Unity
    // guarantees the NativeArray is valid for the duration of this callback,
    // so copy it into managed memory before returning.
    private void OnImageConversionComplete(
        XRCpuImage.AsyncConversionStatus status,
        XRCpuImage.ConversionParams conversionParams,
        NativeArray<byte> data)
    {
        try
        {
            if (status != XRCpuImage.AsyncConversionStatus.Ready)
            {
                conversionFailureCount++;
                Debug.LogWarning(
                    $"[CameraFrameProvider] Camera conversion callback failed: {status}. " +
                    $"Source={LastFrameWidth}x{LastFrameHeight}, output={conversionParams.outputDimensions}.",
                    this);
                return;
            }

            int sizeX = conversionParams.outputDimensions.x;
            int sizeY = conversionParams.outputDimensions.y;
            int expectedBytes = sizeX * sizeY * 3;
            if (!data.IsCreated || data.Length < expectedBytes)
            {
                conversionFailureCount++;
                Debug.LogWarning(
                    $"[CameraFrameProvider] Converted frame has unexpected data length. " +
                    $"Expected at least {expectedBytes}, received {(data.IsCreated ? data.Length : 0)}.",
                    this);
                return;
            }

            if (pixelBuffer == null || pixelBuffer.Length != data.Length)
                pixelBuffer = new byte[data.Length];
            if (inputBuffer == null)
                inputBuffer = new float[3 * InputSize * InputSize];
            if (columnScratch == null)
                columnScratch = new int[InputSize];

            data.CopyTo(pixelBuffer);
            DisplayFrameMapper.RotateToChw(pixelBuffer, sizeX, sizeY,
                pendingFrameInfo.RotationDegrees, InputSize, inputBuffer, columnScratch);

            FrameInputReady?.Invoke(pendingFrameInfo, inputBuffer);
        }
        catch (Exception exception)
        {
            conversionFailureCount++;
            Debug.LogError($"[CameraFrameProvider] Processing converted camera frame failed: {exception}", this);
        }
        finally
        {
            conversionPending = false;
        }
    }

    private void OnGUI()
    {
        if (!showOnScreenDiagnostics)
            return;

        const float width = 300f;
        const float height = 128f;
        GUI.Box(new Rect(12f, 12f, width, height), "AR CAMERA");
        string managerState = cameraManager == null
            ? "ARCameraManager: MISSING"
            : cameraManager.enabled ? "ARCameraManager: enabled (polling)" : "ARCameraManager: disabled";
        GUI.Label(new Rect(24f, 38f, width - 24f, height - 38f),
            $"{managerState}\nFrames: {AcquiredFrameCount} | Unavailable: {UnavailableFrameCount}\n" +
            $"Source: {LastFrameWidth} x {LastFrameHeight} | Rotate: {LastRotationDegrees}\n" +
            $"Conversion failures: {conversionFailureCount}");
    }

    public void SetTargetCaptureFps(float fps)
    {
        targetCaptureFps = Mathf.Max(1f, fps);
    }
}
