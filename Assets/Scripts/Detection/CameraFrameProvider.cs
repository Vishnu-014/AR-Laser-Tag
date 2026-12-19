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
    [SerializeField] private bool showOnScreenDiagnostics;

    private float nextCaptureTime;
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
            cameraManager = FindAnyObjectByType<ARCameraManager>();
    }

    private void OnEnable() { }

    private void Update()
    {
        CompletePendingConversion();
        TryAcquireLatestFrame();
    }

    private void OnDisable()
    {
        DisposePendingConversion();
    }

    private void OnDestroy()
    {
        DisposePendingConversion();

        if (convertedTexture != null)
        {
            Destroy(convertedTexture);
            convertedTexture = null;
        }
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
            Debug.LogWarning($"[CameraFrameProvider] Could not start image conversion: {exception}", this);
        }
        finally
        {
            image.Dispose();
        }

        if (logFrameAcquisition)
            Debug.Log($"[CameraFrameProvider] Acquired frame {pendingFrameInfo.FrameNumber}: {pendingFrameInfo.Width}x{pendingFrameInfo.Height}", this);
    }

    private void CompletePendingConversion()
    {
        if (!conversionPending)
            return;

        // Both Pending and Processing mean the asynchronous conversion is not
        // finished yet. Do not count either state as a conversion failure.
        XRCpuImage.AsyncConversionStatus status = pendingConversion.status;
        if (status == XRCpuImage.AsyncConversionStatus.Pending ||
            status == XRCpuImage.AsyncConversionStatus.Processing)
            return;

        try
        {
            if (pendingConversion.status != XRCpuImage.AsyncConversionStatus.Ready)
            {
                conversionFailureCount++;
                Debug.LogWarning(
                    $"[CameraFrameProvider] Async image conversion ended with status: {pendingConversion.status}",
                    this);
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

        const float width = 300f;
        const float height = 112f;
        GUI.Box(new Rect(12f, 12f, width, height), "AR CAMERA");
        string managerState = cameraManager == null
            ? "ARCameraManager: MISSING"
            : cameraManager.enabled ? "ARCameraManager: enabled (polling)" : "ARCameraManager: disabled";
        GUI.Label(new Rect(24f, 38f, width - 24f, height - 38f),
            $"{managerState}\nFrames: {AcquiredFrameCount} | Unavailable: {UnavailableFrameCount}\n" +
            $"Source: {LastFrameWidth} x {LastFrameHeight}\nConversion failures: {conversionFailureCount}");
    }

    public void SetTargetCaptureFps(float fps)
    {
        targetCaptureFps = Mathf.Max(1f, fps);
    }
}
