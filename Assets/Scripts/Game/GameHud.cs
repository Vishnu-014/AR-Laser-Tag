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
public sealed class GameHud : MonoBehaviour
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

    Canvas canvas;
    Font font;
    Sprite circle, ring;

    // screens
    GameObject safety, menu, lobby, scanPanel, hud, countdownGo, over;

    // menu
    InputField nameInput, codeInput;
    Text menuMessage;

    // lobby
    Text lobbyHeader, lobbyInfo;
    Button startButton, scanButton;
    readonly List<LobbyRow> rows = new List<LobbyRow>();

    // scan
    Text scanTitle;

    // hud
    RectTransform hpFill;
    Image hpFillImage;
    Text hpText, timerText, aliveText, killsText, shotText, reasonText, tagText, outText;
    Image reticle, flashImage, beam, muzzleFlash;
    float beamTimer;
    Color beamColor = Teal;
    RectTransform lockRoot;
    Image[] lockLines = new Image[4];
    Text countdownText;
    Text overTitle, overBoard;
    Button playAgain;

    // misc
    AudioSource audioSource;
    AudioClip beepFire, beepHit, beepHurt, beepTick;
    float flash, shotTimer;
    int lastTick = -1;
    bool safetyOk, debugOn;
    GameObject legacyStatus;
    readonly List<GameObject> legacyHidden = new List<GameObject>();

    class LobbyRow
    {
        public GameObject root;
        public Text name, status;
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
        BuildHud();
        BuildCountdown();
        BuildOver();
        BuildAudio();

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

    GameObject Group(Transform parent, string name, Color bg)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Z; rt.anchorMax = O; rt.offsetMin = Z; rt.offsetMax = Z;
        var img = go.GetComponent<Image>();
        img.color = bg;
        img.raycastTarget = bg.a > 0.01f;
        return go;
    }

    static void Place(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.offsetMin = oMin; rt.offsetMax = oMax;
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

    Button Btn(Transform parent, string label, Color c, Sprite sprite, int fontSize,
        Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, UnityAction action)
    {
        var go = new GameObject(label + "Button", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
        var img = go.GetComponent<Image>();
        img.color = c; img.sprite = sprite;
        var b = go.GetComponent<Button>();
        b.targetGraphic = img;
        var nav = b.navigation; nav.mode = Navigation.Mode.None; b.navigation = nav;
        ColorBlock cb = b.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(1f, 1f, 1f, 0.9f);
        cb.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
        cb.disabledColor = new Color(1f, 1f, 1f, 0.35f);
        b.colors = cb;
        b.onClick.AddListener(action);
        Label(go.transform, label, fontSize, TextAnchor.MiddleCenter, Color.white, Z, O, Z, Z).fontStyle = FontStyle.Bold;
        return b;
    }

    InputField MakeInput(Transform parent, string placeholder, string initial,
        Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, int limit, InputField.ContentType type)
    {
        var go = new GameObject("Input", typeof(RectTransform), typeof(Image), typeof(InputField));
        go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
        go.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.12f);
        Text ph = Label(go.transform, placeholder, 44, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.4f), Z, O, new Vector2(12, 0), new Vector2(-12, 0));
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
        safety = Group(canvas.transform, "Safety", new Color(0.03f, 0.05f, 0.08f, 0.97f));
        Label(safety.transform, "SAFETY FIRST", 72, TextAnchor.MiddleCenter, Teal,
            new Vector2(0, 0.74f), new Vector2(1, 0.86f), Z, Z).fontStyle = FontStyle.Bold;
        Label(safety.transform,
            "This is a game of looking, not running.\n\n" +
            "- Play only in a safe, open place\n" +
            "- Walk. Never run while looking at the screen\n" +
            "- Watch for stairs, roads, walls and other people\n" +
            "- Only play with people who agreed to play\n" +
            "- No toy guns: the phone is the only \"weapon\"\n" +
            "- The app keeps no photos and no face data. Clothes colours are numbers and are deleted when the game ends",
            40, TextAnchor.UpperLeft, Color.white, new Vector2(0.08f, 0.30f), new Vector2(0.92f, 0.72f), Z, Z);
        Btn(safety.transform, "I UNDERSTAND", Green, null, 46, new Vector2(0.15f, 0.14f), new Vector2(0.85f, 0.23f), Z, Z,
            () => { safetyOk = true; PlayerPrefs.SetInt("ltSafetyOk", 1); PlayerPrefs.Save(); });
    }

    void BuildMenu()
    {
        menu = Group(canvas.transform, "Menu", new Color(0.03f, 0.05f, 0.08f, 0.9f));
        Label(menu.transform, "AR LASER TAG", 84, TextAnchor.MiddleCenter, Teal,
            new Vector2(0, 0.80f), new Vector2(1, 0.92f), Z, Z).fontStyle = FontStyle.Bold;

        string saved = PlayerPrefs.GetString("ltName", "");
        if (saved.Length == 0) saved = "Player" + Random.Range(10, 99);

        Label(menu.transform, "YOUR NAME", 34, TextAnchor.LowerCenter, new Color(1, 1, 1, 0.6f),
            new Vector2(0.1f, 0.70f), new Vector2(0.9f, 0.73f), Z, Z);
        nameInput = MakeInput(menu.transform, "Name", saved, new Vector2(0.1f, 0.62f), new Vector2(0.9f, 0.70f), Z, Z,
            12, InputField.ContentType.Alphanumeric);

        Btn(menu.transform, "HOST A GAME", Blue, null, 48, new Vector2(0.1f, 0.48f), new Vector2(0.9f, 0.57f), Z, Z, OnHostClicked);

        Label(menu.transform, "or join a friend: type their ROOM CODE", 34, TextAnchor.LowerCenter, new Color(1, 1, 1, 0.6f),
            new Vector2(0.1f, 0.36f), new Vector2(0.9f, 0.40f), Z, Z);
        codeInput = MakeInput(menu.transform, "1234", "", new Vector2(0.1f, 0.28f), new Vector2(0.9f, 0.36f), Z, Z,
            4, InputField.ContentType.IntegerNumber);
        Btn(menu.transform, "JOIN", Green, null, 48, new Vector2(0.1f, 0.17f), new Vector2(0.9f, 0.26f), Z, Z, OnJoinClicked);

        menuMessage = Label(menu.transform, "", 36, TextAnchor.UpperCenter, new Color(1f, 0.8f, 0.3f),
            new Vector2(0.08f, 0.07f), new Vector2(0.92f, 0.15f), Z, Z);
        Label(menu.transform, "All phones: same Wi-Fi, or the host's hotspot", 32, TextAnchor.MiddleCenter, new Color(1, 1, 1, 0.5f),
            new Vector2(0.05f, 0.02f), new Vector2(0.95f, 0.06f), Z, Z);
    }

    void BuildLobby()
    {
        lobby = Group(canvas.transform, "Lobby", new Color(0.03f, 0.05f, 0.08f, 0.88f));
        lobbyHeader = Label(lobby.transform, "", 56, TextAnchor.MiddleCenter, Teal,
            new Vector2(0.05f, 0.86f), new Vector2(0.95f, 0.97f), Z, Z);
        lobbyHeader.fontStyle = FontStyle.Bold;

        var list = new GameObject("Rows", typeof(RectTransform));
        list.transform.SetParent(lobby.transform, false);
        Place(list.GetComponent<RectTransform>(), new Vector2(0.04f, 0.30f), new Vector2(0.96f, 0.85f), Z, Z);
        for (int i = 0; i < 10; i++)
        {
            var row = new LobbyRow();
            float top = 1f - i * 0.1f;
            row.root = Group(list.transform, "Row" + i, new Color(1, 1, 1, 0.07f));
            Place(row.root.GetComponent<RectTransform>(), new Vector2(0, top - 0.092f), new Vector2(1, top), Z, Z);
            row.name = Label(row.root.transform, "", 40, TextAnchor.MiddleLeft, Color.white, new Vector2(0, 0), new Vector2(0.45f, 1), new Vector2(16, 0), Z);
            row.shirt = Img(row.root.transform, "Shirt", Color.grey, null, new Vector2(0.47f, 0.2f), new Vector2(0.55f, 0.8f), Z, Z);
            row.pants = Img(row.root.transform, "Pants", Color.grey, null, new Vector2(0.57f, 0.2f), new Vector2(0.65f, 0.8f), Z, Z);
            row.status = Label(row.root.transform, "", 34, TextAnchor.MiddleRight, Color.white, new Vector2(0.66f, 0), new Vector2(1, 1), Z, new Vector2(-16, 0));
            row.root.SetActive(false);
            rows.Add(row);
        }

        lobbyInfo = Label(lobby.transform, "", 36, TextAnchor.UpperCenter, new Color(1f, 0.85f, 0.4f),
            new Vector2(0.06f, 0.22f), new Vector2(0.94f, 0.30f), Z, Z);

        scanButton = Btn(lobby.transform, "SCAN MY CLOTHES", Blue, null, 40, new Vector2(0.06f, 0.13f), new Vector2(0.94f, 0.21f), Z, Z,
            () => { if (scanner != null) scanner.Begin(); });
        startButton = Btn(lobby.transform, "START GAME", Green, null, 46, new Vector2(0.06f, 0.04f), new Vector2(0.62f, 0.12f), Z, Z,
            () => { if (game != null) game.StartGame(); });
        Btn(lobby.transform, "LEAVE", Grey, null, 38, new Vector2(0.66f, 0.04f), new Vector2(0.94f, 0.12f), Z, Z,
            () => { if (game != null) game.Leave(); });
    }

    void BuildScan()
    {
        scanPanel = Group(canvas.transform, "Scan", new Color(0, 0, 0, 0));
        Image banner = Img(scanPanel.transform, "Banner", Panel, null, new Vector2(0, 0.80f), new Vector2(1, 1), Z, Z);
        banner.raycastTarget = true;
        scanTitle = Label(banner.transform, "", 54, TextAnchor.MiddleCenter, Teal, Z, O, new Vector2(20, 0), new Vector2(-20, 0));
        scanTitle.fontStyle = FontStyle.Bold;

        // ring in the middle: this is the spot that is read
        Img(scanPanel.transform, "ScanRing", Teal, ring, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-70, -50), new Vector2(70, 50));

        Label(scanPanel.transform, "Fill the ring with one colour of the clothes.\nClose enough that nothing else is inside it.",
            34, TextAnchor.MiddleCenter, Color.white, new Vector2(0.05f, 0.24f), new Vector2(0.95f, 0.32f), Z, Z);
        Btn(scanPanel.transform, "CAPTURE", Red, null, 48, new Vector2(0.1f, 0.12f), new Vector2(0.62f, 0.22f), Z, Z,
            () => { if (scanner != null) scanner.Capture(); });
        Btn(scanPanel.transform, "BACK", Grey, null, 38, new Vector2(0.66f, 0.12f), new Vector2(0.92f, 0.22f), Z, Z,
            () => { if (scanner != null) scanner.Cancel(); });
    }

    void BuildHud()
    {
        hud = Group(canvas.transform, "Hud", new Color(0, 0, 0, 0));
        flashImage = Img(hud.transform, "Flash", new Color(1, 0, 0, 0), null, Z, O, Z, Z);

        // top-left: HP
        Img(hud.transform, "HpBack", new Color(0, 0, 0, 0.55f), null, new Vector2(0, 1), new Vector2(0, 1), new Vector2(24, -120), new Vector2(504, -64));
        hpFillImage = Img(hud.transform, "HpFill", Teal, null, new Vector2(0, 1), new Vector2(0, 1), new Vector2(28, -116), new Vector2(500, -68));
        hpFill = hpFillImage.GetComponent<RectTransform>();
        hpText = Label(hud.transform, "HP 100", 40, TextAnchor.MiddleLeft, Color.white, new Vector2(0, 1), new Vector2(0, 1), new Vector2(34, -170), new Vector2(504, -124));
        hpText.fontStyle = FontStyle.Bold;
        killsText = Label(hud.transform, "KILLS 0", 34, TextAnchor.MiddleLeft, new Color(1, 1, 1, 0.8f), new Vector2(0, 1), new Vector2(0, 1), new Vector2(34, -214), new Vector2(504, -172));

        // top-centre-right: timer and alive
        timerText = Label(hud.transform, "5:00", 64, TextAnchor.MiddleCenter, Color.white, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-330, -130), new Vector2(-24, -50));
        timerText.fontStyle = FontStyle.Bold;
        aliveText = Label(hud.transform, "ALIVE 0/0", 36, TextAnchor.MiddleCenter, Teal, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-330, -180), new Vector2(-24, -130));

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

        // reticle: teal ring in the middle
        reticle = Img(hud.transform, "Reticle", Teal, ring, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-60, -60), new Vector2(60, 60));
        BuildBlaster();
        reasonText = Label(hud.transform, "", 30, TextAnchor.MiddleCenter, new Color(1, 1, 1, 0.8f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-300, -140), new Vector2(300, -80));

        shotText = Label(hud.transform, "", 60, TextAnchor.MiddleCenter, Color.yellow,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-400, 90), new Vector2(400, 190));
        shotText.fontStyle = FontStyle.Bold;

        outText = Label(hud.transform, "YOU ARE OUT\nwatch the others", 64, TextAnchor.MiddleCenter, Red,
            new Vector2(0, 0.55f), new Vector2(1, 0.7f), Z, Z);
        outText.fontStyle = FontStyle.Bold;

        // FIRE: big round button, bottom right
        Button fire = Btn(hud.transform, "FIRE", Red, circle, 52, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-330, 90), new Vector2(-50, 370),
            () => { if (targeting != null) targeting.Fire(); });
        fire.gameObject.name = "FireRound";

        // DBG toggle, small, bottom-left
        Btn(hud.transform, "DBG", new Color(0.2f, 0.2f, 0.2f, 0.7f), null, 28, new Vector2(0, 0), new Vector2(0, 0), new Vector2(24, 24), new Vector2(150, 90),
            ToggleDebug);
    }

    // A cartoon sci-fi blaster at the bottom centre (clearly a toy, not a real gun shape)
    // and the laser beam that flies from its tip up to the reticle when you fire.
    void BuildBlaster()
    {
        const float tipY = 330f;   // height of the muzzle above the screen bottom
        Vector2 b = new Vector2(0.5f, 0f);
        Color dark = new Color(0.10f, 0.14f, 0.20f, 0.95f);
        Color mid = new Color(0.18f, 0.25f, 0.34f, 0.95f);

        beam = Img(hud.transform, "Beam", Teal, null, b, b, new Vector2(-7, tipY), new Vector2(7, tipY + 10));
        beam.rectTransform.pivot = new Vector2(0.5f, 0f);
        beam.gameObject.SetActive(false);

        Img(hud.transform, "BlasterBarrel", mid, null, b, b, new Vector2(-28, 150), new Vector2(28, tipY));
        Img(hud.transform, "BlasterTip", Teal, null, b, b, new Vector2(-34, tipY - 26), new Vector2(34, tipY));
        Img(hud.transform, "BlasterBody", dark, null, b, b, new Vector2(-80, 40), new Vector2(80, 170));
        Img(hud.transform, "BlasterStripe", Teal, null, b, b, new Vector2(-60, 96), new Vector2(60, 104));
        Img(hud.transform, "BlasterCore", Teal, circle, b, b, new Vector2(-18, 60), new Vector2(18, 90));
        Img(hud.transform, "BlasterGrip", dark, null, b, b, new Vector2(-34, -40), new Vector2(34, 50));

        muzzleFlash = Img(hud.transform, "MuzzleFlash", new Color(1f, 1f, 0.8f, 0.9f), circle, b, b,
            new Vector2(-60, tipY - 40), new Vector2(60, tipY + 80));
        muzzleFlash.gameObject.SetActive(false);
    }

    void FireBeam(bool hit)
    {
        beamColor = hit ? Red : Teal;
        beamTimer = 0.18f;
        // The beam runs from the blaster tip straight up to the screen centre (the reticle).
        float canvasH = canvas.GetComponent<RectTransform>().rect.height;
        float length = Mathf.Max(50f, canvasH * 0.5f - 330f);
        RectTransform rt = beam.rectTransform;
        rt.offsetMin = new Vector2(-7, 330f);
        rt.offsetMax = new Vector2(7, 330f + length);
        beam.gameObject.SetActive(true);
        muzzleFlash.gameObject.SetActive(true);
    }

    void BuildCountdown()
    {
        countdownGo = Group(canvas.transform, "Countdown", new Color(0, 0, 0, 0.35f));
        countdownGo.GetComponent<Image>().raycastTarget = false;
        countdownText = Label(countdownGo.transform, "5", 300, TextAnchor.MiddleCenter, Teal, Z, O, Z, Z);
        countdownText.fontStyle = FontStyle.Bold;
        Label(countdownGo.transform, "GET READY", 56, TextAnchor.MiddleCenter, Color.white, new Vector2(0, 0.62f), new Vector2(1, 0.72f), Z, Z);
    }

    void BuildOver()
    {
        over = Group(canvas.transform, "Over", new Color(0.03f, 0.05f, 0.08f, 0.92f));
        overTitle = Label(over.transform, "", 72, TextAnchor.MiddleCenter, Teal, new Vector2(0.05f, 0.80f), new Vector2(0.95f, 0.92f), Z, Z);
        overTitle.fontStyle = FontStyle.Bold;
        overBoard = Label(over.transform, "", 42, TextAnchor.UpperLeft, Color.white, new Vector2(0.1f, 0.30f), new Vector2(0.9f, 0.78f), Z, Z);
        playAgain = Btn(over.transform, "PLAY AGAIN", Green, null, 44, new Vector2(0.06f, 0.14f), new Vector2(0.62f, 0.23f), Z, Z,
            () => { if (game != null) game.PlayAgain(); });
        Btn(over.transform, "LEAVE", Grey, null, 38, new Vector2(0.66f, 0.14f), new Vector2(0.94f, 0.23f), Z, Z,
            () => { if (game != null) game.Leave(); });
    }

    void BuildAudio()
    {
        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        beepFire = Beep(900f, 0.07f, 0.35f);
        beepHit = Beep(1400f, 0.12f, 0.45f);
        beepHurt = Beep(180f, 0.25f, 0.5f);
        beepTick = Beep(600f, 0.08f, 0.35f);
    }

    static AudioClip Beep(float freq, float seconds, float volume)
    {
        int rate = 22050;
        int n = Mathf.RoundToInt(rate * seconds);
        var data = new float[n];
        for (int i = 0; i < n; i++)
        {
            float env = 1f - (float)i / n;
            data[i] = Mathf.Sin(2f * Mathf.PI * freq * i / rate) * volume * env;
        }
        AudioClip c = AudioClip.Create("beep", n, 1, rate, false);
        c.SetData(data, 0);
        return c;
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
        debugOn = !debugOn;
        if (detection != null) detection.SetDebugVisible(debugOn, debugOn);
        if (legacyStatus != null) legacyStatus.SetActive(debugOn);
    }

    void OnPhase(GameManager.Phase p)
    {
        if (p != GameManager.Phase.Lobby && scanner != null) scanner.Cancel();
        lastTick = -1;
        if (p == GameManager.Phase.Playing) Play(beepHit);
    }

    void OnGotHit()
    {
        flash = 1f;
        Play(beepHurt);
        Handheld.Vibrate();
    }

    void OnHitLanded() { Play(beepHit); }

    void OnShot(bool hit, string msg)
    {
        shotText.text = msg;
        shotText.color = hit ? Color.yellow : new Color(1, 1, 1, 0.8f);
        shotTimer = 0.8f;
        Play(hit ? beepHit : beepFire);
        if (game != null && game.CurrentPhase == GameManager.Phase.Playing && game.IsMeAlive) FireBeam(hit);
        if (hit) Handheld.Vibrate();
    }

    void Play(AudioClip c)
    {
        if (audioSource != null && c != null) audioSource.PlayOneShot(c);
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
        lobby.SetActive(phase == GameManager.Phase.Lobby && !scanning);
        scanPanel.SetActive(phase == GameManager.Phase.Lobby && scanning);
        hud.SetActive(phase == GameManager.Phase.Countdown || phase == GameManager.Phase.Playing);
        countdownGo.SetActive(phase == GameManager.Phase.Countdown);
        over.SetActive(phase == GameManager.Phase.Over);

        if (phase == GameManager.Phase.Menu && menuMessage != null && game.Message.Length > 0)
            menuMessage.text = game.Message;

        if (lobby.activeSelf) UpdateLobby();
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

        int count = game.Roster.Count;
        bool needScan = count >= 3;
        for (int i = 0; i < rows.Count; i++)
        {
            LobbyRow row = rows[i];
            bool used = i < count;
            row.root.SetActive(used);
            if (!used) continue;
            GameManager.PlayerInfo p = game.Roster[i];
            row.name.text = p.name + (p.id == net.MyId ? " (you)" : "");
            if (p.hasSig)
            {
                row.shirt.color = ColourMath.LabToRgb(p.sig[0], p.sig[1], p.sig[2]);
                row.pants.color = ColourMath.LabToRgb(p.sig[3], p.sig[4], p.sig[5]);
            }
            else { row.shirt.color = row.pants.color = new Color(0.3f, 0.3f, 0.3f, 1f); }
            if (p.alike) { row.status.text = "TOO ALIKE"; row.status.color = Red; }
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
        if (game.HasMySignature == false) info += needScan ? "\nTap SCAN MY CLOTHES (needed with 3+ players)" : "\nTip: both scan clothes so you cannot hit yourself";
        lobbyInfo.text = info;

        startButton.gameObject.SetActive(host);
        string w;
        startButton.interactable = host && game.CanStart(out w);
        scanButton.interactable = net.Connected;
        scanButton.GetComponentInChildren<Text>().text = game.HasMySignature ? "SCAN AGAIN" : "SCAN MY CLOTHES";
    }

    void UpdateHud(GameManager.Phase phase)
    {
        GameManager.PlayerInfo me = game.Me;
        int hp = me != null ? me.hp : net.MyHp;
        int kills = me != null ? me.kills : net.MyKills;
        hp = Mathf.Clamp(hp, 0, 100);

        float f = hp / 100f;
        hpFill.anchorMax = hpFill.anchorMin;   // keep the fill anchored at the top-left corner
        hpFill.offsetMax = new Vector2(28 + 472 * f, -68);
        hpFillImage.color = f > 0.6f ? Teal : f > 0.3f ? new Color(1f, 0.8f, 0.2f) : Red;
        hpText.text = "HP " + hp;
        killsText.text = "KILLS " + kills;

        int secs = Mathf.CeilToInt(game.TimeLeft);
        timerText.text = phase == GameManager.Phase.Playing ? (secs / 60) + ":" + (secs % 60).ToString("00") : "--:--";
        aliveText.text = "ALIVE " + game.AliveCount + "/" + game.Roster.Count;

        bool out_ = phase == GameManager.Phase.Playing && !game.IsMeAlive;
        outText.gameObject.SetActive(out_);

        // red flash after being hit
        flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 1.5f);
        flashImage.color = new Color(1f, 0f, 0f, flash * 0.45f);

        // shot message
        if (shotTimer > 0f) shotTimer -= Time.deltaTime;
        shotText.gameObject.SetActive(shotTimer > 0f);

        // laser beam fade
        if (beamTimer > 0f)
        {
            beamTimer -= Time.deltaTime;
            float k = Mathf.Clamp01(beamTimer / 0.18f);
            beam.color = new Color(beamColor.r, beamColor.g, beamColor.b, k);
            if (beamTimer <= 0f) { beam.gameObject.SetActive(false); muzzleFlash.gameObject.SetActive(false); }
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
        Color c = li.canHit ? Red : new Color(1f, 0.85f, 0.3f);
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
                                 : "PERSON  " + Mathf.RoundToInt(li.distance) + "m";
    }

    static void SetLine(Image img, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color c)
    {
        RectTransform rt = img.rectTransform;
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.offsetMin = oMin; rt.offsetMax = oMax;
        img.color = c;
    }

    void UpdateCountdown()
    {
        int n = Mathf.CeilToInt(game.TimeLeft);
        countdownText.text = n > 0 ? n.ToString() : "GO";
        if (n != lastTick) { lastTick = n; Play(beepTick); }
    }

    void UpdateOver()
    {
        string title;
        if (game.WinnerId < 0) title = "NO WINNER";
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
            if (a.id == game.WinnerId) return -1;
            if (b.id == game.WinnerId) return 1;
            int k = b.kills.CompareTo(a.kills);
            return k != 0 ? k : b.hp.CompareTo(a.hp);
        });
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < sorted.Count; i++)
        {
            GameManager.PlayerInfo p = sorted[i];
            sb.Append(i + 1).Append(".  ").Append(p.name).Append("   kills ").Append(p.kills)
              .Append("   HP ").Append(Mathf.Max(0, p.hp)).Append(p.Alive ? "" : "   (out)").Append('\n');
        }
        overBoard.text = sb.ToString();
        playAgain.gameObject.SetActive(game.IsHost);
    }
}
