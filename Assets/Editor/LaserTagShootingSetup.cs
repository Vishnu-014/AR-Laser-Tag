using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Connects shooting to multiplayer and adds the "HIT!" marker and the red
// damage flash. Run after "LaserTag > 3 Add multiplayer".
public static class LaserTagShootingSetup
{
    [MenuItem("LaserTag/4 Add shooting between players")]
    public static void AddShooting()
    {
        NetManager net = Object.FindFirstObjectByType<NetManager>();
        Shooter shooter = Object.FindFirstObjectByType<Shooter>();
        GameObject canvasGo = GameObject.Find("Canvas");
        if (net == null || shooter == null || canvasGo == null)
        {
            Debug.LogError("LaserTag: open Assets/Scenes/Main and run steps 2 and 3 first.");
            return;
        }

        shooter.net = net;
        EditorUtility.SetDirty(shooter);

        if (net.damageFlash == null)
        {
            // Full-screen red image behind the buttons, invisible until you are hit.
            var flashGo = new GameObject("DamageFlash", typeof(RectTransform), typeof(Image));
            flashGo.transform.SetParent(canvasGo.transform, false);
            flashGo.transform.SetAsFirstSibling();
            var frt = flashGo.GetComponent<RectTransform>();
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = frt.offsetMax = Vector2.zero;
            var img = flashGo.GetComponent<Image>();
            img.color = new Color(1f, 0f, 0f, 0f);
            img.raycastTarget = false;
            net.damageFlash = img;
        }

        if (net.hitText == null)
        {
            var hitGo = new GameObject("HitText", typeof(RectTransform), typeof(Text));
            hitGo.transform.SetParent(canvasGo.transform, false);
            var hrt = hitGo.GetComponent<RectTransform>();
            hrt.anchorMin = hrt.anchorMax = new Vector2(0.5f, 0.5f);
            hrt.anchoredPosition = new Vector2(0, -90);
            hrt.sizeDelta = new Vector2(500, 100);
            var txt = hitGo.GetComponent<Text>();
            txt.alignment = TextAnchor.MiddleCenter;
            txt.fontSize = 64;
            txt.color = Color.yellow;
            txt.raycastTarget = false;
            txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            txt.text = "";
            net.hitText = txt;
        }

        EditorUtility.SetDirty(net);
        EditorSceneManager.MarkSceneDirty(net.gameObject.scene);
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("LaserTag: player-vs-player shooting added and scene saved.");
    }
}
