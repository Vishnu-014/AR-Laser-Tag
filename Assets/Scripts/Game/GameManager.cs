using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using UnityEngine;

// Game flow on top of NetManager. The HOST phone is the referee:
//   MENU -> LOBBY (room code, player list, clothes scans)
//        -> COUNTDOWN (5 s) -> PLAYING (timer, elimination) -> OVER (scoreboard)
//
// Messages (extra to NetManager's, all plain text over the same UDP socket):
//   SIG|l1|a1|b1|l2|a2|b2|secret client -> host : my shirt and trousers colour numbers
//   GS|phase|timeLeft|winner|roster|mode|teams|winnerTeam   host -> everyone, 4 times a second
//      roster entry: id,name,hp,kills,hasSig,alike,l1,a1,b1,l2,a2,b2,online,team,deaths
//
// Rules: 200 HP, 20 damage (40 for a headshot), 10 body hits = out. Last player alive wins. If the
// timer runs out the player with the most HP wins (kills break a tie).
public sealed class GameManager : MonoBehaviour
{
    public enum Phase { Menu = 0, Lobby = 1, Countdown = 2, Playing = 3, Over = 4 }
    public enum Mode { Elimination = 0, Respawn = 1 }

    public sealed class PlayerInfo
    {
        public int id;
        public string name = "";
        public int hp = 200;
        public int kills;
        public bool hasSig;
        public bool alike;                 // looks too much like another player
        public bool online = true;         // false while the phone has dropped off
        public int team;                   // 0 = no teams, 1 = RED, 2 = BLUE
        public int deaths;
        public float[] sig = new float[6]; // shirt Lab, trousers Lab
        public bool Alive { get { return hp > 0; } }
    }

    [Header("References")]
    public NetManager net;

    [Header("Rules")]
    public float countdownSeconds = 5f;
    public float roundSeconds = 300f;
    public int maxPlayers = 10;
    public float respawnSeconds = 5f;
    [Tooltip("Two players whose clothes are closer than this (sum of shirt + trousers distance) are flagged as look-alikes.")]
    public float alikeDistance = 30f;

    public Phase CurrentPhase { get; private set; } = Phase.Menu;
    public float TimeLeft { get; private set; }
    public int WinnerId { get; private set; } = -1;
    public int WinnerTeam { get; private set; }
    public Mode CurrentMode { get; private set; } = Mode.Elimination;
    public bool TeamsEnabled { get; private set; }
    public static string TeamName(int team) { return team == 1 ? "RED" : team == 2 ? "BLUE" : ""; }
    public string Message { get; private set; } = "";
    public bool HasMySignature { get; private set; }
    // The clothes scan is kept in memory for as long as the app is open, so it does not have to be
    // repeated for every match. Never written to disk. Gone when the app is closed.
    public bool HasSavedClothes { get; private set; }
    public float[] MySignature { get { return mySig; } }
    public List<PlayerInfo> Roster { get { return roster; } }
    public bool IsHost { get { return net != null && net.CurrentRole == NetManager.Role.Host; } }

    // Host: the START POINT screen is open (clients open it too, so everyone follows the steps).
    public bool ReadyPrepare { get; private set; }
    public void SetReadyPrepare(bool on)
    {
        if (!IsHost) return;
        if (CurrentPhase != Phase.Lobby && CurrentPhase != Phase.Playing) return;
        ReadyPrepare = on;
        Broadcast();
    }

    public event Action<Phase> PhaseChanged;

    readonly List<PlayerInfo> roster = new List<PlayerInfo>();
    readonly Dictionary<int, float[]> hostSigs = new Dictionary<int, float[]>();   // host side
    readonly float[] mySig = new float[6];
    readonly float[] savedSig = new float[6];      // in memory only, until the app closes
    readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    readonly Dictionary<int, int> frozenTeams = new Dictionary<int, int>();   // host: teams are fixed once the game starts
    float broadcastTimer, sigResendTimer, lastGsTime, searchingSince;

    void Awake()
    {
        if (net == null) net = FindAnyObjectByType<NetManager>();
    }

    void OnEnable()
    {
        if (net == null) net = FindAnyObjectByType<NetManager>();
        if (net != null)
        {
            net.ExtraMessage += OnMessage;
            net.PlayerEliminated += OnEliminated;
            net.DamageAllowed = DamageAllowed;
            net.showAvatars = false;     // real people are shot, not capsule stand-ins
        }
    }

    void OnDisable()
    {
        if (net != null)
        {
            net.ExtraMessage -= OnMessage;
            net.PlayerEliminated -= OnEliminated;
            if (net.DamageAllowed == (System.Func<int, int, bool>)DamageAllowed) net.DamageAllowed = null;
        }
    }

    // ---------- buttons ----------

    public void HostGame(string playerName, string code)
    {
        net.playerName = NetManager.Clean(playerName);
        net.roomCode = code;
        CurrentMode = Mode.Elimination;
        TeamsEnabled = false;
        frozenTeams.Clear();
        ApplyModeToNet();
        net.combatEnabled = false;
        net.acceptNewPlayers = true;
        net.ResetPlayers();
        net.StartHost();
        ClearSignatures();
        ReapplySavedClothes();
        Message = "";
        SetPhase(net.CurrentRole == NetManager.Role.Host ? Phase.Lobby : Phase.Menu);
        if (CurrentPhase == Phase.Menu) Message = "Could not start the room. Is Wi-Fi or the hotspot on?";
        RebuildHostRoster();
    }

    public void JoinGame(string playerName, string code)
    {
        net.playerName = NetManager.Clean(playerName);
        net.roomCode = code;
        net.StartJoin();
        lastGsTime = Time.time;
        searchingSince = 0f;
        ClearSignatures();
        ReapplySavedClothes();
        roster.Clear();
        Message = "";
        SetPhase(net.CurrentRole == NetManager.Role.Client ? Phase.Lobby : Phase.Menu);
    }

    public void Leave()
    {
        net.Leave();
        net.combatEnabled = true;       // plain phone-to-phone testing keeps working
        net.eliminationMode = false;
        net.respawnDelay = 0f;
        net.keepDisconnectedPlayers = false;
        frozenTeams.Clear();
        WinnerTeam = 0;
        net.acceptNewPlayers = true;
        ClearSignatures();
        roster.Clear();
        WinnerId = -1;
        SetPhase(Phase.Menu);
    }

    public bool CanStart(out string why)
    {
        why = "";
        if (!IsHost || CurrentPhase != Phase.Lobby) { why = "Only the host can start"; return false; }
        RebuildHostRoster();
        if (roster.Count < 2) { why = "Waiting for at least 1 more player"; return false; }
        if (roster.Count > maxPlayers) { why = "Too many players"; return false; }
        if (roster.Count >= 3)
        {
            foreach (PlayerInfo p in roster)
                if (!p.hasSig) { why = p.name + " must scan clothes first"; return false; }
        }
        return true;
    }

    public void StartGame()
    {
        if (!CanStart(out string _)) return;
        ReadyPrepare = false;
        net.ResetPlayers();
        net.acceptNewPlayers = false;
        net.combatEnabled = false;
        ApplyModeToNet();
        FreezeTeams();
        TimeLeft = countdownSeconds;
        WinnerId = -1;
        WinnerTeam = 0;
        SetPhase(Phase.Countdown);
        Broadcast();
    }

    // Host: back to the lobby for another round.
    public void PlayAgain()
    {
        if (!IsHost) return;
        net.ResetPlayers();
        net.acceptNewPlayers = true;
        net.combatEnabled = false;
        frozenTeams.Clear();
        WinnerId = -1;
        WinnerTeam = 0;
        SetPhase(Phase.Lobby);
        Broadcast();
    }

    // Host, lobby only.
    public void CycleMode()
    {
        if (!IsHost || CurrentPhase != Phase.Lobby) return;
        CurrentMode = CurrentMode == Mode.Elimination ? Mode.Respawn : Mode.Elimination;
        ApplyModeToNet();
        Broadcast();
    }

    public void ToggleTeams()
    {
        if (!IsHost || CurrentPhase != Phase.Lobby) return;
        TeamsEnabled = !TeamsEnabled;
        RebuildHostRoster();
        Broadcast();
    }

    void ApplyModeToNet()
    {
        net.eliminationMode = CurrentMode == Mode.Elimination;
        net.respawnDelay = CurrentMode == Mode.Respawn ? respawnSeconds : 0f;
    }

    // Teams alternate RED, BLUE by player number. Fixed when the game starts.
    int TeamFor(int id, int index)
    {
        if (!TeamsEnabled) return 0;
        int t;
        if (frozenTeams.TryGetValue(id, out t)) return t;
        return index % 2 == 0 ? 1 : 2;
    }

    void FreezeTeams()
    {
        frozenTeams.Clear();
        RebuildHostRoster();
        foreach (PlayerInfo p in roster) if (p.team != 0) frozenTeams[p.id] = p.team;
    }

    // Used by the host: friends cannot hurt each other when teams are on.
    bool DamageAllowed(int shooterId, int targetId)
    {
        if (ReadyPrepare && CurrentPhase == Phase.Playing) return false;   // regrouping: nobody can be hit
        if (!TeamsEnabled) return true;
        PlayerInfo a = GetPlayer(shooterId), b = GetPlayer(targetId);
        if (a == null || b == null) return true;
        return a.team == 0 || a.team != b.team;
    }

    // Called by ClothesScanner when the player has captured shirt and trousers.
    public void SetMySignature(float[] sig)
    {
        Array.Copy(sig, mySig, 6);
        Array.Copy(sig, savedSig, 6);
        HasSavedClothes = true;
        HasMySignature = true;
        if (IsHost) hostSigs[0] = (float[])sig.Clone();
        else SendSignature();
    }

    public PlayerInfo GetPlayer(int id)
    {
        foreach (PlayerInfo p in roster) if (p.id == id) return p;
        return null;
    }

    public PlayerInfo Me { get { return GetPlayer(net != null ? net.MyId : -1); } }

    public bool IsMeAlive
    {
        get
        {
            PlayerInfo me = Me;
            return me != null ? me.Alive : net != null && net.MyHp > 0;
        }
    }

    public int AliveCount
    {
        get { int n = 0; foreach (PlayerInfo p in roster) if (p.Alive) n++; return n; }
    }

    // ---------- loop ----------

    void Update()
    {
        if (net == null || CurrentPhase == Phase.Menu) return;

        if (net.CurrentRole == NetManager.Role.None)
        {
            // The socket closed under us.
            SetPhase(Phase.Menu);
            return;
        }

        if (IsHost) HostTick();
        else ClientTick();
    }

    void HostTick()
    {
        switch (CurrentPhase)
        {
            case Phase.Countdown:
                TimeLeft -= Time.deltaTime;
                if (TimeLeft <= 0f)
                {
                    TimeLeft = roundSeconds;
                    net.combatEnabled = true;
                    SetPhase(Phase.Playing);
                }
                break;
            case Phase.Playing:
                if (!ReadyPrepare) TimeLeft -= Time.deltaTime;    // paused while everyone regroups
                RebuildHostRoster();
                if (TimeLeft <= 0f) EndOnTimer();
                else if (CurrentMode == Mode.Elimination && roster.Count >= 2) CheckElimination();
                break;
        }

        broadcastTimer += Time.deltaTime;
        if (broadcastTimer >= 0.25f)
        {
            broadcastTimer = 0f;
            RebuildHostRoster();
            Broadcast();
        }
    }

    void ClientTick()
    {
        if (!net.Connected || IsConnectionStale)
        {
            if (searchingSince == 0f) searchingSince = Time.time;
            bool inGame = CurrentPhase == Phase.Countdown || CurrentPhase == Phase.Playing;
            Message = inGame && Time.time - searchingSince > 20f
                ? "Could not rejoin. The host may have removed you. Tap EXIT."
                : "Connection lost. Reconnecting to room " + net.roomCode + "...";
            return;
        }
        searchingSince = 0f;
        Message = "";

        sigResendTimer += Time.deltaTime;
        if (sigResendTimer >= 1f && HasMySignature && CurrentPhase == Phase.Lobby)
        {
            sigResendTimer = 0f;
            SendSignature();
        }

        // Local count-down between host messages so the numbers move smoothly.
        if (CurrentPhase == Phase.Countdown || (CurrentPhase == Phase.Playing && !ReadyPrepare))
            TimeLeft = Mathf.Max(0f, TimeLeft - Time.deltaTime);
    }

    void OnEliminated(int shooterId, int victimId)
    {
        // Winner check happens in HostTick; this just makes the roster fresh.
        if (IsHost) RebuildHostRoster();
    }

    void EndRound(int winnerId, int winnerTeam)
    {
        WinnerId = winnerId;
        WinnerTeam = winnerTeam;
        ReadyPrepare = false;
        net.combatEnabled = false;
        RebuildHostRoster();
        ClearSignatures();             // everyone's numbers are cleared for the next round ...
        ReapplySavedClothes();         // ... and my own saved scan is put back, so no new scan is needed
        RebuildHostRoster();
        SetPhase(Phase.Over);
        Broadcast();
    }

    // Elimination: round ends when one player (or one team) is left standing.
    void CheckElimination()
    {
        if (TeamsEnabled)
        {
            int aliveTeam = 0, teamsAlive = 0;
            for (int t = 1; t <= 2; t++)
                foreach (PlayerInfo p in roster) if (p.team == t && p.Alive) { teamsAlive++; aliveTeam = t; break; }
            if (teamsAlive <= 1) EndRound(-1, aliveTeam);
        }
        else if (AliveCount <= 1) EndRound(LastAlive(), 0);
    }

    // Timer ran out. Elimination: most HP. Respawn: most kills (fewer deaths breaks a tie).
    void EndOnTimer()
    {
        if (TeamsEnabled)
        {
            int[] score = new int[3];
            foreach (PlayerInfo p in roster)
                score[p.team] += CurrentMode == Mode.Respawn ? p.kills * 1000 - p.deaths : Mathf.Max(0, p.hp) * 10 + p.kills;
            EndRound(-1, score[1] == score[2] ? 0 : (score[1] > score[2] ? 1 : 2));
            return;
        }
        PlayerInfo best = null;
        foreach (PlayerInfo p in roster)
        {
            if (best == null) { best = p; continue; }
            bool better = CurrentMode == Mode.Respawn
                ? (p.kills > best.kills || (p.kills == best.kills && p.deaths < best.deaths))
                : (p.hp > best.hp || (p.hp == best.hp && p.kills > best.kills));
            if (better) best = p;
        }
        EndRound(best != null ? best.id : -1, 0);
    }

    int LastAlive()
    {
        foreach (PlayerInfo p in roster) if (p.Alive) return p.id;
        return -1;
    }

    // ---------- roster (host builds it, clients receive it) ----------

    void RebuildHostRoster()
    {
        if (!IsHost) return;

        var ids = new List<int> { 0 };
        ids.AddRange(net.ClientIds());
        ids.Sort();

        // keep PlayerInfo objects stable where possible
        var old = new Dictionary<int, PlayerInfo>();
        foreach (PlayerInfo p in roster) old[p.id] = p;
        roster.Clear();
        foreach (int id in ids)
        {
            PlayerInfo pi;
            if (!old.TryGetValue(id, out pi)) pi = new PlayerInfo { id = id };
            pi.name = net.GetName(id);
            pi.hp = net.GetHp(id);
            pi.kills = net.GetKills(id);
            pi.deaths = net.GetDeaths(id);
            pi.online = net.IsOnline(id);
            pi.team = TeamFor(id, ids.IndexOf(id));
            float[] s;
            pi.hasSig = hostSigs.TryGetValue(id, out s);
            if (pi.hasSig) Array.Copy(s, pi.sig, 6);
            pi.alike = false;
            roster.Add(pi);
        }
        for (int i = 0; i < roster.Count; i++)
            for (int j = i + 1; j < roster.Count; j++)
                if (roster[i].hasSig && roster[j].hasSig &&
                    ColourMath.SigDistance(roster[i].sig, roster[j].sig) < alikeDistance)
                    roster[i].alike = roster[j].alike = true;
    }

    void Broadcast()
    {
        var sb = new StringBuilder("GS|");
        sb.Append((int)CurrentPhase).Append('|')
          .Append(TimeLeft.ToString("F1", Inv)).Append('|')
          .Append(WinnerId).Append('|');
        for (int i = 0; i < roster.Count; i++)
        {
            PlayerInfo p = roster[i];
            if (i > 0) sb.Append(';');
            sb.Append(p.id).Append(',').Append(p.name).Append(',').Append(p.hp).Append(',')
              .Append(p.kills).Append(',').Append(p.hasSig ? 1 : 0).Append(',').Append(p.alike ? 1 : 0);
            for (int k = 0; k < 6; k++) sb.Append(',').Append(p.sig[k].ToString("F1", Inv));
            sb.Append(',').Append(p.online ? 1 : 0).Append(',').Append(p.team).Append(',').Append(p.deaths);
        }
        sb.Append('|').Append((int)CurrentMode).Append('|').Append(TeamsEnabled ? 1 : 0).Append('|').Append(WinnerTeam)
          .Append('|').Append(ReadyPrepare && (CurrentPhase == Phase.Lobby || CurrentPhase == Phase.Playing) ? 1 : 0);
        net.BroadcastToClients(sb.ToString());
    }

    void SendSignature()
    {
        if (net.HostEndpoint == null) return;
        var sb = new StringBuilder("SIG");
        for (int k = 0; k < 6; k++) sb.Append('|').Append(mySig[k].ToString("F1", Inv));
        sb.Append('|').Append(net.MySecret);
        net.SendMessage(sb.ToString(), net.HostEndpoint);
    }

    void OnMessage(string[] p, IPEndPoint from)
    {
        try
        {
            if (p[0] == "SIG" && IsHost && p.Length >= 8 && CurrentPhase == Phase.Lobby)
            {
                int id = net.IdOf(from);
                if (id < 0 || !net.VerifySecret(from, p[7])) return;
                var s = new float[6];
                for (int k = 0; k < 6; k++) s[k] = float.Parse(p[1 + k], Inv);
                hostSigs[id] = s;
            }
            else if (p[0] == "GS" && !IsHost && p.Length >= 5 && from.Equals(net.HostEndpoint))
            {
                ApplyState(p);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("LaserTag game message: " + e.Message);
        }
    }

    void ApplyState(string[] p)
    {
        Phase newPhase = (Phase)int.Parse(p[1], Inv);
        float timeLeft = float.Parse(p[2], Inv);
        WinnerId = int.Parse(p[3], Inv);
        if (p.Length >= 8)
        {
            CurrentMode = (Mode)int.Parse(p[5], Inv);
            TeamsEnabled = p[6] == "1";
            WinnerTeam = int.Parse(p[7], Inv);
        }
        ReadyPrepare = p.Length >= 9 && p[8] == "1";
        lastGsTime = Time.time;

        roster.Clear();
        if (p[4].Length > 0)
        {
            foreach (string entry in p[4].Split(';'))
            {
                string[] f = entry.Split(',');
                if (f.Length < 12) continue;
                var pi = new PlayerInfo
                {
                    id = int.Parse(f[0], Inv),
                    name = f[1],
                    hp = int.Parse(f[2], Inv),
                    kills = int.Parse(f[3], Inv),
                    hasSig = f[4] == "1",
                    alike = f[5] == "1"
                };
                if (f.Length >= 15)
                {
                    pi.online = f[12] == "1";
                    pi.team = int.Parse(f[13], Inv);
                    pi.deaths = int.Parse(f[14], Inv);
                }
                for (int k = 0; k < 6; k++) pi.sig[k] = float.Parse(f[6 + k], Inv);
                roster.Add(pi);
            }
        }

        // Round over: the active numbers are reset.
        // (a client puts its saved scan straight back, so it is sent again in the next lobby)
        if ((newPhase == Phase.Over && CurrentPhase != Phase.Over) || (newPhase == Phase.Lobby && CurrentPhase != Phase.Lobby))
        {
            HasMySignature = false; Array.Clear(mySig, 0, 6);
            ReapplySavedClothes();
        }

        // Time only jumps when it is clearly different, to avoid flicker.
        if (Mathf.Abs(timeLeft - TimeLeft) > 0.6f || newPhase != CurrentPhase) TimeLeft = timeLeft;
        if (newPhase != CurrentPhase) SetPhase(newPhase);
    }

    // Puts the scan from earlier in this app session back in use (host: into the host list; client: it is
    // sent to the host by the normal once-a-second resend while in the lobby). Does nothing before the first scan.
    void ReapplySavedClothes()
    {
        if (!HasSavedClothes) return;
        Array.Copy(savedSig, mySig, 6);
        HasMySignature = true;
        if (IsHost) hostSigs[0] = (float[])savedSig.Clone();
    }

    void ClearSignatures()
    {
        hostSigs.Clear();
        Array.Clear(mySig, 0, 6);
        HasMySignature = false;
    }

    void SetPhase(Phase p)
    {
        if (CurrentPhase == p) return;
        CurrentPhase = p;
        if (net != null) net.keepDisconnectedPlayers = p == Phase.Countdown || p == Phase.Playing;
        if (PhaseChanged != null) PhaseChanged(p);
    }

    public bool IsConnectionStale
    {
        get { return !IsHost && CurrentPhase != Phase.Menu && Time.time - lastGsTime > 4f; }
    }
}
