using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.InferenceEngine;

/// <summary>
/// Runs the Apache-2.0 D-FINE nano person detector through Sentis.
/// Expected model: tinylens/face-hand-person-detector-small/onnx/model.onnx
/// Input: pixel_values [1,3,640,640], RGB float in [0,1].
/// Outputs: scores [1,300,3] (face, hand, person) and boxes [1,300,4]
/// (normalized cx,cy,width,height).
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

    [Header("Overlay camera")]
    [SerializeField] private Camera arCamera;

    [Header("Diagnostics")]
    [SerializeField] private bool showDetectionOverlay = true;
    [SerializeField] private bool showDiagnostics = true;

    private const int InputSize = 640;
    private const int QueryCount = 300;
    private const int ClassCount = 3;
    private const int PersonClassIndex = 2;

    private Worker worker;
    private Tensor<float> inputTensor;
    private Tensor<float> scoresOutput;
    private Tensor<float> boxesOutput;
    private bool readbackPending;
    private bool hasStarted;
    private float inferenceStartedAt;
    private float lastInferenceCompletedAt;
    private string runtimeStatus = "Waiting for model";
    private string backendName = "Not initialized";
    private float modelLoadMs;
    private float workerCreateMs;
    private float inputTensorCreateMs;
    private float initializationTotalMs;
    private readonly List<PersonDetection> detections = new List<PersonDetection>(20);

    public int FramesReceived { get; private set; }
    public int InferenceCount { get; private set; }
    public int SkippedFrames { get; private set; }
    public float LastFrameIntervalMs { get; private set; }
    public float LastInferenceMs { get; private set; }
    public float InferenceFps { get; private set; }
    public bool ModelConfigured => worker != null;
    public IReadOnlyList<PersonDetection> Detections => detections;
    public string RuntimeStatus => runtimeStatus;

    public event Action<IReadOnlyList<PersonDetection>> DetectionsUpdated;

    [Serializable]
    public struct PersonDetection
    {
        public int FrameNumber;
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
            frameProvider.FrameImageCaptured += OnFrameImageCaptured;

        if (hasStarted && worker == null)
            InitializeModel();
    }

    private void Start()
    {
        hasStarted = true;
        InitializeModel();
    }

    private void OnDisable()
    {
        if (frameProvider != null)
            frameProvider.FrameImageCaptured -= OnFrameImageCaptured;

        ReleaseRuntime();
    }

    private void Update()
    {
        if (readbackPending)
            TryCompleteReadback();
    }

    private void InitializeModel()
    {
        if (modelAsset == null)
        {
            runtimeStatus = "Model missing — import and assign model.onnx";
            Debug.LogWarning("[PersonDetectionManager] Assign the D-FINE person detector ModelAsset in the Inspector.", this);
            return;
        }

        var initializationWatch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var phaseWatch = System.Diagnostics.Stopwatch.StartNew();
            Model runtimeModel = ModelLoader.Load(modelAsset);
            modelLoadMs = (float)phaseWatch.Elapsed.TotalMilliseconds;

            BackendType backend = preferGpu && SystemInfo.supportsComputeShaders
                ? BackendType.GPUCompute
                : BackendType.CPU;

            phaseWatch.Restart();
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
            workerCreateMs = (float)phaseWatch.Elapsed.TotalMilliseconds;

            backendName = backend.ToString();
            phaseWatch.Restart();
            inputTensor = new Tensor<float>(new TensorShape(1, 3, InputSize, InputSize));
            inputTensorCreateMs = (float)phaseWatch.Elapsed.TotalMilliseconds;
            initializationTotalMs = (float)initializationWatch.Elapsed.TotalMilliseconds;
            runtimeStatus = "Model ready — waiting for camera frames";
            Debug.Log($"[PersonDetectionManager] Model loaded. Backend: {backendName}", this);
        }
        catch (Exception exception)
        {
            runtimeStatus = "Model load failed — see Console";
            Debug.LogError($"[PersonDetectionManager] Sentis model initialization failed: {exception}", this);
            ReleaseRuntime();
        }
    }

    private void OnFrameImageCaptured(CameraFrameProvider.CameraFrameInfo frameInfo, Texture2D image)
    {
        FramesReceived++;

        if (worker == null || inputTensor == null || image == null)
            return;

        if (readbackPending)
        {
            SkippedFrames++;
            return;
        }

        try
        {
            // The camera provider supplies an RGB24 640x640 texture. Sentis
            // converts it to NCHW float values normalized to [0,1].
            TextureConverter.ToTensor(image, inputTensor);

            inferenceStartedAt = Time.realtimeSinceStartup;
            worker.Schedule(inputTensor);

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
        }
    }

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
                FramesReceived,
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

    private void OnGUI()
    {
        if (showDetectionOverlay)
        {
            Color previousColor = GUI.color;
            GUI.color = Color.green;

            for (int i = 0; i < detections.Count; i++)
            {
                PersonDetection detection = detections[i];
                Rect box = detection.NormalizedBox;
                // Model boxes use normalized image coordinates with an origin at
                // the top-left. IMGUI also uses a top-left origin. Map into the
                // AR camera viewport rather than the full display, and do not
                // invert Y a second time.
                Rect cameraRect = arCamera != null
                    ? arCamera.pixelRect
                    : new Rect(0f, 0f, Screen.width, Screen.height);
                float guiTop = Screen.height - cameraRect.yMax;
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
            const float height = 126f;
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
                $"Init ms: model {modelLoadMs:0} | worker {workerCreateMs:0} | tensor {inputTensorCreateMs:0} | total {initializationTotalMs:0}");
        }
    }

    public float GetConfidenceThreshold() => confidenceThreshold;

    private void ReleaseRuntime()
    {
        readbackPending = false;
        scoresOutput = null;
        boxesOutput = null;

        inputTensor?.Dispose();
        inputTensor = null;

        worker?.Dispose();
        worker = null;
    }
}
