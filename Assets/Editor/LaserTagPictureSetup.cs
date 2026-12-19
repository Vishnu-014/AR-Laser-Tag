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
        NetManager net = Object.FindFirstObjectByType<NetManager>();
        GameObject canvasGo = GameObject.Find("Canvas");
        Unity.XR.CoreUtils.XROrigin origin = Object.FindFirstObjectByType<Unity.XR.CoreUtils.XROrigin>();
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
        manager.referenceLibrary = lib;
        EditorUtility.SetDirty(manager);

        // The calibrator, next to NetManager.
        var cal = net.GetComponent<ImageCalibrator>();
        if (cal == null) cal = net.gameObject.AddComponent<ImageCalibrator>();
        cal.imageManager = manager;
        cal.net = net;
        EditorUtility.SetDirty(cal);

        // SCAN PICTURE button under the other three.
        if (canvasGo.transform.Find("ScanButton") == null)
        {
            var go = new GameObject("ScanButton", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(canvasGo.transform, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0, -490);
            rt.sizeDelta = new Vector2(500, 120);
            go.GetComponent<Image>().color = new Color(0.55f, 0.25f, 0.75f, 0.9f);

            var txtGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            txtGo.transform.SetParent(go.transform, false);
            var trt = txtGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = trt.offsetMax = Vector2.zero;
            var txt = txtGo.GetComponent<Text>();
            txt.text = "SCAN PICTURE";
            txt.alignment = TextAnchor.MiddleCenter;
            txt.fontSize = 44;
            txt.color = Color.white;
            txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            UnityEventTools.AddPersistentListener(go.GetComponent<Button>().onClick,
                                                  new UnityAction(cal.StartScan));
        }

        EditorSceneManager.MarkSceneDirty(net.gameObject.scene);
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("LaserTag: picture calibration added and scene saved.");
    }
}
