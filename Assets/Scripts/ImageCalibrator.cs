using System;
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

    // Runtime poster (see PosterShare): a photo added to a new image library
    // while the app runs. The library is swapped in once ARCore accepts it.
    MutableRuntimeReferenceImageLibrary pendingLib;
    AddReferenceImageJobState pendingJob;
    bool adding;
    Action<bool, string> addDone;

    // Adds a photo as the picture to scan. widthMeters = real width of what the
    // photo shows (0 = unknown, ARCore estimates it). done(true, "") when ARCore
    // accepted it, done(false, reason) when it cannot be used.
    public bool AddPoster(Texture2D tex, float widthMeters, string imageName, Action<bool, string> done)
    {
        if (imageManager == null || tex == null)
        {
            if (done != null) done(false, "Picture tracking is not set up. Run LaserTag > 5 in Unity.");
            return false;
        }
        if (adding)
        {
            if (done != null) done(false, "Still checking the previous poster.");
            return false;
        }

        try
        {
            // CreateRuntimeLibrary and the referenceLibrary setter are marked
            // obsolete in AR Foundation 6.7 (async replacements exist) but still
            // work. Kept on purpose so this compiles on the project's 6.7.1;
            // moving to the async versions is a later clean-up.
#pragma warning disable CS0618
            var lib = imageManager.CreateRuntimeLibrary() as MutableRuntimeReferenceImageLibrary;
#pragma warning restore CS0618
            if (lib == null)
            {
                if (done != null) done(false, "This phone cannot add pictures while the app is running.");
                return false;
            }
            pendingJob = lib.ScheduleAddImageWithValidationJob(
                tex, imageName, widthMeters > 0f ? (float?)widthMeters : null);
            pendingLib = lib;
            addDone = done;
            adding = true;
            return true;
        }
        catch (Exception e)
        {
            if (done != null) done(false, "Poster error: " + e.Message);
            return false;
        }
    }

    void CheckPendingPoster()
    {
        AddReferenceImageJobStatus st = pendingJob.status;
        if (st == AddReferenceImageJobStatus.None || st == AddReferenceImageJobStatus.Pending) return;

        adding = false;
        Action<bool, string> cb = addDone;
        addDone = null;

        if (st == AddReferenceImageJobStatus.Success)
        {
            try
            {
#pragma warning disable CS0618
                imageManager.referenceLibrary = pendingLib;
#pragma warning restore CS0618
            }
            catch (Exception e)
            {
                if (cb != null) cb(false, "Could not use the poster: " + e.Message);
                return;
            }
            if (cb != null) cb(true, "");
        }
        else
        {
            string why = st == AddReferenceImageJobStatus.ErrorInvalidImage
                ? "Not enough detail to recognise (too plain, blurry or too small)."
                : "ARCore could not add the picture.";
            if (cb != null) cb(false, why);
        }
    }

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
        if (adding) CheckPendingPoster();

        if (!scanning || imageManager == null) return;

        if (Time.time - scanStart > scanTimeout)
        {
            scanning = false;
            net.extraStatus = "Picture not found. Check light and print size, then tap SCAN PICTURE again.";
            return;
        }

        ARTrackedImage found = null;
        // AR Foundation 6: the collection gives the tracked images directly.
        foreach (ARTrackedImage image in imageManager.trackables)
        {
            if (image.trackingState == TrackingState.Tracking) { found = image; break; }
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
