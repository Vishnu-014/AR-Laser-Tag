using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// Adds the HOST / JOIN / CALIBRATE buttons, status text and the networking
// object to the scene that is currently open (Assets/Scenes/Main).
public static class LaserTagMultiplayerSetup
{
    [MenuItem("LaserTag/3 Add multiplayer (host and join)")]
    public static void AddMultiplayer()
    {
        if (Object.FindFirstObjectByType<NetManager>() != null)
        {
            Debug.Log("LaserTag: multiplayer is already in this scene.");
            return;
        }

        Camera cam = Camera.main;
        if (cam == null) cam = Object.FindFirstObjectByType<Camera>();
        GameObject canvasGo = GameObject.Find("Canvas");
        if (cam == null || canvasGo == null)
        {
            Debug.LogError("LaserTag: open Assets/Scenes/Main first (it needs the camera and Canvas " +
                           "made by 'LaserTag > 2 Create game scene').");
            return;
        }

        EnsureFolder("Assets/Prefabs");
        EnsureFolder("Assets/Materials");

        // Avatar: a 1 m tall capsule that stands for the other player.
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var mat = new Material(shader) { color = Color.white };
        AssetDatabase.CreateAsset(mat, "Assets/Materials/Avatar.mat");

        var capsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        capsule.name = "Avatar";
        capsule.transform.localScale = new Vector3(0.4f, 0.5f, 0.4f);
        capsule.GetComponent<Renderer>().sharedMaterial = mat;
        var avatarPrefab = PrefabUtility.SaveAsPrefabAsset(capsule, "Assets/Prefabs/Avatar.prefab");
        Object.DestroyImmediate(capsule);

        // Status text at the top.
        var statusGo = new GameObject("StatusText", typeof(RectTransform), typeof(Text));
        statusGo.transform.SetParent(canvasGo.transform, false);
        var srt = statusGo.GetComponent<RectTransform>();
        srt.anchorMin = srt.anchorMax = new Vector2(0.5f, 1f);
        srt.anchoredPosition = new Vector2(0, -150);
        srt.sizeDelta = new Vector2(1040, 220);
        var status = statusGo.GetComponent<Text>();
        status.alignment = TextAnchor.UpperCenter;
        status.fontSize = 40;
        status.color = Color.white;
        status.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        status.text = "";

        // Networking object.
        var netGo = new GameObject("Net");
        var net = netGo.AddComponent<NetManager>();
        net.arCamera = cam;
        net.avatarPrefab = avatarPrefab;
        net.statusText = status;

        // Buttons.
        MakeButton(canvasGo.transform, "HostButton", "HOST", new Vector2(-350, -340),
                   new Color(0.15f, 0.4f, 0.85f, 0.9f), new UnityAction(net.StartHost));
        MakeButton(canvasGo.transform, "JoinButton", "JOIN", new Vector2(0, -340),
                   new Color(0.1f, 0.65f, 0.3f, 0.9f), new UnityAction(net.StartJoin));
        MakeButton(canvasGo.transform, "CalibrateButton", "CALIBRATE", new Vector2(350, -340),
                   new Color(0.9f, 0.55f, 0.1f, 0.9f), new UnityAction(net.Calibrate));

        // Make sure the Android build is allowed to use the network.
        PlayerSettings.Android.forceInternetPermission = true;

        EditorSceneManager.MarkSceneDirty(net.gameObject.scene);
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("LaserTag: multiplayer added and scene saved.");
    }

    static void MakeButton(Transform parent, string name, string label, Vector2 pos,
                           Color color, UnityAction onClick)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(330, 130);
        go.GetComponent<Image>().color = color;

        var txtGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
        txtGo.transform.SetParent(go.transform, false);
        var trt = txtGo.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = trt.offsetMax = Vector2.zero;
        var txt = txtGo.GetComponent<Text>();
        txt.text = label;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.fontSize = 44;
        txt.color = Color.white;
        txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        UnityEventTools.AddPersistentListener(go.GetComponent<Button>().onClick, onClick);
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace("\\", "/");
        string name = System.IO.Path.GetFileName(path);
        AssetDatabase.CreateFolder(parent, name);
    }
}
