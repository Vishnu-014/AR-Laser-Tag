using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Look-and-feel toolbox for the game screens: rounded sprites, glow, vignette,
// synthesised sound effects and small animation components. Everything is made
// in code at start-up, so there are no art or audio files to import.
public static class UiKit
{
    static Sprite button, panel, glow, vignette;

    public static Sprite ButtonSprite { get { if (button == null) button = Rounded(128, 44, 1.0f, 0.74f); return button; } }
    public static Sprite PanelSprite { get { if (panel == null) panel = Rounded(128, 40, 1f, 1f); return panel; } }
    public static Sprite GlowSprite { get { if (glow == null) glow = MakeGlow(128); return glow; } }
    public static Sprite VignetteSprite { get { if (vignette == null) vignette = MakeVignette(128); return vignette; } }

    // 9-sliceable rounded rectangle. Use with Image.type = Sliced.
    public static Sprite Rounded(int size, int radius, float topShade, float bottomShade)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float c = size * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float qx = Mathf.Abs(x + 0.5f - c) - (c - radius);
                float qy = Mathf.Abs(y + 0.5f - c) - (c - radius);
                float d = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
                float a = Mathf.Clamp01(0.5f - d);
                float k = Mathf.Lerp(bottomShade, topShade, (y + 0.5f) / size);
                // thin bright rim at the top edge gives a glassy look
                float rim = (y > size - 10 && d < -1f) ? 0.10f * (1f - (size - y) / 10f) : 0f;
                tex.SetPixel(x, y, new Color(Mathf.Clamp01(k + rim), Mathf.Clamp01(k + rim), Mathf.Clamp01(k + rim), a));
            }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
    }

    static Sprite MakeGlow(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r;
                float a = Mathf.Pow(Mathf.Clamp01(1f - d), 2.2f);
                tex.SetPixel(x, y, new Color(1, 1, 1, a));
            }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    // Clear in the middle, coloured toward the edges (damage flash).
    static Sprite MakeVignette(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r;
                float a = Mathf.SmoothStep(0.35f, 1.15f, d);
                tex.SetPixel(x, y, new Color(1, 1, 1, a));
            }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    public static Sprite VerticalGradient(Color top, Color bottom)
    {
        var tex = new Texture2D(4, 128, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < 128; y++)
            for (int x = 0; x < 4; x++)
                tex.SetPixel(x, y, Color.Lerp(bottom, top, y / 127f));
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, 4, 128), new Vector2(0.5f, 0.5f), 100f);
    }
}

// Synthesised sound effects (no audio files).
public static class UiSfx
{
    public static AudioSource Source;
    static AudioClip click, confirm, back, pew, hitMark, hurt, tick, go, win, lose, ambient;

    public static AudioClip Click { get { return click ?? (click = Make("click", 0.07f, (t, k) => Mathf.Sin(2f * Mathf.PI * (1300f * t + 3000f * t * t)) * 0.6f * Env(k, 0.02f))); } }
    public static AudioClip Confirm { get { return confirm ?? (confirm = Make("confirm", 0.22f, (t, k) => (Mathf.Sin(2f * Mathf.PI * 660f * t) * (k < 0.5f ? 1f : 0f) + Mathf.Sin(2f * Mathf.PI * 990f * t) * (k >= 0.5f ? 1f : 0f)) * 0.5f * Env(k, 0.05f))); } }
    public static AudioClip Back { get { return back ?? (back = Make("back", 0.14f, (t, k) => Mathf.Sin(2f * Mathf.PI * (760f * t - 1600f * t * t)) * 0.5f * Env(k, 0.05f))); } }
    public static AudioClip Tick { get { return tick ?? (tick = Make("tick", 0.09f, (t, k) => Mathf.Sin(2f * Mathf.PI * 720f * t) * 0.5f * Env(k, 0.05f))); } }
    public static AudioClip Go { get { return go ?? (go = Make("go", 0.4f, (t, k) => (Mathf.Sin(2f * Mathf.PI * (900f * t + 1200f * t * t)) + 0.4f * Mathf.Sin(2f * Mathf.PI * 1800f * t)) * 0.4f * Env(k, 0.05f))); } }
    public static AudioClip HitMark { get { return hitMark ?? (hitMark = Make("hitmark", 0.14f, (t, k) => (k < 0.5f ? Mathf.Sin(2f * Mathf.PI * 1900f * t) : Mathf.Sin(2f * Mathf.PI * 2600f * t)) * 0.45f * Env(k, 0.04f))); } }

    // laser "pew": fast downward sweep plus a short noise crack
    public static AudioClip Pew
    {
        get
        {
            if (pew != null) return pew;
            var rnd = new System.Random(7);
            const float dur = 0.2f;
            pew = Make("pew", dur, (t, k) =>
            {
                float phase = 2f * Mathf.PI * (2600f * t + 0.5f * (240f - 2600f) * t * t / dur);
                float noise = ((float)rnd.NextDouble() * 2f - 1f) * Mathf.Exp(-k * 28f) * 0.5f;
                return (Mathf.Sin(phase) * 0.55f + Mathf.Sign(Mathf.Sin(phase)) * 0.12f + noise) * Env(k, 0.02f) * (1f - k * 0.5f);
            });
            return pew;
        }
    }

    // low thud when you are hit
    public static AudioClip Hurt
    {
        get
        {
            if (hurt != null) return hurt;
            var rnd = new System.Random(11);
            hurt = Make("hurt", 0.35f, (t, k) =>
            {
                float phase = 2f * Mathf.PI * (180f * t - 350f * t * t);
                return (Mathf.Sin(phase) * 0.8f + ((float)rnd.NextDouble() * 2f - 1f) * 0.25f * Mathf.Exp(-k * 12f)) * Env(k, 0.02f) * (1f - k);
            });
            return hurt;
        }
    }

    public static AudioClip Win { get { return win ?? (win = Arp("win", new[] { 523f, 659f, 784f, 1047f })); } }
    public static AudioClip Lose { get { return lose ?? (lose = Arp("lose", new[] { 440f, 392f, 330f, 262f })); } }

    // Quiet sci-fi pad that loops without a click (whole cycles per loop).
    public static AudioClip Ambient
    {
        get
        {
            if (ambient != null) return ambient;
            const float dur = 6f;
            ambient = Make("ambient", dur, (t, k) =>
                (0.5f * Mathf.Sin(2f * Mathf.PI * 110f * t) + 0.3f * Mathf.Sin(2f * Mathf.PI * 165f * t) + 0.2f * Mathf.Sin(2f * Mathf.PI * 220f * t))
                * (0.65f + 0.35f * Mathf.Sin(2f * Mathf.PI * t / dur)) * 0.22f, false);
            return ambient;
        }
    }

    public static void Play(AudioClip c, float volume = 1f)
    {
        if (Source != null && c != null) Source.PlayOneShot(c, volume);
    }

    static AudioClip Arp(string name, float[] notes)
    {
        float step = 0.11f;
        return Make(name, step * notes.Length + 0.25f, (t, k) =>
        {
            int i = Mathf.Min(notes.Length - 1, (int)(t / step));
            float lt = t - i * step;
            return (Mathf.Sin(2f * Mathf.PI * notes[i] * t) + 0.3f * Mathf.Sin(4f * Mathf.PI * notes[i] * t)) * 0.35f * Mathf.Exp(-lt * 6f);
        });
    }

    // fast attack, fade-out
    static float Env(float k, float attack) { return Mathf.Clamp01(k / attack) * (1f - k); }

    static AudioClip Make(string name, float seconds, Func<float, float, float> f, bool fadeEdges = true)
    {
        const int rate = 22050;
        int n = Mathf.RoundToInt(rate * seconds);
        var data = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            data[i] = Mathf.Clamp(f(t, i / (float)n), -1f, 1f);
        }
        AudioClip c = AudioClip.Create(name, n, 1, rate, false);
        c.SetData(data, 0);
        return c;
    }
}

// ---------- animation components ----------

// Press = shrinks a little, release = springs back, click = sound.
public sealed class UiButtonFx : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
{
    public bool pulse;                       // gentle idle breathing (for the main button)
    public AudioClip sound;
    float target = 1f, current = 1f;
    float vel;

    public void OnPointerDown(PointerEventData e) { target = 0.93f; }
    public void OnPointerUp(PointerEventData e) { target = 1f; }
    Button button;
    Image image;
    Color baseColor;

    void Start()
    {
        button = GetComponent<Button>();
        image = GetComponent<Image>();
        if (image != null) baseColor = image.color;
    }

    public void OnPointerClick(PointerEventData e)
    {
        if (button != null && !button.interactable) return;
        UiSfx.Play(sound != null ? sound : UiSfx.Click);
    }

    void Update()
    {
        // a disabled button looks faded (the Button itself has no colour transition)
        if (button != null && image != null)
            image.color = new Color(baseColor.r, baseColor.g, baseColor.b, button.interactable ? baseColor.a : 0.35f);
        float goal = target;
        if (pulse && target >= 1f) goal = 1f + 0.025f * Mathf.Sin(Time.unscaledTime * 3f);
        // critically damped spring: smooth with a hint of overshoot on release
        float diff = goal - current;
        vel += diff * 260f * Time.unscaledDeltaTime;
        vel *= Mathf.Exp(-18f * Time.unscaledDeltaTime);
        current += vel * Time.unscaledDeltaTime;
        transform.localScale = new Vector3(current, current, 1f);
    }

    void OnDisable() { current = target = 1f; vel = 0f; transform.localScale = Vector3.one; }
}

// Pops in when shown: fade + overshoot scale, with an optional delay for a stagger.
public sealed class UiPop : MonoBehaviour
{
    public float delay;
    public float duration = 0.35f;
    CanvasGroup group;
    float start;
    bool done;

    void OnEnable()
    {
        done = false;
        group = GetComponent<CanvasGroup>();
        if (group == null) group = gameObject.AddComponent<CanvasGroup>();
        start = Time.unscaledTime + delay;
        group.alpha = 0f;
        transform.localScale = Vector3.one * 0.85f;
    }

    void Update()
    {
        if (done) return;
        float k = (Time.unscaledTime - start) / duration;
        if (k < 0f) return;
        if (k >= 1f)
        {
            group.alpha = 1f;
            // do not touch scale after finishing (UiButtonFx owns it on buttons)
            if (GetComponent<UiButtonFx>() == null) transform.localScale = Vector3.one;
            done = true;
            return;
        }
        group.alpha = Mathf.Clamp01(k * 2f);
        float s = EaseOutBack(k);
        float v = Mathf.LerpUnclamped(0.85f, 1f, s);
        if (GetComponent<UiButtonFx>() == null) transform.localScale = new Vector3(v, v, 1f);
    }

    static float EaseOutBack(float x)
    {
        const float c1 = 1.70158f, c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
    }
}

// A whole screen fades in and settles when it appears.
public sealed class UiScreenFx : MonoBehaviour
{
    CanvasGroup group;
    float start;

    void OnEnable()
    {
        group = GetComponent<CanvasGroup>();
        if (group == null) group = gameObject.AddComponent<CanvasGroup>();
        start = Time.unscaledTime;
        group.alpha = 0f;
    }

    void Update()
    {
        float k = Mathf.Clamp01((Time.unscaledTime - start) / 0.28f);
        group.alpha = k * k * (3f - 2f * k);
    }
}

// Slow drifting light streaks for the menu background.
public sealed class UiDrift : MonoBehaviour
{
    public float speed = 40f;      // pixels per second along x
    public float range = 1500f;
    RectTransform rt;
    float x0;

    void Awake() { rt = (RectTransform)transform; x0 = rt.anchoredPosition.x; }

    void Update()
    {
        float x = x0 + speed * Time.unscaledTime;
        x = Mathf.Repeat(x + range * 0.5f, range) - range * 0.5f;
        rt.anchoredPosition = new Vector2(x, rt.anchoredPosition.y);
    }
}

// Breathing scale and glow, for titles and the FIRE ring.
public sealed class UiPulse : MonoBehaviour
{
    public float amount = 0.04f;
    public float speed = 2f;
    public float phase;

    void Update()
    {
        float s = 1f + amount * Mathf.Sin(Time.unscaledTime * speed + phase);
        transform.localScale = new Vector3(s, s, 1f);
    }
}

// Blaster in the player's hands: idle sway, kick-back when firing.
public sealed class UiGunSway : MonoBehaviour
{
    RectTransform rt;
    Vector2 basePos;
    float recoil;
    float roll;

    void Awake() { rt = (RectTransform)transform; basePos = rt.anchoredPosition; }

    public void Kick()
    {
        recoil = 1f;
        roll = UnityEngine.Random.Range(-2.5f, 2.5f);
    }

    void Update()
    {
        recoil = Mathf.MoveTowards(recoil, 0f, Time.unscaledDeltaTime * 7f);
        float t = Time.unscaledTime;
        float sx = Mathf.Sin(t * 1.3f) * 7f;
        float sy = Mathf.Sin(t * 2.1f) * 4f;
        rt.anchoredPosition = basePos + new Vector2(sx, sy - 55f * recoil);
        float s = 1f - 0.05f * recoil;
        rt.localScale = new Vector3(s, s, 1f);
        rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(t * 1.1f) * 1.2f + roll * recoil);
    }

    void OnEnable() { recoil = 0f; }
}

// Short pop-and-fade used for hit markers and muzzle flash.
public sealed class UiFlash : MonoBehaviour
{
    public float duration = 0.2f;
    public float growth = 0.6f;
    Graphic[] graphics;
    float t;

    public void Show()
    {
        if (graphics == null) graphics = GetComponentsInChildren<Graphic>(true);
        gameObject.SetActive(true);
        t = 1f;
    }

    void Update()
    {
        t -= Time.unscaledDeltaTime / duration;
        if (t <= 0f) { gameObject.SetActive(false); return; }
        float s = 1f + (1f - t) * growth;
        transform.localScale = new Vector3(s, s, 1f);
        foreach (Graphic g in graphics)
        {
            Color c = g.color; c.a = t; g.color = c;
        }
    }
}
