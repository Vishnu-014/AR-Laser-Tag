using System;
using System.Collections.Generic;
using UnityEngine;

// Turns "FIRE" into a hit on a real person.
//
// 1. The person detector gives boxes around every person the camera sees.
// 2. The box under the crosshair is the person you are aiming at. If any
//    part of that person is visible to the camera, they can be hit (people
//    hidden behind cover are not in the camera picture, so they are safe).
// 3. Who is that person?
//      - 2 players in the game: the other player. Nothing else to check.
//      - 3 to 10 players: compare the colours of the shirt and trousers with
//        the numbers each player scanned in the lobby. If the match is not
//        clear, nobody is hit ("not sure = no hit").
// 4. The player number goes to the host (NetManager.ReportHit), which takes
//    the HP off. Clients never change HP themselves.
[DisallowMultipleComponent]
public sealed class PersonTargeting : MonoBehaviour
{
    [Header("References")]
    public PersonDetectionManager detection;
    public CameraFrameRing frameRing;
    public GameManager game;
    public NetManager net;
    public Camera arCamera;

    [Header("Aiming")]
    [Tooltip("Detections older than this many seconds are ignored.")]
    public float maxDetectionAge = 0.9f;
    [Tooltip("1 = the detector box as is. Below 1 shrinks it a little so a shot must be on the body, not the box edge.")]
    [Range(0.5f, 1.2f)] public float hitBoxScale = 0.9f;
    public float maxRange = 25f;
    public float personHeightMeters = 1.7f;
    public float fireCooldown = 0.35f;

    [Header("Detection speed")]
    [Tooltip("How many camera pictures per second are offered to the detector. The detector itself decides how many it can finish (about 2 to 3 per second on CPU).")]
    public float captureFps = 4f;

    [Header("Clothes matching (3 or more players)")]
    [Tooltip("Best match must be closer than this (shirt + trousers).")]
    public float matchThreshold = 45f;
    [Tooltip("Best match must beat the second best by at least this much.")]
    public float matchMargin = 12f;

    public struct LockInfo
    {
        public bool hasPerson;     // a person box is under the crosshair
        public bool canHit;        // identity is clear and in range
        public int targetId;
        public string name;
        public int hp;
        public float distance;
        public Rect box;           // viewport 0..1, origin top-left
        public string reason;      // why not, when canHit is false
    }

    struct Tracked
    {
        public Rect box;
        public bool sigValid;
        public float[] sig;
    }

    readonly List<Tracked> tracked = new List<Tracked>();
    float detectionTime = -999f;
    float lastFire = -999f;

    public LockInfo Current { get; private set; }
    public string LastShotMessage { get; private set; } = "";

    // (hit, message)
    public event Action<bool, string> ShotFired;

    void Awake()
    {
        if (detection == null) detection = FindAnyObjectByType<PersonDetectionManager>();
        if (frameRing == null) frameRing = FindAnyObjectByType<CameraFrameRing>();
        if (game == null) game = FindAnyObjectByType<GameManager>();
        if (net == null) net = FindAnyObjectByType<NetManager>();
        if (arCamera == null) arCamera = Camera.main;
        CameraFrameProvider provider = FindAnyObjectByType<CameraFrameProvider>();
        if (provider != null) provider.SetTargetCaptureFps(captureFps);
    }

    void OnEnable()
    {
        if (detection == null) detection = FindAnyObjectByType<PersonDetectionManager>();
        if (detection != null) detection.DetectionsUpdated += OnDetections;
    }

    void OnDisable()
    {
        if (detection != null) detection.DetectionsUpdated -= OnDetections;
    }

    void Update()
    {
        Current = Evaluate();
    }

    // ---------- detections ----------

    void OnDetections(IReadOnlyList<PersonDetectionManager.PersonDetection> list)
    {
        tracked.Clear();
        detectionTime = Time.realtimeSinceStartup;
        if (list == null) return;

        float[] chw = null;
        Rect visible = new Rect(0, 0, 1, 1);
        bool haveFrame = false;
        if (list.Count > 0 && frameRing != null)
        {
            float age;
            haveFrame = frameRing.TryGet(list[0].FrameNumber, out chw, out visible, out age);
        }

        for (int i = 0; i < list.Count; i++)
        {
            Tracked t = new Tracked { box = list[i].NormalizedBox, sigValid = false, sig = new float[6] };
            if (haveFrame) t.sigValid = SampleClothes(chw, visible, t.box, t.sig);
            tracked.Add(t);
        }
    }

    // Shirt = upper chest, trousers = upper legs, in the middle of the box.
    // If the person touches the top or bottom of the screen the box does not
    // cover the whole body, so the patches would be wrong: say "unknown".
    bool SampleClothes(float[] chw, Rect visible, Rect box, float[] sig)
    {
        if (box.yMin < 0.01f || box.yMax > 0.99f) return false;
        if (box.height < 0.12f) return false;   // too small to read colours

        Rect shirtV = new Rect(box.x + 0.30f * box.width, box.y + 0.25f * box.height,
                               0.40f * box.width, 0.20f * box.height);
        Rect pantsV = new Rect(box.x + 0.30f * box.width, box.y + 0.60f * box.height,
                               0.40f * box.width, 0.25f * box.height);
        Vector3 shirt, pants;
        if (!ColourMath.MedianLab(chw, frameRing.Size, CameraFrameRing.ViewportToImage(shirtV, visible), out shirt)) return false;
        if (!ColourMath.MedianLab(chw, frameRing.Size, CameraFrameRing.ViewportToImage(pantsV, visible), out pants)) return false;
        sig[0] = shirt.x; sig[1] = shirt.y; sig[2] = shirt.z;
        sig[3] = pants.x; sig[4] = pants.y; sig[5] = pants.z;
        return true;
    }

    // ---------- aiming ----------

    LockInfo Evaluate()
    {
        var info = new LockInfo { targetId = -1, name = "", reason = "" };

        if (Time.realtimeSinceStartup - detectionTime > maxDetectionAge)
        {
            info.reason = "no fresh detection";
            return info;
        }

        // Person box that contains the crosshair (screen centre). Smallest wins.
        int best = -1;
        float bestArea = float.MaxValue;
        for (int i = 0; i < tracked.Count; i++)
        {
            Rect b = Shrink(tracked[i].box, hitBoxScale);
            if (!b.Contains(new Vector2(0.5f, 0.5f))) continue;
            float area = b.width * b.height;
            if (area < bestArea) { bestArea = area; best = i; }
        }
        if (best < 0)
        {
            info.reason = "no person under crosshair";
            return info;
        }

        Tracked t = tracked[best];
        info.hasPerson = true;
        info.box = t.box;
        info.distance = EstimateDistance(t.box);

        if (info.distance > maxRange)
        {
            info.reason = "too far";
            return info;
        }

        int id;
        string why;
        if (Identify(t, out id, out why))
        {
            info.canHit = true;
            info.targetId = id;
            GameManager.PlayerInfo p = game != null ? game.GetPlayer(id) : null;
            if (p != null) { info.name = p.name; info.hp = p.hp; }
        }
        else
        {
            info.reason = why;
        }
        return info;
    }

    bool Identify(Tracked t, out int id, out string why)
    {
        id = -1; why = "";
        if (game == null || net == null) { why = "no game"; return false; }

        int myId = net.MyId;
        GameManager.PlayerInfo me = null;
        var others = new List<GameManager.PlayerInfo>();
        foreach (GameManager.PlayerInfo p in game.Roster)
        {
            if (p.id == myId) me = p;
            else if (p.Alive) others.Add(p);
        }
        if (others.Count == 0) { why = "nobody to shoot"; return false; }

        bool iScanned = me != null && me.hasSig;

        // Two phones and not everyone scanned: any person you see is the other player.
        if (game.Roster.Count == 2 && !(iScanned && others[0].hasSig))
        {
            id = others[0].id;
            return true;
        }

        if (!t.sigValid) { why = "cannot read clothes"; return false; }

        // Candidates: every other alive player with scanned clothes, and ME.
        // If the person looks most like me, it is me: no hit.
        int bestId = -1;
        float bestD = float.MaxValue, secondD = float.MaxValue;
        float meD = float.MaxValue, otherBest = float.MaxValue;
        if (iScanned)
        {
            meD = ColourMath.SigDistance(t.sig, me.sig);
            bestD = meD; bestId = myId;
        }
        for (int i = 0; i < others.Count; i++)
        {
            if (!others[i].hasSig) continue;
            float d = ColourMath.SigDistance(t.sig, others[i].sig);
            if (d < otherBest) otherBest = d;
            if (d < bestD) { secondD = bestD; bestD = d; bestId = others[i].id; }
            else if (d < secondD) secondD = d;
        }
        if (bestId < 0) { why = "no clothes data"; return false; }

        string nums = " (me " + Mathf.RoundToInt(meD >= 9999f ? 0f : meD) + " / them " +
                      Mathf.RoundToInt(otherBest >= 9999f ? 0f : otherBest) + ")";
        if (bestId == myId && secondD - bestD >= matchMargin) { why = "THAT IS YOU" + nums; return false; }
        if (bestD > matchThreshold) { why = "unknown person" + nums; return false; }
        if (secondD - bestD < matchMargin) { why = "not sure who" + nums; return false; }
        if (bestId == myId) { why = "THAT IS YOU" + nums; return false; }
        id = bestId;
        return true;
    }

    float EstimateDistance(Rect box)
    {
        float tanHalf = 1f / Mathf.Max(0.1f, arCamera != null ? arCamera.projectionMatrix[1, 1] : 1.6f);
        float heightFraction = Mathf.Max(0.02f, box.height);
        return personHeightMeters / (2f * tanHalf * heightFraction);
    }

    static Rect Shrink(Rect r, float scale)
    {
        Vector2 c = r.center;
        float w = r.width * scale, h = r.height * scale;
        return new Rect(c.x - w * 0.5f, c.y - h * 0.5f, w, h);
    }

    // ---------- fire ----------

    public void Fire()
    {
        if (game == null || net == null) return;
        if (game.CurrentPhase != GameManager.Phase.Playing) { Say(false, "Game not running"); return; }
        if (!game.IsMeAlive) { Say(false, "You are out"); return; }
        if (Time.time - lastFire < fireCooldown) return;
        lastFire = Time.time;

        LockInfo info = Evaluate();
        Current = info;
        if (!info.hasPerson) { Say(false, "MISS"); return; }
        if (!info.canHit) { Say(false, info.reason.ToUpperInvariant()); return; }

        net.ReportHit(info.targetId);
        Say(true, "HIT " + info.name);
    }

    void Say(bool hit, string msg)
    {
        LastShotMessage = msg;
        if (ShotFired != null) ShotFired(hit, msg);
    }
}
