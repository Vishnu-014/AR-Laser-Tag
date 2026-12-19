using System;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

/// <summary>
/// Throttles AR camera CPU-image acquisition and asynchronously converts frames
/// to a reusable RGB texture for on-device inference. The native CPU image is
/// disposed immediately after the async conversion request is created.
/// </summary>
[DisallowMultipleComponent]
public sealed class CameraFrameProvider : MonoBehaviour
{
    [Header("AR camera")]
    [SerializeField] private ARCameraManager cameraManager;

    [Header("Capture")]
    [SerializeField, Min(1f)] private float targetCaptureFps = 5f;
    [SerializeField, Range(160, 1280)] private int inferenceImageSize = 640;
    [SerializeField] private bool mirrorY = true;
    [SerializeField] private bool logFrameAcquisition;

    [Header("Diagnostics")]
    [SerializeField] private bool showOnScreenDiagnostics = false;
    [SerializeField] private bool diagnosticsExpanded;

    private float nextCaptureTime;
    private bool subscribed;
    private bool conversionPending;
    private XRCpuImage.AsyncConversion pendingConversion;
    private CameraFrameInfo pendingFrameInfo;
    private Texture2D convertedTexture;
    private int conversionFailureCount;

    public int AcquiredFrameCount { get; private set; }
    public int UnavailableFrameCount { get; private set; }
    public int ConversionFailureCount => conversionFailureCount;
    public int LastFrameWidth { get; private set; }
    public int LastFrameHeight { get; private set; }
    public double LastCaptureTime { get; private set; }
    public bool IsConversionPending => conversionPending;

    public event Action<CameraFrameInfo> FrameMetadataCaptured;
    public event Action<CameraFrameInfo, Texture2D> FrameImageCaptured;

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

    private void OnEnable() => Subscribe();

    private void Update()
    {
        CompletePendingConversion();
    }

    private void OnDisable()
    {
        Unsubscribe();
        DisposePendingConversion();
    }

    private void OnDestroy()
    {
        Unsubscribe();
        DisposePendingConversion();

        if (convertedTexture != null)
        {
            Destroy(convertedTexture);
            convertedTexture = null;
        }
    }

    private void Subscribe()
    {
        if (subscribed)
            return;

        if (cameraManager == null)
            cameraManager = FindFirstObjectByType<ARCameraManager>();

        if (cameraManager == null)
        {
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
        if (conversionPending || Time.unscaledTime < nextCaptureTime)
            return;

        nextCaptureTime = Time.unscaledTime + 1f / Mathf.Max(1f, targetCaptureFps);

        if (cameraManager == null || !cameraManager.TryAcquireLatestCpuImage(out XRCpuImage image))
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

            pendingFrameInfo = new CameraFrameInfo
            {
                FrameNumber = AcquiredFrameCount,
                Width = image.width,
                Height = image.height,
                CaptureTime = LastCaptureTime
            };

            FrameMetadataCaptured?.Invoke(pendingFrameInfo);

            var conversionParams = new XRCpuImage.ConversionParams
            {
                inputRect = new RectInt(0, 0, image.width, image.height),
                outputDimensions = new Vector2Int(inferenceImageSize, inferenceImageSize),
                outputFormat = TextureFormat.RGB24,
                transformation = mirrorY
                    ? XRCpuImage.Transformation.MirrorY
                    : XRCpuImage.Transformation.None
            };

            pendingConversion = image.ConvertAsync(conversionParams);
            conversionPending = true;
        }
        catch (Exception exception)
        {
            conversionFailureCount++;
            Debug.LogWarning($"[CameraFrameProvider] Could not start image conversion: {exception.Message}", this);
        }
        finally
        {
            // ConvertAsync owns its conversion data; the acquired CPU image can
            // be released immediately and must not be retained by subscribers.
            image.Dispose();
        }

        if (logFrameAcquisition)
            Debug.Log($"[CameraFrameProvider] Frame {pendingFrameInfo.FrameNumber}: {pendingFrameInfo.Width}x{pendingFrameInfo.Height}", this);
    }

    private void CompletePendingConversion()
    {
        if (!conversionPending || pendingConversion.status == XRCpuImage.AsyncConversionStatus.Processing)
            return;

        try
        {
            if (pendingConversion.status != XRCpuImage.AsyncConversionStatus.Ready)
            {
                conversionFailureCount++;
                return;
            }

            var pixels = pendingConversion.GetData<byte>();
            int size = inferenceImageSize;

            if (convertedTexture == null || convertedTexture.width != size || convertedTexture.height != size)
            {
                if (convertedTexture != null)
                    Destroy(convertedTexture);

                convertedTexture = new Texture2D(size, size, TextureFormat.RGB24, false, false)
                {
                    name = "AR Camera Inference Frame",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
            }

            convertedTexture.LoadRawTextureData(pixels);
            convertedTexture.Apply(false, false);
            FrameImageCaptured?.Invoke(pendingFrameInfo, convertedTexture);
        }
        catch (Exception exception)
        {
            conversionFailureCount++;
            Debug.LogWarning($"[CameraFrameProvider] Image conversion failed: {exception.Message}", this);
        }
        finally
        {
            pendingConversion.Dispose();
            pendingConversion = default;
            conversionPending = false;
        }
    }

    private void DisposePendingConversion()
    {
        if (!conversionPending)
            return;

        pendingConversion.Dispose();
        pendingConversion = default;
        conversionPending = false;
    }

    private void OnGUI()
    {
        if (!showOnScreenDiagnostics)
            return;

        // Keep diagnostics collapsed by default and away from the lobby HUD.
        const float width = 220f;
        const float headerHeight = 30f;
        float x = Screen.width - width - 12f;
        const float y = 12f;

        if (GUI.Button(new Rect(x, y, width, headerHeight),
            diagnosticsExpanded ? "DEBUG  ▼" : "DEBUG  ▲"))
        {
            diagnosticsExpanded = !diagnosticsExpanded;
        }

        if (!diagnosticsExpanded)
            return;

        GUI.Box(new Rect(x, y + headerHeight + 4f, width, 96f), "");
        string managerState = cameraManager == null
            ? "Camera manager: missing"
            : subscribed ? "Camera manager: ready" : "Camera manager: waiting";
        string message =
            managerState + "\\n" +
            $"Frames: {AcquiredFrameCount}   Missing: {UnavailableFrameCount}\\n" +
            $"Source: {LastFrameWidth} x {LastFrameHeight}\\n" +
            $"Conversion failures: {conversionFailureCount}";
        GUI.Label(new Rect(x + 10f, y + headerHeight + 12f, width - 20f, 78f), message);
    }

    public void SetTargetCaptureFps(float fps)
    {
        targetCaptureFps = Mathf.Max(1f, fps);
    }
}
