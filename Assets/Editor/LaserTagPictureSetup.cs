using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEditor.XR.ARSubsystems;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

// Adds picture-scan calibration to the open scene (Assets/Scenes/Main):
// builds the image library, adds the image tracking manager to the XR Origin,
// and adds a SCAN PICTURE button.
//
// Which picture is used:
//   1. Your own photo of a poster or object in the room: put it in
//      Assets/Markers and name it  RoomPoster_<width>cm.jpg  (or .png), for
//      example  RoomPoster_60cm.jpg  = a poster that is 60 cm wide in real life.
//      If you leave out the width (RoomPoster.jpg) the size is unknown and
//      ARCore estimates it, which is less accurate.
//   2. Otherwise the printed LaserTagMarker.png (20 cm wide).
public static class LaserTagPictureSetup
{
    const string MarkerPath = "Assets/Markers/LaserTagMarker.png";
    const string LibraryPath = "Assets/Markers/LaserTagImages.asset";
    const float MarkerWidthMeters = 0.20f;   // printed picture: print exactly this wide

    // Finds Assets/Markers/RoomPoster*.jpg|jpeg|png. Returns null if none.
    static string FindRoomPoster()
    {
        string[] guids = AssetDatabase.FindAssets("RoomPoster t:Texture2D", new[] { "Assets/Markers" });
        foreach (string g in guids)
        {
            string p = AssetDatabase.GUIDToAssetPath(g);
            if (System.IO.Path.GetFileName(p).StartsWith("RoomPoster")) return p;
        }
        return null;
    }

    // "RoomPoster_60cm.jpg" -> 0.60. Returns 0 when no width is in the name.
    static float WidthFromName(string path)
    {
        var m = System.Text.RegularExpressions.Regex.Match(
            System.IO.Path.GetFileNameWithoutExtension(path), @"_(\d+(?:\.\d+)?)cm$");
        if (!m.Success) return 0f;
        float cm;
        if (!float.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out cm)) return 0f;
        return cm / 100f;
    }

    [MenuItem("LaserTag/5 Add picture calibration")]
    public static void AddPictureCalibration()
    {
        NetManager net = Object.FindAnyObjectByType<NetManager>();
        GameObject canvasGo = GameObject.Find("Canvas");
        Unity.XR.CoreUtils.XROrigin origin = Object.FindAnyObjectByType<Unity.XR.CoreUtils.XROrigin>();
        if (net == null || canvasGo == null || origin == null)
        {
            Debug.LogError("LaserTag: open Assets/Scenes/Main and run steps 2 and 3 first.");
            return;
        }

        string picturePath = FindRoomPoster();
        float widthMeters;
        if (picturePath != null)
        {
            widthMeters = WidthFromName(picturePath);
        }
        else
        {
            picturePath = MarkerPath;
            widthMeters = MarkerWidthMeters;
        }

        AssetDatabase.ImportAsset(picturePath);
        Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(picturePath);
        if (tex == null)
        {
            Debug.LogError("LaserTag: " + picturePath + " not found.");
            return;
        }

        // Image library with the one picture.
        var lib = AssetDatabase.LoadAssetAtPath<XRReferenceImageLibrary>(LibraryPath);
        if (lib == null)
        {
            lib = ScriptableObject.CreateInstance<XRReferenceImageLibrary>();
            AssetDatabase.CreateAsset(lib, LibraryPath);
        }
        while (lib.count > 0) lib.RemoveAt(0);
        lib.Add();
        lib.SetName(0, System.IO.Path.GetFileNameWithoutExtension(picturePath));
        lib.SetTexture(0, tex, true);
        if (widthMeters > 0f)
        {
            // Keep the photo's own proportions; only the width is known.
            float height = widthMeters * tex.height / tex.width;
            lib.SetSpecifySize(0, true);
            lib.SetSize(0, new Vector2(widthMeters, height));
        }
        else
        {
            lib.SetSpecifySize(0, false);
        }
        EditorUtility.SetDirty(lib);
        AssetDatabase.SaveAssets();
        Debug.Log("LaserTag: using picture " + picturePath +
                  (widthMeters > 0f ? " (" + (widthMeters * 100f) + " cm wide)" : " (size unknown, less accurate)"));

        // Image tracking on the XR Origin.
        var manager = origin.GetComponent<ARTrackedImageManager>();
        if (manager == null) manager = origin.gameObject.AddComponent<ARTrackedImageManager>();
#pragma warning disable CS0618   // setter is obsolete in AR Foundation 6.7 but still works
        manager.referenceLibrary = lib;
#pragma warning restore CS0618
        EditorUtility.SetDirty(manager);

        // The calibrator, next to NetManager.
        var cal = net.GetComponent<ImageCalibrator>();
        if (cal == null) cal = net.gameObject.AddComponent<ImageCalibrator>();
        cal.imageManager = manager;
        cal.net = net;
        EditorUtility.SetDirty(cal);

        // Poster sharing: the host photographs any poster and the other phones download it.
        var share = net.GetComponent<PosterShare>();
        if (share == null) share = net.gameObject.AddComponent<PosterShare>();
        share.net = net;
        share.calibrator = cal;
        share.cameraManager = Object.FindAnyObjectByType<ARCameraManager>();
        if (share.cameraManager != null) share.viewCamera = share.cameraManager.GetComponent<Camera>();

        // Three buttons stacked at the bottom-left (clear of FIRE in the middle and
        // the detection panel at the top right). Bottom to top:
        // SCAN PICTURE, WIDTH, SET POSTER.
        Text scanLabel, widthLabel, posterLabel;
        EnsureButton(canvasGo.transform, "ScanButton", "SCAN PICTURE", 150,
                     new Color(0.55f, 0.25f, 0.75f, 0.9f), cal.StartScan, out scanLabel);
        EnsureButton(canvasGo.transform, "WidthButton", "WIDTH: AUTO", 262,
                     new Color(0.25f, 0.35f, 0.45f, 0.9f), share.OnWidthPressed, out widthLabel);
        EnsureButton(canvasGo.transform, "SetPosterButton", "SET POSTER", 374,
                     new Color(0.85f, 0.45f, 0.1f, 0.9f), share.OnSetPosterPressed, out posterLabel);
        share.widthLabel = widthLabel;
        share.setPosterLabel = posterLabel;
        share.frameGuide = EnsureFrameGuide(canvasGo.transform);
        EditorUtility.SetDirty(share);

        EditorSceneManager.MarkSceneDirty(net.gameObject.scene);
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("LaserTag: picture calibration added and scene saved.");
    }

    // Creates a bottom-left button, or moves and relabels it if it already exists.
    // The click handler is added only once, so running the menu again is safe.
    static void EnsureButton(Transform canvas, string name, string text, float y, Color color,
                             UnityAction onClick, out Text label)
    {
        Transform existing = canvas.Find(name);
        GameObject go;
        bool isNew = existing == null;
        if (isNew)
        {
            go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(canvas, false);

            var txtGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            txtGo.transform.SetParent(go.transform, false);
            var trt = txtGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = trt.offsetMax = Vector2.zero;
            var t = txtGo.GetComponent<Text>();
            t.text = text;
            t.alignment = TextAnchor.MiddleCenter;
            t.fontSize = 34;
            t.color = Color.white;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
        else
        {
            go = existing.gameObject;
        }

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = Vector2.zero;
        rt.anchoredPosition = new Vector2(20f, y);
        rt.sizeDelta = new Vector2(360f, 100f);
        go.GetComponent<Image>().color = color;

        label = go.transform.Find("Label") != null ? go.transform.Find("Label").GetComponent<Text>() : null;
        if (label != null) label.fontSize = 34;

        if (isNew)
            UnityEventTools.AddPersistentListener(go.GetComponent<Button>().onClick, onClick);
        EditorUtility.SetDirty(go);
    }

    // A square outline (four thin bars) in the middle of the screen. PosterShare
    // sizes and shows it while the host is lining up the poster.
    static RectTransform EnsureFrameGuide(Transform canvas)
    {
        Transform existing = canvas.Find("PosterFrame");
        if (existing != null) return existing.GetComponent<RectTransform>();

        var go = new GameObject("PosterFrame", typeof(RectTransform));
        go.transform.SetParent(canvas, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(600f, 600f);

        Color c = new Color(1f, 0.85f, 0.1f, 0.95f);
        Bar(go.transform, "Top",    new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1f),   new Vector2(0, 8), c);
        Bar(go.transform, "Bottom", new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0f),   new Vector2(0, 8), c);
        Bar(go.transform, "Left",   new Vector2(0, 0), new Vector2(0, 1), new Vector2(0f, 0.5f),   new Vector2(8, 0), c);
        Bar(go.transform, "Right",  new Vector2(1, 0), new Vector2(1, 1), new Vector2(1f, 0.5f),   new Vector2(8, 0), c);

        go.SetActive(false);
        return rt;
    }

    static void Bar(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax,
                    Vector2 pivot, Vector2 size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = size;
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;   // never block taps on the buttons underneath
    }
}
