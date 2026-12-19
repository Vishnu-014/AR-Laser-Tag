using UnityEngine;
using UnityEngine.XR.ARFoundation;

/// <summary>
/// Milestone M2 integration boundary. This component measures and exposes
/// camera-frame cadence while a compatible person-detection model is selected
/// and integrated. It deliberately does not fabricate detections.
/// </summary>
[DisallowMultipleComponent]
public sealed class PersonDetectionManager : MonoBehaviour
{
    [SerializeField] private CameraFrameProvider frameProvider;
    [SerializeField, Range(0.05f, 0.95f)] private float confidenceThreshold = 0.45f;

    public int FramesReceived { get; private set; }
    public float LastFrameIntervalMs { get; private set; }
    public bool ModelConfigured => false; // Set true only when a validated model/runtime is integrated.

    private double previousCaptureTime;

    private void Awake()
    {
        if (frameProvider == null)
            frameProvider = FindFirstObjectByType<CameraFrameProvider>();
    }

    private void OnEnable()
    {
        if (frameProvider != null)
            frameProvider.FrameMetadataCaptured += OnFrameMetadata;
    }

    private void OnDisable()
    {
        if (frameProvider != null)
            frameProvider.FrameMetadataCaptured -= OnFrameMetadata;
    }

    private void OnFrameMetadata(CameraFrameProvider.CameraFrameInfo info)
    {
        FramesReceived++;
        if (previousCaptureTime > 0)
            LastFrameIntervalMs = (float)((info.CaptureTime - previousCaptureTime) * 1000.0);
        previousCaptureTime = info.CaptureTime;
    }

    public float GetConfidenceThreshold() => confidenceThreshold;
}
