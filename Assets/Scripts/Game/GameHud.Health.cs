using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

// Plain-words messages when the phone cannot run the game properly:
//   - camera permission was refused (with a button to open the phone's settings),
//   - this phone has no AR support (ARCore),
//   - Google's AR services need to be installed or updated,
//   - AR tracking is lost in the middle of a game (dark room, blank wall, moving too fast).
//
// The checks are skipped in the Unity editor, where there is no real AR session.
public sealed partial class GameHud
{
    GameObject healthRoot;
    Text healthText;
    Button healthButton;
    float healthNextCheck;
    bool cameraAsked;
    float cameraAskedAt;
    float trackingLostSince = -1f;

    void BuildHealth()
    {
        healthRoot = Group(canvas.transform, "Health", new Color(0, 0, 0, 0));
        RectTransform card = Card(healthRoot.transform, "HealthCard", new Vector2(0.06f, 0.56f), new Vector2(0.94f, 0.80f));
        healthText = Label(card, "", 36, TextAnchor.MiddleCenter, Color.white,
            new Vector2(0.05f, 0.36f), new Vector2(0.95f, 0.96f), Z, Z);
        popDelay = 0f;
        healthButton = Btn(card, "OPEN SETTINGS", Blue, null, 32, new Vector2(0.20f, 0.06f), new Vector2(0.80f, 0.32f), Z, Z, OpenAppSettings);
        healthRoot.SetActive(false);
    }

    void HealthUpdate(GameManager.Phase phase)
    {
        if (healthRoot == null) return;
        if (Time.unscaledTime < healthNextCheck) return;
        healthNextCheck = Time.unscaledTime + 0.5f;

        string msg = null;
        bool settingsButton = false;

#if UNITY_ANDROID && !UNITY_EDITOR
        // 1. Camera permission
        if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera))
        {
            if (!cameraAsked)
            {
                cameraAsked = true;
                cameraAskedAt = Time.unscaledTime;
                UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Camera);
            }
            else if (Application.isFocused && Time.unscaledTime - cameraAskedAt > 1.5f)
            {
                msg = "The camera is switched off for this game.\n\nThe game needs the camera to see the other players. " +
                      "Tap OPEN SETTINGS, choose Permissions, and allow Camera.";
                settingsButton = true;
            }
        }

        // 2. AR support
        if (msg == null)
        {
            ARSessionState st = ARSession.state;
            if (st == ARSessionState.Unsupported)
                msg = "This phone cannot run AR (Google ARCore), so the game cannot work here.\n\nTry a newer Android phone.";
            else if (st == ARSessionState.NeedsInstall || st == ARSessionState.Installing)
                msg = "Google Play Services for AR is being installed or updated.\n\nPlease wait, or install it from Google Play.";
            else if (phase == GameManager.Phase.Playing && st != ARSessionState.SessionTracking)
            {
                // 3. Tracking lost during a game: wait 3 seconds before bothering the player
                if (trackingLostSince < 0f) trackingLostSince = Time.unscaledTime;
                if (Time.unscaledTime - trackingLostSince > 3f) msg = TrackingHelp(ARSession.notTrackingReason);
            }
            else trackingLostSince = -1f;
        }
#endif

        healthRoot.SetActive(msg != null);
        if (msg != null)
        {
            healthText.text = msg;
            healthButton.gameObject.SetActive(settingsButton);
        }
    }

    static string TrackingHelp(NotTrackingReason reason)
    {
        string why;
        switch (reason)
        {
            case NotTrackingReason.InsufficientLight: why = "It is too dark. Move to a brighter place."; break;
            case NotTrackingReason.InsufficientFeatures: why = "Point the phone at something with detail, not a plain wall or the floor."; break;
            case NotTrackingReason.ExcessiveMotion: why = "Move the phone more slowly."; break;
            case NotTrackingReason.Relocalizing: why = "Look around slowly at where you were a moment ago."; break;
            default: why = "Move the phone slowly and look at the room around you."; break;
        }
        return "Tracking is lost. Shots and the radar may be wrong.\n\n" + why;
    }

    // Opens this app's page in the phone's Settings, where the camera permission can be switched on.
    void OpenAppSettings()
    {
        UiSfx.Play(UiSfx.Click);
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var intent = new AndroidJavaObject("android.content.Intent", "android.settings.APPLICATION_DETAILS_SETTINGS"))
            using (var uriClass = new AndroidJavaClass("android.net.Uri"))
            using (var uri = uriClass.CallStatic<AndroidJavaObject>("fromParts", "package", Application.identifier, null))
            {
                intent.Call<AndroidJavaObject>("setData", uri);
                activity.Call("startActivity", intent);
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Could not open the app settings: " + e.Message);
        }
#endif
    }
}
