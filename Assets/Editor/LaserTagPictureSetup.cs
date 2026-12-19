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
// builds the image library from Assets/Markers/LaserTagMarker.png, adds the
// image tracking manager to the XR Origin, and adds a SCAN PICTURE button.
public static class LaserTagPictureSetup
{
    const string MarkerPath = "Assets/Markers/LaserTagMarker.png";
    const string LibraryPath = "Assets/Markers/LaserTagImages.asset";
    const float MarkerWidthMeters = 0.20f;   // print the picture exactly this wide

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

        AssetDatabase.ImportAsset(MarkerPath);
        Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(MarkerPath);
        if (tex == null)
        {
            Debug.LogError("LaserTag: " + MarkerPath + " not found.");
            return;
        }

        // Image library with the one picture, 20 cm wide.
        var lib = AssetDatabase.LoadAssetAtPath<XRReferenceImageLibrary>(LibraryPath);
        if (lib == null)
        {
            lib = ScriptableObject.CreateInstance<XRReferenceImageLibrary>();
            AssetDatabase.CreateAsset(lib, LibraryPath);
        }
        while (lib.count > 0) lib.RemoveAt(0);
        lib.Add();
        lib.SetName(0, "LaserTagMarker");
        lib.SetTexture(0, tex, true);
        lib.SetSpecifySize(0, true);
        lib.SetSize(0, new Vector2(MarkerWidthMeters, MarkerWidthMeters));
        EditorUtility.SetDirty(lib);
        AssetDatabase.SaveAssets();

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
