using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// How-to-play guide: six short animated pages, drawn with code (no art files).
//
//   - Shown once, the first time the game is opened (after the safety notice).
//   - "HOW TO PLAY" on the menu opens it any time.
//   - "SHOW ME" on the START POINT screen opens it at the start point page.
//
// Each page is a small loop: phones, a stick person, a crosshair and so on,
// moved every frame by a UiTick. Simple words, big pictures.
public sealed partial class GameHud
{
    static readonly string[] GuideTitles =
    {
        "HOST OR JOIN",
        "SCAN YOUR CLOTHES",
        "SET THE START POINT",
        "AIM AND FIRE",
        "HEADSHOT = DOUBLE",
        "RADAR AND REGROUP",
    };

    static readonly string[] GuideText =
    {
        "One player taps HOST A GAME and gets a 4-digit code. Everyone else types that code and taps JOIN. All phones use the same Wi-Fi, or the host's hotspot.",
        "Scan your shirt, then your trousers, once. Only colour numbers are saved. No photos. They are deleted when the game ends. Wear different colours from your friends.",
        "Stand side by side, phones up, facing the same way. Wait for TRACKING OK. Only the HOST taps READY NOW. Then the host taps BACK, then START GAME.",
        "Put the crosshair on a player and tap FIRE. The game works out who it is from clothes colour and position. Hide behind a wall and you are safe.",
        "Everyone has 200 HP. A hit on the body takes 20. A hit on the head takes 40. Aim high!",
        "The round radar shows where the others are. If phones get mixed up, the host taps REGROUP twice to pause the game and set the start point again.",
    };

    static readonly Color Lime = new Color(0.35f, 1f, 0.55f, 1f);
    static readonly Color SkinTone = new Color(0.95f, 0.76f, 0.62f, 1f);

    GameObject guide;
    bool guideOpen, guideAutoDone;
    int guidePage;
    readonly List<GameObject> guidePages = new List<GameObject>();
    readonly List<Image> guideDots = new List<Image>();
    Text guideTitle, guideCaption, guideNextLabel;
    Button guidePrev;

    // ------------------------------------------------------------------
    // open / close
    // ------------------------------------------------------------------

    void OpenGuide(int page)
    {
        guideOpen = true;
        ShowGuidePage(page);
        UiSfx.Play(UiSfx.Click);
    }

    void CloseGuide()
    {
        guideOpen = false;
        PlayerPrefs.SetInt("ltGuideSeen", 1);
        PlayerPrefs.Save();
        UiSfx.Play(UiSfx.Back);
    }

    // Called every frame from Update(): first-run auto open, and show/hide.
    void GuideUpdate(GameManager.Phase phase)
    {
        if (guide == null) return;
        if (!guideAutoDone && safetyOk && phase == GameManager.Phase.Menu)
        {
            guideAutoDone = true;
            if (PlayerPrefs.GetInt("ltGuideSeen", 0) == 0) guideOpen = true;
        }
        if (guide.activeSelf != guideOpen) guide.SetActive(guideOpen);
    }

    void ShowGuidePage(int page)
    {
        guidePage = Mathf.Clamp(page, 0, guidePages.Count - 1);
        for (int i = 0; i < guidePages.Count; i++) guidePages[i].SetActive(i == guidePage);
        for (int i = 0; i < guideDots.Count; i++)
            guideDots[i].color = i == guidePage ? Teal : new Color(1f, 1f, 1f, 0.25f);
        guideTitle.text = GuideTitles[guidePage];
        guideCaption.text = GuideText[guidePage];
        bool last = guidePage == guidePages.Count - 1;
        guideNextLabel.text = last ? "GOT IT" : "NEXT";
        guidePrev.gameObject.SetActive(guidePage > 0);
    }

    // ------------------------------------------------------------------
    // build
    // ------------------------------------------------------------------

    void BuildGuide()
    {
        guide = MakeScreen("Guide", true);
        guideTitle = Label(guide.transform, "", 56, TextAnchor.MiddleCenter, Teal,
            new Vector2(0.04f, 0.90f), new Vector2(0.72f, 0.97f), Z, Z);
        guideTitle.fontStyle = FontStyle.Bold;

        popDelay = 0f;
        Btn(guide.transform, "SKIP", Grey, null, 30, new Vector2(0.75f, 0.915f), new Vector2(0.96f, 0.965f), Z, Z, CloseGuide);

        RectTransform stage = Card(guide.transform, "GuideStage", new Vector2(0.05f, 0.40f), new Vector2(0.95f, 0.89f));
        stage.gameObject.AddComponent<RectMask2D>();

        var builders = new System.Action<RectTransform, UiTick>[]
        {
            GuidePageHost, GuidePageScan, GuidePageStartPoint, GuidePageFire, GuidePageHead, GuidePageRadar,
        };
        guidePages.Clear();
        guideDots.Clear();
        for (int i = 0; i < builders.Length; i++)
        {
            var page = new GameObject("Page" + i, typeof(RectTransform));
            page.transform.SetParent(stage, false);
            Place(page.GetComponent<RectTransform>(), Z, O, Z, Z);
            var tick = page.AddComponent<UiTick>();
            builders[i](page.GetComponent<RectTransform>(), tick);
            page.SetActive(false);
            guidePages.Add(page);
        }

        guideCaption = Label(guide.transform, "", 36, TextAnchor.UpperCenter, Color.white,
            new Vector2(0.07f, 0.225f), new Vector2(0.93f, 0.385f), Z, Z);

        for (int i = 0; i < builders.Length; i++)
        {
            float cx = 0.5f + (i - (builders.Length - 1) * 0.5f) * 0.05f;
            Image dot = Img(guide.transform, "Dot" + i, Color.white, circle,
                new Vector2(cx - 0.012f, 0.195f), new Vector2(cx + 0.012f, 0.208f), Z, Z);
            guideDots.Add(dot);
        }

        popDelay = 0f;
        guidePrev = Btn(guide.transform, "BACK", Grey, null, 40, new Vector2(0.06f, 0.06f), new Vector2(0.32f, 0.15f), Z, Z,
            () => { ShowGuidePage(guidePage - 1); UiSfx.Play(UiSfx.Click); });
        Button next = Btn(guide.transform, "NEXT", Green, null, 48, new Vector2(0.36f, 0.06f), new Vector2(0.94f, 0.15f), Z, Z,
            () =>
            {
                if (guidePage >= guidePages.Count - 1) CloseGuide();
                else { ShowGuidePage(guidePage + 1); UiSfx.Play(UiSfx.Click); }
            });
        guideNextLabel = next.GetComponentInChildren<Text>();

        ShowGuidePage(0);
        guide.SetActive(false);
    }

    // ------------------------------------------------------------------
    // small drawing helpers (positions are in the stage's own units, 0,0 = centre)
    // ------------------------------------------------------------------

    static Color A(Color c, float a) { return new Color(c.r, c.g, c.b, a); }
    static Color Tint(Color c, float k) { return new Color(c.r * k, c.g * k, c.b * k, 1f); }
    static float Ramp(float t, float from, float to) { return Mathf.Clamp01((t - from) / (to - from)); }

    RectTransform Shape(Transform parent, Color c, Sprite sprite, float x, float y, float w, float h, bool sliced = false)
    {
        Image im = Img(parent, "S", c, sprite, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Z, Z);
        RectTransform rt = im.rectTransform;
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = new Vector2(x, y);
        if (sliced) im.type = Image.Type.Sliced;
        return rt;
    }

    Text Words(Transform parent, string text, int size, Color c, float x, float y, float w, float h)
    {
        Text t = Label(parent, text, size, TextAnchor.MiddleCenter, c, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Z, Z);
        t.rectTransform.sizeDelta = new Vector2(w, h);
        t.rectTransform.anchoredPosition = new Vector2(x, y);
        t.fontStyle = FontStyle.Bold;
        return t;
    }

    // A glass phone. screen = the dark inside, for text.
    RectTransform Phone(Transform parent, float x, float y, float w, float h, out RectTransform screen)
    {
        RectTransform body = Shape(parent, new Color(0.1f, 0.95f, 0.85f, 0.55f), UiKit.PanelSprite, x, y, w, h, true);
        screen = Shape(body, new Color(0.03f, 0.05f, 0.09f, 1f), UiKit.PanelSprite, 0, 0, w - 10f, h - 10f, true);
        return body;
    }

    // A thin line between two points.
    void Line(RectTransform line, Vector2 from, Vector2 to, float thickness)
    {
        Vector2 d = to - from;
        line.anchoredPosition = (from + to) * 0.5f;
        line.sizeDelta = new Vector2(thickness, d.magnitude);
        line.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg - 90f);
    }

    class Figure
    {
        public RectTransform root, head, torso, legL, legR, armL, armR;
        public void Shirt(Color c) { Paint(torso, c); Paint(armL, Tint(c, 0.85f)); Paint(armR, Tint(c, 0.85f)); }
        public void Pants(Color c) { Paint(legL, c); Paint(legR, c); }
        static void Paint(RectTransform r, Color c) { r.GetComponent<Image>().color = c; }
    }

    // A simple stick-style person, about 400 units tall at scale 1 (feet at y-180, top of head at y+200).
    Figure Person(Transform parent, float x, float y, float scale, Color shirt, Color pants)
    {
        var f = new Figure();
        f.root = Shape(parent, new Color(0, 0, 0, 0), null, x, y, 10, 10);
        f.root.localScale = Vector3.one * scale;
        f.legL = Shape(f.root, pants, UiKit.ButtonSprite, -26, -105, 44, 150, true);
        f.legR = Shape(f.root, pants, UiKit.ButtonSprite, 26, -105, 44, 150, true);
        f.armL = Shape(f.root, Tint(shirt, 0.85f), UiKit.ButtonSprite, -74, 45, 30, 130, true);
        f.armR = Shape(f.root, Tint(shirt, 0.85f), UiKit.ButtonSprite, 74, 45, 30, 130, true);
        f.torso = Shape(f.root, shirt, UiKit.ButtonSprite, 0, 45, 104, 150, true);
        f.head = Shape(f.root, SkinTone, circle, 0, 165, 76, 76);
        return f;
    }

    // A crosshair that can be moved by its root.
    RectTransform Crosshair(Transform parent, Color c)
    {
        RectTransform root = Shape(parent, new Color(0, 0, 0, 0), null, 0, 0, 10, 10);
        Shape(root, c, ring, 0, 0, 120, 120);
        Shape(root, c, null, 0, 0, 170, 5);
        Shape(root, c, null, 0, 0, 5, 170);
        return root;
    }

    // ------------------------------------------------------------------
    // page 0: host or join
    // ------------------------------------------------------------------

    void GuidePageHost(RectTransform root, UiTick tick)
    {
        RectTransform hostScreen, joinScreen;
        Phone(root, -300, 20, 260, 470, out hostScreen);
        Phone(root, 300, 20, 260, 470, out joinScreen);

        Words(hostScreen, "HOST", 38, Teal, 0, 150, 220, 50);
        Words(hostScreen, "ROOM CODE", 24, new Color(1, 1, 1, 0.6f), 0, 70, 220, 40);
        Words(hostScreen, "4271", 72, Color.white, 0, 0, 230, 90);
        Words(joinScreen, "JOIN", 38, Lime, 0, 150, 220, 50);
        Words(joinScreen, "TYPE THE CODE", 22, new Color(1, 1, 1, 0.6f), 0, 70, 230, 40);
        Text typed = Words(joinScreen, "", 72, Color.white, 0, 0, 230, 90);
        Text joined = Words(joinScreen, "JOINED!", 44, Lime, 0, -130, 230, 60);

        RectTransform waves = Shape(root, A(Teal, 0.45f), ring, 0, 20, 110, 110);
        RectTransform dot = Shape(root, Teal, circle, 0, 20, 34, 34);
        Words(root, "SAME WI-FI OR HOTSPOT", 28, new Color(1, 1, 1, 0.6f), 0, -290, 700, 50);

        tick.onTick = t =>
        {
            float c = t % 4.5f;
            int n = Mathf.Clamp(Mathf.FloorToInt(c / 0.4f), 0, 4);
            typed.text = "4271".Substring(0, n);
            joined.color = A(Lime, Ramp(c, 2.2f, 2.6f) * (1f - Ramp(c, 4.0f, 4.4f)));
            float k = (c % 1.1f) / 1.1f;
            float arc = Mathf.Sin(k * Mathf.PI);
            dot.anchoredPosition = new Vector2(Mathf.Lerp(-130f, 130f, k), 20f + arc * 70f);
            dot.localScale = Vector3.one * (0.6f + 0.6f * arc);
            waves.localScale = Vector3.one * (1f + 0.3f * Mathf.Sin(t * 4f));
        };
    }

    // ------------------------------------------------------------------
    // page 1: scan clothes
    // ------------------------------------------------------------------

    void GuidePageScan(RectTransform root, UiTick tick)
    {
        Color shirtC = new Color(0.85f, 0.2f, 0.25f, 1f), pantsC = new Color(0.15f, 0.25f, 0.6f, 1f);
        Color grey = new Color(0.4f, 0.45f, 0.5f, 1f);
        Figure p = Person(root, -200, 0, 1.15f, grey, grey);
        RectTransform frame = Shape(root, A(Teal, 0.32f), UiKit.PanelSprite, -200, 52, 210, 190, true);
        RectTransform shirtSwatch = Shape(root, grey, UiKit.ButtonSprite, 120, 90, 140, 140, true);
        RectTransform pantsSwatch = Shape(root, grey, UiKit.ButtonSprite, 120, -110, 140, 140, true);
        Words(root, "SHIRT", 32, Color.white, 330, 90, 200, 50);
        Words(root, "TROUSERS", 32, Color.white, 330, -110, 220, 50);
        Text note = Words(root, "ONLY COLOUR NUMBERS. NO PHOTOS.", 28, Lime, 0, -375, 900, 50);
        Image shirtImg = shirtSwatch.GetComponent<Image>(), pantsImg = pantsSwatch.GetComponent<Image>();
        Image frameImg = frame.GetComponent<Image>();

        tick.onTick = t =>
        {
            float c = t % 5.4f;
            bool shirtDone = c >= 1.6f, pantsDone = c >= 3.6f;
            p.Shirt(shirtDone ? shirtC : grey);
            p.Pants(pantsDone ? pantsC : grey);
            shirtImg.color = shirtDone ? shirtC : grey;
            pantsImg.color = pantsDone ? pantsC : grey;
            shirtSwatch.localScale = Vector3.one * (1f + 0.15f * Mathf.Exp(-(c - 1.6f) * 6f) * (shirtDone ? 1f : 0f));
            pantsSwatch.localScale = Vector3.one * (1f + 0.15f * Mathf.Exp(-(c - 3.6f) * 6f) * (pantsDone ? 1f : 0f));

            bool onShirt = c < 2.0f;
            float move = Mathf.SmoothStep(0f, 1f, Ramp(c, 2.0f, 2.8f));
            float y = onShirt ? 52f : Mathf.Lerp(52f, -121f, move);
            frame.anchoredPosition = new Vector2(-200f, y);
            frame.sizeDelta = new Vector2(210f, Mathf.Lerp(190f, 200f, move));
            float scanning = (c < 1.6f || (c > 2.0f && c < 3.6f)) ? 1f : 0.25f;
            frameImg.color = A(Teal, (0.2f + 0.2f * Mathf.Sin(t * 8f)) * scanning + 0.06f);
            note.color = A(Lime, Ramp(c, 3.8f, 4.2f) * (1f - Ramp(c, 5.0f, 5.4f)));
        };
    }

    // ------------------------------------------------------------------
    // page 2: start point (phones together, READY NOW, BACK, START GAME)
    // ------------------------------------------------------------------

    void GuidePageStartPoint(RectTransform root, UiTick tick)
    {
        const int phones = 4;
        var checks = new Text[phones];
        var arrows = new RectTransform[phones];
        for (int i = 0; i < phones; i++)
        {
            float x = -300f + i * 200f;
            RectTransform scr;
            Phone(root, x, 150, 150, 250, out scr);
            checks[i] = Words(scr, "OK", 44, Lime, 0, 20, 130, 60);
            Words(scr, "TRACKING", 16, new Color(1, 1, 1, 0.6f), 0, -30, 130, 30);
            arrows[i] = Shape(root, A(Teal, 0.9f), null, x, 330, 8, 70);
            Shape(arrows[i], A(Teal, 0.9f), null, 0, 42, 30, 30).localRotation = Quaternion.Euler(0, 0, 45f);
        }
        Words(root, "SAME DIRECTION", 28, new Color(1, 1, 1, 0.6f), 0, -20, 600, 40);

        string[] names = { "READY NOW", "BACK", "START GAME" };
        float[] xs = { -300f, 0f, 300f };
        float[] ws = { 250f, 200f, 280f };
        Color[] cols = { Green, Grey, Green };
        var chips = new RectTransform[3];
        var chipImgs = new Image[3];
        for (int i = 0; i < 3; i++)
        {
            chips[i] = Shape(root, cols[i], UiKit.ButtonSprite, xs[i], -170, ws[i], 90, true);
            chipImgs[i] = chips[i].GetComponent<Image>();
            Words(chips[i], names[i], 30, Color.white, 0, 0, ws[i], 60);
            Words(root, (i + 1).ToString(), 30, Teal, xs[i] - ws[i] * 0.5f - 6f, -120, 40, 40);
        }
        Words(root, ">", 44, new Color(1, 1, 1, 0.5f), -140, -170, 50, 60);
        Words(root, ">", 44, new Color(1, 1, 1, 0.5f), 150, -170, 50, 60);
        Words(root, "ONLY THE HOST TAPS THESE", 28, new Color(1, 1, 1, 0.6f), 0, -290, 800, 40);
        RectTransform ripple = Shape(root, A(Lime, 0f), ring, -300, -170, 100, 100);
        Image rippleImg = ripple.GetComponent<Image>();

        tick.onTick = t =>
        {
            float c = t % 5.4f;
            for (int i = 0; i < phones; i++)
            {
                checks[i].color = A(Lime, Ramp(c, 0.3f + 0.4f * i, 0.6f + 0.4f * i));
                arrows[i].localScale = Vector3.one * (1f + 0.08f * Mathf.Sin(t * 5f + i));
            }
            for (int i = 0; i < 3; i++)
            {
                float h = Ramp(c, 2.0f + 1.0f * i, 2.2f + 1.0f * i) * (1f - Ramp(c, 2.9f + 1.0f * i, 3.1f + 1.0f * i));
                chips[i].localScale = Vector3.one * (1f + 0.10f * h);
                Color baseC = cols[i];
                chipImgs[i].color = Color.Lerp(Tint(baseC, 0.55f), baseC, 0.35f + 0.65f * h);
            }
            float r = Ramp(c, 2.0f, 3.0f);
            ripple.localScale = Vector3.one * (1f + 5f * r);
            rippleImg.color = A(Lime, (1f - r) * 0.6f * (c >= 2.0f && c <= 3.0f ? 1f : 0f));
        };
    }

    // ------------------------------------------------------------------
    // page 3: aim and fire
    // ------------------------------------------------------------------

    void GuidePageFire(RectTransform root, UiTick tick)
    {
        Color shirtC = new Color(0.85f, 0.2f, 0.25f, 1f), pantsC = new Color(0.15f, 0.25f, 0.6f, 1f);
        Vector2 personAt = new Vector2(60f, -20f);
        Figure p = Person(root, personAt.x, personAt.y, 1.0f, shirtC, pantsC);

        // lock-on box
        var box = new Image[4];
        box[0] = Shape(root, Teal, null, personAt.x - 105f, personAt.y + 10f, 5, 400).GetComponent<Image>();
        box[1] = Shape(root, Teal, null, personAt.x + 105f, personAt.y + 10f, 5, 400).GetComponent<Image>();
        box[2] = Shape(root, Teal, null, personAt.x, personAt.y + 210f, 215, 5).GetComponent<Image>();
        box[3] = Shape(root, Teal, null, personAt.x, personAt.y - 190f, 215, 5).GetComponent<Image>();

        RectTransform beam = Shape(root, A(Teal, 0f), null, 0, 0, 10, 100);
        Image beamImg = beam.GetComponent<Image>();
        RectTransform cross = Crosshair(root, Teal);
        RectTransform fire = Shape(root, Red, circle, 340, -330, 150, 150);
        Words(fire, "FIRE", 40, Color.white, 0, 0, 150, 60);
        Text hit = Words(root, "HIT  -20", 54, Lime, personAt.x, personAt.y + 60f, 400, 80);
        Words(root, "CROSSHAIR ON THE PLAYER, THEN FIRE", 26, new Color(1, 1, 1, 0.6f), -60, -395, 800, 40);

        tick.onTick = t =>
        {
            float c = t % 4.4f;
            float move = Mathf.SmoothStep(0f, 1f, Ramp(c, 0f, 1.4f));
            Vector2 cp = Vector2.Lerp(new Vector2(-290f, 150f), new Vector2(personAt.x, personAt.y + 45f), move);
            cross.anchoredPosition = cp;
            float lock_ = Ramp(c, 1.4f, 1.6f);
            for (int i = 0; i < 4; i++) box[i].color = A(Teal, lock_);

            bool firing = c >= 2.0f && c < 2.3f;
            float flash = firing ? 1f - Ramp(c, 2.0f, 2.3f) : 0f;
            Line(beam, new Vector2(0f, -430f), cp, 10f);
            beamImg.color = A(Teal, flash);
            fire.localScale = Vector3.one * (1f + 0.15f * (c >= 1.9f && c < 2.2f ? 1f : 0f));
            cross.localScale = Vector3.one * (1f + 0.2f * flash);

            float h = Ramp(c, 2.1f, 2.3f) * (1f - Ramp(c, 3.4f, 3.8f));
            hit.color = A(Lime, h);
            hit.rectTransform.anchoredPosition = new Vector2(personAt.x, personAt.y + 60f + 50f * Ramp(c, 2.1f, 3.8f));
        };
    }

    // ------------------------------------------------------------------
    // page 4: headshot
    // ------------------------------------------------------------------

    void GuidePageHead(RectTransform root, UiTick tick)
    {
        Color shirtC = new Color(0.85f, 0.2f, 0.25f, 1f), pantsC = new Color(0.15f, 0.25f, 0.6f, 1f);
        Figure p = Person(root, -170, -10, 1.2f, shirtC, pantsC);
        Vector2 headAt = new Vector2(-170f, -10f + 165f * 1.2f);
        Vector2 bodyAt = new Vector2(-170f, -10f + 45f * 1.2f);

        RectTransform headRing = Shape(root, A(Red, 0.9f), ring, headAt.x, headAt.y, 120, 120);
        RectTransform lineHead = Shape(root, A(Red, 0.8f), null, 0, 0, 4, 10);
        RectTransform lineBody = Shape(root, A(Teal, 0.8f), null, 0, 0, 4, 10);
        Line(lineHead, headAt + new Vector2(70f, 0f), new Vector2(150f, headAt.y), 4f);
        Line(lineBody, bodyAt + new Vector2(70f, 0f), new Vector2(150f, bodyAt.y), 4f);
        Text headLabel = Words(root, "HEAD  -40", 44, Red, 320, headAt.y, 300, 70);
        Text bodyLabel = Words(root, "BODY  -20", 44, Teal, 320, bodyAt.y, 300, 70);
        Text banner = Words(root, "HEADSHOT!", 64, Red, 0, -360, 700, 90);
        RectTransform cross = Crosshair(root, Color.white);

        tick.onTick = t =>
        {
            float c = t % 5f;
            bool onHead = c < 2.5f;
            Vector2 target = onHead ? headAt : bodyAt;
            float move = Mathf.SmoothStep(0f, 1f, Ramp(c % 2.5f, 0f, 0.6f));
            Vector2 start = onHead ? bodyAt : headAt;
            cross.anchoredPosition = Vector2.Lerp(start, target, move);
            cross.localScale = Vector3.one * 0.7f;
            headRing.localScale = Vector3.one * (1f + 0.25f * Mathf.Sin(t * 6f));
            headLabel.color = A(Red, onHead ? 1f : 0.35f);
            bodyLabel.color = A(Teal, onHead ? 0.35f : 1f);
            banner.color = A(Red, onHead ? Ramp(c, 0.7f, 0.9f) * (1f - Ramp(c, 2.2f, 2.5f)) : 0f);
            banner.rectTransform.localScale = Vector3.one * (1f + 0.15f * Mathf.Sin(t * 10f));
        };
    }

    // ------------------------------------------------------------------
    // page 5: radar and regroup
    // ------------------------------------------------------------------

    void GuidePageRadar(RectTransform root, UiTick tick)
    {
        Vector2 centre = new Vector2(-170f, 110f);
        Shape(root, A(Teal, 0.10f), circle, centre.x, centre.y, 380, 380);
        Shape(root, A(Teal, 0.7f), ring, centre.x, centre.y, 380, 380);
        Shape(root, A(Teal, 0.35f), ring, centre.x, centre.y, 190, 190);
        RectTransform sweep = Shape(root, new Color(0, 0, 0, 0), null, centre.x, centre.y, 10, 10);
        Shape(sweep, A(Teal, 0.45f), null, 0, 95, 4, 190);
        Shape(root, Teal, circle, centre.x, centre.y, 26, 26);
        Words(root, "UP = WHERE YOU LOOK", 24, new Color(1, 1, 1, 0.6f), centre.x, centre.y - 225f, 420, 40);

        var reds = new RectTransform[3];
        for (int i = 0; i < 3; i++) reds[i] = Shape(root, Red, circle, centre.x, centre.y, 26, 26);
        RectTransform blue = Shape(root, new Color(0.3f, 0.6f, 1f, 1f), circle, centre.x, centre.y, 26, 26);

        // HP bar
        Shape(root, new Color(1, 1, 1, 0.12f), UiKit.ButtonSprite, 270, 230, 300, 40, true);
        RectTransform fill = Shape(root, new Color(0.2f, 0.9f, 0.45f, 1f), UiKit.ButtonSprite, 120, 230, 300, 40, true);
        fill.pivot = new Vector2(0f, 0.5f);
        fill.anchoredPosition = new Vector2(120f, 230f);
        Text hpText = Words(root, "200 HP", 36, Color.white, 270, 290, 300, 50);

        // REGROUP chip
        RectTransform regroup = Shape(root, new Color(0.12f, 0.3f, 0.4f, 1f), UiKit.ButtonSprite, 270, 20, 300, 80, true);
        Words(regroup, "REGROUP", 34, Color.white, 0, 0, 300, 60);
        Text note = Words(root, "HOST TAPS TWICE:\nGAME PAUSES", 26, new Color(1, 1, 1, 0.7f), 270, -70, 320, 80);
        Words(root, "Phones lost? Regroup, face the same way, READY NOW.", 24, new Color(1, 1, 1, 0.55f), 0, -340, 880, 70);

        tick.onTick = t =>
        {
            sweep.localRotation = Quaternion.Euler(0f, 0f, -t * 110f);
            for (int i = 0; i < 3; i++)
            {
                float a = t * (0.5f + 0.25f * i) + i * 2.1f;
                float r = 60f + 100f * (0.5f + 0.5f * Mathf.Sin(t * 0.7f + i * 1.7f));
                reds[i].anchoredPosition = centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            }
            float ab = t * 0.4f + 1f;
            blue.anchoredPosition = centre + new Vector2(Mathf.Cos(ab), Mathf.Sin(ab * 1.3f)) * 110f;

            float c = t % 5f;
            float hp = c < 1.5f ? 1f : (c < 1.7f ? Mathf.Lerp(1f, 0.9f, Ramp(c, 1.5f, 1.7f)) : 0.9f);
            fill.sizeDelta = new Vector2(300f * hp, 40f);
            hpText.text = hp > 0.95f ? "200 HP" : "180 HP";
            hpText.color = (c >= 1.5f && c < 1.9f) ? Red : Color.white;

            float h = Ramp(c, 2.6f, 2.8f) * (1f - Ramp(c, 4.0f, 4.2f));
            regroup.localScale = Vector3.one * (1f + 0.10f * h);
            note.color = A(Color.white, 0.35f + 0.5f * h);
        };
    }
}

// Calls onTick(seconds since this object became active) every frame.
public sealed class UiTick : MonoBehaviour
{
    public System.Action<float> onTick;
    float t;

    void OnEnable() { t = 0f; }

    void Update()
    {
        t += Time.unscaledDeltaTime;
        if (onTick != null) onTick(t);
    }
}
