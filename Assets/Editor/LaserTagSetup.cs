using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;

// Adds a "LaserTag" menu to the Unity editor that configures the Android
// build settings and builds the whole prototype scene for you.
public static class LaserTagSetup
{
    [MenuItem("LaserTag/1 Configure Android settings")]
    public static void ConfigureAndroid()
    {
        PlayerSettings.companyName = "LaserTagDev";
        PlayerSettings.productName = "LaserTag";
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.example.lasertag");

        // ARCore needs OpenGLES3 only and 64-bit ARM.
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;

        Debug.Log("LaserTag: Android settings applied. Now tick ARCore in " +
                  "Project Settings > XR Plug-in Management > Android.");
    }

    [MenuItem("LaserTag/2 Create game scene")]
    public static void CreateScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // AR Session + XR Origin come from AR Foundation's own menu items.
        bool okSession = EditorApplication.ExecuteMenuItem("GameObject/XR/AR Session");
        bool okOrigin = EditorApplication.ExecuteMenuItem("GameObject/XR/XR Origin (Mobile AR)");
        if (!okSession || !okOrigin)
        {
            Debug.LogError("LaserTag: could not create AR Session / XR Origin. " +
                           "Install 'AR Foundation' and 'Google ARCore XR Plug-in' in " +
                           "Window > Package Manager, then run this again. " +
                           "Or add them by hand: GameObject > XR.");
            return;
        }

        Camera cam = Camera.main;
        if (cam == null) cam = Object.FindFirstObjectByType<Camera>();
        if (cam == null)
        {
            Debug.LogError("LaserTag: no camera found inside XR Origin.");
            return;
        }

        EnsureFolder("Assets/Prefabs");
        EnsureFolder("Assets/Materials");
        EnsureFolder("Assets/Scenes");

        // Red material for targets.
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var mat = new Material(shader) { color = Color.red };
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.red);
        AssetDatabase.CreateAsset(mat, "Assets/Materials/Target.mat");

        // Target prefab (a 0.5 m red cube).
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = "Target";
        cube.transform.localScale = Vector3.one * 0.5f;
        cube.GetComponent<Renderer>().sharedMaterial = mat;
        cube.AddComponent<Target>();
        var prefab = PrefabUtility.SaveAsPrefabAsset(cube, "Assets/Prefabs/Target.prefab");
        Object.DestroyImmediate(cube);

        // Game logic object.
        var game = new GameObject("Game");
        var shooter = game.AddComponent<Shooter>();
        shooter.arCamera = cam;
        var spawner = game.AddComponent<TargetSpawner>();
        spawner.arCamera = cam;
        spawner.targetPrefab = prefab;

        BuildUi(shooter);

        string path = "Assets/Scenes/Main.unity";
        EditorSceneManager.SaveScene(scene, path);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(path, true) };

        Debug.Log("LaserTag: scene saved to " + path + " and added to Build Settings.");
    }

    static void BuildUi(Shooter shooter)
    {
        var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);

        // Crosshair dot in the middle of the screen.
        var cross = new GameObject("Crosshair", typeof(RectTransform), typeof(Image));
        cross.transform.SetParent(canvasGo.transform, false);
        var crt = cross.GetComponent<RectTransform>();
        crt.anchorMin = crt.anchorMax = new Vector2(0.5f, 0.5f);
        crt.anchoredPosition = Vector2.zero;
        crt.sizeDelta = new Vector2(24, 24);
        cross.GetComponent<Image>().color = Color.white;

        // FIRE button at the bottom.
        var btnGo = new GameObject("FireButton", typeof(RectTransform), typeof(Image), typeof(Button));
        btnGo.transform.SetParent(canvasGo.transform, false);
        var brt = btnGo.GetComponent<RectTransform>();
        brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0f);
        brt.anchoredPosition = new Vector2(0, 220);
        brt.sizeDelta = new Vector2(420, 180);
        btnGo.GetComponent<Image>().color = new Color(0.85f, 0.15f, 0.15f, 0.9f);

        var txtGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
        txtGo.transform.SetParent(btnGo.transform, false);
        var trt = txtGo.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = trt.offsetMax = Vector2.zero;
        var txt = txtGo.GetComponent<Text>();
        txt.text = "FIRE";
        txt.alignment = TextAnchor.MiddleCenter;
        txt.fontSize = 64;
        txt.color = Color.white;
        txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        UnityEventTools.AddPersistentListener(btnGo.GetComponent<Button>().onClick,
                                              new UnityAction(shooter.Shoot));

        if (Object.FindFirstObjectByType<EventSystem>() == null)
        {
            var es = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            es.AddComponent<StandaloneInputModule>();
#endif
        }
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace("\\", "/");
        string name = System.IO.Path.GetFileName(path);
        AssetDatabase.CreateFolder(parent, name);
    }
}
