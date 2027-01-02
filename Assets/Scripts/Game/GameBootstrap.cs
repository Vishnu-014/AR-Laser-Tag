using UnityEngine;

// Makes sure the game exists in the running app.
//
// The game is a "GameSystems" object (lobby, shooting, clothes scan, HUD). Until
// now it only existed if someone ran the editor menu "LaserTag / 6 Add game" and
// saved the scene. A release build made without that step would start with no
// menu at all. This creates the same object at start-up when the scene does not
// have it, wired the same way as the editor menu does.
public static class GameBootstrap
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        Screen.sleepTimeout = SleepTimeout.NeverSleep;      // the phone must not dim or lock in the middle of a match
        if (Object.FindAnyObjectByType<GameManager>() != null) return;     // the scene already has the game

        NetManager net = Object.FindAnyObjectByType<NetManager>();
        PersonDetectionManager detection = Object.FindAnyObjectByType<PersonDetectionManager>();
        CameraFrameProvider provider = Object.FindAnyObjectByType<CameraFrameProvider>();
        if (net == null || detection == null || provider == null)
        {
            Debug.LogError("GameBootstrap: the scene needs NetManager, PersonDetectionManager and CameraFrameProvider (see the LaserTag editor menus 1 to 5).");
            return;
        }

        var go = new GameObject("GameSystems");
        go.SetActive(false);        // wire everything first, then wake it up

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

        // Real-player game: the red practice cubes are not needed.
        TargetSpawner spawner = Object.FindAnyObjectByType<TargetSpawner>();
        if (spawner != null) spawner.enabled = false;

        go.SetActive(true);
        Debug.Log("GameBootstrap: GameSystems created at start-up.");
    }
}
