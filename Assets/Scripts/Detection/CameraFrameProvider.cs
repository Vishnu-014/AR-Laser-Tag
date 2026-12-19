using System;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using Unity.Collections;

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
    [SerializeField, Min(1f)] private float targetCaptureFps = 2f;
    [SerializeField, Range(160, 1280)] private int inferenceImageSize = 640;
    [SerializeField] private bool mirrorY = true;
    [SerializeField] private bool logFrameAcquisition;

    [Header("Diagnostics")]
    [SerializeField] private bool showOnScreenDiagnostics;

    private float nextCaptureTime;
    private bool conversionPending;
    private CameraFrameInfo pendingFrameInfo;
    private Texture2D convertedTexture;
    // Reuse the CPU pixel buffer to avoid allocating ~900 KB on every frame.
    private byte[] pixelBuffer;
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
        TryAcquireLatestFrame();
    }

    private void OnDestroy()
    {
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

            // XRCpuImage does not upscale during conversion: output dimensions
            // must fit inside the source image. Most ARCore streams are 4:3
            // (for example 640x480), while the detector tensor is square.
            // Convert at the source aspect ratio here; TextureConverter.ToTensor
            // resizes this texture to the model's 640x640 input tensor.
            var outputWidth = Mathf.Min(inferenceImageSize, image.width);
            var outputHeight = Mathf.Min(inferenceImageSize, image.height);

            var conversionParams = new XRCpuImage.ConversionParams
            {
                inputRect = new RectInt(0, 0, image.width, image.height),
                outputDimensions = new Vector2Int(outputWidth, outputHeight),
                outputFormat = TextureFormat.RGB24,
                transformation = mirrorY
                    ? XRCpuImage.Transformation.MirrorY
                    : XRCpuImage.Transformation.None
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
            Debug.Log($"[CameraFrameProvider] Acquired frame {pendingFrameInfo.FrameNumber}: {pendingFrameInfo.Width}x{pendingFrameInfo.Height}", this);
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

            int expectedBytes = conversionParams.outputDimensions.x *
                                conversionParams.outputDimensions.y * 3;
            if (!data.IsCreated || data.Length < expectedBytes)
            {
                conversionFailureCount++;
                Debug.LogWarning(
                    $"[CameraFrameProvider] Converted frame has unexpected data length. " +
                    $"Expected at least {expectedBytes}, received {(data.IsCreated ? data.Length : 0)}.",
                    this);
                return;
            }

            int sizeX = conversionParams.outputDimensions.x;
            int sizeY = conversionParams.outputDimensions.y;
            if (convertedTexture == null ||
                convertedTexture.width != sizeX ||
                convertedTexture.height != sizeY)
            {
                if (convertedTexture != null)
                    Destroy(convertedTexture);

                convertedTexture = new Texture2D(sizeX, sizeY, TextureFormat.RGB24, false, false)
                {
                    name = "AR Camera Inference Frame",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
            }

            if (pixelBuffer == null || pixelBuffer.Length != data.Length)
                pixelBuffer = new byte[data.Length];

            data.CopyTo(pixelBuffer);
            convertedTexture.LoadRawTextureData(pixelBuffer);
            convertedTexture.Apply(false, false);
            FrameImageCaptured?.Invoke(pendingFrameInfo, convertedTexture);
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
