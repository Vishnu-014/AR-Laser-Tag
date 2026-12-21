using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;

// Phones on the same Wi-Fi or hotspot share positions and shoot each other.
// One phone is the HOST (it keeps health and kills), the others JOIN.
//
// Messages (plain text over UDP, port 47777):
//   DISC|code                     client -> broadcast: "is there a host with this room code?"
//   GJOIN|name|code               client -> host:      "I am in the lobby" (sent about 2 times a second)
//   GID|id                        host   -> client:    your player number
//   HOST                          host   -> client:    "yes, I am here"
//   POS|x|y|z|yaw                 client -> host:      my position
//   SHOT|targetId                 client -> host:      my crosshair hit this player
//   ST|hp|kills|id,x,y,z,yaw|...  host   -> client:    your hp and kills, everyone else
//
// Each phone has its own AR coordinate system, so players press CALIBRATE
// while standing at the same spot facing the same direction.
public class NetManager : MonoBehaviour
{
    public enum Role { None, Host, Client }

    [Header("Scene references")]
    public Camera arCamera;
    public GameObject avatarPrefab;
    public Text statusText;
    public Image damageFlash;   // full-screen red image, flashes when you are hit
    public Text hitText;        // "HIT!" marker when your shot lands

    [Header("Network")]
    public int port = 47777;
    public float sendInterval = 0.1f;   // 10 updates per second
    public float peerTimeout = 5f;      // seconds of silence before a player is dropped
    public float avatarYOffset = -0.4f; // capsule centre sits below the camera
    public bool showDebug = true;       // show shared x,z positions in the status line
    public string roomCode = "";        // 4 digits; empty = anyone can join (old behaviour)
    public string playerName = "Player";

    [Header("Rules")]
    public int maxHp = 200;             // health at the start (and after a respawn)
    public int damage = 20;             // per hit on another player
    public float headshotMultiplier = 2f;   // damage multiplier when the crosshair was on the head
    public float shotCooldown = 0.3f;   // minimum seconds between one player's shots (client waits 0.35)
    public float respawnDelay = 0f;     // >0 and not elimination: a downed player comes back after this many seconds
    public float spawnProtectSeconds = 2f;   // nobody can hit a player who just respawned

    [Header("Host checks (anti-cheat) and reconnect")]
    public float reconnectGraceSeconds = 45f;   // a player who drops during a game keeps their place this long
    public bool keepDisconnectedPlayers;        // GameManager turns this on while a game is running
    public float maxShotRange = 30f;            // reject hits claimed from further away (metres)
    public float maxClaimAge = 1.5f;            // reject hits claimed from detections older than this (seconds)
    public int maxHitsPer5s = 8;                // more accepted hits than this in 5 s are ignored
    public bool combatEnabled = true;   // GameManager turns this off outside a running game
    public bool eliminationMode = false; // true: 0 HP = out for the round (no respawn)
    public bool acceptNewPlayers = true; // GameManager closes the room when a game starts

    // Extra line for the status text, set by ImageCalibrator and PosterShare.
    public string extraStatus = "";

    // Hooks for other components (PosterShare) that share this UDP socket.
    // ExtraMessage fires for any message type NetManager does not know.
    public event Action<string[], IPEndPoint> ExtraMessage;
    public IPEndPoint HostEndpoint { get { return hostEp; } }
    public void SendMessage(string text, IPEndPoint to)
    {
        if (udp != null && to != null) Send(text, to);
    }

    public Role CurrentRole { get; private set; } = Role.None;
    public int MyHp { get { return myHp; } }
    public int MyKills { get { return myKills; } }
    public int MyId { get { return CurrentRole == Role.Host ? 0 : myId; } }
    public bool Connected { get { return CurrentRole == Role.Host || (CurrentRole == Role.Client && hostEp != null); } }

    // Host: somebody was reduced to 0 HP. (shooterId, victimId)
    public event Action<int, int> PlayerEliminated;
    // This phone took damage / landed a hit (used for vibration and sound).
    // Host: GameManager decides who may hurt whom (teams, no friendly fire).
    public Func<int, int, bool> DamageAllowed;
    public int RejectedShots { get; private set; }
    public string LastReject { get; private set; } = "";
    public string DeviceToken { get { return deviceToken; } }
    public event Action GotHit;
    public event Action HitLanded;

    // ---------- shared start point (READY) ----------
    // Everybody holds the phone up at the same spot, facing the same way. The
    // host taps READY: every phone makes its own position (0,0) and its own
    // facing "forward". After that the shared coordinates of all phones line up
    // (to about 1 m, and they drift while people walk).

    [Tooltip("Show the old capsule stand-ins for other players (test mode). The game turns this off.")]
    public bool showAvatars = true;

    public bool Calibrated { get { return calibrated; } }
    public bool MyTracking { get { return IsTracking; } }
    // Number of the latest READY this phone has used (0 = none yet).
    public int ReadyNumber { get { return CurrentRole == Role.Host ? readySeq : lastReadySeq; } }
    // True once a READY has been used in this room, so shared positions can be trusted a little.
    public bool PositionsShared { get { return calibrated && ReadyNumber != 0; } }
    public float LastReadyTime { get; private set; } = -999f;
    public event Action ReadySet;      // this phone just used a READY

    // Host: set the start point on every phone, including this one.
    public void HostReady()
    {
        if (CurrentRole != Role.Host) return;
        if (arCamera == null) arCamera = Camera.main;      // safety: the scene field was left empty
        if (arCamera == null) return;
        Calibrate();
        readySeq = (readySeq == 0 ? UnityEngine.Random.Range(1, 90000) : readySeq) + 1;
        readyResendUntil = Time.time + 0.7f;     // UDP can lose a message: send it several times
        LastReadyTime = Time.time;
        BroadcastToClients("RDY|" + readySeq);
        if (ReadySet != null) ReadySet();
    }

    // Host: did this phone confirm the newest READY? (needs tracking too)
    public bool IsPlayerReady(int id)
    {
        if (readySeq == 0) return false;
        if (id == 0) return calibrated;
        return peers.TryGetValue(id, out Peer p) && p.readyAck == readySeq && Time.time - p.lastSeen <= 2f;
    }

    // Host: does ARCore know where this phone is right now? (sent with GJOIN/POS)
    public bool IsPlayerTracking(int id)
    {
        if (id == 0) return IsTracking;
        return peers.TryGetValue(id, out Peer p) && p.tracking && Time.time - p.lastSeen <= 2f;
    }

    // Position and facing of a player in the shared frame. False when this
    // phone has no shared start point, the player did not confirm it, or the
    // last position is old.
    public bool TryGetSharedPose(int id, out Vector3 pos, out float yaw)
    {
        pos = Vector3.zero; yaw = 0f;
        if (!PositionsShared) return false;
        if (id == MyId)
        {
            if (!IsTracking) return false;
            GetMyShared(out pos, out yaw);
            return true;
        }
        if (!peers.TryGetValue(id, out Peer p)) return false;
        if (!p.hasPos || !p.tracking || Time.time - p.lastSeen > 1.5f) return false;
        if (CurrentRole == Role.Host && p.readyAck != readySeq) return false;   // that phone did not use the newest READY
        pos = p.pos; yaw = p.yaw;
        return true;
    }

    // Host side helpers for GameManager.
    public List<int> ClientIds()
    {
        return new List<int>(clientEps.Keys);
    }
    public string GetName(int id)
    {
        if (id == 0) return playerName;
        return peers.TryGetValue(id, out Peer p) && !string.IsNullOrEmpty(p.name) ? p.name : "P" + id;
    }
    public int GetHp(int id)
    {
        if (id == 0) return myHp;
        return peers.TryGetValue(id, out Peer p) ? p.hp : 0;
    }
    public int GetKills(int id)
    {
        if (id == 0) return myKills;
        return peers.TryGetValue(id, out Peer p) ? p.kills : 0;
    }
    public int IdOf(IPEndPoint ep)
    {
        return ep != null && clientIds.TryGetValue(ep.ToString(), out int id) ? id : -1;
    }
    public void BroadcastToClients(string text)
    {
        if (udp == null) return;
        foreach (var kv in clientEps) Send(text, kv.Value);
    }
    // Host: everyone back to full health and zero kills (new round).
    public void ResetPlayers()
    {
        myHp = maxHp; myKills = 0;
        foreach (var kv in peers) { kv.Value.hp = maxHp; kv.Value.kills = 0; }
        lastShot.Clear();
        respawnAt.Clear(); protectUntil.Clear(); deaths.Clear(); hitTimes.Clear();
    }
    public void Leave() { Disconnect(); }

    public int GetDeaths(int id)
    {
        return deaths.TryGetValue(id, out int d) ? d : 0;
    }
    // False while a phone has dropped off (Wi-Fi lost, app in background).
    public bool IsOnline(int id)
    {
        if (id == 0) return true;
        return peers.TryGetValue(id, out Peer p) && Time.time - p.lastSeen <= peerTimeout;
    }
    // Host: is this message really from the phone that was given that secret?
    public bool VerifySecret(IPEndPoint ep, string secret)
    {
        int id = IdOf(ep);
        return id >= 0 && peers.TryGetValue(id, out Peer p) && p.secret.Length > 0 && p.secret == secret;
    }
    public string MySecret { get { return mySecret; } }

    class Peer
    {
        public int id;
        public Vector3 pos;      // shared coordinates
        public float yaw;        // shared yaw (degrees)
        public float lastSeen;
        public bool placed;
        public bool tracking = true;   // false while that phone's AR tracking is lost
        public int hp = 200;     // host side only (set to maxHp when the player joins)
        public int kills;        // host side only
        public string name = "";
        public string secret = "";   // issued by the host; must come back with every shot
        public string token = "";    // phone's own id, lets it return after a dropped connection
        public bool hasPos;      // false until the first POS message (lobby players have none)
        public int readyAck;     // host side: newest READY number this phone says it used
        public GameObject avatar;
    }

    readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    readonly Color[] Colors =
    {
        new Color(0.2f, 0.6f, 1f), new Color(0.2f, 0.9f, 0.4f),
        new Color(1f, 0.8f, 0.2f), new Color(0.9f, 0.3f, 0.9f)
    };

    UdpClient udp;
    IPEndPoint hostEp;                                   // client side: where the host is
    readonly Dictionary<int, Peer> peers = new Dictionary<int, Peer>();
    readonly Dictionary<string, int> clientIds = new Dictionary<string, int>();   // host side
    readonly Dictionary<int, IPEndPoint> clientEps = new Dictionary<int, IPEndPoint>();
    readonly Dictionary<int, float> lastShot = new Dictionary<int, float>();      // host side
    int nextId = 1;

    int myHp = 200;
    int myId = -1;
    string mySecret = "";
    string deviceToken = "";
    int shotSeq;                                          // client: counts shots
    float lastSocketReset;
    readonly Dictionary<string, int> tokenToId = new Dictionary<string, int>();   // host side
    readonly Dictionary<int, int> lastSeq = new Dictionary<int, int>();           // host: last shot number per shooter
    readonly Dictionary<int, float> respawnAt = new Dictionary<int, float>();
    readonly Dictionary<int, float> protectUntil = new Dictionary<int, float>();
    readonly Dictionary<int, int> deaths = new Dictionary<int, int>();
    readonly Dictionary<int, Queue<float>> hitTimes = new Dictionary<int, Queue<float>>();
    int myKills;
    float flash, hitTimer;

    float sendTimer, discoverTimer, searchStart, lastStateTime, joinTimer;
    int readySeq, lastReadySeq;          // host: number of its READY; client: last READY it used
    float readyResendUntil;
    bool calibrated;
    Vector3 originPos;
    float originYaw;
    string error = "";

    void Start()
    {
        deviceToken = PlayerPrefs.GetString("ltToken", "");
        if (deviceToken.Length == 0)
        {
            deviceToken = Guid.NewGuid().ToString("N").Substring(0, 12);
            PlayerPrefs.SetString("ltToken", deviceToken);
            PlayerPrefs.Save();
        }
        if (statusText != null) statusText.verticalOverflow = VerticalWrapMode.Overflow;
    }

    // ---------- buttons ----------

    public void StartHost()
    {
        Disconnect();
        try
        {
            udp = new UdpClient(port);
            udp.EnableBroadcast = true;
            CurrentRole = Role.Host;
            error = "";
        }
        catch (Exception e)
        {
            error = "Host failed: " + e.Message;
            Disconnect();
        }
    }

    public void StartJoin()
    {
        Disconnect();
        try
        {
            udp = new UdpClient(0);
            udp.EnableBroadcast = true;
            CurrentRole = Role.Client;
            searchStart = Time.time;
            discoverTimer = 1f;   // search immediately
            error = "";
        }
        catch (Exception e)
        {
            error = "Join failed: " + e.Message;
            Disconnect();
        }
    }

    public void Calibrate()
    {
        originPos = arCamera.transform.position;
        originYaw = Heading(arCamera.transform);
        calibrated = true;
    }

    // Used by ImageCalibrator: both phones set the shared zero point to the
    // same printed picture, so the position and direction match exactly.
    public void CalibrateFromPose(Vector3 pos, float yawDegrees)
    {
        originPos = pos;
        originYaw = yawDegrees;
        calibrated = true;
    }

    // Direction the player is facing, in degrees. Works even when the phone
    // is tilted steeply or lying flat on a table (then the top edge of the
    // phone is used instead of the camera's forward direction).
    static float Heading(Transform t)
    {
        Vector3 f = t.forward;
        Vector3 flat = new Vector3(f.x, 0f, f.z);
        if (flat.magnitude < 0.5f)
        {
            Vector3 u = t.up;
            flat = new Vector3(u.x, 0f, u.z) * (f.y < 0f ? 1f : -1f);
        }
        return Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
    }

    // Called by Shooter when the crosshair is on another player.
    // distance (metres) and age (seconds) of the detection are the shooter's
    // claim; the host rejects claims that are impossible.
    public void ReportHit(int targetId, float distance = 0f, float ageSeconds = 0f, bool head = false)
    {
        hitTimer = 0.4f;
        if (CurrentRole == Role.Host)
        {
            if (ClaimOk(distance, ageSeconds)) ApplyDamage(0, targetId, head);
        }
        else if (CurrentRole == Role.Client && hostEp != null)
        {
            shotSeq++;
            Send("SHOT|" + targetId + "|" + shotSeq + "|" + F(distance) + "|" +
                 Mathf.RoundToInt(ageSeconds * 1000f) + "|" + mySecret + "|" + (head ? "1" : "0"), hostEp);
        }
    }

    bool ClaimOk(float distance, float ageSeconds)
    {
        if (distance > maxShotRange) { Reject("too far (" + F(distance) + " m)"); return false; }
        if (ageSeconds > maxClaimAge) { Reject("old detection"); return false; }
        return true;
    }

    void Reject(string why)
    {
        RejectedShots++;
        LastReject = why;
        Debug.Log("LaserTag host rejected a shot: " + why);
    }

    // ---------- main loop ----------

    void Update()
    {
        if (statusText != null) statusText.text = BuildStatus();

        if (damageFlash != null)
        {
            flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 1.5f);
            damageFlash.color = new Color(1f, 0f, 0f, flash * 0.5f);
        }
        if (hitText != null)
        {
            hitTimer -= Time.deltaTime;
            hitText.text = hitTimer > 0f ? "HIT!" : "";
        }

        if (udp == null) return;

        try { ReceiveAll(); }
        catch (Exception e) { Debug.LogWarning("LaserTag receive: " + e.Message); }

        if (CurrentRole == Role.Host) RespawnTick();
        if (CurrentRole == Role.Client && hostEp == null) DiscoverTick();

        sendTimer += Time.deltaTime;
        if (sendTimer >= sendInterval)
        {
            sendTimer = 0f;
            try { SendTick(); }
            catch (Exception e) { Debug.LogWarning("LaserTag send: " + e.Message); }
        }

        RemoveStalePeers();
        UpdateAvatars();
    }

    void ReceiveAll()
    {
        while (udp != null && udp.Available > 0)
        {
            IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
            byte[] data = udp.Receive(ref from);
            Handle(Encoding.UTF8.GetString(data), from);
        }
    }

    // After a Wi-Fi drop the old socket can stay dead. If the host is still not
    // found after a few seconds, open a fresh one.
    void ResetClientSocket()
    {
        lastSocketReset = Time.time;
        try
        {
            if (udp != null) udp.Close();
            udp = new UdpClient(0);
            udp.EnableBroadcast = true;
        }
        catch (Exception e) { Debug.LogWarning("LaserTag socket reset: " + e.Message); }
    }

    void DiscoverTick()
    {
        discoverTimer += Time.deltaTime;
        if (discoverTimer < 1f) return;
        discoverTimer = 0f;

        if (Time.time - searchStart > 6f && Time.time - lastSocketReset > 6f) ResetClientSocket();
        if (udp == null) return;

        byte[] d = Encoding.UTF8.GetBytes("DISC|" + roomCode);
        SendRaw(d, new IPEndPoint(IPAddress.Broadcast, port));
        // Common default address of an Android phone's hotspot.
        SendRaw(d, new IPEndPoint(IPAddress.Parse("192.168.43.1"), port));
    }

    void SendTick()
    {
        if (CurrentRole == Role.Client)
        {
            if (hostEp == null) return;
            joinTimer += sendInterval;
            if (joinTimer >= 0.5f)
            {
                joinTimer = 0f;
                Send("GJOIN|" + Clean(playerName) + "|" + roomCode + "|" + deviceToken + "|" + (IsTracking ? "1" : "0"), hostEp);
            }
            if (!calibrated) return;
            GetMyShared(out Vector3 s, out float yaw);
            Send("POS|" + F(s.x) + "|" + F(s.y) + "|" + F(s.z) + "|" + F(yaw) + "|" + (IsTracking ? "1" : "0") + "|" + lastReadySeq, hostEp);
        }
        else if (CurrentRole == Role.Host)
        {
            if (Time.time < readyResendUntil) BroadcastToClients("RDY|" + readySeq);
            foreach (var kv in clientEps) Send(BuildState(kv.Key), kv.Value);
        }
    }

    string BuildState(int recipientId)
    {
        int hp = maxHp, kills = 0;
        if (peers.TryGetValue(recipientId, out Peer rp)) { hp = rp.hp; kills = rp.kills; }

        var sb = new StringBuilder("ST|" + hp + "|" + kills);
        if (calibrated)
        {
            GetMyShared(out Vector3 s, out float yaw);
            sb.Append('|').Append(Entry(0, s, yaw, IsTracking));
        }
        foreach (var kv in peers)
        {
            if (kv.Key == recipientId || !kv.Value.hasPos) continue;
            // After a READY, only phones that used it are in the same frame.
            if (readySeq != 0 && kv.Value.readyAck != readySeq) continue;
            sb.Append('|').Append(Entry(kv.Key, kv.Value.pos, kv.Value.yaw, kv.Value.tracking));
        }
        return sb.ToString();
    }

    string Entry(int id, Vector3 p, float yaw, bool tracking)
    {
        return id + "," + F(p.x) + "," + F(p.y) + "," + F(p.z) + "," + F(yaw) + "," + (tracking ? "1" : "0");
    }

    // True while ARCore knows where this phone is. When it is false (camera
    // covered, blank wall, moving too fast) the position stops updating.
    static bool IsTracking
    {
        get { return ARSession.state == ARSessionState.SessionTracking; }
    }

    string F(float v) { return v.ToString("F2", Inv); }

    // ---------- incoming messages ----------

    void Handle(string msg, IPEndPoint from)
    {
        string[] p = msg.Split('|');
        switch (p[0])
        {
            case "DISC":
                if (CurrentRole == Role.Host &&
                    (roomCode.Length == 0 || (p.Length >= 2 && p[1] == roomCode)))
                    Send("HOST", from);
                break;

            case "HOST":
                if (CurrentRole == Role.Client && hostEp == null)
                {
                    hostEp = from;
                    lastStateTime = Time.time;
                }
                break;

            case "POS":
                if (CurrentRole == Role.Host && p.Length >= 5)
                {
                    int id = IdOf(from);
                    if (id < 0) break;     // not registered (GJOIN comes first)
                    Peer peer = GetPeer(id);
                    peer.hasPos = true;
                    peer.pos = new Vector3(P(p[1]), P(p[2]), P(p[3]));
                    peer.yaw = P(p[4]);
                    peer.tracking = p.Length < 6 || p[5] == "1";
                    int ack; peer.readyAck = p.Length >= 7 && int.TryParse(p[6], out ack) ? ack : 0;
                    peer.lastSeen = Time.time;
                }
                break;

            case "RDY":
                // Host says "set the start point now". The number stops a repeated
                // copy of the same message from resetting the point twice.
                if (arCamera == null) arCamera = Camera.main;
                if (CurrentRole == Role.Client && p.Length >= 2 && from.Equals(hostEp) &&
                    int.TryParse(p[1], out int rn) && rn != lastReadySeq && arCamera != null)
                {
                    lastReadySeq = rn;
                    Calibrate();
                    LastReadyTime = Time.time;
                    if (ReadySet != null) ReadySet();
                }
                break;

            case "GJOIN":
                if (CurrentRole == Role.Host && p.Length >= 2 &&
                    (roomCode.Length == 0 || (p.Length >= 3 && p[2] == roomCode)))
                {
                    string tok = p.Length >= 4 ? p[3] : "";
                    int gid = RegisterClient(from, tok);
                    if (gid < 0) break;
                    Peer gp = GetPeer(gid);
                    gp.name = Clean(p[1]);
                    if (p.Length >= 5) gp.tracking = p[4] == "1";     // lobby: is ARCore tracking on that phone?
                    gp.lastSeen = Time.time;
                    if (gp.secret.Length == 0) gp.secret = Guid.NewGuid().ToString("N").Substring(0, 10);
                    Send("GID|" + gid + "|" + gp.secret, from);
                }
                break;

            case "GID":
                if (CurrentRole == Role.Client && p.Length >= 2 && from.Equals(hostEp))
                {
                    int.TryParse(p[1], out myId);
                    if (p.Length >= 3) mySecret = p[2];
                }
                break;

            case "SHOT":
                if (CurrentRole == Role.Host && p.Length >= 6 &&
                    clientIds.TryGetValue(from.ToString(), out int shooterId))
                {
                    if (!VerifySecret(from, p[5])) { Reject("wrong secret"); break; }
                    int seq = int.Parse(p[2], Inv);
                    if (lastSeq.TryGetValue(shooterId, out int prevSeq) && seq <= prevSeq)
                    { Reject("repeated shot number"); break; }
                    lastSeq[shooterId] = seq;
                    if (!ClaimOk(P(p[3]), int.Parse(p[4], Inv) / 1000f)) break;
                    ApplyDamage(shooterId, int.Parse(p[1], Inv), p.Length >= 7 && p[6] == "1");
                }
                break;

            case "ST":
                if (CurrentRole == Role.Client && p.Length >= 3 && from.Equals(hostEp))
                {
                    lastStateTime = Time.time;

                    int newHp = int.Parse(p[1], Inv);
                    if (newHp < myHp) { flash = 1f; if (GotHit != null) GotHit(); }
                    myHp = newHp;
                    myKills = int.Parse(p[2], Inv);

                    var seen = new HashSet<int>();
                    for (int i = 3; i < p.Length; i++)
                    {
                        string[] e = p[i].Split(',');
                        if (e.Length < 5) continue;
                        int id = int.Parse(e[0], Inv);
                        seen.Add(id);
                        Peer peer = GetPeer(id);
                        peer.pos = new Vector3(P(e[1]), P(e[2]), P(e[3]));
                        peer.yaw = P(e[4]);
                        peer.hasPos = true;
                        peer.tracking = e.Length < 6 || e[5] == "1";
                        peer.lastSeen = Time.time;
                    }
                    var gone = new List<int>();
                    foreach (var kv in peers) if (!seen.Contains(kv.Key)) gone.Add(kv.Key);
                    foreach (int id in gone) RemovePeer(id);
                }
                break;

            default:
                if (ExtraMessage != null) ExtraMessage(p, from);
                break;
        }
    }

    float P(string s) { return float.Parse(s, Inv); }

    // ---------- rules (host only) ----------

    void ApplyDamage(int shooterId, int targetId, bool head = false)
    {
        if (!combatEnabled || targetId == shooterId) return;
        float now = Time.time;

        if (GetHp(shooterId) <= 0) { Reject("shooter is down"); return; }
        if (GetHp(targetId) <= 0) return;                                  // already down
        if (targetId != 0 && !IsOnline(targetId)) { Reject("target is offline"); return; }
        if (protectUntil.TryGetValue(targetId, out float until) && now < until) return;   // just respawned
        if (DamageAllowed != null && !DamageAllowed(shooterId, targetId)) { Reject("same team"); return; }

        if (lastShot.TryGetValue(shooterId, out float last) && now - last < shotCooldown) { Reject("too fast"); return; }

        // Too many accepted hits in a short time.
        if (!hitTimes.TryGetValue(shooterId, out Queue<float> q)) hitTimes[shooterId] = q = new Queue<float>();
        while (q.Count > 0 && now - q.Peek() > 5f) q.Dequeue();
        if (q.Count >= maxHitsPer5s) { Reject("too many hits"); return; }

        Peer targetPeer = null;
        if (targetId != 0 && !peers.TryGetValue(targetId, out targetPeer)) return;

        lastShot[shooterId] = now;
        q.Enqueue(now);

        int dmg = head ? Mathf.RoundToInt(damage * headshotMultiplier) : damage;
        bool killed = false;
        if (targetId == 0)
        {
            myHp -= dmg;
            flash = 1f;
            if (GotHit != null) GotHit();
            if (myHp <= 0) { killed = true; myHp = 0; }
        }
        else
        {
            targetPeer.hp -= dmg;
            if (targetPeer.hp <= 0) { killed = true; targetPeer.hp = 0; }
        }

        if (shooterId == 0 && HitLanded != null) HitLanded();

        if (killed)
        {
            deaths[targetId] = GetDeaths(targetId) + 1;
            if (shooterId == 0) myKills++;
            else if (peers.TryGetValue(shooterId, out Peer shooter)) shooter.kills++;

            if (!eliminationMode)
            {
                if (respawnDelay > 0f) respawnAt[targetId] = now + respawnDelay;   // comes back later
                else SetHp(targetId, maxHp);                                         // instant (old behaviour)
            }
            if (PlayerEliminated != null) PlayerEliminated(shooterId, targetId);
        }
    }

    void SetHp(int id, int value)
    {
        if (id == 0) myHp = value;
        else if (peers.TryGetValue(id, out Peer p)) p.hp = value;
    }

    // Host: bring downed players back when their wait is over.
    void RespawnTick()
    {
        if (respawnAt.Count == 0) return;
        List<int> ready = null;
        foreach (var kv in respawnAt)
            if (Time.time >= kv.Value) { if (ready == null) ready = new List<int>(); ready.Add(kv.Key); }
        if (ready == null) return;
        foreach (int id in ready)
        {
            respawnAt.Remove(id);
            SetHp(id, maxHp);
            protectUntil[id] = Time.time + spawnProtectSeconds;
        }
    }

    // Adds a phone to the host's player list (first message from it).
    int RegisterClient(IPEndPoint from, string token = "")
    {
        string key = from.ToString();
        if (clientIds.TryGetValue(key, out int id)) return id;

        // A phone coming back after a dropped connection (new address or port):
        // same token = same player, with the same HP and kills.
        if (token.Length > 0 && tokenToId.TryGetValue(token, out id) && peers.ContainsKey(id))
        {
            string oldKey = null;
            foreach (var kv in clientIds) if (kv.Value == id) oldKey = kv.Key;
            if (oldKey != null) clientIds.Remove(oldKey);
            clientIds[key] = id;
            clientEps[id] = from;
            peers[id].lastSeen = Time.time;
            Debug.Log("LaserTag: player " + id + " is back");
            return id;
        }

        if (!acceptNewPlayers || clientIds.Count >= 9) return -1;   // room closed or full (host + 9 = 10)
        id = nextId++;
        clientIds[key] = id;
        clientEps[id] = from;
        if (token.Length > 0) { tokenToId[token] = id; GetPeer(id).token = token; }
        return id;
    }

    // Names travel inside "|" , ";" separated messages, so keep them plain.
    public static string Clean(string s)
    {
        if (string.IsNullOrEmpty(s)) return "Player";
        var sb = new StringBuilder();
        foreach (char c in s)
            if (char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_') sb.Append(c);
        string r = sb.ToString().Trim();
        if (r.Length > 12) r = r.Substring(0, 12);
        return r.Length == 0 ? "Player" : r;
    }

    // ---------- players ----------

    Peer GetPeer(int id)
    {
        if (peers.TryGetValue(id, out Peer peer)) return peer;

        peer = new Peer { id = id, lastSeen = Time.time, hp = maxHp };
        if (avatarPrefab != null)
        {
            peer.avatar = Instantiate(avatarPrefab);
            peer.avatar.name = "Player " + id;
            peer.avatar.SetActive(false);
            peer.avatar.AddComponent<PlayerAvatar>().id = id;
            Color c = Colors[id % Colors.Length];
            foreach (var r in peer.avatar.GetComponentsInChildren<Renderer>())
            {
                r.material.color = c;
                if (r.material.HasProperty("_BaseColor")) r.material.SetColor("_BaseColor", c);
            }
        }
        peers[id] = peer;
        return peer;
    }

    void RemovePeer(int id)
    {
        if (!peers.TryGetValue(id, out Peer peer)) return;
        if (peer.avatar != null) Destroy(peer.avatar);
        peers.Remove(id);
    }

    void RemoveStalePeers()
    {
        if (CurrentRole == Role.Host)
        {
            var stale = new List<int>();
            foreach (var kv in peers)
                if (Time.time - kv.Value.lastSeen > (keepDisconnectedPlayers ? reconnectGraceSeconds : peerTimeout)) stale.Add(kv.Key);
            foreach (int id in stale)
            {
                RemovePeer(id);
                clientEps.Remove(id);
                string key = null;
                foreach (var kv in clientIds) if (kv.Value == id) key = kv.Key;
                if (key != null) clientIds.Remove(key);
                string tk = null;
                foreach (var kv in tokenToId) if (kv.Value == id) tk = kv.Key;
                if (tk != null) tokenToId.Remove(tk);
            }
        }
        else if (CurrentRole == Role.Client && hostEp != null &&
                 Time.time - lastStateTime > peerTimeout)
        {
            // Host went quiet: forget it and search again.
            hostEp = null;
            searchStart = Time.time;
            foreach (int id in new List<int>(peers.Keys)) RemovePeer(id);
        }
    }

    void UpdateAvatars()
    {
        foreach (var kv in peers)
        {
            Peer peer = kv.Value;
            if (peer.avatar == null) continue;

            bool show = showAvatars && calibrated && peer.tracking && peer.hasPos;
            peer.avatar.SetActive(show);
            if (!show) continue;

            Vector3 target = FromShared(peer.pos) + Vector3.up * avatarYOffset;
            Transform t = peer.avatar.transform;
            if (!peer.placed) { t.position = target; peer.placed = true; }
            else t.position = Vector3.Lerp(t.position, target, 10f * Time.deltaTime);
            t.rotation = Quaternion.Euler(0f, peer.yaw + originYaw, 0f);
        }
    }

    // ---------- shared coordinates ----------

    void GetMyShared(out Vector3 pos, out float yaw)
    {
        Transform c = arCamera.transform;
        pos = Quaternion.Euler(0f, -originYaw, 0f) * (c.position - originPos);
        yaw = Heading(c) - originYaw;
    }

    Vector3 FromShared(Vector3 s)
    {
        return originPos + Quaternion.Euler(0f, originYaw, 0f) * s;
    }

    // ---------- sockets ----------

    void Send(string text, IPEndPoint to)
    {
        byte[] b = Encoding.UTF8.GetBytes(text);
        SendRaw(b, to);
    }

    void SendRaw(byte[] b, IPEndPoint to)
    {
        try { udp.Send(b, b.Length, to); }
        catch (Exception e) { Debug.LogWarning("LaserTag send: " + e.Message); }
    }

    void Disconnect()
    {
        if (udp != null) { udp.Close(); udp = null; }
        foreach (int id in new List<int>(peers.Keys)) RemovePeer(id);
        peers.Clear();
        clientIds.Clear();
        clientEps.Clear();
        lastShot.Clear();
        tokenToId.Clear(); lastSeq.Clear(); respawnAt.Clear(); protectUntil.Clear(); deaths.Clear(); hitTimes.Clear();
        mySecret = ""; shotSeq = 0;
        readySeq = 0; lastReadySeq = 0; readyResendUntil = 0f; calibrated = false;
        hostEp = null;
        nextId = 1;
        myHp = maxHp;
        myKills = 0;
        myId = -1;
        CurrentRole = Role.None;
    }

    void OnDestroy() { Disconnect(); }
    void OnApplicationQuit() { Disconnect(); }

    // ---------- status text ----------

    string BuildStatus()
    {
        string cal = calibrated ? "calibrated" : "NOT calibrated: tap CALIBRATE";
        string s;
        string warn = (CurrentRole != Role.None && !IsTracking)
            ? "TRACKING LOST: move slowly and show the room\n" : "";
        switch (CurrentRole)
        {
            case Role.Host:
                s = "HOST | players joined: " + peers.Count + " | " + cal +
                    "\nHP " + myHp + "   Kills " + myKills;
                break;
            case Role.Client:
                if (hostEp == null)
                {
                    s = "Searching for host...";
                    if (Time.time - searchStart > 10f)
                        s += "\nNot found. Same Wi-Fi or hotspot? Host tapped HOST?";
                }
                else
                {
                    s = "CONNECTED to " + hostEp.Address + " | others: " + peers.Count + " | " + cal +
                        "\nHP " + myHp + "   Kills " + myKills;
                }
                break;
            default:
                s = "Tap HOST on one phone, JOIN on the other";
                break;
        }
        if (extraStatus.Length > 0) s += "\n" + extraStatus;
        if (showDebug && calibrated && CurrentRole != Role.None)
        {
            GetMyShared(out Vector3 me, out float myYaw);
            s += "\nme " + F(me.x) + "," + F(me.z) + " (" + F(myYaw) + ")";
            foreach (var kv in peers)
                s += " | P" + kv.Key + " " + F(kv.Value.pos.x) + "," + F(kv.Value.pos.z) +
                     " (" + F(kv.Value.yaw) + ")" + (kv.Value.tracking ? "" : " LOST");
        }
        if (error.Length > 0) s += "\n" + error;
        return warn + s;
    }
}
