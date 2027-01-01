using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.InferenceEngine;

/// <summary>
/// Runs the Apache-2.0 D-FINE nano person detector through Sentis.
/// Expected model: tinylens/face-hand-person-detector-small/onnx/model.onnx
/// Input: pixel_values [1,3,640,640], RGB float in [0,1].
/// Outputs: scores [1,300,3] (face, hand, person) and boxes [1,300,4]
/// (normalized cx,cy,width,height).
///
/// Coordinate contract: the detector sees the camera image rotated into
/// display orientation (see CameraFrameProvider / DisplayFrameMapper). Boxes it
/// returns are mapped through the part of that image that is actually visible
/// on screen, so <see cref="PersonDetection.NormalizedBox"/> is in VIEWPORT
/// coordinates: 0..1 across the AR camera's pixel rect, origin top-left.
///
/// Startup: model loading and worker creation are single blocking Sentis calls,
/// so they are deferred until the first frames have rendered (camera feed and
/// controls appear immediately) and the first inference is warmed up over
/// several frames instead of stalling gameplay.
/// </summary>
[DisallowMultipleComponent]
public sealed class PersonDetectionManager : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private CameraFrameProvider frameProvider;
    [SerializeField] private ModelAsset modelAsset;

    [Header("Model contract")]
    [SerializeField] private string scoresOutputName = "scores";
    [SerializeField] private string boxesOutputName = "boxes";
    [SerializeField, Range(0.05f, 0.95f)] private float confidenceThreshold = 0.45f;
    [SerializeField, Range(0.1f, 0.9f)] private float nmsIoUThreshold = 0.5f;
    [SerializeField, Range(1, 50)] private int maxDetections = 20;
    [SerializeField] private bool preferGpu = true;

    [Header("Startup")]
    [Tooltip("Frames to render before the (blocking) model load starts, so the camera feed and controls are visible first.")]
    [SerializeField, Range(1, 60)] private int startupDeferFrames = 3;
    [Tooltip("Milliseconds of warm-up inference work per frame while the model warms up.")]
    [SerializeField, Range(1, 33)] private int warmupBudgetMs = 8;

    [Header("Overlay camera")]
    [SerializeField] private Camera arCamera;

    [Header("Diagnostics")]
    [SerializeField] private bool showDetectionOverlay = true;
    [SerializeField] private bool showDiagnostics = true;
    [Tooltip("Show a thumbnail of the exact image the detector receives. People should be upright.")]
    [SerializeField] private bool showInputPreview = true;

    private const int InputSize = CameraFrameProvider.InputSize;
    private const int QueryCount = 300;
    private const int ClassCount = 3;
    private const int PersonClassIndex = 2;
    private const int PreviewSize = 128;
    // Ignore boxes that are almost entirely outside the visible screen area.
    private const float MinVisibleBoxSize = 0.01f;

    private Worker worker;
    private Tensor<float> pendingInputTensor;
    private Tensor<float> warmupInput;
    private Tensor<float> scoresOutput;
    private Tensor<float> boxesOutput;
    private Coroutine initializationRoutine;
    private bool modelReady;
    private bool readbackPending;
    private bool hasStarted;
    private float inferenceStartedAt;
    private float lastInferenceCompletedAt;
    private int scheduledFrameNumber;
    private Rect scheduledVisibleRegion = new Rect(0f, 0f, 1f, 1f);
    private int scheduledRotation;
    private string runtimeStatus = "Waiting for model";
    private string backendName = "Not initialized";
    private float modelLoadMs;
    private float workerCreateMs;
    private float warmupMs;
    private float readyAtSeconds;
    private Texture2D previewTexture;
    private byte[] previewBytes;
    private readonly List<PersonDetection> detections = new List<PersonDetection>(20);

    public int FramesReceived { get; private set; }
    public int InferenceCount { get; private set; }
    public int SkippedFrames { get; private set; }
    public float LastFrameIntervalMs { get; private set; }
    public float LastInferenceMs { get; private set; }
    public float InferenceFps { get; private set; }
    public bool ModelConfigured => modelReady;
    public IReadOnlyList<PersonDetection> Detections => detections;
    public string RuntimeStatus => runtimeStatus;

    public event Action<IReadOnlyList<PersonDetection>> DetectionsUpdated;

    [Serializable]
    public struct PersonDetection
    {
        public int FrameNumber;
        /// <summary>Viewport-normalized box (0..1 across the AR camera rect, origin top-left).</summary>
        public Rect NormalizedBox;
        public float Confidence;

        public PersonDetection(int frameNumber, Rect normalizedBox, float confidence)
        {
            FrameNumber = frameNumber;
            NormalizedBox = normalizedBox;
            Confidence = confidence;
        }
    }

    private void Awake()
    {
        // Release builds (Development Build off) never draw debug boxes or panels.
        if (!Debug.isDebugBuild) { showDetectionOverlay = false; showDiagnostics = false; showInputPreview = false; }
        if (arCamera == null)
            arCamera = GetComponent<Camera>();

        if (arCamera == null)
            arCamera = Camera.main;

        if (frameProvider == null)
            frameProvider = FindAnyObjectByType<CameraFrameProvider>();
    }

    private void OnEnable()
    {
        if (frameProvider == null)
            frameProvider = FindAnyObjectByType<CameraFrameProvider>();

        if (frameProvider != null)
            frameProvider.FrameInputReady += OnFrameInputReady;

        if (hasStarted)
            BeginInitialization();
    }

    private void Start()
    {
        hasStarted = true;
        BeginInitialization();
    }

    private void OnDisable()
    {
        if (frameProvider != null)
            frameProvider.FrameInputReady -= OnFrameInputReady;

        if (initializationRoutine != null)
        {
            StopCoroutine(initializationRoutine);
            initializationRoutine = null;
        }

        ReleaseRuntime();
    }

    private void OnDestroy()
    {
        if (previewTexture != null)
        {
            Destroy(previewTexture);
            previewTexture = null;
        }
    }

    private void Update()
    {
        if (readbackPending)
            TryCompleteReadback();
    }

    // ------------------------------------------------------------------
    // Startup
    // ------------------------------------------------------------------

    private void BeginInitialization()
    {
        if (modelReady || initializationRoutine != null)
            return;

        if (modelAsset == null)
        {
            runtimeStatus = "Model missing — import and assign model.onnx";
            Debug.LogWarning("[PersonDetectionManager] Assign the D-FINE person detector ModelAsset in the Inspector.", this);
            return;
        }

        initializationRoutine = StartCoroutine(InitializeModelRoutine());
    }

    private IEnumerator InitializeModelRoutine()
    {
        runtimeStatus = "Starting — model loads after first frames";

        // Let the AR camera feed and the controls render before any blocking
        // Sentis work starts.
        for (int i = 0; i < startupDeferFrames; i++)
            yield return null;

        runtimeStatus = "Loading model… (app may pause briefly)";
        yield return null; // give IMGUI one frame to show the status

        var phaseWatch = System.Diagnostics.Stopwatch.StartNew();
        if (!TryLoadModel(out Model runtimeModel))
        {
            initializationRoutine = null;
            yield break;
        }
        modelLoadMs = (float)phaseWatch.Elapsed.TotalMilliseconds;

        runtimeStatus = "Creating inference worker…";
        yield return null;

        phaseWatch.Restart();
        if (!TryCreateWorker(runtimeModel))
        {
            initializationRoutine = null;
            yield break;
        }
        workerCreateMs = (float)phaseWatch.Elapsed.TotalMilliseconds;

        // Warm up: the first Schedule pays lazy kernel/memory setup. Run one
        // dummy inference layer-by-layer under a per-frame time budget instead
        // of letting the first camera frame absorb it.
        runtimeStatus = "Warming up model…";
        yield return null;

        phaseWatch.Restart();
        IEnumerator warmup = null;
        try
        {
            warmupInput = new Tensor<float>(new TensorShape(1, 3, InputSize, InputSize));
            warmup = worker.ScheduleIterable(warmupInput);
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[PersonDetectionManager] Warm-up unavailable, continuing without it: {exception.Message}", this);
        }

        var budgetWatch = System.Diagnostics.Stopwatch.StartNew();
        while (warmup != null)
        {
            bool hasMore;
            try
            {
                hasMore = warmup.MoveNext();
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[PersonDetectionManager] Warm-up stopped early: {exception.Message}", this);
                break;
            }

            if (!hasMore)
                break;

            if (budgetWatch.ElapsedMilliseconds >= warmupBudgetMs)
            {
                yield return null;
                budgetWatch.Restart();
            }
        }

        warmupInput?.Dispose();
        warmupInput = null;
        warmupMs = (float)phaseWatch.Elapsed.TotalMilliseconds;

        readyAtSeconds = Time.realtimeSinceStartup;
        modelReady = true;
        initializationRoutine = null;
        runtimeStatus = "Model ready — waiting for camera frames";
        Debug.Log(
            $"[PersonDetectionManager] Model ready. Backend: {backendName}. " +
            $"load {modelLoadMs:0} ms, worker {workerCreateMs:0} ms, warm-up {warmupMs:0} ms, " +
            $"ready {readyAtSeconds:0.0} s after app start.", this);
    }

    private bool TryLoadModel(out Model runtimeModel)
    {
        runtimeModel = null;
        try
        {
            runtimeModel = ModelLoader.Load(modelAsset);
            return true;
        }
        catch (Exception exception)
        {
            FailInitialization(exception);
            return false;
        }
    }

    private bool TryCreateWorker(Model runtimeModel)
    {
        BackendType backend = preferGpu && SystemInfo.supportsComputeShaders
            ? BackendType.GPUCompute
            : BackendType.CPU;

        try
        {
            try
            {
                worker = new Worker(runtimeModel, backend);
            }
            catch (Exception gpuException) when (backend == BackendType.GPUCompute)
            {
                Debug.LogWarning($"[PersonDetectionManager] GPU worker unavailable; falling back to CPU. {gpuException.Message}", this);
                worker = new Worker(runtimeModel, BackendType.CPU);
                backend = BackendType.CPU;
            }

            backendName = backend.ToString();
            return true;
        }
        catch (Exception exception)
        {
            FailInitialization(exception);
            return false;
        }
    }

    private void FailInitialization(Exception exception)
    {
        runtimeStatus = "Model load failed — see Console";
        Debug.LogError($"[PersonDetectionManager] Sentis model initialization failed: {exception}", this);
        ReleaseRuntime();
    }

    // ------------------------------------------------------------------
    // Inference
    // ------------------------------------------------------------------

    private void OnFrameInputReady(CameraFrameProvider.CameraFrameInfo frameInfo, float[] chwRgb)
    {
        FramesReceived++;

        if (!modelReady || worker == null || chwRgb == null)
            return;

        if (readbackPending)
        {
            SkippedFrames++;
            return;
        }

        try
        {
            // chwRgb is reused by the provider; the tensor constructor copies it.
            pendingInputTensor?.Dispose();
            pendingInputTensor = new Tensor<float>(new TensorShape(1, 3, InputSize, InputSize), chwRgb);

            scheduledFrameNumber = frameInfo.FrameNumber;
            scheduledVisibleRegion = frameInfo.VisibleRegion;
            scheduledRotation = frameInfo.RotationDegrees;
            UpdateInputPreview(chwRgb);

            inferenceStartedAt = Time.realtimeSinceStartup;
            worker.Schedule(pendingInputTensor);

            scoresOutput = worker.PeekOutput(scoresOutputName) as Tensor<float>;
            boxesOutput = worker.PeekOutput(boxesOutputName) as Tensor<float>;

            if (scoresOutput == null || boxesOutput == null)
                throw new InvalidOperationException(
                    $"Model outputs not found. Expected '{scoresOutputName}' and '{boxesOutputName}'.");

            scoresOutput.ReadbackRequest();
            boxesOutput.ReadbackRequest();
            readbackPending = true;
            runtimeStatus = "Inference running";
        }
        catch (Exception exception)
        {
            runtimeStatus = "Inference error — see Console";
            Debug.LogError($"[PersonDetectionManager] Could not schedule inference: {exception}", this);
            readbackPending = false;
            pendingInputTensor?.Dispose();
            pendingInputTensor = null;
        }
    }

    private void TryCompleteReadback()
    {
        if (scoresOutput == null || boxesOutput == null ||
            !scoresOutput.IsReadbackRequestDone() ||
            !boxesOutput.IsReadbackRequestDone())
            return;

        try
        {
            // Both ReadbackRequest operations have completed before this
            // method is called, so DownloadToArray reads the CPU copies without
            // waiting for GPU work on the main thread.
            float[] scores = scoresOutput.DownloadToArray();
            float[] boxes = boxesOutput.DownloadToArray();

            if (scores.Length < QueryCount * ClassCount || boxes.Length < QueryCount * 4)
                throw new InvalidOperationException(
                    $"Unexpected output sizes. scores={scores.Length}, boxes={boxes.Length}. " +
                    "Expected at least 900 and 1200 float values.");

            DecodePersonDetections(scores, boxes);
            MapDetectionsToViewport();
            InferenceCount++;
            LastInferenceMs = (Time.realtimeSinceStartup - inferenceStartedAt) * 1000f;

            if (lastInferenceCompletedAt > 0f)
            {
                float interval = Time.realtimeSinceStartup - lastInferenceCompletedAt;
                if (interval > 0f)
                    InferenceFps = 1f / interval;
            }

            lastInferenceCompletedAt = Time.realtimeSinceStartup;
            runtimeStatus = $"Detecting — {detections.Count} person(s)";
            DetectionsUpdated?.Invoke(detections);
        }
        catch (Exception exception)
        {
            runtimeStatus = "Output decode error — see Console";
            Debug.LogError($"[PersonDetectionManager] Could not decode model outputs: {exception}", this);
            detections.Clear();
        }
        finally
        {
            readbackPending = false;
            scoresOutput = null;
            boxesOutput = null;
            pendingInputTensor?.Dispose();
            pendingInputTensor = null;
        }
    }

    /// <summary>
    /// Decodes person boxes in DISPLAY-IMAGE normalized coordinates (what the
    /// detector saw), applies confidence filtering and NMS.
    /// </summary>
    private void DecodePersonDetections(float[] scores, float[] boxes)
    {
        var candidates = new List<PersonDetection>(QueryCount);

        for (int query = 0; query < QueryCount; query++)
        {
            float confidence = scores[query * ClassCount + PersonClassIndex];
            if (confidence < confidenceThreshold)
                continue;

            int boxOffset = query * 4;
            float centerX = boxes[boxOffset];
            float centerY = boxes[boxOffset + 1];
            float width = boxes[boxOffset + 2];
            float height = boxes[boxOffset + 3];

            if (!IsFinite(centerX) || !IsFinite(centerY) ||
                !IsFinite(width) || !IsFinite(height) ||
                width <= 0f || height <= 0f)
                continue;

            float xMin = Mathf.Clamp01(centerX - width * 0.5f);
            float yMin = Mathf.Clamp01(centerY - height * 0.5f);
            float xMax = Mathf.Clamp01(centerX + width * 0.5f);
            float yMax = Mathf.Clamp01(centerY + height * 0.5f);

            if (xMax <= xMin || yMax <= yMin)
                continue;

            candidates.Add(new PersonDetection(
                scheduledFrameNumber,
                new Rect(xMin, yMin, xMax - xMin, yMax - yMin),
                confidence));
        }

        candidates.Sort((a, b) => b.Confidence.CompareTo(a.Confidence));
        detections.Clear();

        for (int i = 0; i < candidates.Count && detections.Count < maxDetections; i++)
        {
            bool overlapsKeptDetection = false;
            for (int j = 0; j < detections.Count; j++)
            {
                if (IntersectionOverUnion(candidates[i].NormalizedBox, detections[j].NormalizedBox) > nmsIoUThreshold)
                {
                    overlapsKeptDetection = true;
                    break;
                }
            }

            if (!overlapsKeptDetection)
                detections.Add(candidates[i]);
        }
    }

    /// <summary>
    /// Converts boxes from display-image coordinates to viewport coordinates
    /// using the visible region captured with the frame, clipping boxes that
    /// extend beyond the screen and dropping ones that are off-screen.
    /// </summary>
    private void MapDetectionsToViewport()
    {
        Rect visible = scheduledVisibleRegion;

        for (int i = detections.Count - 1; i >= 0; i--)
        {
            PersonDetection detection = detections[i];
            Rect box = detection.NormalizedBox;

            if (!DisplayFrameMapper.TryMapToViewport(
                    box.xMin, box.yMin, box.xMax, box.yMax,
                    visible.x, visible.y, visible.width, visible.height,
                    MinVisibleBoxSize,
                    out float xMin, out float yMin, out float xMax, out float yMax))
            {
                detections.RemoveAt(i);
                continue;
            }

            detection.NormalizedBox = new Rect(xMin, yMin, xMax - xMin, yMax - yMin);
            detections[i] = detection;
        }
    }

    private static float IntersectionOverUnion(Rect a, Rect b)
    {
        float xMin = Mathf.Max(a.xMin, b.xMin);
        float yMin = Mathf.Max(a.yMin, b.yMin);
        float xMax = Mathf.Min(a.xMax, b.xMax);
        float yMax = Mathf.Min(a.yMax, b.yMax);
        float intersection = Mathf.Max(0f, xMax - xMin) * Mathf.Max(0f, yMax - yMin);
        float union = a.width * a.height + b.width * b.height - intersection;
        return union > 0f ? intersection / union : 0f;
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    // ------------------------------------------------------------------
    // Diagnostics
    // ------------------------------------------------------------------

    private void UpdateInputPreview(float[] chwRgb)
    {
        if (!showInputPreview)
            return;

        if (previewTexture == null)
        {
            previewTexture = new Texture2D(PreviewSize, PreviewSize, TextureFormat.RGB24, false)
            {
                name = "Detector input preview",
                filterMode = FilterMode.Bilinear
            };
            previewBytes = new byte[PreviewSize * PreviewSize * 3];
        }

        const int stride = InputSize / PreviewSize;
        const int plane = InputSize * InputSize;

        for (int py = 0; py < PreviewSize; py++)
        {
            // Texture2D row 0 is the bottom, the buffer's row 0 is the top.
            int sourceRow = (PreviewSize - 1 - py) * stride;
            for (int px = 0; px < PreviewSize; px++)
            {
                int s = sourceRow * InputSize + px * stride;
                int d = (py * PreviewSize + px) * 3;
                previewBytes[d] = (byte)(Mathf.Clamp01(chwRgb[s]) * 255f + 0.5f);
                previewBytes[d + 1] = (byte)(Mathf.Clamp01(chwRgb[plane + s]) * 255f + 0.5f);
                previewBytes[d + 2] = (byte)(Mathf.Clamp01(chwRgb[2 * plane + s]) * 255f + 0.5f);
            }
        }

        previewTexture.LoadRawTextureData(previewBytes);
        previewTexture.Apply(false);
    }

    private void OnGUI()
    {
        if (showDetectionOverlay)
        {
            Color previousColor = GUI.color;
            GUI.color = Color.green;

            // Boxes are already viewport-normalized with a top-left origin,
            // which matches IMGUI. Map them into the AR camera's pixel rect
            // (not necessarily the whole display) and do not flip Y.
            Rect cameraRect = arCamera != null
                ? arCamera.pixelRect
                : new Rect(0f, 0f, Screen.width, Screen.height);
            float guiTop = Screen.height - cameraRect.yMax;

            for (int i = 0; i < detections.Count; i++)
            {
                PersonDetection detection = detections[i];
                Rect box = detection.NormalizedBox;
                Rect screenRect = new Rect(
                    cameraRect.xMin + box.xMin * cameraRect.width,
                    guiTop + box.yMin * cameraRect.height,
                    box.width * cameraRect.width,
                    box.height * cameraRect.height);

                GUI.Box(screenRect, $"PERSON {detection.Confidence:0.00}");
            }

            GUI.color = previousColor;
        }

        if (showDiagnostics)
        {
            const float width = 300f;
            const float height = 142f;
            // Keep diagnostics below the top-row game controls.
            const float diagnosticsTop = 112f;
            GUI.Box(new Rect(Screen.width - width - 12f, diagnosticsTop, width, height), "PERSON DETECTION");
            GUI.Label(new Rect(Screen.width - width, diagnosticsTop + 26f, width - 20f, height - 30f),
                $"Status: {runtimeStatus}\nBackend: {backendName}\n" +
                $"Frames: {FramesReceived} | Inferences: {InferenceCount}\n" +
                $"Camera acquired: {(frameProvider != null ? frameProvider.AcquiredFrameCount : 0)} | Unavailable: {(frameProvider != null ? frameProvider.UnavailableFrameCount : 0)}\n" +
                $"Conversion failures: {(frameProvider != null ? frameProvider.ConversionFailureCount : 0)}\n" +
                $"People: {detections.Count} | Skipped: {SkippedFrames}\n" +
                $"Inference: {LastInferenceMs:0.0} ms | {InferenceFps:0.0} FPS\n" +
                $"Init ms: load {modelLoadMs:0} | worker {workerCreateMs:0} | warm-up {warmupMs:0} | ready @ {readyAtSeconds:0.0}s\n" +
                $"Rotate: {scheduledRotation} | Visible: {scheduledVisibleRegion.width:0.00} x {scheduledVisibleRegion.height:0.00}");

            if (showInputPreview && previewTexture != null)
            {
                float previewTop = diagnosticsTop + height + 6f;
                Rect previewRect = new Rect(Screen.width - width - 12f, previewTop, PreviewSize, PreviewSize);
                GUI.DrawTexture(previewRect, previewTexture, ScaleMode.StretchToFill, false);
                GUI.Label(new Rect(previewRect.xMax + 6f, previewTop, width - PreviewSize - 6f, 60f),
                    "DETECTOR INPUT\n(people must be\nupright)");
            }
        }
    }

    public float GetConfidenceThreshold() => confidenceThreshold;

    /// <summary>Lets the game HUD hide the green debug boxes and the diagnostics panel.</summary>
    public void SetDebugVisible(bool boxes, bool diagnostics)
    {
        showDetectionOverlay = boxes;
        showDiagnostics = diagnostics;
    }

    /// <summary>Timestamp (Time.realtimeSinceStartup) when the latest detections were produced.</summary>
    public float LastDetectionTime => lastInferenceCompletedAt;

    private void ReleaseRuntime()
    {
        modelReady = false;
        readbackPending = false;
        scoresOutput = null;
        boxesOutput = null;

        pendingInputTensor?.Dispose();
        pendingInputTensor = null;

        warmupInput?.Dispose();
        warmupInput = null;

        worker?.Dispose();
        worker = null;
    }
}
