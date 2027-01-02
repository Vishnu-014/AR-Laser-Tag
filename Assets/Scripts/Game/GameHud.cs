using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// Draws every game screen with code (no scene editing needed beyond adding
// this component): safety notice, menu, lobby, clothes scan, count-down,
// in-game HUD (HP, timer, reticle, lock-on, FIRE), and the scoreboard.
//
// Look: dark glass panels, teal reticle, round red FIRE button.
[DisallowMultipleComponent]
public sealed partial class GameHud : MonoBehaviour
{
    [Header("References")]
    public GameManager game;
    public NetManager net;
    public PersonTargeting targeting;
    public ClothesScanner scanner;
    public PersonDetectionManager detection;

    static readonly Color Teal = new Color(0.1f, 0.95f, 0.85f, 1f);
    static readonly Color Red = new Color(1f, 0.2f, 0.25f, 1f);
    static readonly Color Panel = new Color(0.04f, 0.07f, 0.1f, 0.88f);
    static readonly Color Blue = new Color(0.12f, 0.4f, 0.8f, 1f);
    static readonly Color Green = new Color(0.1f, 0.6f, 0.35f, 1f);
    static readonly Color Grey = new Color(0.25f, 0.3f, 0.35f, 1f);

    // Shown small at the bottom of the menu and lobby so you can tell which build a phone is running.
    // Development builds show the build name; release builds only show the version number.
    public const string BuildTag = "build P1 (production candidate)";
    static string TagText { get { return Debug.isDebugBuild ? BuildTag + "  v" + Application.version : "v" + Application.version; } }

    Canvas canvas;
    Font font;
    Sprite circle, ring;

    // screens
    GameObject safety, menu, lobby, scanPanel, readyPanel, hud, countdownGo, over;

    // start point (READY)
    Text readyStatus, readyTitle;
    Button readyNow, readyButton;
    RectTransform radarRoot;
    readonly List<Image> radarDots = new List<Image>();
    [Tooltip("Radar edge distance in metres.")] public float radarRangeM = 20f;
    Button regroupButton;
    float regroupAsk = -99f;
    bool readyOpen, prepSeen, readyMsgBad;
    string readyMsg;
    float readyMsgTime;

    // menu
    InputField nameInput, codeInput;
    Text menuMessage;

    // lobby
    Text lobbyHeader, lobbyInfo, connText;
    Button modeButton, teamsButton;
    Button startButton, scanButton;
    readonly List<LobbyRow> rows = new List<LobbyRow>();

    // scan
    Text scanTitle;

    // hud
    RectTransform hpFill;
    Image hpFillImage;
    Text hpText, timerText, aliveText, killsText, shotText, reasonText, tagText, outText;
    Image reticle, flashImage, beam, beamHalo;
    UiFlash hitMarker, muzzleFx;
    UiGunSway gunSway;
    GameObject muzzleGo;
    float beamTimer;
    Color beamColor = Teal;
    RectTransform lockRoot;
    Image[] lockLines = new Image[4];
    Text countdownText;
    Text overTitle, overBoard;
    Button playAgain;

    // misc
    AudioSource audioSource;
    float flash, shotTimer;
    int lastTick = -1;
    bool safetyOk, debugOn;
    GameObject legacyStatus;
    readonly List<GameObject> legacyHidden = new List<GameObject>();

    class LobbyRow
    {
        public GameObject root;
        public Text name, status, initial;
        public Image avatar;
        public Image shirt, pants;
    }

    // ------------------------------------------------------------------
    // build
    // ------------------------------------------------------------------

    void Awake()
    {
        if (game == null) game = FindAnyObjectByType<GameManager>();
        if (net == null) net = FindAnyObjectByType<NetManager>();
        if (targeting == null) targeting = FindAnyObjectByType<PersonTargeting>();
        if (scanner == null) scanner = FindAnyObjectByType<ClothesScanner>();
        if (detection == null) detection = FindAnyObjectByType<PersonDetectionManager>();
    }

    void Start()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        circle = MakeCircle(128, 0f);
        ring = MakeCircle(128, 0.10f);
        safetyOk = PlayerPrefs.GetInt("ltSafetyOk", 0) == 1;

        BuildCanvas();
        BuildSafety();
        BuildMenu();
        BuildLobby();
        BuildScan();
        BuildReady();
        BuildHud();
        BuildCountdown();
        BuildOver();
        BuildAudio();
        BuildGuide();
        BuildHealth();

        HideLegacyControls();
        if (detection != null) detection.SetDebugVisible(false, false);

        if (net != null)
        {
            net.GotHit += OnGotHit;
            net.HitLanded += OnHitLanded;
        }
        if (targeting != null) targeting.ShotFired += OnShot;
        if (game != null) game.PhaseChanged += OnPhase;
    }

    void OnDestroy()
    {
        if (net != null) { net.GotHit -= OnGotHit; net.HitLanded -= OnHitLanded; }
        if (targeting != null) targeting.ShotFired -= OnShot;
        if (game != null) game.PhaseChanged -= OnPhase;
    }

    void HideLegacyControls()
    {
        // The old buttons from the first prototype are replaced by these screens.
        foreach (string n in new[] { "HostButton", "JoinButton", "FireButton", "CalibrateButton", "Crosshair" })
        {
            GameObject g = GameObject.Find(n);
            if (g != null) { g.SetActive(false); legacyHidden.Add(g); }
        }
        legacyStatus = GameObject.Find("StatusText");
        if (legacyStatus != null) legacyStatus.SetActive(false);
    }

    void BuildCanvas()
    {
        var go = new GameObject("GameHudCanvas", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(transform, false);
        canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080f, 1920f);
        scaler.matchWidthOrHeight = 0.5f;
    }

    // ----- small widget helpers -----

    static readonly Vector2 Z = Vector2.zero, O = Vector2.one;
    Sprite smallPill;

    static void Place(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.offsetMin = oMin; rt.offsetMax = oMax;
    }

    // Plain full-size container. Panels with a visible background block touches.
    GameObject Group(Transform parent, string name, Color bg)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), Z, O, Z, Z);
        var img = go.GetComponent<Image>();
        img.color = bg;
        img.raycastTarget = bg.a > 0.01f;
        return go;
    }

    // A full screen with animated background that fades in when shown.
    GameObject MakeScreen(string name, bool animatedBackdrop)
    {
        GameObject g = Group(canvas.transform, name, new Color(0, 0, 0, 0));
        g.AddComponent<CanvasGroup>();
        g.AddComponent<UiScreenFx>();
        if (animatedBackdrop) Backdrop(g.transform);
        g.GetComponent<Image>().raycastTarget = animatedBackdrop;
        return g;
    }

    void Backdrop(Transform parent)
    {
        Image bg = Img(parent, "Bg", Color.white, UiKit.VerticalGradient(new Color(0.02f, 0.05f, 0.11f, 0.96f), new Color(0.10f, 0.03f, 0.18f, 0.96f)), Z, O, Z, Z);
        bg.raycastTarget = true;
        // soft glow behind the title
        Img(parent, "BgGlow", new Color(0.1f, 0.9f, 0.85f, 0.22f), UiKit.GlowSprite, new Vector2(0.5f, 0.8f), new Vector2(0.5f, 0.8f), new Vector2(-620, -420), new Vector2(620, 420))
            .gameObject.AddComponent<UiPulse>().amount = 0.06f;
        // slow diagonal light streaks
        float[] ys = { 250, 620, 980, 1350, 1700 };
        float[] ws = { 50, 120, 30, 90, 60 };
        float[] sp = { 26, -18, 40, -30, 22 };
        for (int i = 0; i < ys.Length; i++)
        {
            Image s = Img(parent, "Streak" + i, new Color(0.2f, 0.95f, 0.9f, 0.05f), null,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-ws[i] * 0.5f, ys[i]), new Vector2(ws[i] * 0.5f, ys[i] + 900));
            s.rectTransform.localRotation = Quaternion.Euler(0, 0, 18f);
            var d = s.gameObject.AddComponent<UiDrift>();
            d.speed = sp[i]; d.range = 1600f;
        }
    }

    // Glass card with a thin teal border.
    RectTransform Card(Transform parent, string name, Vector2 aMin, Vector2 aMax)
    {
        Image border = Img(parent, name + "Border", new Color(0.1f, 0.95f, 0.85f, 0.45f), UiKit.PanelSprite, aMin, aMax, Z, Z);
        border.type = Image.Type.Sliced;
        Image inner = Img(border.transform, name, new Color(0.05f, 0.09f, 0.15f, 0.92f), UiKit.PanelSprite, Z, O, new Vector2(3, 3), new Vector2(-3, -3));
        inner.type = Image.Type.Sliced;
        return inner.rectTransform;
    }

    Image Img(Transform parent, string name, Color c, Sprite sprite, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
        var img = go.GetComponent<Image>();
        img.color = c; img.sprite = sprite; img.raycastTarget = false;
        return img;
    }

    Text Label(Transform parent, string text, int size, TextAnchor align, Color c,
        Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
        var t = go.GetComponent<Text>();
        t.font = font; t.fontSize = size; t.alignment = align; t.color = c; t.text = text;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    static void Glow(Text t, Color c, float dist)
    {
        var o = t.gameObject.AddComponent<Outline>();
        o.effectColor = c;
        o.effectDistance = new Vector2(dist, -dist);
    }

    float popDelay;

    // Premium button: rounded glossy body, glow edge, press spring, click sound, pop-in.
    Button Btn(Transform parent, string label, Color c, Sprite sprite, int fontSize,
        Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, UnityAction action)
    {
        bool round = sprite != null;     // a given sprite (the circle) keeps its shape
        var go = new GameObject(label + "Button", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
        var img = go.GetComponent<Image>();
        img.color = c;
        img.sprite = round ? sprite : UiKit.ButtonSprite;
        if (!round) img.type = Image.Type.Sliced;
        var b = go.GetComponent<Button>();
        b.targetGraphic = img;
        b.transition = Selectable.Transition.None;      // UiButtonFx does the animation
        var nav = b.navigation; nav.mode = Navigation.Mode.None; b.navigation = nav;
        b.onClick.AddListener(action);

        var glowEdge = go.AddComponent<Outline>();
        glowEdge.effectColor = new Color(c.r, c.g, c.b, 0.55f);
        glowEdge.effectDistance = new Vector2(0f, -6f);

        var fx = go.AddComponent<UiButtonFx>();
        fx.pulse = fontSize >= 46 && !round;
        var pop = go.AddComponent<UiPop>();
        pop.delay = popDelay;
        popDelay += 0.06f;

        Text t = Label(go.transform, label, fontSize, TextAnchor.MiddleCenter, Color.white, Z, O, Z, Z);
        t.fontStyle = FontStyle.Bold;
        var shadow = t.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0, 0, 0, 0.5f);
        shadow.effectDistance = new Vector2(0, -3);
        return b;
    }

    InputField MakeInput(Transform parent, string placeholder, string initial,
        Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, int limit, InputField.ContentType type)
    {
        var go = new GameObject("Input", typeof(RectTransform), typeof(Image), typeof(InputField));
        go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
        var bg = go.GetComponent<Image>();
        bg.sprite = UiKit.ButtonSprite; bg.type = Image.Type.Sliced;
        bg.color = new Color(1f, 1f, 1f, 0.10f);
        var edge = go.AddComponent<Outline>();
        edge.effectColor = new Color(0.1f, 0.95f, 0.85f, 0.35f);
        edge.effectDistance = new Vector2(2, -2);
        Text ph = Label(go.transform, placeholder, 44, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.35f), Z, O, new Vector2(12, 0), new Vector2(-12, 0));
        Text tx = Label(go.transform, "", 48, TextAnchor.MiddleCenter, Color.white, Z, O, new Vector2(12, 0), new Vector2(-12, 0));
        tx.supportRichText = false;
        var f = go.GetComponent<InputField>();
        f.textComponent = tx; f.placeholder = ph;
        f.characterLimit = limit; f.contentType = type;
        f.text = initial;
        return f;
    }

    // ----- screens -----

    void BuildSafety()
    {
        safety = MakeScreen("Safety", true);
        Label(safety.transform, "SAFETY FIRST", 80, TextAnchor.MiddleCenter, Teal,
            new Vector2(0, 0.78f), new Vector2(1, 0.88f), Z, Z).fontStyle = FontStyle.Bold;
        RectTransform card = Card(safety.transform, "SafetyCard", new Vector2(0.06f, 0.30f), new Vector2(0.94f, 0.76f));
        Label(card, "This is a game of looking, not running.\n\n" +
            "-  Play only in a safe, open place\n" +
            "-  Walk. Never run while looking at the screen\n" +
            "-  Watch for stairs, roads, walls and people\n" +
            "-  Only play with people who agreed to play\n" +
            "-  The phone is the only blaster. No toy guns\n" +
            "-  No photos or face data are kept. Clothes colours are just numbers, kept only while the app is open",
            38, TextAnchor.UpperLeft, Color.white, Z, O, new Vector2(40, 30), new Vector2(-40, -30));
        popDelay = 0.1f;
        Btn(safety.transform, "I UNDERSTAND", Green, null, 48, new Vector2(0.12f, 0.15f), new Vector2(0.88f, 0.24f), Z, Z,
            () => { safetyOk = true; PlayerPrefs.SetInt("ltSafetyOk", 1); PlayerPrefs.Save(); UiSfx.Play(UiSfx.Confirm); });
    }

    void BuildMenu()
    {
        menu = MakeScreen("Menu", true);
        Text title = Label(menu.transform, "AR LASER TAG", 100, TextAnchor.MiddleCenter, Color.white,
            new Vector2(0, 0.80f), new Vector2(1, 0.92f), Z, Z);
        title.fontStyle = FontStyle.Bold;
        Glow(title, new Color(0.1f, 0.95f, 0.85f, 0.55f), 5f);
        title.gameObject.AddComponent<UiPulse>().amount = 0.025f;
        popDelay = 0f;
        Btn(menu.transform, "HOW TO PLAY", Blue, null, 28, new Vector2(0.60f, 0.935f), new Vector2(0.95f, 0.985f), Z, Z,
            () => OpenGuide(0));
        Label(menu.transform, "REAL PLAYERS  •  REAL WORLD", 34, TextAnchor.MiddleCenter, Teal,
            new Vector2(0, 0.765f), new Vector2(1, 0.805f), Z, Z);

        string saved = PlayerPrefs.GetString("ltName", "");
        if (saved.Length == 0) saved = "Player" + Random.Range(10, 99);

        RectTransform card = Card(menu.transform, "MenuCard", new Vector2(0.06f, 0.17f), new Vector2(0.94f, 0.74f));
        Label(card, "CALLSIGN", 30, TextAnchor.LowerLeft, new Color(1, 1, 1, 0.55f), new Vector2(0.07f, 0.89f), new Vector2(0.93f, 0.95f), Z, Z);
        nameInput = MakeInput(card, "Name", saved, new Vector2(0.07f, 0.77f), new Vector2(0.93f, 0.89f), Z, Z, 12, InputField.ContentType.Alphanumeric);

        popDelay = 0.15f;
        Btn(card, "HOST A GAME", Blue, null, 50, new Vector2(0.07f, 0.55f), new Vector2(0.93f, 0.70f), Z, Z, OnHostClicked);

        Label(card, "—  OR JOIN A FRIEND  —", 30, TextAnchor.MiddleCenter, new Color(1, 1, 1, 0.45f), new Vector2(0.07f, 0.45f), new Vector2(0.93f, 0.52f), Z, Z);
        Label(card, "ROOM CODE", 30, TextAnchor.LowerLeft, new Color(1, 1, 1, 0.55f), new Vector2(0.07f, 0.37f), new Vector2(0.93f, 0.43f), Z, Z);
        codeInput = MakeInput(card, "1234", "", new Vector2(0.07f, 0.25f), new Vector2(0.93f, 0.37f), Z, Z, 4, InputField.ContentType.IntegerNumber);
        Btn(card, "JOIN", Green, null, 50, new Vector2(0.07f, 0.05f), new Vector2(0.93f, 0.20f), Z, Z, OnJoinClicked);

        Label(menu.transform, TagText, 24, TextAnchor.LowerCenter, new Color(1, 1, 1, 0.35f), new Vector2(0.05f, 0.005f), new Vector2(0.95f, 0.03f), Z, Z);
        menuMessage = Label(menu.transform, "", 36, TextAnchor.UpperCenter, new Color(1f, 0.8f, 0.3f),
            new Vector2(0.08f, 0.09f), new Vector2(0.92f, 0.16f), Z, Z);
        Label(menu.transform, "All phones on the same Wi-Fi, or the host's hotspot", 30, TextAnchor.MiddleCenter, new Color(1, 1, 1, 0.45f),
            new Vector2(0.05f, 0.03f), new Vector2(0.95f, 0.07f), Z, Z);
    }

    void BuildLobby()
    {
        lobby = MakeScreen("Lobby", true);
        lobbyHeader = Label(lobby.transform, "", 64, TextAnchor.MiddleCenter, Color.white,
            new Vector2(0.05f, 0.85f), new Vector2(0.95f, 0.97f), Z, Z);
        lobbyHeader.fontStyle = FontStyle.Bold;
        Glow(lobbyHeader, new Color(0.1f, 0.95f, 0.85f, 0.5f), 4f);

        popDelay = 0f;
        modeButton = Btn(lobby.transform, "MODE", Blue, null, 32, new Vector2(0.04f, 0.79f), new Vector2(0.52f, 0.845f), Z, Z,
            () => { if (game != null) game.CycleMode(); });
        teamsButton = Btn(lobby.transform, "TEAMS", Grey, null, 32, new Vector2(0.56f, 0.79f), new Vector2(0.96f, 0.845f), Z, Z,
            () => { if (game != null) game.ToggleTeams(); });

        RectTransform listCard = Card(lobby.transform, "ListCard", new Vector2(0.04f, 0.35f), new Vector2(0.96f, 0.78f));
        for (int i = 0; i < 10; i++)
        {
            var row = new LobbyRow();
            float top = 1f - i * 0.1f - 0.005f;
            Image bg = Img(listCard, "Row" + i, new Color(1, 1, 1, 0.07f), UiKit.ButtonSprite,
                new Vector2(0.02f, top - 0.088f), new Vector2(0.98f, top), Z, Z);
            bg.type = Image.Type.Sliced;
            row.root = bg.gameObject;
            row.root.AddComponent<UiPop>().duration = 0.25f;
            Image av = Img(row.root.transform, "Avatar", Teal, UiKit.GlowSprite, new Vector2(0.01f, 0.08f), new Vector2(0.1f, 0.92f), Z, Z);
            av.color = new Color(0.1f, 0.6f, 0.9f, 0.9f);
            row.avatar = av;
            row.initial = Label(row.root.transform, "", 34, TextAnchor.MiddleCenter, Color.white, new Vector2(0.01f, 0), new Vector2(0.1f, 1), Z, Z);
            row.initial.fontStyle = FontStyle.Bold;
            row.name = Label(row.root.transform, "", 38, TextAnchor.MiddleLeft, Color.white, new Vector2(0.12f, 0), new Vector2(0.52f, 1), Z, Z);
            row.shirt = Img(row.root.transform, "Shirt", Color.grey, UiKit.ButtonSprite, new Vector2(0.53f, 0.2f), new Vector2(0.60f, 0.8f), Z, Z);
            row.shirt.type = Image.Type.Sliced;
            row.pants = Img(row.root.transform, "Pants", Color.grey, UiKit.ButtonSprite, new Vector2(0.62f, 0.2f), new Vector2(0.69f, 0.8f), Z, Z);
            row.pants.type = Image.Type.Sliced;
            row.status = Label(row.root.transform, "", 32, TextAnchor.MiddleRight, Color.white, new Vector2(0.70f, 0), new Vector2(1, 1), Z, new Vector2(-16, 0));
            row.status.fontStyle = FontStyle.Bold;
            row.root.SetActive(false);
            rows.Add(row);
        }

        Label(lobby.transform, TagText, 24, TextAnchor.LowerCenter, new Color(1, 1, 1, 0.35f), new Vector2(0.05f, 0.005f), new Vector2(0.95f, 0.03f), Z, Z);
        lobbyInfo = Label(lobby.transform, "", 34, TextAnchor.UpperCenter, new Color(1f, 0.85f, 0.4f),
            new Vector2(0.06f, 0.225f), new Vector2(0.94f, 0.345f), Z, Z);

        popDelay = 0.1f;
        scanButton = Btn(lobby.transform, "SCAN CLOTHES", Blue, null, 32, new Vector2(0.06f, 0.13f), new Vector2(0.49f, 0.215f), Z, Z,
            () => { if (scanner != null) scanner.Begin(); });
        readyButton = Btn(lobby.transform, "START POINT", Blue, null, 32, new Vector2(0.51f, 0.13f), new Vector2(0.94f, 0.215f), Z, Z,
            () => { readyOpen = true; if (game != null) game.SetReadyPrepare(true); });
        startButton = Btn(lobby.transform, "START GAME", Green, null, 48, new Vector2(0.06f, 0.035f), new Vector2(0.62f, 0.12f), Z, Z,
            () => { if (game != null) game.StartGame(); UiSfx.Play(UiSfx.Confirm); });
        Btn(lobby.transform, "LEAVE", Grey, null, 40, new Vector2(0.66f, 0.035f), new Vector2(0.94f, 0.12f), Z, Z,
            () => { if (game != null) game.Leave(); UiSfx.Play(UiSfx.Back); });
    }

    void BuildScan()
    {
        scanPanel = MakeScreen("Scan", false);
        Image banner = Img(scanPanel.transform, "Banner", new Color(0.03f, 0.06f, 0.1f, 0.9f), UiKit.PanelSprite, new Vector2(0.04f, 0.80f), new Vector2(0.96f, 0.97f), Z, Z);
        banner.type = Image.Type.Sliced; banner.raycastTarget = true;
        scanTitle = Label(banner.transform, "", 52, TextAnchor.MiddleCenter, Teal, Z, O, new Vector2(20, 0), new Vector2(-20, 0));
        scanTitle.fontStyle = FontStyle.Bold;

        // scan ring in the middle: this is the spot that is read
        Image sr = Img(scanPanel.transform, "ScanRing", Teal, ring, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-70, -50), new Vector2(70, 50));
        sr.gameObject.AddComponent<UiPulse>().amount = 0.08f;

        Label(scanPanel.transform, "Fill the ring with one colour of the clothes.\nGet close so nothing else is inside it.",
            34, TextAnchor.MiddleCenter, Color.white, new Vector2(0.05f, 0.24f), new Vector2(0.95f, 0.32f), Z, Z);
        popDelay = 0f;
        Btn(scanPanel.transform, "CAPTURE", Red, null, 50, new Vector2(0.08f, 0.11f), new Vector2(0.62f, 0.22f), Z, Z,
            () => { if (scanner != null) scanner.Capture(); UiSfx.Play(UiSfx.Confirm); });
        Btn(scanPanel.transform, "BACK", Grey, null, 40, new Vector2(0.66f, 0.11f), new Vector2(0.92f, 0.22f), Z, Z,
            () => { if (scanner != null) scanner.Cancel(); UiSfx.Play(UiSfx.Back); });
    }

    // START POINT screen: a step-by-step guide that every player sees. The host
    // taps READY NOW when everyone is tracking, and every phone sets (0,0) and
    // "forward" at that moment.
    void BuildReady()
    {
        readyPanel = MakeScreen("StartPoint", true);
        RectTransform card = Card(readyPanel.transform, "ReadyCard", new Vector2(0.04f, 0.28f), new Vector2(0.96f, 0.96f));
        readyTitle = Label(card, "SET THE START POINT", 46, TextAnchor.MiddleCenter, Teal, new Vector2(0f, 0.90f), new Vector2(0.70f, 1f), Z, Z);
        readyTitle.fontStyle = FontStyle.Bold;
        popDelay = 0f;
        Btn(card, "SHOW ME", Blue, null, 30, new Vector2(0.72f, 0.915f), new Vector2(0.98f, 0.985f), Z, Z, () => OpenGuide(2));
        Label(card,
            "1. Stand in a row, side by side, close together.\n" +
            "2. Hold your phone UP, camera facing the same wall as everyone else. Do not lay it flat.\n" +
            "3. Move it slowly left and right until it says TRACKING OK.\n" +
            "4. Keep it steady. Only the HOST taps READY NOW (green button).\n" +
            "5. Wait until every name below says START POINT SET.\n" +
            "6. The host taps BACK. READY NOW only sets the start point, it does not start the game.\n" +
            "7. The host taps START GAME in the lobby. After the countdown, walk apart and play.",
            32, TextAnchor.UpperLeft, Color.white, new Vector2(0.05f, 0.48f), new Vector2(0.95f, 0.90f), Z, Z);
        readyStatus = Label(card, "", 34, TextAnchor.UpperLeft, Color.white, new Vector2(0.05f, 0.02f), new Vector2(0.95f, 0.47f), Z, Z);
        readyStatus.supportRichText = true;

        popDelay = 0f;
        readyNow = Btn(readyPanel.transform, "READY NOW", Green, null, 46, new Vector2(0.06f, 0.13f), new Vector2(0.62f, 0.24f), Z, Z,
            () =>
            {
                string reason = ReadyBlockReason();
                if (reason != null) { readyMsg = reason; readyMsgBad = true; }
                else
                {
                    net.HostReady();
                    readyMsg = net.Calibrated ? "START POINT SENT to all phones" : "Could not set the start point (no AR camera)";
                    readyMsgBad = !net.Calibrated;
                }
                readyMsgTime = Time.time;
                UiSfx.Play(UiSfx.Confirm);
            });
        Btn(readyPanel.transform, "BACK", Grey, null, 40, new Vector2(0.66f, 0.13f), new Vector2(0.94f, 0.24f), Z, Z,
            () => { readyOpen = false; if (game != null) game.SetReadyPrepare(false); UiSfx.Play(UiSfx.Back); });
        Label(readyPanel.transform, TagText, 24, TextAnchor.LowerCenter, new Color(1, 1, 1, 0.35f), new Vector2(0.05f, 0.005f), new Vector2(0.95f, 0.03f), Z, Z);
    }

    // Why READY NOW cannot work yet, or null when it can. The button stays tappable
    // so the host always gets an answer instead of a silent grey button.
    string ReadyBlockReason()
    {
        if (!game.IsHost) return "Only the host can tap READY NOW";
        int total = 0;
        foreach (GameManager.PlayerInfo p in game.Roster)
        {
            total++;
            if (p.online && !net.IsPlayerTracking(p.id))
                return (p.id == net.MyId ? "Your phone" : p.name) + " is not tracking yet. Move the phone slowly and show the room.";
        }
        if (total < 2) return "Wait for at least one more player to join";
        return null;
    }

    void UpdateReady()
    {
        bool host = game.IsHost;
        readyNow.gameObject.SetActive(host);
        readyTitle.text = game.CurrentPhase == GameManager.Phase.Playing ? "REGROUP - GAME PAUSED" : "SET THE START POINT";
        var sb = new System.Text.StringBuilder();
        const string ok = "<color=#33e0a0>", warn = "<color=#ffcc44>", bad = "<color=#ff5566>", end = "</color>";
        if (readyMsg != null && Time.time - readyMsgTime < 5f)
            sb.Append(readyMsgBad ? bad : ok).Append(readyMsg).Append(end).Append("\n\n");

        if (host)
        {
            bool allTracking = true;
            int set = 0, total = 0;
            foreach (GameManager.PlayerInfo p in game.Roster)
            {
                bool trk = net.IsPlayerTracking(p.id), isSet = net.IsPlayerReady(p.id);
                total++;
                if (isSet) set++;
                if (p.online && !trk) allTracking = false;
                string state = !p.online ? bad + "OFFLINE" + end
                    : isSet ? ok + "START POINT SET" + end
                    : trk ? ok + "TRACKING OK" + end
                    : warn + "MOVE PHONE SLOWLY" + end;
                sb.Append(p.name).Append(p.id == net.MyId ? " (you)" : "").Append("   ").Append(state).Append('\n');
            }
            sb.Append("\nSet: ").Append(set).Append(" / ").Append(total);
            if (!allTracking) sb.Append("\n").Append(warn).Append("Wait until every phone says TRACKING OK").Append(end);
            else if (set < total) sb.Append("\nTap READY NOW");
            if (set == total && total >= 2)
                sb.Append("\n").Append(ok).Append("All set. Now tap BACK, then START GAME.").Append(end);
            readyNow.interactable = true;
        }
        else
        {
            bool trk = net.MyTracking;
            bool isSet = net.Calibrated && net.ReadyNumber != 0;
            sb.Append("Your phone: ").Append(trk ? ok + "TRACKING OK" + end : warn + "MOVE PHONE SLOWLY, SHOW THE ROOM" + end).Append('\n');
            sb.Append(isSet ? ok + "START POINT SET. Stay where you are. The host will tap START GAME." + end : "Waiting for the host to tap READY NOW...");
        }
        readyStatus.text = sb.ToString();
    }

    void BuildHud()
    {
        smallPill = UiKit.Rounded(64, 22, 1f, 0.78f);
        hud = Group(canvas.transform, "Hud", new Color(0, 0, 0, 0));

        // damage vignette (red edges) instead of a flat red screen
        flashImage = Img(hud.transform, "Flash", new Color(1, 0.05f, 0.1f, 0), UiKit.VignetteSprite, Z, O, Z, Z);

        // top-left: HP bar
        Image back = Img(hud.transform, "HpBack", new Color(0.02f, 0.05f, 0.09f, 0.7f), smallPill, new Vector2(0, 1), new Vector2(0, 1), new Vector2(24, -124), new Vector2(508, -60));
        back.type = Image.Type.Sliced;
        hpFillImage = Img(hud.transform, "HpFill", Teal, smallPill, new Vector2(0, 1), new Vector2(0, 1), new Vector2(30, -118), new Vector2(502, -66));
        hpFillImage.type = Image.Type.Sliced;
        hpFill = hpFillImage.GetComponent<RectTransform>();
        hpText = Label(hud.transform, "HP 200", 42, TextAnchor.MiddleLeft, Color.white, new Vector2(0, 1), new Vector2(0, 1), new Vector2(34, -176), new Vector2(504, -128));
        hpText.fontStyle = FontStyle.Bold;
        Glow(hpText, new Color(0, 0, 0, 0.7f), 2f);
        killsText = Label(hud.transform, "KILLS 0", 34, TextAnchor.MiddleLeft, new Color(1, 1, 1, 0.85f), new Vector2(0, 1), new Vector2(0, 1), new Vector2(34, -220), new Vector2(504, -178));

        // top-right: timer pill and alive count
        Image timerBack = Img(hud.transform, "TimerBack", new Color(0.02f, 0.05f, 0.09f, 0.7f), smallPill, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-300, -132), new Vector2(-24, -56));
        timerBack.type = Image.Type.Sliced;
        timerText = Label(hud.transform, "5:00", 62, TextAnchor.MiddleCenter, Color.white, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-300, -132), new Vector2(-24, -56));
        timerText.fontStyle = FontStyle.Bold;
        aliveText = Label(hud.transform, "ALIVE 0/0", 34, TextAnchor.MiddleCenter, Teal, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-300, -184), new Vector2(-24, -134));

        // radar: round map under the timer. Up = where you look. Needs the START POINT.
        var rr = new GameObject("Radar", typeof(RectTransform));
        rr.transform.SetParent(hud.transform, false);
        radarRoot = rr.GetComponent<RectTransform>();
        Place(radarRoot, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-300, -470), new Vector2(-24, -194));
        Img(radarRoot, "RadarBack", new Color(0.02f, 0.06f, 0.1f, 0.6f), circle, Z, O, Z, Z);
        Img(radarRoot, "RadarRing", new Color(0.1f, 0.95f, 0.85f, 0.55f), ring, Z, O, Z, Z);
        Img(radarRoot, "RadarMe", Color.white, circle, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-9, -9), new Vector2(9, 9));
        Img(radarRoot, "RadarFwd", new Color(1, 1, 1, 0.5f), null, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-2, 9), new Vector2(2, 44));
        Text rl = Label(radarRoot, "RADAR ~" + (int)radarRangeM + " m", 22, TextAnchor.LowerCenter, new Color(1, 1, 1, 0.6f), Z, new Vector2(1, 0), new Vector2(0, -26), new Vector2(0, -2));
        rl.horizontalOverflow = HorizontalWrapMode.Overflow;
        for (int i = 0; i < 10; i++)
        {
            Image d = Img(radarRoot, "Dot" + i, Red, circle, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-11, -11), new Vector2(11, 11));
            d.gameObject.SetActive(false);
            radarDots.Add(d);
        }

        // lock-on box (4 lines) and its tag
        var lr = new GameObject("Lock", typeof(RectTransform));
        lr.transform.SetParent(hud.transform, false);
        lockRoot = lr.GetComponent<RectTransform>();
        Place(lockRoot, Z, O, Z, Z);
        for (int i = 0; i < 4; i++)
            lockLines[i] = Img(lockRoot, "L" + i, Red, null, Z, Z, Z, Z);
        tagText = Label(lockRoot, "", 36, TextAnchor.MiddleLeft, Red, Z, Z, Z, Z);
        tagText.fontStyle = FontStyle.Bold;
        tagText.horizontalOverflow = HorizontalWrapMode.Overflow;
        Glow(tagText, new Color(0, 0, 0, 0.8f), 2f);

        // reticle: teal ring with a soft glow
        Img(hud.transform, "ReticleGlow", new Color(0.1f, 0.95f, 0.85f, 0.18f), UiKit.GlowSprite, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-110, -110), new Vector2(110, 110));
        reticle = Img(hud.transform, "Reticle", Teal, ring, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-56, -56), new Vector2(56, 56));
        reasonText = Label(hud.transform, "", 30, TextAnchor.MiddleCenter, new Color(1, 1, 1, 0.85f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-330, -150), new Vector2(330, -85));
        Glow(reasonText, new Color(0, 0, 0, 0.8f), 2f);

        // hit marker (X) in the middle, pops when a shot lands
        var hm = new GameObject("HitMarker", typeof(RectTransform));
        hm.transform.SetParent(hud.transform, false);
        Place(hm.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-30, -30), new Vector2(30, 30));
        for (int i = 0; i < 2; i++)
        {
            Image bar = Img(hm.transform, "Bar" + i, Color.white, null, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-34, -4), new Vector2(34, 4));
            bar.rectTransform.localRotation = Quaternion.Euler(0, 0, i == 0 ? 45f : -45f);
        }
        hitMarker = hm.AddComponent<UiFlash>();
        hitMarker.duration = 0.25f; hitMarker.growth = 0.5f;
        hm.SetActive(false);

        shotText = Label(hud.transform, "", 58, TextAnchor.MiddleCenter, Color.yellow,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-400, 110), new Vector2(400, 210));
        shotText.fontStyle = FontStyle.Bold;
        Glow(shotText, new Color(0, 0, 0, 0.8f), 3f);

        outText = Label(hud.transform, "YOU ARE OUT\nwatch the others", 64, TextAnchor.MiddleCenter, Red,
            new Vector2(0, 0.55f), new Vector2(1, 0.7f), Z, Z);
        outText.fontStyle = FontStyle.Bold;
        Glow(outText, new Color(0, 0, 0, 0.8f), 3f);

        connText = Label(hud.transform, "", 38, TextAnchor.MiddleCenter, new Color(1f, 0.8f, 0.3f),
            new Vector2(0.05f, 0.82f), new Vector2(0.95f, 0.88f), Z, Z);
        connText.fontStyle = FontStyle.Bold;
        Glow(connText, new Color(0, 0, 0, 0.85f), 3f);

        BuildBlaster();

        // FIRE: glowing round button, bottom right
        Img(hud.transform, "FireGlow", new Color(1f, 0.2f, 0.25f, 0.35f), UiKit.GlowSprite, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-440, -20), new Vector2(60, 480))
            .gameObject.AddComponent<UiPulse>().amount = 0.07f;
        popDelay = 0f;
        Button fire = Btn(hud.transform, "FIRE", Red, circle, 54, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-330, 90), new Vector2(-50, 370),
            () => { if (targeting != null) targeting.Fire(); });
        fire.gameObject.name = "FireRound";
        Img(fire.transform, "FireRing", new Color(1, 1, 1, 0.55f), ring, Z, O, new Vector2(14, 14), new Vector2(-14, -14));

        // DBG toggle, small, bottom-left
        Btn(hud.transform, "EXIT", new Color(0.35f, 0.12f, 0.15f, 0.8f), null, 28, new Vector2(0, 0), new Vector2(0, 0), new Vector2(164, 24), new Vector2(290, 90),
            () => { if (game != null) game.Leave(); UiSfx.Play(UiSfx.Back); });
        regroupButton = Btn(hud.transform, "REGROUP", new Color(0.12f, 0.3f, 0.4f, 0.85f), null, 26, new Vector2(0, 0), new Vector2(0, 0), new Vector2(314, 24), new Vector2(490, 90),
            () =>
            {
                if (game == null || !game.IsHost) return;
                if (Time.time - regroupAsk > 3f) { regroupAsk = Time.time; UiSfx.Play(UiSfx.Click); return; }   // first tap asks, second tap confirms
                regroupAsk = -99f;
                readyOpen = true; game.SetReadyPrepare(true); UiSfx.Play(UiSfx.Confirm);
            });
        if (Debug.isDebugBuild)      // debug tools are for development builds only
            Btn(hud.transform, "DBG", new Color(0.2f, 0.2f, 0.25f, 0.75f), null, 28, new Vector2(0, 0), new Vector2(0, 0), new Vector2(24, 24), new Vector2(150, 90),
                ToggleDebug);
    }

    // The player's laser blaster (drawn in code), and the laser beam from its tip.
    const float GunHeight = 440f, GunWidth = 314f, GunLift = -70f;
    float GunTipY { get { return GunLift + GunHeight * BlasterArt.TipV; } }

    void BuildBlaster()
    {
        Vector2 b = new Vector2(0.5f, 0f);

        // soft glow behind the gun
        Img(hud.transform, "GunGlow", new Color(0.1f, 0.9f, 0.85f, 0.16f), UiKit.GlowSprite, b, b, new Vector2(-300, 60), new Vector2(300, 520));

        Image gun = Img(hud.transform, "Blaster", Color.white, BlasterArt.Create(), b, b,
            new Vector2(-GunWidth * 0.5f, GunLift), new Vector2(GunWidth * 0.5f, GunLift + GunHeight));
        gun.rectTransform.pivot = new Vector2(0.5f, 0f);
        // pivot changed the position basis: set it explicitly
        gun.rectTransform.anchorMin = gun.rectTransform.anchorMax = b;
        gun.rectTransform.sizeDelta = new Vector2(GunWidth, GunHeight);
        gun.rectTransform.anchoredPosition = new Vector2(0f, GunLift);
        gun.preserveAspect = true;
        gunSway = gun.gameObject.AddComponent<UiGunSway>();

        // beam: bright core with a wide soft halo
        beam = Img(hud.transform, "Beam", Color.white, null, b, b, new Vector2(-5, GunTipY), new Vector2(5, GunTipY + 10));
        beam.rectTransform.pivot = new Vector2(0.5f, 0f);
        beamHalo = Img(beam.transform, "Halo", Teal, UiKit.GlowSprite, Z, O, new Vector2(-26, -10), new Vector2(26, 10));
        beam.gameObject.SetActive(false);

        // muzzle flash at the tip
        muzzleGo = Img(hud.transform, "MuzzleFlash", new Color(0.9f, 1f, 0.95f, 0.95f), UiKit.GlowSprite, b, b,
            new Vector2(-90, GunTipY - 90), new Vector2(90, GunTipY + 90)).gameObject;
        muzzleFx = muzzleGo.AddComponent<UiFlash>();
        muzzleFx.duration = 0.12f; muzzleFx.growth = 0.4f;
        muzzleGo.SetActive(false);
    }

    void FireBeam(bool hit)
    {
        beamColor = hit ? Red : Teal;
        beamTimer = 0.2f;
        // straight up from the blaster tip to the screen centre (the reticle)
        float canvasH = canvas.GetComponent<RectTransform>().rect.height;
        float length = Mathf.Max(60f, canvasH * 0.5f - GunTipY);
        RectTransform rt = beam.rectTransform;
        rt.offsetMin = new Vector2(-5, GunTipY);
        rt.offsetMax = new Vector2(5, GunTipY + length);
        beamHalo.color = new Color(beamColor.r, beamColor.g, beamColor.b, 0.8f);
        beam.gameObject.SetActive(true);
        muzzleFx.Show();
        if (gunSway != null) gunSway.Kick();
        if (hit && hitMarker != null) hitMarker.Show();
    }

    void BuildCountdown()
    {
        countdownGo = Group(canvas.transform, "Countdown", new Color(0, 0, 0, 0.4f));
        countdownGo.GetComponent<Image>().raycastTarget = false;
        countdownText = Label(countdownGo.transform, "5", 320, TextAnchor.MiddleCenter, Color.white, Z, O, Z, Z);
        countdownText.fontStyle = FontStyle.Bold;
        Glow(countdownText, new Color(0.1f, 0.95f, 0.85f, 0.7f), 6f);
        Text ready = Label(countdownGo.transform, "GET READY", 60, TextAnchor.MiddleCenter, Teal, new Vector2(0, 0.62f), new Vector2(1, 0.72f), Z, Z);
        ready.fontStyle = FontStyle.Bold;
        ready.gameObject.AddComponent<UiPulse>().amount = 0.05f;
    }

    void BuildOver()
    {
        over = MakeScreen("Over", true);
        overTitle = Label(over.transform, "", 84, TextAnchor.MiddleCenter, Color.white, new Vector2(0.04f, 0.80f), new Vector2(0.96f, 0.93f), Z, Z);
        overTitle.fontStyle = FontStyle.Bold;
        Glow(overTitle, new Color(1f, 0.8f, 0.2f, 0.6f), 5f);
        overTitle.gameObject.AddComponent<UiPulse>().amount = 0.03f;
        RectTransform card = Card(over.transform, "BoardCard", new Vector2(0.06f, 0.30f), new Vector2(0.94f, 0.78f));
        overBoard = Label(card, "", 42, TextAnchor.UpperLeft, Color.white, Z, O, new Vector2(40, 30), new Vector2(-40, -30));
        popDelay = 0.1f;
        playAgain = Btn(over.transform, "PLAY AGAIN", Green, null, 46, new Vector2(0.06f, 0.14f), new Vector2(0.62f, 0.24f), Z, Z,
            () => { if (game != null) game.PlayAgain(); UiSfx.Play(UiSfx.Confirm); });
        Btn(over.transform, "LEAVE", Grey, null, 40, new Vector2(0.66f, 0.14f), new Vector2(0.94f, 0.24f), Z, Z,
            () => { if (game != null) game.Leave(); UiSfx.Play(UiSfx.Back); });
    }

    void BuildAudio()
    {
        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        UiSfx.Source = audioSource;

        var amb = gameObject.AddComponent<AudioSource>();
        amb.clip = UiSfx.Ambient;
        amb.loop = true;
        amb.volume = 0.18f;
        amb.Play();
    }

    // Soft-edged disc, or a ring when thickness > 0 (fraction of the radius).
    static Sprite MakeCircle(int size, float ringThickness)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r;
                float a = Mathf.Clamp01((1f - d) * r * 0.5f);            // outer edge
                if (ringThickness > 0f) a *= Mathf.Clamp01((d - (1f - ringThickness)) * r * 0.5f);   // hole
                tex.SetPixel(x, y, new Color(1, 1, 1, a));
            }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    // ------------------------------------------------------------------
    // actions and events
    // ------------------------------------------------------------------

    void OnHostClicked()
    {
        string nm = NetManager.Clean(nameInput.text);
        PlayerPrefs.SetString("ltName", nm);
        string code = Random.Range(1000, 10000).ToString();
        game.HostGame(nm, code);
        menuMessage.text = game.Message;
    }

    void OnJoinClicked()
    {
        if (codeInput.text.Length != 4) { menuMessage.text = "Type the 4-digit room code from the host"; return; }
        string nm = NetManager.Clean(nameInput.text);
        PlayerPrefs.SetString("ltName", nm);
        game.JoinGame(nm, codeInput.text);
        menuMessage.text = "";
    }

    void ToggleDebug()
    {
        if (!Debug.isDebugBuild) return;
        debugOn = !debugOn;
        if (detection != null) detection.SetDebugVisible(debugOn, debugOn);
        if (legacyStatus != null) legacyStatus.SetActive(debugOn);
    }

    void OnPhase(GameManager.Phase p)
    {
        if (p != GameManager.Phase.Lobby && scanner != null) scanner.Cancel();
        lastTick = -1;
        if (p == GameManager.Phase.Playing) Play(UiSfx.Go);
        if (p == GameManager.Phase.Over)
            Play(game.WinnerId >= 0 && game.WinnerId == net.MyId ? UiSfx.Win : UiSfx.Lose);
    }

    void OnGotHit()
    {
        flash = 1f;
        Play(UiSfx.Hurt);
        Handheld.Vibrate();
    }

    void OnHitLanded() { Play(UiSfx.HitMark); }

    void OnShot(bool hit, string msg)
    {
        shotText.text = msg;
        shotText.color = hit ? Color.yellow : new Color(1, 1, 1, 0.8f);
        shotTimer = 0.8f;
        if (game != null && game.CurrentPhase == GameManager.Phase.Playing && game.IsMeAlive)
        {
            Play(UiSfx.Pew);
            if (hit) Play(UiSfx.HitMark);
            FireBeam(hit);
        }
        if (hit) Handheld.Vibrate();
    }

    void Play(AudioClip c)
    {
        UiSfx.Play(c);
    }

    // ------------------------------------------------------------------
    // per-frame
    // ------------------------------------------------------------------

    void Update()
    {
        if (game == null || canvas == null) return;

        GameManager.Phase phase = game.CurrentPhase;
        bool scanning = scanner != null &&
            (scanner.CurrentStep == ClothesScanner.Step.Shirt || scanner.CurrentStep == ClothesScanner.Step.Pants);

        safety.SetActive(phase == GameManager.Phase.Menu && !safetyOk);
        menu.SetActive(phase == GameManager.Phase.Menu && safetyOk);
        // START POINT screen: clients open it by themselves when the host does.
        if (phase != GameManager.Phase.Lobby && phase != GameManager.Phase.Playing) { readyOpen = false; prepSeen = false; }
        else if (!game.IsHost)
        {
            bool prep = game.ReadyPrepare;
            if (prep && !prepSeen) readyOpen = true;
            if (!prep && prepSeen) readyOpen = false;
            prepSeen = prep;
        }
        bool showReady = (phase == GameManager.Phase.Lobby || phase == GameManager.Phase.Playing) && !scanning && readyOpen;

        lobby.SetActive(phase == GameManager.Phase.Lobby && !scanning && !showReady);
        readyPanel.SetActive(showReady);
        scanPanel.SetActive(phase == GameManager.Phase.Lobby && scanning);
        hud.SetActive((phase == GameManager.Phase.Countdown || phase == GameManager.Phase.Playing) && !showReady);
        if (regroupButton != null)
        {
            regroupButton.gameObject.SetActive(game.IsHost && phase == GameManager.Phase.Playing);
            regroupButton.GetComponentInChildren<Text>().text = Time.time - regroupAsk < 3f ? "TAP AGAIN" : "REGROUP";
        }
        countdownGo.SetActive(phase == GameManager.Phase.Countdown);
        over.SetActive(phase == GameManager.Phase.Over);
        GuideUpdate(phase);
        HealthUpdate(phase);

        if (phase == GameManager.Phase.Menu && menuMessage != null && game.Message.Length > 0)
            menuMessage.text = game.Message;

        if (lobby.activeSelf) UpdateLobby();
        if (readyPanel.activeSelf) UpdateReady();
        if (scanPanel.activeSelf) scanTitle.text = scanner.Message;
        if (hud.activeSelf) UpdateHud(phase);
        if (countdownGo.activeSelf) UpdateCountdown();
        if (over.activeSelf) UpdateOver();
    }

    void UpdateLobby()
    {
        bool host = game.IsHost;
        lobbyHeader.text = host
            ? "ROOM  " + net.roomCode + "\n<size=30>friends: tap JOIN and type this code</size>"
            : "ROOM  " + net.roomCode;
        lobbyHeader.supportRichText = true;

        modeButton.GetComponentInChildren<Text>().text = game.CurrentMode == GameManager.Mode.Elimination ? "MODE: ELIMINATION" : "MODE: RESPAWN";
        teamsButton.GetComponentInChildren<Text>().text = game.TeamsEnabled ? "TEAMS: ON" : "TEAMS: OFF";
        modeButton.interactable = host;      // only the host can change the rules
        teamsButton.interactable = host;

        int count = game.Roster.Count;
        bool needScan = count >= 3;
        for (int i = 0; i < rows.Count; i++)
        {
            LobbyRow row = rows[i];
            bool used = i < count;
            row.root.SetActive(used);
            if (!used) continue;
            GameManager.PlayerInfo p = game.Roster[i];
            row.name.text = p.name + (p.id == net.MyId ? " (you)" : "") + (p.team != 0 ? "  [" + GameManager.TeamName(p.team) + "]" : "");
            row.avatar.color = p.team == 1 ? new Color(0.9f, 0.2f, 0.25f, 0.95f) : p.team == 2 ? new Color(0.15f, 0.45f, 1f, 0.95f) : new Color(0.1f, 0.6f, 0.9f, 0.9f);
            row.initial.text = p.name.Length > 0 ? p.name.Substring(0, 1).ToUpperInvariant() : "?";
            if (p.hasSig)
            {
                row.shirt.color = ColourMath.LabToRgb(p.sig[0], p.sig[1], p.sig[2]);
                row.pants.color = ColourMath.LabToRgb(p.sig[3], p.sig[4], p.sig[5]);
            }
            else { row.shirt.color = row.pants.color = new Color(0.3f, 0.3f, 0.3f, 1f); }
            if (!p.online) { row.status.text = "OFFLINE"; row.status.color = Red; }
            else if (p.alike) { row.status.text = "TOO ALIKE"; row.status.color = Red; }
            else if (needScan && !p.hasSig) { row.status.text = "SCAN"; row.status.color = new Color(1f, 0.8f, 0.3f); }
            else { row.status.text = "READY"; row.status.color = Teal; }
        }

        bool anyAlike = false;
        foreach (GameManager.PlayerInfo p in game.Roster) if (p.alike) anyAlike = true;

        string info;
        if (!net.Connected) info = "Searching for room " + net.roomCode + "...";
        else if (host)
        {
            string why;
            info = game.CanStart(out why) ? "Everyone is ready" : why;
        }
        else info = "Waiting for the host to start";
        if (anyAlike) info += "\nSome players wear similar clothes. Change a shirt or hits may be missed.";
        if (game.HasMySignature == false) info += needScan ? "\nTap SCAN CLOTHES (needed with 3+ players)" : "\nTip: both scan clothes so you cannot hit yourself";
        else info += "\nYour clothes are saved until you close the app. Tap CHANGE CLOTHES if you changed your outfit.";
        if (net.Connected && game.Roster.Count >= 3 && !(net.Calibrated && net.ReadyNumber != 0))
            info += "\nTip: tap START POINT (everyone together) so hits also use position.";
        lobbyInfo.text = info;

        startButton.gameObject.SetActive(host);
        string w;
        startButton.interactable = host && game.CanStart(out w);
        scanButton.interactable = net.Connected;
        scanButton.GetComponentInChildren<Text>().text = game.HasMySignature ? "CHANGE CLOTHES" : "SCAN CLOTHES";
        readyButton.interactable = net.Connected;
        readyButton.GetComponentInChildren<Text>().text = net.Calibrated && net.ReadyNumber != 0 ? "START POINT: SET" : "START POINT";
    }

    // Other players as dots, from the shared start point. Positions drift and come
    // only from phones that used START POINT, so this is a rough guide (hidden otherwise).
    void UpdateRadar()
    {
        bool ok = net != null && net.PositionsShared;
        radarRoot.gameObject.SetActive(ok);
        if (!ok) return;
        for (int i = 0; i < radarDots.Count; i++) radarDots[i].gameObject.SetActive(false);

        Vector3 mp; float myYaw;
        if (!net.TryGetSharedPose(net.MyId, out mp, out myYaw)) return;
        GameManager.PlayerInfo me = game.Me;
        float half = 138f - 14f;
        int n = 0;
        foreach (GameManager.PlayerInfo p in game.Roster)
        {
            if (p.id == net.MyId || !p.Alive || n >= radarDots.Count) continue;
            Vector3 cp; float cy;
            if (!net.TryGetSharedPose(p.id, out cp, out cy)) continue;
            float dx = cp.x - mp.x, dz = cp.z - mp.z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            float ang = (Mathf.Atan2(dx, dz) * Mathf.Rad2Deg - myYaw) * Mathf.Deg2Rad;   // + = to my right
            float r = Mathf.Min(dist / radarRangeM, 1f) * half;
            Image d = radarDots[n++];
            d.rectTransform.anchoredPosition = new Vector2(Mathf.Sin(ang) * r, Mathf.Cos(ang) * r);
            bool mate = game.TeamsEnabled && me != null && me.team != 0 && p.team == me.team;
            Color c = mate ? new Color(0.3f, 0.6f, 1f) : Red;
            c.a = dist > radarRangeM ? 0.45f : 1f;
            d.color = c;
            d.gameObject.SetActive(true);
        }
    }

    void UpdateHud(GameManager.Phase phase)
    {
        GameManager.PlayerInfo me = game.Me;
        int hp = me != null ? me.hp : net.MyHp;
        int kills = me != null ? me.kills : net.MyKills;
        int maxHp = Mathf.Max(1, net.maxHp);
        hp = Mathf.Clamp(hp, 0, maxHp);

        float f = hp / (float)maxHp;
        hpFill.anchorMax = hpFill.anchorMin;   // keep the fill anchored at the top-left corner
        hpFill.offsetMax = new Vector2(28 + 472 * f, -68);
        hpFillImage.color = f > 0.6f ? Teal : f > 0.3f ? new Color(1f, 0.8f, 0.2f) : Red;
        hpText.text = "HP " + hp;
        killsText.text = "KILLS " + kills;

        int secs = Mathf.CeilToInt(game.TimeLeft);
        timerText.text = phase == GameManager.Phase.Playing ? (secs / 60) + ":" + (secs % 60).ToString("00") : "--:--";
        aliveText.text = ScoreLine();
        UpdateRadar();
        connText.text = (!net.Connected || game.IsConnectionStale) && !game.IsHost ? game.Message : "";

        bool out_ = phase == GameManager.Phase.Playing && !game.IsMeAlive;
        outText.text = game.CurrentMode == GameManager.Mode.Respawn ? "DOWN\nrespawning..." : "YOU ARE OUT\nwatch the others";
        outText.gameObject.SetActive(out_);

        // red flash after being hit
        flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 1.5f);
        flashImage.color = new Color(1f, 0.05f, 0.1f, flash * 0.9f);

        // shot message
        if (shotTimer > 0f) shotTimer -= Time.deltaTime;
        shotText.gameObject.SetActive(shotTimer > 0f);

        // laser beam fade
        if (beamTimer > 0f)
        {
            beamTimer -= Time.deltaTime;
            float k = Mathf.Clamp01(beamTimer / 0.2f);
            beam.color = new Color(1f, 1f, 1f, k);
            beamHalo.color = new Color(beamColor.r, beamColor.g, beamColor.b, 0.8f * k);
            if (beamTimer <= 0f) beam.gameObject.SetActive(false);
        }

        // lock-on
        PersonTargeting.LockInfo li = targeting != null ? targeting.Current : default(PersonTargeting.LockInfo);
        bool show = phase == GameManager.Phase.Playing && li.hasPerson;
        lockRoot.gameObject.SetActive(show);
        reticle.color = show && li.canHit ? Red : Teal;
        reasonText.text = show && !li.canHit ? li.reason : "";
        if (show) DrawLock(li);
    }

    void DrawLock(PersonTargeting.LockInfo li)
    {
        Rect b = li.box;
        float x0 = b.xMin, x1 = b.xMax, yTop = 1f - b.yMin, yBot = 1f - b.yMax;
        Color c = li.canHit ? Red : li.isTeammate ? new Color(0.25f, 0.55f, 1f) : new Color(1f, 0.85f, 0.3f);
        const float t = 4f;

        SetLine(lockLines[0], new Vector2(x0, yTop), new Vector2(x1, yTop), new Vector2(0, -t), new Vector2(0, t), c);   // top
        SetLine(lockLines[1], new Vector2(x0, yBot), new Vector2(x1, yBot), new Vector2(0, -t), new Vector2(0, t), c);   // bottom
        SetLine(lockLines[2], new Vector2(x0, yBot), new Vector2(x0, yTop), new Vector2(-t, 0), new Vector2(t, 0), c);   // left
        SetLine(lockLines[3], new Vector2(x1, yBot), new Vector2(x1, yTop), new Vector2(-t, 0), new Vector2(t, 0), c);   // right

        RectTransform tr = tagText.rectTransform;
        tr.anchorMin = tr.anchorMax = new Vector2(x0, yTop);
        tr.pivot = new Vector2(0, 0);
        tr.anchoredPosition = new Vector2(0, 8);
        tr.sizeDelta = new Vector2(500, 50);
        tagText.color = c;
        tagText.text = li.canHit ? li.name.ToUpperInvariant() + "  " + li.hp + "  " + Mathf.RoundToInt(li.distance) + "m"
                                 : li.isTeammate ? "TEAMMATE " + li.name.ToUpperInvariant() : "PERSON  " + Mathf.RoundToInt(li.distance) + "m";
    }

    static void SetLine(Image img, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color c)
    {
        RectTransform rt = img.rectTransform;
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.offsetMin = oMin; rt.offsetMax = oMax;
        img.color = c;
    }

    // Top-right line under the timer.
    string ScoreLine()
    {
        if (game.TeamsEnabled)
        {
            int red = 0, blue = 0;
            foreach (GameManager.PlayerInfo p in game.Roster)
            {
                int v = game.CurrentMode == GameManager.Mode.Respawn ? p.kills : (p.Alive ? 1 : 0);
                if (p.team == 1) red += v; else if (p.team == 2) blue += v;
            }
            return "RED " + red + "  BLUE " + blue;
        }
        if (game.CurrentMode == GameManager.Mode.Respawn)
        {
            int top = 0;
            foreach (GameManager.PlayerInfo p in game.Roster) top = Mathf.Max(top, p.kills);
            return "TOP KILLS " + top;
        }
        return "ALIVE " + game.AliveCount + "/" + game.Roster.Count;
    }

    void UpdateCountdown()
    {
        int n = Mathf.CeilToInt(game.TimeLeft);
        countdownText.text = n > 0 ? n.ToString() : "GO";
        if (n != lastTick) { lastTick = n; Play(UiSfx.Tick); }
    }

    void UpdateOver()
    {
        string title;
        GameManager.PlayerInfo meInfo = game.Me;
        if (game.WinnerTeam != 0)
            title = meInfo != null && meInfo.team == game.WinnerTeam ? "YOUR TEAM WINS!" : GameManager.TeamName(game.WinnerTeam) + " TEAM WINS";
        else if (game.TeamsEnabled && game.WinnerId < 0) title = "DRAW";
        else if (game.WinnerId < 0) title = "NO WINNER";
        else if (game.WinnerId == net.MyId) title = "YOU WIN!";
        else
        {
            GameManager.PlayerInfo w = game.GetPlayer(game.WinnerId);
            title = (w != null ? w.name.ToUpperInvariant() : "PLAYER") + " WINS";
        }
        overTitle.text = title;

        var sorted = new List<GameManager.PlayerInfo>(game.Roster);
        sorted.Sort((a, b) =>
        {
            if (game.WinnerTeam != 0 && a.team != b.team) return a.team == game.WinnerTeam ? -1 : 1;
            if (a.id == game.WinnerId) return -1;
            if (b.id == game.WinnerId) return 1;
            int k = b.kills.CompareTo(a.kills);
            return k != 0 ? k : b.hp.CompareTo(a.hp);
        });
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < sorted.Count; i++)
        {
            GameManager.PlayerInfo p = sorted[i];
            sb.Append(i + 1).Append(".  ").Append(p.name);
            if (p.team != 0) sb.Append(" [").Append(GameManager.TeamName(p.team)).Append(']');
            sb.Append("   kills ").Append(p.kills);
            if (game.CurrentMode == GameManager.Mode.Respawn) sb.Append("   deaths ").Append(p.deaths);
            else sb.Append("   HP ").Append(Mathf.Max(0, p.hp)).Append(p.Alive ? "" : "   (out)");
            sb.Append('\n');
        }
        overBoard.text = sb.ToString();
        playAgain.gameObject.SetActive(game.IsHost);
    }
}
