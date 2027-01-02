using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// LaserTag > 7 Production settings (Play Store)
// LaserTag > 8 Build Play Store bundle (.aab)
// LaserTag > 9 Next version number
//
// 7 sets the Player Settings a Google Play release needs (release build, App Bundle,
//   IL2CPP, ARM64 only, minimum Android 8.0, newest Android target, version 1.0.0,
//   game name, app icon) and prints a list of what is still missing.
// 8 runs 7, refuses to build while something is missing (package name, signing key),
//   then builds Builds/ARLaserTag-<version>-<code>.aab.
// 9 adds 1 to the version code. Google Play needs a higher number for every upload.
//
// Nothing here is a secret. The signing key and its password are NEVER stored in the
// project: pick the key file in Player Settings > Publishing Settings on your own computer.
public static class LaserTagReleaseSetup
{
    // Set this BEFORE the first upload to Google Play. The package name can never be
    // changed afterwards. Example: "com.yourname.arlasertag". Leave empty to keep the
    // name that is in Player Settings (which must not start with com.example).
    const string PackageName = "com.vishnu.lasertag";

    const string Version = "1.0.0";
    const string GameName = "AR Laser Tag";
    const string IconPath = "Assets/Icons/AppIcon.png";

    [MenuItem("LaserTag/7 Production settings (Play Store)")]
    public static void Apply()
    {
        NamedBuildTarget android = NamedBuildTarget.Android;

        PlayerSettings.productName = GameName;
        PlayerSettings.bundleVersion = Version;
        if (PlayerSettings.Android.bundleVersionCode < 1) PlayerSettings.Android.bundleVersionCode = 1;

        PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;   // needs Android SDK 36 installed (Google Play: new apps must target API 36)

        EditorUserBuildSettings.buildAppBundle = true;
        EditorUserBuildSettings.development = false;
        EditorUserBuildSettings.allowDebugging = false;
        EditorUserBuildSettings.connectProfiler = false;

        if (PackageName.Length > 0) PlayerSettings.SetApplicationIdentifier(android, PackageName);

        AssetDatabase.ImportAsset(IconPath);
        Texture2D icon = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
        if (icon != null) PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
        else Debug.LogWarning("LaserTag: icon not found at " + IconPath + " (the default Unity icon will be used).");

        AssetDatabase.SaveAssets();

        List<string> problems = Problems();
        if (problems.Count == 0)
            Debug.Log("LaserTag: production settings applied. Nothing missing. You can run 'LaserTag/8 Build Play Store bundle'.");
        else
            Debug.LogWarning("LaserTag: production settings applied, but this is still missing before you can upload:\n - " + string.Join("\n - ", problems));
    }

    [MenuItem("LaserTag/8 Build Play Store bundle (.aab)")]
    public static void BuildBundle()
    {
        Apply();
        List<string> problems = Problems();
        if (problems.Count > 0)
        {
            EditorUtility.DisplayDialog("Not ready for the Play Store",
                "Fix these first:\n\n - " + string.Join("\n - ", problems) + "\n\n(Details are also in the Console.)", "OK");
            return;
        }

        var scenes = new List<string>();
        foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes)
            if (s.enabled) scenes.Add(s.path);

        Directory.CreateDirectory("Builds");
        string path = Path.Combine("Builds", "ARLaserTag-" + PlayerSettings.bundleVersion + "-" + PlayerSettings.Android.bundleVersionCode + ".aab");

        var options = new BuildPlayerOptions
        {
            scenes = scenes.ToArray(),
            locationPathName = path,
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = BuildOptions.None,
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        if (report.summary.result == BuildResult.Succeeded)
        {
            Debug.Log("LaserTag: built " + path + " (" + (report.summary.totalSize / (1024 * 1024)) + " MB). Upload this file in Google Play Console.");
            EditorUtility.RevealInFinder(path);
        }
        else
        {
            Debug.LogError("LaserTag: the build did not succeed (" + report.summary.result + "). See the errors above in the Console.");
        }
    }

    [MenuItem("LaserTag/9 Next version number")]
    public static void NextVersionCode()
    {
        PlayerSettings.Android.bundleVersionCode++;
        AssetDatabase.SaveAssets();
        Debug.Log("LaserTag: version " + PlayerSettings.bundleVersion + ", version code " + PlayerSettings.Android.bundleVersionCode);
    }

    // What still stops an upload to Google Play. Empty = ready.
    static List<string> Problems()
    {
        var list = new List<string>();

        string id = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
        if (string.IsNullOrEmpty(id) || id.StartsWith("com.example") || id.StartsWith("com.unity") || id.Contains("Unity-Technologies"))
            list.Add("Package name is '" + id + "'. Google Play refuses this. Set your own (for example com.yourname.arlasertag) in Player Settings > Other Settings > Package Name, or in PackageName at the top of LaserTagReleaseSetup.cs. It can never be changed after the first upload.");

        if (!PlayerSettings.Android.useCustomKeystore || string.IsNullOrEmpty(PlayerSettings.Android.keystoreName))
            list.Add("No release signing key. In Player Settings > Publishing Settings tick 'Custom Keystore', create or pick your keystore, and type its password. Keep the key file and password safe: you need the same key for every update.");

        bool anyScene = false;
        foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes) if (s.enabled) anyScene = true;
        if (!anyScene) list.Add("No scene is ticked in File > Build Profiles (Scene List).");

        return list;
    }
}
