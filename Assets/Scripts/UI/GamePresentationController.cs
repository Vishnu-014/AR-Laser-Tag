using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Applies a consistent mobile-game presentation to the existing scene controls
/// without replacing their Button.onClick events or gameplay scripts.
/// </summary>
[DisallowMultipleComponent]
public sealed class GamePresentationController : MonoBehaviour
{
    [Header("Layout")]
    [SerializeField] private float bottomMargin = 28f;   // HOST / JOIN / CALIBRATE row sits this far above the screen bottom
    [SerializeField] private float sideMargin = 24f;
    [SerializeField] private float buttonHeight = 58f;
    [SerializeField] private float buttonGap = 10f;
    [SerializeField] private float fireButtonWidth = 220f;

    [Header("Presentation")]
    [SerializeField] private bool applyOnAwake = true;
    [SerializeField] private bool hideLegacyStatusText = true;

    private void Awake()
    {
        if (applyOnAwake)
            ApplyPresentation();
    }

    [ContextMenu("Apply Presentation")]
    public void ApplyPresentation()
    {
        Button host = FindButton("HostButton");
        Button join = FindButton("JoinButton");
        Button calibrate = FindButton("CalibrateButton");
        Button fire = FindButton("FireButton");

        StyleButton(host, new Color(0.12f, 0.34f, 0.72f), "HOST");
        StyleButton(join, new Color(0.08f, 0.55f, 0.36f), "JOIN");
        StyleButton(calibrate, new Color(0.72f, 0.42f, 0.10f), "CALIBRATE");
        StyleButton(fire, new Color(0.78f, 0.12f, 0.16f), "FIRE");

        RectTransform canvasRect = host != null
            ? host.GetComponentInParent<Canvas>()?.GetComponent<RectTransform>()
            : null;

        if (canvasRect == null && fire != null)
            canvasRect = fire.GetComponentInParent<Canvas>()?.GetComponent<RectTransform>();

        if (canvasRect != null)
            LayoutControls(canvasRect, host, join, calibrate, fire);

        if (hideLegacyStatusText)
        {
            GameObject status = GameObject.Find("StatusText");
            if (status != null)
            {
                Text label = status.GetComponent<Text>();
                if (label != null)
                {
                    label.fontSize = 20;
                    label.color = Color.white;
                    label.alignment = TextAnchor.UpperCenter;
                }
            }
        }
    }

    private void LayoutControls(RectTransform canvas, Button host, Button join,
        Button calibrate, Button fire)
    {
        float width = canvas.rect.width;
        float available = Mathf.Max(180f, width - sideMargin * 2f);
        float gap = buttonGap;
        float each = (available - gap * 2f) / 3f;

        // Bottom row: HOST | JOIN | CALIBRATE. The top of the screen stays free
        // for the status text.
        Place(host, new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(sideMargin, bottomMargin), new Vector2(each, buttonHeight));
        Place(join, new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(sideMargin + each + gap, bottomMargin), new Vector2(each, buttonHeight));
        Place(calibrate, new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(sideMargin + (each + gap) * 2f, bottomMargin), new Vector2(each, buttonHeight));

        // FIRE sits just above that row, in the middle.
        Place(fire, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, bottomMargin + buttonHeight + 20f),
            new Vector2(Mathf.Min(fireButtonWidth, available), 76f));
    }

    private static void Place(Button button, Vector2 anchorMin, Vector2 anchorMax,
        Vector2 position, Vector2 size)
    {
        if (button == null) return;
        RectTransform rect = button.GetComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = new Vector2(anchorMin.x == 0.5f ? 0.5f : 0f, anchorMax.y == 1f ? 1f : 0f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static Button FindButton(string objectName)
    {
        GameObject target = GameObject.Find(objectName);
        return target != null ? target.GetComponent<Button>() : null;
    }

    private static void StyleButton(Button button, Color baseColor, string label)
    {
        if (button == null) return;

        Image image = button.GetComponent<Image>();
        if (image != null)
        {
            image.color = baseColor;
            image.raycastTarget = true;
        }

        ColorBlock colors = button.colors;
        colors.normalColor = baseColor;
        colors.highlightedColor = Color.Lerp(baseColor, Color.white, 0.16f);
        colors.pressedColor = Color.Lerp(baseColor, Color.black, 0.18f);
        colors.selectedColor = colors.highlightedColor;
        colors.disabledColor = new Color(baseColor.r, baseColor.g, baseColor.b, 0.35f);
        colors.fadeDuration = 0.12f;
        button.colors = colors;

        Text text = button.GetComponentInChildren<Text>(true);
        if (text != null)
        {
            text.text = label;
            text.fontSize = label == "FIRE" ? 30 : 18;
            text.fontStyle = FontStyle.Bold;
            text.color = Color.white;
            text.alignment = TextAnchor.MiddleCenter;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 14;
            text.resizeTextMaxSize = label == "FIRE" ? 30 : 20;
        }

        Navigation navigation = button.navigation;
        navigation.mode = Navigation.Mode.None;
        button.navigation = navigation;
    }
}
