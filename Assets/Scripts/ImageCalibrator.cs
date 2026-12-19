using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

// Calibrates by scanning a printed picture instead of tapping CALIBRATE.
// Both phones scan the SAME picture, so they get the same zero point and the
// same forward direction. Scan again at any time to re-sync after drift.
//
// The "picture" can be the printed LaserTagMarker, or any detailed poster or
// object already in the room (see LaserTagPictureSetup). It must stay in the
// same place and be flat (on a wall, or upright).
public class ImageCalibrator : MonoBehaviour
{
    public ARTrackedImageManager imageManager;
    public NetManager net;
    public float holdSeconds = 1.0f;   // keep the picture in view this long
    public float scanTimeout = 20f;    // give up after this many seconds

    bool scanning;
    float seenFor, scanStart;

    // Hook to the SCAN PICTURE button.
    public void StartScan()
    {
        scanning = true;
        seenFor = 0f;
        scanStart = Time.time;
        net.extraStatus = "Scanning: aim at the picture from about 0.5 to 1 m";
    }

    void Update()
    {
        if (!scanning || imageManager == null) return;

        if (Time.time - scanStart > scanTimeout)
        {
            scanning = false;
            net.extraStatus = "Picture not found. Check light and print size, then tap SCAN PICTURE again.";
            return;
        }

        ARTrackedImage found = null;
        foreach (var kv in imageManager.trackables)
        {
            if (kv.Value.trackingState == TrackingState.Tracking) { found = kv.Value; break; }
        }

        if (found == null) { seenFor = 0f; return; }

        seenFor += Time.deltaTime;
        if (seenFor < holdSeconds) return;

        Transform t = found.transform;

        // Direction the picture faces (its normal), flattened to the floor plane.
        Vector3 n = t.up;
        Vector3 flat = new Vector3(n.x, 0f, n.z);
        if (flat.magnitude < 0.5f)
        {
            // Picture lying flat: use its own forward axis instead.
            Vector3 f = t.forward;
            flat = new Vector3(f.x, 0f, f.z);
        }
        float yaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;

        net.CalibrateFromPose(t.position, yaw);
        scanning = false;
        net.extraStatus = "Calibrated from the picture. Tap SCAN PICTURE again any time to re-sync.";
    }
}
