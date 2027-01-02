using System;
using System.Collections.Generic;
using UnityEngine;

// Turns "FIRE" into a hit on a real person.
//
// 1. The person detector gives boxes around every person the camera sees.
// 2. PersonTracker gives each person a stable track number, averages their
//    clothes colours over several detections and estimates their movement.
// 3. The track under the crosshair is the person you aim at. "Under the
//    crosshair" means inside the approximate body outline (BodyShape), with
//    the box moved forward to cover the detector's delay. If any part of the
//    person is visible they can be hit; people hidden behind cover are not in
//    the camera picture, so they are safe.
// 4. Who is it?
//      - 2 players and not both scanned: the other player.
//      - otherwise: compare clothes colours with every scanned player
//        INCLUDING YOURSELF; unclear or "you" means no hit.
//    An identity only changes after two detections agree, and one player can
//    never be assigned to two people on screen at the same time.
// 5. The player number goes to the host (NetManager.ReportHit), which takes
//    the HP off. Clients never change HP themselves.
[DisallowMultipleComponent]
public sealed class PersonTargeting : MonoBehaviour
{
    [Header("References")]
    public PersonDetectionManager detection;
    public CameraFrameRing frameRing;
    [Tooltip("Optional real body mask. Idle when no model file is installed.")]
    public PersonMaskSegmenter maskSegmenter;
    [Tooltip("Use the body mask (when a model is installed) to decide if the crosshair is on the body.")]
    public bool useMask = true;
    [Tooltip("At FIRE, read the person's clothes colours from body pixels only (needs the mask) and check them again. " +
             "If they disagree with the tracked identity the shot is refused. Unclear colours also refuse when Strict is on.")]
    public bool maskColourCheck = true;
    [Tooltip("ON: a shot is also refused when the body-pixel colours are unclear. OFF (default): unclear colours fall back to the tracked identity; only a clear disagreement refuses.")]
    public bool requireClearColours = false;
    [Tooltip("Optional face detector. Finds the real head so HEADSHOT means the crosshair is on the head. Idle when no face model file is installed.")]
    public FaceHeadDetector faceDetector;
    public bool useFace = true;
    public GameManager game;
    public NetManager net;
    public Camera arCamera;

    [Header("Aiming")]
    [Tooltip("Tracks last seen longer ago than this many seconds cannot be shot.")]
    public float maxDetectionAge = 0.9f;
    [Tooltip("Grows the body outline a little (fraction of the box) to forgive aiming and detector delay.")]
    [Range(0f, 0.2f)] public float bodyForgiveness = 0.05f;
    [Tooltip("Move boxes forward along the person's speed to cover the detector delay.")]
    public bool predictMovement = true;
    public float maxRange = 25f;
    public float personHeightMeters = 1.7f;
    [Tooltip("Extra room around the head ellipse (fraction of the box) for a headshot.")]
    public float headForgiveness = 0.02f;
    public float fireCooldown = 0.35f;

    [Header("Detection speed")]
    [Tooltip("How many camera pictures per second are offered to the detector. The detector itself decides how many it can finish (about 2 to 3 per second on CPU).")]
    public float captureFps = 4f;

    [Header("Clothes matching (3 or more players, or 2 players who both scanned)")]
    [Tooltip("Best match must be closer than this (shirt + trousers).")]
    public float matchThreshold = 45f;
    [Tooltip("Best match must beat the second best by at least this much.")]
    public float matchMargin = 12f;
    [Tooltip("0 = off, 1 = full white balance (cancels yellow or blue light). Same value as ClothesScanner.")]
    [Range(0f, 1f)] public float whiteBalance = 0.7f;

    [Header("Position check (needs the host's READY start point)")]
    public bool usePosition = true;
    [Tooltip("How far (metres) a phone's position may be off because of drift and a loose READY.")]
    public float positionDrift = 1.5f;
    [Tooltip("Colour-distance points added per 'tolerance' of position mismatch.")]
    public float positionWeight = 15f;
    [Tooltip("When position clearly picks one player, the colour limit is raised by this factor.")]
    public float positionBoost = 1.4f;

    public struct LockInfo
    {
        public bool hasPerson;     // a person is under the crosshair
        public bool canHit;        // identity is clear and in range
        public int trackId;
        public int targetId;
        public string name;
        public int hp;
        public float distance;
        public float age;          // seconds since the detection this is based on
        public bool isTeammate;
        public bool isHead;        // the crosshair is on the head (double damage)
        public bool maskUsed;      // the answer came from the body mask, not only the outline
        public string headMethod;  // "face", "neck" or "fallback": what decided the head area
        public Rect box;           // viewport 0..1, origin top-left (moved forward for delay)
        public string reason;      // why not, when canHit is false
    }

    readonly PersonTracker tracker = new PersonTracker();
    float detectionTime = -999f;
    float lastFire = -999f;

    public LockInfo Current { get; private set; }
    public string LastShotMessage { get; private set; } = "";
    public PersonTracker Tracker { get { return tracker; } }

    // (hit, message)
    public event Action<bool, string> ShotFired;

    void Awake()
    {
        if (detection == null) detection = FindAnyObjectByType<PersonDetectionManager>();
        if (frameRing == null) frameRing = FindAnyObjectByType<CameraFrameRing>();
        if (game == null) game = FindAnyObjectByType<GameManager>();
        if (net == null) net = FindAnyObjectByType<NetManager>();
        if (arCamera == null) arCamera = Camera.main;
        if (maskSegmenter == null) maskSegmenter = GetComponent<PersonMaskSegmenter>();
        if (maskSegmenter == null) maskSegmenter = gameObject.AddComponent<PersonMaskSegmenter>();   // idle until a model file is present
        if (faceDetector == null) faceDetector = GetComponent<FaceHeadDetector>();
        if (faceDetector == null) faceDetector = gameObject.AddComponent<FaceHeadDetector>();         // idle until a model file is present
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
        tracker.Clear();
    }

    void Update()
    {
        Current = Evaluate();
    }

    // ---------- detections ----------

    void OnDetections(IReadOnlyList<PersonDetectionManager.PersonDetection> list)
    {
        float now = Time.realtimeSinceStartup;
        detectionTime = now;
        if (list == null) return;

        float[] chw = null;
        Rect visible = new Rect(0, 0, 1, 1);
        bool haveFrame = false;
        if (list.Count > 0 && frameRing != null)
        {
            float age;
            haveFrame = frameRing.TryGet(list[0].FrameNumber, out chw, out visible, out age);
        }

        Vector3 gain = haveFrame ? ColourMath.FrameGains(chw, frameRing.Size, whiteBalance) : Vector3.one;
        var boxes = new List<Rect>(list.Count);
        var sigs = new List<float[]>(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            Rect box = list[i].NormalizedBox;
            boxes.Add(box);
            float[] sig = new float[6];
            sigs.Add(haveFrame && SampleClothes(chw, visible, box, gain, sig) ? sig : null);
        }

        tracker.Update(boxes, sigs, now);
        ResolveIdentities(now);
    }

    // Shirt = upper chest, trousers = upper legs, in the middle of the box.
    // If the person touches the top or bottom of the screen the box does not
    // cover the whole body, so the patches would be wrong: say "unknown".
    bool SampleClothes(float[] chw, Rect visible, Rect box, Vector3 gain, float[] sig)
    {
        if (box.yMin < 0.01f || box.yMax > 0.99f) return false;
        if (box.height < 0.12f) return false;   // too small to read colours

        Rect shirtV = new Rect(box.x + 0.30f * box.width, box.y + 0.25f * box.height,
                               0.40f * box.width, 0.20f * box.height);
        Rect pantsV = new Rect(box.x + 0.30f * box.width, box.y + 0.60f * box.height,
                               0.40f * box.width, 0.25f * box.height);
        Vector3 shirt, pants;
        if (!ColourMath.MedianLab(chw, frameRing.Size, CameraFrameRing.ViewportToImage(shirtV, visible), gain, out shirt)) return false;
        if (!ColourMath.MedianLab(chw, frameRing.Size, CameraFrameRing.ViewportToImage(pantsV, visible), gain, out pants)) return false;
        sig[0] = shirt.x; sig[1] = shirt.y; sig[2] = shirt.z;
        sig[3] = pants.x; sig[4] = pants.y; sig[5] = pants.z;
        return true;
    }

    // ---------- identity ----------

    void ResolveIdentities(float now)
    {
        if (game == null || net == null) return;

        foreach (PersonTracker.Track t in tracker.Tracks)
        {
            if (t.lastSeen != now) continue;     // only tracks detected this round

            int id; float dist; string why;
            bool ok = Identify(t, out id, out dist, out why);

            if (ok)
            {
                t.unknownCount = 0;
                if (t.identityId == id) { t.pendingId = -1; t.pendingCount = 0; t.identityDistance = dist; }
                else if (t.identityId < 0)
                {
                    t.identityId = id; t.identityDistance = dist;       // first assignment
                    t.pendingId = -1; t.pendingCount = 0;
                }
                else
                {
                    // a different answer: change only after two detections agree
                    if (t.pendingId == id) t.pendingCount++;
                    else { t.pendingId = id; t.pendingCount = 1; }
                    if (t.pendingCount >= 2)
                    {
                        t.identityId = id; t.identityDistance = dist;
                        t.pendingId = -1; t.pendingCount = 0;
                    }
                }
                t.reason = why;      // keeps "THAT IS YOU (me x / them y)" for the screen
            }
            else
            {
                t.reason = why;
                t.unknownCount++;
                // two "not sure" answers in a row: forget who it was
                if (t.unknownCount >= 2) { t.identityId = -1; t.identityDistance = float.MaxValue; }
            }
        }

        // One player cannot be two people: the closer colour match keeps the identity.
        foreach (PersonTracker.Track a in tracker.Tracks)
        {
            if (a.identityId < 0) continue;
            foreach (PersonTracker.Track b in tracker.Tracks)
            {
                if (b == a || b.identityId != a.identityId) continue;
                if (b.identityDistance < a.identityDistance ||
                    (b.identityDistance == a.identityDistance && b.id < a.id))
                {
                    a.identityId = -1; a.reason = "someone else looks closer";
                    break;
                }
            }
        }
    }

    // Decide who a track is, from the averaged clothes colours.
    // sigOverride: use these six colour numbers instead of the track's averaged ones
    // (used at FIRE with colours read from body pixels only).
    bool Identify(PersonTracker.Track t, out int id, out float dist, out string why, float[] sigOverride = null)
    {
        id = -1; dist = float.MaxValue; why = "";
        float[] tsig = sigOverride ?? t.sig;
        int tsigCount = sigOverride != null ? 1 : t.sigCount;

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
            id = others[0].id; dist = 0f;
            return true;
        }

        if (tsigCount == 0) { why = "cannot read clothes"; return false; }

        // Candidates: every other alive player with scanned clothes, and ME.
        // Each gets a colour distance and, when the shared start point (READY)
        // is in use, a position mismatch: where the host says that player is,
        // compared with where this person appears on screen (direction and distance).
        var candId = new List<int>();
        var candCol = new List<float>();
        var candMis = new List<float>();     // -1 = no usable position
        var candAng = new List<float>();
        float meD = float.MaxValue, otherBest = float.MaxValue;
        if (iScanned)
        {
            meD = ColourMath.SigDistance(tsig, me.sig);
            candId.Add(myId); candCol.Add(meD); candMis.Add(-1f); candAng.Add(0f);
        }
        bool anyPos = false;
        for (int i = 0; i < others.Count; i++)
        {
            if (!others[i].hasSig) continue;
            float d = ColourMath.SigDistance(tsig, others[i].sig);
            if (d < otherBest) otherBest = d;
            float ang;
            float m = PositionMismatch(others[i].id, t.box, out ang);
            if (m >= 0f) anyPos = true;
            candId.Add(others[i].id); candCol.Add(d); candMis.Add(m); candAng.Add(ang);
        }
        if (candId.Count == 0) { why = "no clothes data"; return false; }

        // Combined score = colour distance + position penalty. A player with no
        // usable position gets a middle penalty; "me" gets none (so that someone
        // who looks like you is never shot as somebody else).
        int bestIdx = -1, secondIdx = -1;
        var score = new float[candId.Count];
        for (int i = 0; i < candId.Count; i++)
        {
            float pen = 0f;
            if (anyPos && candId[i] != myId)
                pen = positionWeight * (candMis[i] < 0f ? 1f : Mathf.Min(candMis[i], 3f));
            score[i] = candCol[i] + pen;
            if (bestIdx < 0 || score[i] < score[bestIdx]) { secondIdx = bestIdx; bestIdx = i; }
            else if (secondIdx < 0 || score[i] < score[secondIdx]) secondIdx = i;
        }
        int bestId = candId[bestIdx];
        float bestD = score[bestIdx];
        float secondD = secondIdx >= 0 ? score[secondIdx] : float.MaxValue;
        float bestColour = candCol[bestIdx];

        string posTxt = "";
        if (anyPos && candId[bestIdx] != myId)
            posTxt = candMis[bestIdx] < 0f ? " / pos ?" : " / pos " + Mathf.RoundToInt(candAng[bestIdx]) + "deg";
        string nums = " (me " + Mathf.RoundToInt(meD >= 9999f ? 0f : meD) + " / them " +
                      Mathf.RoundToInt(otherBest >= 9999f ? 0f : otherBest) + posTxt + ")";

        if (bestId == myId && secondD - bestD >= matchMargin) { id = myId; dist = bestD; why = "THAT IS YOU" + nums; return true; }

        // Position confirms one player and clearly rules out all the others:
        // then colour only has to be roughly right.
        bool confirmed = false;
        if (anyPos && bestId != myId && candMis[bestIdx] >= 0f && candMis[bestIdx] <= 0.6f &&
            (meD >= 9999f || meD > bestColour + 5f))
        {
            confirmed = true;
            for (int i = 0; i < candId.Count; i++)
            {
                if (i == bestIdx || candId[i] == myId) continue;
                if (candMis[i] < 1.2f) { confirmed = false; break; }   // unknown position counts as "not ruled out"
            }
        }

        float limit = confirmed ? Mathf.Min(matchThreshold * positionBoost, 80f) : matchThreshold;
        if (bestColour > limit) { why = "unknown person" + nums; return false; }
        if (!confirmed && secondD - bestD < matchMargin) { why = "not sure who" + nums; return false; }
        id = bestId; dist = bestD;
        if (bestId == myId) why = "THAT IS YOU" + nums;
        else if (confirmed) why = "position match" + nums;
        return true;
    }

    // How far this player's expected place is from where this person appears:
    // 1.0 = right at the allowed error, 0 = perfect. Returns -1 when there is
    // no shared start point, or either phone's position is missing or old.
    float PositionMismatch(int playerId, Rect box, out float angleErrorDeg)
    {
        angleErrorDeg = 0f;
        if (!usePosition || net == null || !net.PositionsShared) return -1f;
        Vector3 mp, cp; float myYaw, cYaw;
        if (!net.TryGetSharedPose(net.MyId, out mp, out myYaw)) return -1f;
        if (!net.TryGetSharedPose(playerId, out cp, out cYaw)) return -1f;

        float dx = cp.x - mp.x, dz = cp.z - mp.z;
        float expectedDist = Mathf.Sqrt(dx * dx + dz * dz);
        float expectedBearing = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;       // same sense as yaw: right = bigger
        float relative = Mathf.DeltaAngle(myYaw, expectedBearing);         // + = to the right of where I look

        float tanHalfH = 1f / Mathf.Max(0.1f, arCamera != null ? arCamera.projectionMatrix[0, 0] : 1.0f);
        float seenBearing = Mathf.Atan((box.center.x - 0.5f) * 2f * tanHalfH) * Mathf.Rad2Deg;
        float seenDist = EstimateDistance(box);

        angleErrorDeg = Mathf.Abs(Mathf.DeltaAngle(relative, seenBearing));
        // Allowed error: the position drift seen from this far away, plus a
        // few degrees for compass/FOV error. Close people allow a lot, far ones little.
        float angTol = Mathf.Atan(positionDrift / Mathf.Max(1f, seenDist)) * Mathf.Rad2Deg + 8f;
        float distTol = positionDrift + 0.35f * seenDist;                  // box height is only a rough distance
        return Mathf.Max(angleErrorDeg / angTol, Mathf.Abs(expectedDist - seenDist) / distTol);
    }

    // ---------- aiming ----------

    // useMask: also cut the person out with the segmentation model (only done when FIRE is pressed).
    LockInfo Evaluate(bool useMaskNow = false)
    {
        var info = new LockInfo { targetId = -1, name = "", reason = "" };
        float now = Time.realtimeSinceStartup;

        if (now - detectionTime > maxDetectionAge)
        {
            info.reason = "no fresh detection";
            return info;
        }

        // Track whose body outline contains the crosshair (screen centre).
        // Smallest box wins (nearest person is usually the larger one, but a
        // person standing in front of another covers the one behind).
        PersonTracker.Track best = null;
        Rect bestBox = default(Rect);
        float bestArea = float.MaxValue;
        Vector2 centre = new Vector2(0.5f, 0.5f);
        foreach (PersonTracker.Track t in tracker.Tracks)
        {
            if (now - t.lastSeen > maxDetectionAge) continue;
            Rect box = predictMovement ? PersonTracker.Predict(t, now) : t.box;
            if (!BodyShape.ContainsPoint(box, centre, bodyForgiveness)) continue;
            float area = box.width * box.height;
            if (area < bestArea) { bestArea = area; best = t; bestBox = box; }
        }
        if (best == null)
        {
            info.reason = "no person under crosshair";
            return info;
        }

        info.hasPerson = true;
        info.trackId = best.id;
        info.box = bestBox;
        info.isHead = BodyShape.HeadContainsPoint(bestBox, centre, headForgiveness);
        info.distance = EstimateDistance(best.box);
        info.age = now - best.lastSeen;
        int resolvedId = best.identityId;      // who this is; may be corrected by the body colours below
        string resolvedWhy = best.reason;
        float[] maskSig = null;

        // Face: where is the real head? Only on FIRE. A found face decides the headshot; no face = keep the answer below.
        bool faceKnown = false, faceHead = false;
        if (useMaskNow && useFace && faceDetector != null && faceDetector.Ready && frameRing != null)
        {
            float[] fchw; Rect fvis; float fage;
            if (frameRing.TryGet(-1, out fchw, out fvis, out fage) && fage < 0.6f &&
                faceDetector.Detect(fchw, frameRing.Size, CameraFrameRing.ViewportToImage(bestBox, fvis)))
            {
                faceKnown = true;
                faceHead = faceDetector.HeadContains(new Vector2(fvis.x + 0.5f * fvis.width, fvis.y + 0.5f * fvis.height));
            }
        }

        // Real body mask: the outline above is generous; the mask says whether the
        // crosshair is really on the person (and whether it is on the head).
        if (useMaskNow && useMask && maskSegmenter != null && maskSegmenter.Ready && frameRing != null)
        {
            float[] mchw; Rect mvis; float mage;
            if (frameRing.TryGet(-1, out mchw, out mvis, out mage) && mage < 0.6f &&
                maskSegmenter.Segment(mchw, frameRing.Size, CameraFrameRing.ViewportToImage(bestBox, mvis)) && maskSegmenter.HasBody)
            {
                Vector2 imgPoint = new Vector2(mvis.x + 0.5f * mvis.width, mvis.y + 0.5f * mvis.height);
                info.maskUsed = true;
                if (!maskSegmenter.Contains(imgPoint))
                {
                    info.reason = "not on the body";
                    return info;
                }
                info.isHead = maskSegmenter.IsHead(imgPoint);
                info.headMethod = maskSegmenter.HeadMethod;

                // Read the clothes colours again from body pixels only. The box colours
                // include wall, floor and other people; this does not.
                if (maskColourCheck && game != null && net != null && bestBox.yMin >= 0.01f && bestBox.yMax <= 0.99f)
                {
                    float[] sig = new float[6];
                    Vector3 gain = ColourMath.FrameGains(mchw, frameRing.Size, whiteBalance);
                    if (maskSegmenter.MaskedSignature(mchw, frameRing.Size, gain, sig)) maskSig = sig;
                }
            }
        }

        if (faceKnown) { info.isHead = faceHead; info.headMethod = "face"; }

        if (maskSig != null)
        {
            int mid; float md; string mwhy;
            if (Identify(best, out mid, out md, out mwhy, maskSig))
            {
                if (resolvedId >= 0 && mid != resolvedId)
                {
                    info.reason = "not sure who (body colours disagree)";
                    return info;
                }
                resolvedId = mid;
                resolvedWhy = mwhy;
            }
            else if (requireClearColours || resolvedId < 0)
            {
                info.reason = mwhy.Length > 0 ? mwhy : "not sure who";
                return info;
            }
        }

        if (info.distance > maxRange)
        {
            info.reason = "too far";
            return info;
        }

        if (resolvedId < 0)
        {
            info.reason = resolvedWhy.Length > 0 ? resolvedWhy : "not sure who";
            return info;
        }
        if (resolvedId == net.MyId)
        {
            info.reason = resolvedWhy.Length > 0 ? resolvedWhy : "THAT IS YOU";
            return info;
        }

        info.canHit = true;
        info.targetId = resolvedId;
        GameManager.PlayerInfo p = game != null ? game.GetPlayer(resolvedId) : null;
        if (p != null)
        {
            if (!p.Alive) { info.canHit = false; info.reason = "already out"; }
            info.name = p.name; info.hp = p.hp;
            GameManager.PlayerInfo me = game.Me;
            if (game.TeamsEnabled && me != null && me.team != 0 && p.team == me.team)
            {
                info.isTeammate = true; info.canHit = false; info.reason = "TEAMMATE";
            }
            else if (!p.online) { info.canHit = false; info.reason = "offline"; }
        }
        return info;
    }

    float EstimateDistance(Rect box)
    {
        float tanHalf = 1f / Mathf.Max(0.1f, arCamera != null ? arCamera.projectionMatrix[1, 1] : 1.6f);
        float heightFraction = Mathf.Max(0.02f, box.height);
        return personHeightMeters / (2f * tanHalf * heightFraction);
    }

    // ---------- fire ----------

    public void Fire()
    {
        if (game == null || net == null) return;
        if (game.CurrentPhase != GameManager.Phase.Playing) { Say(false, "Game not running"); return; }
        if (game.ReadyPrepare) { Say(false, "Regrouping"); return; }
        if (!game.IsMeAlive) { Say(false, "You are out"); return; }
        if (Time.time - lastFire < fireCooldown) return;
        lastFire = Time.time;

        LockInfo info = Evaluate(true);
        Current = info;
        if (!info.hasPerson) { Say(false, "MISS"); return; }
        if (!info.canHit) { Say(false, info.reason.ToUpperInvariant()); return; }

        net.ReportHit(info.targetId, info.distance, info.age, info.isHead);
        string how = info.maskUsed ? "mask" : "";
        if (info.isHead && !string.IsNullOrEmpty(info.headMethod)) how = how.Length > 0 ? how + ", " + info.headMethod : info.headMethod;
        Say(true, (info.isHead ? "HEADSHOT " : "HIT ") + info.name + (how.Length > 0 ? " (" + how + ")" : ""));
    }

    void Say(bool hit, string msg)
    {
        LastShotMessage = msg;
        if (ShotFired != null) ShotFired(hit, msg);
    }
}
