using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// LaserTag > 6 Add game (lobby, camera shooting, clothes scan, HUD)
//
// Adds one object called "GameSystems" to the open scene (Assets/Scenes/Main)
// with the game scripts, and connects them to the objects already there.
// Run steps 1 to 4 first (and the person-detector set-up that is already in
// the scene). Safe to run twice: it replaces the old GameSystems object.
public static class LaserTagGameSetup
{
    [MenuItem("LaserTag/6 Add game (lobby, camera shooting, HUD)")]
    public static void AddGame()
    {
        NetManager net = Object.FindAnyObjectByType<NetManager>();
        PersonDetectionManager detection = Object.FindAnyObjectByType<PersonDetectionManager>();
        CameraFrameProvider provider = Object.FindAnyObjectByType<CameraFrameProvider>();
        if (net == null || detection == null || provider == null)
        {
            Debug.LogError("LaserTag: open Assets/Scenes/Main. It needs NetManager (menu 3) and the person detector (PersonDetectionManager, CameraFrameProvider).");
            return;
        }

        GameObject old = GameObject.Find("GameSystems");
        if (old != null) Object.DestroyImmediate(old);

        var go = new GameObject("GameSystems");
        var game = go.AddComponent<GameManager>();
        var ring = go.AddComponent<CameraFrameRing>();
        var targeting = go.AddComponent<PersonTargeting>();
        var scanner = go.AddComponent<ClothesScanner>();
        var hud = go.AddComponent<GameHud>();

        Camera cam = net.arCamera != null ? net.arCamera : Camera.main;

        game.net = net;
        targeting.detection = detection;
        targeting.frameRing = ring;
        targeting.game = game;
        targeting.net = net;
        targeting.arCamera = cam;
        scanner.frameRing = ring;
        scanner.game = game;
        hud.game = game;
        hud.net = net;
        hud.targeting = targeting;
        hud.scanner = scanner;
        hud.detection = detection;

        // Real-player mode: the red practice cubes are not needed.
        TargetSpawner spawner = Object.FindAnyObjectByType<TargetSpawner>();
        if (spawner != null)
        {
            spawner.enabled = false;
            EditorUtility.SetDirty(spawner);
        }

        EditorUtility.SetDirty(go);
        EditorSceneManager.MarkSceneDirty(go.scene);
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("LaserTag: game added (GameSystems) and scene saved. Press Play on a phone build: you should see the SAFETY screen, then the menu.");
    }
}
