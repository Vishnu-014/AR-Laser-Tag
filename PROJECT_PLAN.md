# AR Laser Tag — Shared Project Plan & Agent Handoff

> **This file is the single source of truth for requirements, architecture, milestone progress, task ownership, decisions, and verification.**
> Every AI agent and human contributor must read this file before making changes and update it when work changes status.
>
> Repository: https://github.com/Vishnu-014/AR-Laser-Tag  
> Integration branch: `feature/ar-laser-tag-foundation`  
> Production branch: `main` (do not commit or merge directly without owner approval)

---

## 1. Project goal

Build an Android-first, indoor, multiplayer augmented-reality laser-tag game using Unity and AR Foundation. Players use their phones as AR viewers/controllers. The game detects visible people, identifies registered players using unique physical markers, estimates their positions relative to a shared physical reference, and processes simulated laser-tag hits through an authoritative game session.

The first deliverable is **reliable on-device camera frame acquisition and person detection**, not a complete multiplayer game.

### Product requirements

- Android is the first supported platform.
- Use the existing Unity project and scene; do not recreate the project.
- Indoor coordinate sharing must use a common visual reference / shared AR reference. Per-device AR world coordinates must never be compared as if they were already aligned.
- Each player has a unique visual marker. Marker identity must be associated with the corresponding detected person/body.
- Person detection and body/instance segmentation are the first gameplay computer-vision priorities.
- Run inference locally on the Android device for the initial implementation; do not require cloud inference for normal gameplay.
- A hit must not be registered when target identity or detection confidence is insufficient.
- Use software-only simulated laser effects. No physical laser hardware is required.
- The game must support a target of up to 10 players, subject to device/network performance validation.
- Game rules, player health, team rules, hit validation and score must ultimately be authoritative at the host/session authority, not trusted from arbitrary clients.
- Handle camera permission denial, unsupported AR devices, AR tracking loss, marker loss, network disconnects and app pause/resume gracefully.
- Respect privacy: no face recognition is required or planned.

### Initial game-rule defaults (configurable; not final product decisions)

- 100 health points per player.
- 20 damage per accepted hit.
- Five hits to eliminate.
- Friendly fire disabled.
- Initial detection inference target: 5 FPS on a mid-range Android device, then benchmark 10–15 FPS.
- Initial playable test: two devices; scale to four, six and then ten devices.

---

## 2. Repository baseline (inspected)

### Existing project configuration

| Item | Existing value |
|---|---|
| Unity editor | 6000.7.1f1 |
| AR Foundation | 6.7.1 |
| ARCore XR Plugin | 6.7.1 |
| Input System | 6.7.0 |
| Render pipeline | URP 17.7.0 |
| Main scene | `Assets/Scenes/Main.unity` |

Keep these versions initially. Do not upgrade Unity or AR packages as part of an unrelated task.

### Existing scene objects

The current `Main.unity` includes an EventSystem, Main Camera with AR camera components, AR Session, XR Origin, Canvas, Crosshair, StatusText, CalibrateButton, FireButton, JoinButton, HostButton, and a Game object with existing gameplay components.

### Existing scripts

| File | Existing behavior | Planned treatment |
|---|---|---|
| `Assets/Scripts/NetManager.cs` | UDP host/join, manual local-origin calibration, peer avatars | Preserve initially; later harden and replace calibration with shared-reference coordinates |
| `Assets/Scripts/Shooter.cs` | Centre-screen physics raycast against Unity Target colliders | Preserve for virtual-target prototype; later route real-player hits through validated detection results |
| `Assets/Scripts/Target.cs` | Basic health for virtual target | Preserve as a test target; later generalize game health state |
| `Assets/Scripts/TargetSpawner.cs` | Spawns virtual targets after AR tracking starts | Preserve for AR smoke tests; disable in real-player mode |

**Known limitations:** current UDP messages are unauthenticated; manual calibration does not guarantee robust shared AR coordinates; current raycasts cannot hit a real person without a corresponding virtual representation; virtual target health is not a multiplayer-authoritative player health system.

---

## 3. Architecture and data flow

Keep these responsibilities separate. A detected human is not automatically a registered player, and a player marker is not itself a body detection.

1. **AR/camera input:** AR Foundation / ARCore provides camera frames and local camera pose.
2. **Preprocessing:** convert camera image data to the model's required pixel format, rotation and dimensions.
3. **Person detection:** model returns person boxes, confidence, class and frame metadata.
4. **Segmentation:** produce per-person masks, preferably using an instance-segmentation model if its Android performance is acceptable.
5. **Temporal tracking:** associate detections across frames; do not use an unstable per-frame list index as a player ID.
6. **Marker identity:** detect unique player markers and associate each marker to the correct body detection. Preserve an explicit Unknown identity state.
7. **Shared localization:** estimate camera/player pose in a common marker/reference coordinate system; monitor drift and tracking confidence.
8. **Combat:** map crosshair/aim to current detection and mask, resolve player identity, check confidence/rules, then emit a hit request.
9. **Session authority:** validate session membership, teams, cooldowns, hit freshness and health; publish accepted game state.
10. **UI/feedback:** display camera/AR state, detection overlays, identity, health, score and simulated effects.

### Suggested data contracts

- `CameraFrameInfo`: frame number, width, height, capture time, image rotation/format when available.
- `PersonDetection`: frame number, normalized bounding box, class, confidence.
- `PersonMask`: frame number, mask dimensions/data, associated detection/track key.
- `PlayerTrack`: stable local track key, latest box/mask, last-seen time, confidence.
- `PlayerIdentity`: registered player ID, marker ID, confidence, last-confirmed time, identity state.
- `SharedPose`: position/rotation relative to the common reference, timestamp and tracking quality.
- `HitRequest`: shooter ID, target ID, frame/timestamp, aim evidence and session sequence.
- `HitResult`: accepted/rejected, reason, authoritative health/score revision.

Use explicit units and coordinate-space names. Prefer normalized image coordinates for image overlays; clearly distinguish image coordinates, camera coordinates, AR local coordinates and shared-reference coordinates.

---

## 4. Package and dependency policy

Already present: AR Foundation 6.7.1, ARCore XR Plugin 6.7.1, Input System 6.7.0 and URP 17.7.0.

Add dependencies only when a task requires them and record exact package/version, source, license and Android compatibility here before merging.

Candidates to evaluate (not yet approved/installed):
- Unity Inference Engine (Sentis successor/package naming depends on Unity release): local ONNX model inference.
- AprilTag or ArUco detector: robust fiducial marker detection and pose.
- Unity Test Framework: EditMode and PlayMode tests, if not already available.
- ARCore Extensions / Cloud Anchors: optional later evaluation, not a Phase 1 dependency.

Do not install multiple competing CV runtimes. Select one detector/inference path after a small Android benchmark. Verify package compatibility with Unity 6000.7.1f1 and AR Foundation 6.7.1 before adding it.

---

## 5. Milestones and acceptance criteria

Status vocabulary:
- `TODO`: not started.
- `IN_PROGRESS`: actively being implemented.
- `IMPLEMENTED`: code/config exists, but required verification is not complete.
- `VERIFIED`: acceptance criteria passed with recorded evidence.
- `BLOCKED`: waiting on a dependency, device, decision or external issue.
- `DEFERRED`: intentionally postponed with a reason.

A milestone is not complete merely because code compiles. Device-specific acceptance criteria require real Android-device evidence.

### M0 — Repository foundation and collaboration

**Goal:** establish a stable shared project plan and multi-agent workflow.

Acceptance:
- [x] Baseline Unity settings, main scene and existing scripts inspected.
- [x] Shared canonical plan and status tracker added.
- [x] Agent handoff instructions added for Claude and Codex/ChatGPT-style agents.
- [ ] Branch protection / PR review policy configured by repository owner (optional but recommended).

### M1 — Camera frame acquisition (CURRENT)

**Goal:** safely acquire camera CPU-image metadata from the existing AR Camera Manager at a configurable rate, without leaking image resources or blocking the Unity main thread.

Tasks:
- [x] M1-001 Add a throttled AR camera frame acquisition component that records frame dimensions/count/time and disposes every acquired CPU image.
- [x] M1-002 Wire the component into the existing Main scene's Main Camera / ARCameraManager; show a separate on-screen diagnostics panel.
- [x] M1-003 User reports continuous frames, camera lifecycle, multiplayer and stability tests pass on Android; detailed device logs not supplied.
- [ ] M1-004 Add error/status handling for missing manager, unavailable CPU image, permission denial and unsupported device.
- [ ] M1-005 Record measured acquisition FPS, CPU cost and memory stability on at least one Android phone.

Acceptance:
- Camera frames can be acquired repeatedly on a supported Android device.
- Every successfully acquired XRCpuImage is disposed exactly once.
- Capture throttling is configurable (initial target 5 FPS).
- No unbounded allocations or growing native image resource usage during a 10-minute test.
- App remains responsive; no synchronous model inference or expensive conversion on the main thread.

### M2 — Person detection

Tasks:
- [x] M2-001 Select Unity Sentis runtime `com.unity.ai.inference` 2.6.1 for Unity 6000.7.
- [x] M2-002 Add throttled asynchronous AR camera image conversion to reusable RGB24 texture; square 640x640 input and RGB normalization path wired.
- [x] M2-003 Add Sentis model lifecycle, GPUCompute-first with CPU fallback, throttled frame scheduling and asynchronous output readback.
- [x] M2-004 Define normalized `PersonDetection` output contract, person class selection, confidence threshold and IoU non-maximum suppression.
- [x] M2-005 Add debug bounding-box overlay and runtime diagnostics.
- [ ] M2-006 Test one person, multiple people, partial occlusion, movement and low light on target Android devices.
- [ ] M2-007 Benchmark latency, FPS, CPU/GPU use and memory on target phones.

Acceptance:
- Correctly detects one and multiple people in test scenes.
- Boxes align with the camera image in portrait and landscape orientations.
- Confidence and inference timing are visible in debug UI.
- No crash or memory growth during a 10-minute test.
- Record model name/version, input size, measured FPS and known limitations.

### M3 — Body / instance segmentation

Tasks:
- [ ] M3-001 Select segmentation model; prefer one instance-segmentation model if practical. DEFERRED 2026-12-20: no permissively licensed (Apache/MIT/BSD) instance-segmentation ONNX with a known Sentis-compatible output layout could be verified here (the common YOLOv8/YOLO11-seg models are AGPL-3.0), and CPU detection already runs at ~2.3 FPS, so a second model would slow it further. Owner decision needed on model + licence.
- [~] M3-002 Implement mask output and association to each detection. PARTIAL (IMPLEMENTED, NOT RUN): `BodyShape` (in `PersonTracker.cs`) is a FIXED head/torso/legs outline inside each person box, not a measured mask. A shot at the empty corner of a box is now a miss.
- [ ] M3-003 Render debug masks with adjustable opacity. DEFERRED with M3-001 (nothing measured to draw).
- [~] M3-004 Handle overlapping people and partial visibility. PARTIAL (IMPLEMENTED, NOT RUN): smallest outline under the crosshair wins, one player cannot be two people on screen, partly visible people are still shootable, boxes touching the top/bottom screen edge give no clothes reading (3+ players: no hit).
- [ ] M3-005 Benchmark combined detection + segmentation on Android. DEFERRED with M3-001.

Acceptance:
- Masks distinguish visible person pixels from background.
- Each mask maps to the correct detection/track.
- Overlay is correctly aligned after camera rotation/cropping.
- Runtime meets agreed device performance budget.

### M4 — Temporal tracking and player markers

Tasks:
- [x] M4-001 Implement stable local person tracks across frames. IMPLEMENTED (NOT RUN): `PersonTracker` (greedy IoU matching >= 0.25, stable track numbers, velocity, 1.2 s survival without a detection).
- [ ] M4-002 Evaluate AprilTag/ArUco detector and choose one implementation. SUPERSEDED 2026-12-20: owner chose clothes-colour identity (no printed markers) for the game.
- [ ] M4-003 Define printable player marker IDs and marker physical size. SUPERSEDED (see M4-002).
- [ ] M4-004 Detect markers and estimate marker pose/quality. SUPERSEDED (see M4-002).
- [x] M4-005 Associate identity to the correct person detection. IMPLEMENTED (NOT RUN): clothes colours averaged per track and matched to scanned players (including the shooter), instead of markers.
- [x] M4-006 Implement registration, duplicate-identity rejection and Unknown identity state. IMPLEMENTED (NOT RUN): lobby scan = registration; closer colour match keeps an identity when two people resolve to the same player; unclear = Unknown = no hit; identity changes only after 2 agreeing detections; 2 'not sure' results in a row clear it.
- [x] M4-007 Handle temporary occlusion and re-identification. IMPLEMENTED (NOT RUN): a track survives 1.2 s without a detection and keeps its identity; after that the person is a new track and is re-identified from clothes.

Acceptance:
- Marker IDs map to the correct visible body.
- One marker cannot identify two players simultaneously.
- Low-confidence/ambiguous associations remain Unknown and cannot cause hits.
- Temporary occlusion does not immediately create a new player identity.

### M5 — Shared indoor coordinate reference

Tasks:
- [ ] M5-001 Select common printed calibration marker / reference layout.
- [ ] M5-002 Implement marker-relative camera pose calculation.
- [ ] M5-003 Define coordinate convention, origin, scale, units and handedness.
- [ ] M5-004 Integrate shared pose with existing NetManager without assuming local AR spaces align.
- [ ] M5-005 Test two devices at known positions/orientations.
- [ ] M5-006 Add tracking-loss, drift and recalibration state handling.
- [ ] M5-007 Evaluate Cloud Anchors only if marker-based localization is insufficient.
- Note 2026-12-21: owner chose a "READY together" start point instead of a poster for the camera game (see G8). M5-001..003 poster tasks are not used by it; accuracy of the READY method is untested.

Acceptance:
- Two devices observing the same reference express poses in the same coordinate frame within a documented tolerance.
- Tracking loss is surfaced; stale poses are not treated as current.
- Recalibration does not silently teleport or corrupt player state.
- Test report documents accuracy and environmental limits.

### M6 — Combat / hit validation

Tasks:
- [ ] M6-001 Replace direct real-player physics raycast assumptions with detection/mask-based aim evaluation.
- [ ] M6-002 Resolve the aimed body to a stable track and registered player identity.
- [ ] M6-003 Add confidence, freshness, range and team validation.
- [ ] M6-004 Add hit cooldown and duplicate-event protection.
- [ ] M6-005 Implement authoritative health, elimination and score updates.
- [ ] M6-006 Preserve virtual Target/Shooter mode for development smoke tests.
- [ ] M6-007 Add visual/audio/haptic simulated hit feedback.

Acceptance:
- No hit is accepted for unknown or stale identity.
- Friendly fire follows configured rules.
- Replayed/duplicate hit requests cannot apply repeated damage.
- Client cannot directly set another player's health.
- Test hit/miss, occlusion, cooldown, team and tracking-loss cases.

### M7 — Multiplayer and session reliability

Tasks:
- [ ] M7-001 Document current UDP protocol and its limitations.
- [ ] M7-002 Introduce versioned message schema, sequence numbers and timestamps.
- [ ] M7-003 Add session identity and player registration.
- [ ] M7-004 Add host-authoritative validation of hit/game events.
- [ ] M7-005 Add pose interpolation and stale-peer handling.
- [ ] M7-006 Add reconnect, host loss and app pause/resume handling.
- [ ] M7-007 Test two, four, six and ten devices on a dedicated Wi-Fi/hotspot setup.
- [ ] M7-008 Evaluate dedicated backend only if host-authoritative LAN design is insufficient.

Acceptance:
- Players join with unique session IDs.
- State updates are validated and versioned.
- Disconnect/reconnect does not duplicate players or corrupt score.
- Host authority owns health, teams, hits and results.
- Ten-device target is tested and limitations documented.

### M8 — UX, performance, release hardening

Tasks:
- [ ] M8-001 Build registration/lobby/team selection UI.
- [ ] M8-002 Build detection/marker/tracking diagnostics screen.
- [ ] M8-003 Build HUD, health, scoreboard, timer and results.
- [ ] M8-004 Add onboarding and safe-play guidance.
- [ ] M8-005 Profile thermal behavior, battery, frame time and memory.
- [ ] M8-006 Test a full game session and failure/recovery scenarios.
- [ ] M8-007 Document Android build/signing/release process.

Acceptance:
- Full match can start, run, end and show correct results.
- App recovers gracefully from camera/network interruptions.
- Performance and supported-device requirements are documented.
- No known critical crash or game-state corruption remains.

### G — Game loop, camera combat and HUD (prototype track, owner-approved direction 2026-12-20)

Branch: `feature/game-loop-person-combat` (from `agent/claude/merge-phase3-into-m2`, which contains `main` + phase 3). Agent: Claude Code. Cost rule: free, phones only, no server, up to 10 players.

Rules chosen (defaults, change in `GameManager` / `NetManager`): 100 HP, 20 damage, 5 hits = out (elimination, no respawn), last alive wins, 5 s countdown, 5 min timer (most HP wins on timeout), shot cooldown 0.2 s per shooter on the host, range limit 25 m (distance estimated from box height, 1.7 m person).

Tasks:
- [x] G1 Lobby and game flow: 4-digit room code (`DISC|code`, `GJOIN|name|code`), player list, START, countdown, timer, alive list, elimination, scoreboard, play again. Status: IMPLEMENTED (NOT RUN).
- [x] G2 Camera shots: person box under the crosshair + FIRE -> `PersonTargeting` -> `NetManager.ReportHit` -> host damage. 2 players: any person is the other player. Detector capture rate raised to 4 offered frames/s (detector still limited to its own speed). Status: IMPLEMENTED (NOT RUN).
- [x] G3 Clothes scan and matching for 3-10 players: shirt + trousers colour numbers (CIELAB), matched at shoot time with a threshold and a margin; "not sure = no hit"; look-alike warning in lobby; numbers deleted when the round ends. Status: IMPLEMENTED (NOT RUN).
- [x] G4 HUD and menus built in code (`GameHud`): safety screen, menu, lobby, clothes scan, countdown, HP bar, timer, alive count, teal reticle, lock-on box with name/HP/distance, round FIRE, red flash, vibration, beeps, scoreboard. Editor menu `LaserTag/6 Add game` adds one `GameSystems` object. Status: IMPLEMENTED (NOT RUN).
- [ ] G5 Outdoor/indoor test and tuning with 2, then 3+ phones (thresholds `matchThreshold` 45, `matchMargin` 12, `alikeDistance` 30, `maxDetectionAge` 0.9 s). TODO (needs the owner on real phones).
- [ ] G6 Extras: GPS check, radar, teams, respawn mode, Nearby Connections, Play Store packaging. DEFERRED.

Acceptance (all NOT RUN): host creates a room and a second phone joins with the code; START gives 5 s countdown; shooting a person on the other phone takes 20 HP; 5 hits = OUT; last player alive sees WIN and the scoreboard; with 3 phones, scanned clothes make the right person take the hit and a wrong person/unscanned person does not; app shows the safety screen once.

Known limits / honest notes:
- Detection on CPU is ~2.3 FPS with ~360 ms latency; fast-moving targets can be missed. Levers: `preferGpu`, quantised model, smaller model.
- A hit is decided on the shooter's phone from a detection that may be up to 0.9 s old; the host only checks cooldown, game state and that both players are alive (it cannot see the camera picture). A modified client could send fake `SHOT` messages (UDP is unauthenticated, see M7).
- M3/M4 (2026-12-20): hit area is a fixed body outline, not a real mask (arms out to the side, crouching and cover edges are not modelled). Movement prediction assumes straight-line motion for up to 0.35 screen widths and can overshoot a person who stops or turns. Tracks can swap numbers when two people cross; the identity rules then refuse the shot rather than guess. Tunables: `bodyForgiveness` 0.05, `maxDetectionAge` 0.9 s, `predictMovement` on, tracker `matchIoU` 0.25 and `maxMissingSeconds` 1.2.
- Self-hit fix (2026-12-20): `PersonTargeting.Identify` now includes the shooter's own scanned clothes as a candidate; a person that matches the shooter best is refused ("THAT IS YOU"). With 2 players, if both scanned, clothes are used; if either skipped the scan the old "any person = other player" shortcut stays. NOT RUN.
- Clothes matching fails when two players dress alike, in strong light changes, or when the box does not cover the full body (then the shot is refused). A person partly outside the top/bottom of the screen cannot be identified in 3+ player games.
- Premium UI pass (2026-12-20, NOT RUN): new `UiKit.cs` (rounded glossy sprites, glow, vignette, synthesised sound effects, animation components), new `BlasterArt.cs` (sleek original sci-fi laser blaster drawn in code with glowing energy cell, shoulder rails and emitter; deliberately not a real weapon shape, per the safety rule). Screens now have animated gradient background with drifting light streaks, glass cards, glossy rounded buttons with press spring + click sound + pop-in, screen fade-in, pulsing title. In game: gun sway and recoil kick, laser beam with halo and muzzle flash, hit marker, red damage vignette, laser pew / hit / hurt / countdown / win / lose sounds, quiet looping ambient pad. All art and audio are generated at start-up (no files to import). `GameHud.cs` build section rewritten; game logic unchanged.
- Capsule/avatar shots and calibration are no longer part of the camera game flow (old HOST/JOIN/CALIBRATE/FIRE buttons are hidden by `GameHud`). Radar / enemy position in other rooms is NOT built.
- The old `HOST`/`JOIN` protocol still works for phones that send `POS` without a room code only when the host has an empty `roomCode`.
- Privacy: no photo is stored or sent; clothes numbers live in memory and are cleared when a round ends; no face recognition.

Files: `Assets/Scripts/NetManager.cs` (room code, `GJOIN`/`GID`, names, elimination, events, host helpers), `Assets/Scripts/Detection/PersonDetectionManager.cs` (`SetDebugVisible`, `LastDetectionTime`), new `Assets/Scripts/Game/{GameManager,PersonTargeting,ClothesScanner,CameraFrameRing,ColourMath,GameHud}.cs`, new `Assets/Editor/LaserTagGameSetup.cs`.

Checks done outside Unity: brace balance of all C# files; Lab <-> RGB round trip and distance sanity in Python (red vs blue 175, red vs darker red 30). Unity compile, Android run, networking and all acceptance items NOT RUN.

### G7 — Reconnect, host checks, respawn mode, teams (2026-12-20, branch `feature/m3-m4-tracking-identity`)

Status: IMPLEMENTED — Unity compile and device test NOT RUN.

- **Reconnect after a Wi-Fi drop (M7-006 partly):** each phone has a stored device token (`ltToken`) sent in `GJOIN`. While a game runs (`keepDisconnectedPlayers`), the host keeps a silent player for 45 s (`reconnectGraceSeconds`) instead of 5 s. A phone that returns with the same token (even from a new IP/port) gets its old player number, HP, kills and secret back. Clients that lose the host search again and open a fresh UDP socket after 6 s. HUD shows a "Connection lost. Reconnecting..." banner, lobby/scoreboard show OFFLINE, an EXIT button was added to the game screen. A client removed by the host cannot rejoin a running game (it is told after 20 s). Limit: if the HOST phone loses its own network, clients reconnect when it returns, but a host app that is killed ends the game.
- **Host-side hit checks (M6-003/004, M7-004 partly):** the host issues each player a random secret at join; every `SHOT` (and `SIG`) must carry it. `SHOT|target|seq|distance|ageMs|secret`: host rejects a wrong secret, a repeated or older shot number (replay), a claimed distance over 30 m, a detection older than 1.5 s, shooter or target down or offline, a just-respawned target (2 s), same team, a shot sooner than 0.3 s after the shooter's last, and more than 8 accepted hits in 5 s. Rejections are counted (`RejectedShots`, `LastReject`) and logged. Positions are NOT checked (phones are not calibrated together), and the host cannot see the camera picture. Honest limit: UDP is plain text; someone who can read the Wi-Fi traffic or runs a modified app that sends valid-looking claims can still cheat. A real server is the only full fix.
- **Respawn mode:** host picks MODE in the lobby. Elimination = 0 HP is out (last alive wins, timer winner = most HP). Respawn = a downed player returns with full HP after 5 s, 2 s protected; round is timed; winner = most kills (fewer deaths breaks a tie). Deaths are tracked and shown.
- **Teams:** host toggles TEAMS in the lobby; players alternate RED/BLUE by join order and the teams are fixed when the game starts. Friendly fire is blocked on the host and the reticle says TEAMMATE. Team win: last team alive (elimination) or most team kills (respawn), shown as "RED TEAM WINS" etc.
- Message format additions: `GJOIN|name|code|token`, `GID|id|secret`, `GS|...|mode|teams|winnerTeam` with roster entries extended by `online,team,deaths`. Old builds are not compatible with new ones: every phone must install the same build.
- Not built: radar (needs a shared map), team choice by the player, host-migration.
- Test plan (all NOT RUN): 2 phones, turn Wi-Fi off on one for 10 s mid-game and on again: it returns with the same HP/kills; airplane mode for 60 s: host drops it; hold FIRE-spam: rejects appear and damage is limited; respawn mode: 5 hits, 5 s wait, comes back protected; 4 phones with TEAMS on: teammates show TEAMMATE and take no damage.

### G8 — Shared start point (READY) and position + colour identity (2026-12-21, branch `feature/ready-sync-position-identity`)

Status: IMPLEMENTED — Unity compile and device test NOT RUN. Owner-requested change of direction for M5: instead of a poster, all phones are held together at one spot facing the same way and the host taps READY once. This is a SOFT hint next to colour, not a hard rule.

- **READY flow:** lobby button `START POINT` opens a guide screen on every phone (clients open it automatically when the host does, via a trailing `GS` field). Steps are shown on screen (stand in a row, hold the phone up facing the same wall, wait for TRACKING OK, host taps READY NOW, then walk away). Host `READY NOW` is enabled only when every online phone reports ARCore tracking. `NetManager.HostReady()` calibrates the host and sends `RDY|n` (repeated for 0.7 s; `n` stops a repeated copy from resetting twice); each client calibrates once per `n` (origin = its camera position, "forward" = its facing, flat-phone handled by `Heading`) and echoes `n` in `POS|x|y|z|yaw|trk|n`. The host only forwards positions of phones that echoed the newest `n`, so mixed frames are never used. `GJOIN` now carries a tracking flag (`GJOIN|name|code|token|trk`).
- **Position in identity (`PersonTargeting.Identify`):** for each candidate the expected bearing and distance from the shooter to that player (shared frame) are compared with where the person appears (box centre bearing from the camera FOV, distance from box height). Mismatch 1.0 = at the allowed error; allowed angle = atan(`positionDrift` 1.5 m / distance) + 8 deg, allowed distance = 1.5 m + 35% of distance. Score = colour distance + `positionWeight` (15) x min(mismatch, 3); players with no usable position get a middle penalty, "me" gets none. If position clearly picks one player (mismatch <= 0.6 and all others >= 1.2, and the seen person does not look more like the shooter) the colour limit is raised by `positionBoost` 1.4 (max 80) and the colour margin is waived. No shared start point or stale/missing positions -> old colour-only behaviour. Debug text now shows `me x / them y / pos N deg`.
- **Colour:** grey-world white balance (`ColourMath.FrameGains`, strength `whiteBalance` 0.7, gains limited 0.75-1.33) is applied to both scan and live samples. Zone histograms and extra patches were NOT done (they need a larger signature and a protocol change).
- Capsule stand-ins are off in the game (`NetManager.showAvatars=false`).
- Known limits: ARCore drift grows while walking (1-3 m after minutes); a phone facing a different way at READY turns its whole map; two players in a line or side by side cannot be separated by position; box-height distance is rough for crouching or cropped people. There is no mid-game RE-READY button yet (use the lobby between rounds); after ARCore loses and resets tracking, positions can be wrong until the next READY. Same build on every phone (messages `RDY`, extra `POS`/`GJOIN`/`GS` fields; older builds ignore the extras but will not use position).
- Test plan (all NOT RUN): 3 phones, START POINT screen opens on all; READY NOW greys out until all show TRACKING OK; all three then show START POINT SET; walk 10 m apart and confirm `pos N deg` stays small in the debug text for the real person and large for others; stand two look-alike players apart and check the right one takes the hit; turn one phone 90 deg before READY and confirm hits become "not sure" rather than wrong.

### G9 — Health 200, headshots, regroup, radar (2026-12-21, branch `feature/g9-hp-headshot-radar`)

Status: IMPLEMENTED — Unity compile and device test NOT RUN. Owner asked for: better colour matching, mid-game RE-READY, headshot bonus, speed, radar, more health.

- **Health:** `NetManager.maxHp` 200 (was 100), damage 20 -> 10 body hits to put a player out. HUD bar uses `maxHp`. Change `maxHp`/`damage` on the NetManager object. All phones need the same build (client shows what the host sends).
- **Headshot:** `PersonTargeting` checks whether the crosshair is inside the head ellipse of the lock-on box (`BodyShape.HeadContainsPoint`, `headForgiveness` 0.02). `SHOT` gets a last field `|1` for a head hit; the host multiplies damage by `headshotMultiplier` (2 = 40). Shot text shows "HEADSHOT <name>". The host cannot see the camera, so a modified client could always claim a head hit (same limit as other shot claims). A real face model (BlazeFace) is NOT added: it needs a model file import and a licence check on the model card; deferred.
- **Regroup (mid-game RE-READY):** host-only REGROUP button in the HUD (first tap asks, second tap confirms) opens the START POINT screen on every phone, titled "REGROUP - GAME PAUSED". While it is open nobody can be hit, shooting says "Regrouping", and the round timer is paused. Players walk back to the start spot, face the same way, the host taps READY NOW then BACK. The old drift is then removed. Open risk: if players do not really return to the same spot, positions become wrong for the rest of the round.
- **Radar:** round map under the timer (up = where you look, range `radarRangeM` 20 m), dots for other alive players (red, teammates blue, faded when out of range). Uses the shared start point, so it only appears after START POINT/READY and is a rough guide (drift 1-3 m, positions only from phones that used READY).
- **Speed: NOT changed.** `PersonDetectionManager` already prefers the GPU backend with a CPU fallback; the real backend and ms per frame are in the DBG panel (`Backend:` line). Needs the numbers from the owner's phones before choosing a quantised model or lower rate.
- **Colour: not changed beyond G8** (white balance + position). Zone histograms and colour bands need a longer signature, protocol and scan-flow change; not done blind.
- Test plan (NOT RUN): HP shows 200 on all phones and 10 body hits are needed; aim at the head and see 40 damage and "HEADSHOT"; host taps REGROUP twice, all phones show the paused screen, FIRE is blocked, timer stops, READY NOW + BACK resumes; radar dots move as players walk (check left/right is not mirrored).

### G10 — Optional real body mask (M3-001/002/004, 2026-12-21, branch `feature/body-mask-segmentation`)

Status: IMPLEMENTED (code only) — NO MODEL FILE ADDED, Unity compile and device test NOT RUN. The game behaves exactly as before until a model file is installed.

- New `PersonMaskSegmenter` (idle without a model). Model is loaded from `Assets/Resources/PersonMask/selfie_segmentation.onnx` (or a ModelAsset assigned in the Inspector) 3 s after start on the CPU backend; input layout NHWC/NCHW is found by trial, output of 1 class (probability or logits), 2 or 6 classes (class 0 = background) is detected from its size. It turns itself off after 3 failed runs.
- `PersonTargeting`: when FIRE is pressed, the person under the crosshair (found with the normal detector box and outline) is cut out: a square crop of the newest camera picture around the predicted box (8% margin) is scaled to 256x256 and run through the model. If the crosshair is not on the mask (6 mask px forgiveness) the shot says "NOT ON THE BODY"; the headshot test then uses the top 17% of the mask's height instead of the fixed head ellipse. An empty mask is ignored (outline is used). Shot text shows "(mask)". Switch: `PersonTargeting.useMask`.
- Why a crop: selfie-type models struggle with several similar-sized people in one picture; one person per crop avoids that and keeps cost to one small run per shot.
- Candidate model (NOT bundled, licence to be checked on the exact file's card): MediaPipe Selfie Segmentation (Apache-2.0, ~250 KB, 256x256), ONNX copy `onnx-community/mediapipe_selfie_segmentation`. Alternatives: PP-HumanSeg Lite (Apache-2.0, 2.3 MB, 398x224, ~30 ms on an Arm CPU in Paddle's table), RTMDet-Ins (Apache-2.0, heavy, Unity support unverified). YOLOv8/YOLO11 segmentation are AGPL-3.0 and are NOT to be used. Record file name, version and licence here when one is added (rule: document every dependency).
- Limits: selfie models are trained on close, large people; far or partly hidden people may get poor masks (then shots can be refused as "not on the body" — switch `useMask` off if so). Unity supports most ONNX models with opset 7-15. Mask time per shot is unmeasured. The mask is not used for the lock-on box, only when firing.
- Test plan (NOT RUN): install the model, check Console "Mask model ready"; shoot at the corner of a person's box (empty space) and see "NOT ON THE BODY"; shoot at the body and see "HIT ... (mask)"; shoot at the head for "HEADSHOT"; shoot at someone 10 m away; note ms per shot.

### G11 — Better headshot and identity at fire time (2027-01-01, branch `fix/head-and-identity`, built on G10)

Status: IMPLEMENTED (code only) — Unity compile and device test NOT RUN. Owner report from the first phone test: HEADSHOT counted on the body, and the wrong player was hit when clothes looked alike.

- **Headshot:** `PersonMaskSegmenter.FindHead` looks for the neck in the mask (width dips between a wider head and clearly wider shoulders, searched 6%-30% of body height from the top). Only the part above the neck line and not sideways beside the head (tolerance `headDilatePixels` 3 of 256) is the head. If no neck is found the fallback is the top `headFraction` (now 0.13, was 0.17) of the body. Shot text shows `(mask, neck)` or `(mask, fallback)` so the owner can report which rule fired.
- **Identity:** at FIRE, `MaskedSignature` reads shirt and trouser colours from body pixels only (middle half of each mask row, edge pixels removed; same regions and white balance as before) and `PersonTargeting.Identify` is run again with those numbers (`sigOverride`). If the result disagrees with the tracked identity the shot is refused ("not sure who (body colours disagree)"); if it is unclear the shot is refused only while `requireClearColours` is on (G13 renamed the switch from `strictMaskIdentity` and made it OFF by default, because the owner's phone test showed too many "not sure who" refusals). Switches: `PersonTargeting.maskColourCheck`, `requireClearColours`.
- Needs the body mask model (G10). Without it nothing changes.
- Limits: a raised hand or hat can still confuse the neck search (fallback then applies); far people have a small mask and the colour check is skipped when fewer than 15 body pixels are found per region; strict mode can refuse more shots than before — switch it off if shots are refused too often. No number has been measured.
- Test plan (NOT RUN): aim at the chest, shoulder and head from 2, 5 and 10 m and note HEADSHOT vs HIT and `(neck)` vs `(fallback)`; with 3+ players in similar clothes shoot each and note wrong hits and "not sure who" refusals.

### G12 — Production release candidate and guide animations (2027-01-01, branch `release/production-v1`)

Status: IMPLEMENTED (code and documents only) — Unity compile, device test and any Play Store upload NOT RUN. Owner asked: make `main` production code, add a guide animation, merge, so the game can go to the Play Store.

- **Guide animations** (`GameHud.Guide.cs`, new `UiTick`): six animated pages drawn with code (host/join, scan clothes, start point, aim and fire, headshot, radar and regroup). Opens once on first launch after the safety notice (`PlayerPrefs ltGuideSeen`), from menu "HOW TO PLAY", and from "SHOW ME" on the START POINT screen (page 3).
- **Production behaviour:** `Debug.isDebugBuild` gates every debug tool: DBG button, build tag (release shows only `v<version>`), detector boxes/diagnostics/preview and the AR camera diagnostics box. Development builds keep them.
- **Game creates itself:** `GameBootstrap` creates and wires `GameSystems` at start-up when the scene has none, so a build no longer needs editor menu 6 first (menu 6 still works; the bootstrap skips when a `GameManager` exists).
- **Crash-safe start** (`GameHud.Health.cs`): camera permission request and a "camera is off" message with OPEN SETTINGS; ARCore unsupported / installing messages; tracking-lost message after 3 s during play with the reason in plain words. Skipped in the editor.
- **Release tooling** (`Assets/Editor/LaserTagReleaseSetup.cs`): menu 7 sets release Player Settings (IL2CPP, ARM64, min API 26, target = highest installed, App Bundle, development off, version 1.0.0, name "AR Laser Tag", app icon `Assets/Icons/AppIcon.png`) and lists what is missing; menu 8 builds `Builds/ARLaserTag-<version>-<code>.aab` only when the package name is not `com.example*`/`com.unity*` and a release keystore is set; menu 9 bumps the version code. `.gitignore` now blocks `*.keystore`, `*.jks`, `/Builds/`.
- **Store files:** `docs/production/privacy-policy.html` (needs the owner's email), `docs/production/STORE_LISTING.md`, `docs/production/RELEASE_CHECKLIST.md`, icon 512 and feature graphic in `docs/store/`.
- **Mask model not in git:** `Assets/Resources/PersonMask/selfie_segmentation.onnx` must be added and committed by the owner (this workspace cannot reach Hugging Face). Without it the G10/G11 mask features are idle. Record the file's licence here when added.
- **Owner decisions still open:** package name (now `com.vishnu.lasertag`, set in G15; was `com.example.lasertag`, which Google Play refuses), signing keystore, contact email, screenshots.
- **External requirements found (checked 2027-01-01, Google Play Console Help):** new apps must target Android 16 (API 36) since 31 Aug 2026; personal developer accounts created after 13 Nov 2023 need a closed test with 12+ opted-in testers for 14 continuous days before production access; one-time registration fee. Not changed by this task.
- **Not done / limits:** none of G8-G12 has been run on a phone (see each section); the privacy policy and Data safety answers are drafts, not legal advice; the unity analytics built-in module is present in the manifest but no Unity Services package is installed (owner should confirm the Data safety form against the merged Android manifest after the first build); the app uses plain UDP on the local network (unencrypted) and says so in the Data safety suggestions.
- Test plan (NOT RUN): see `docs/production/RELEASE_CHECKLIST.md` section 1.

### G13 — Face detection for real headshots (2027-01-01, branch `feature/face-head-detection`)

Status: IMPLEMENTED (code only) — NO MODEL FILE ADDED, Unity compile and device test NOT RUN. Owner asked to "use face detection" after the G11 test still showed "not sure who". Face DETECTION only: no face recognition, no template, no stored picture (the earlier privacy decision "no face recognition" is unchanged).

- New `FaceHeadDetector` (idle without a model): loads `Assets/Resources/FaceDetect/blaze_face_short_range.onnx` 3.5 s after start on the CPU backend. Input 128x128x3 scaled to [-1, 1] (layout NHWC, NCHW tried if that fails); outputs are found by size (896x16 boxes, 896 scores), scores may be raw or sigmoid. Anchors come from `Resources/FaceDetect/anchors.csv` when present, otherwise built in code (16x16 grid x2, 8x8 grid x6 = 896). Turns itself off after 3 failures.
- `PersonTargeting` (on FIRE only): an upper-body crop of the person under the crosshair goes to the detector; if a face is found, the head area (face box grown by `headWidthScale` 1.45 sideways, 0.45 up, 0.15 down) decides `isHead`; shot text `(face)`. No face found = previous behaviour (mask neck/fallback, then outline). Switch: `PersonTargeting.useFace`.
- Model (NOT bundled): Unity `unity/inference-engine-blaze-face`, Apache-2.0 per its model card (owner must confirm the licence on the exact file; record file name and licence here when added). BlazeFace decoding follows the published MediaPipe/Unity sample: `centre = anchor + raw/128`, size = raw/128; the published sample's post-processing internals could not be read, so the anchor order and box layout are UNVERIFIED until run on a phone. Sanity gates (plausible size, inside the crop, over the person) reduce the damage of a wrong decode.
- Identity: NOT improved by this. `strictMaskIdentity` renamed `requireClearColours`, default OFF (see G11). The remaining "not sure who" refusals come from the colour/position matcher (`matchThreshold` 45, `matchMargin` 12); needs the numbers printed in the refusal text (`me x / them y / pos N deg`) before tuning.
- Limits: faces are small beyond about 5 m and invisible when the person faces away; expect fallback most of the time at range.
- Test plan (NOT RUN): add the model; Console shows "Face model ready"; shoot the face of a player facing you at 2, 4 and 8 m and see `HEADSHOT ... (face)`; shoot the chest and see `HIT`; shoot a player facing away and see the fallback tag.

### G14 — Saved clothes scan, screen-awake, production folder

**Status:** IMPLEMENTED — Unity compile and device test NOT RUN.
- Clothes scan is kept in memory (`GameManager.savedSig`, `HasSavedClothes`) and re-applied on host, join and after each round (`ReapplySavedClothes`). Leaving a game does not re-apply; closing the app clears it. Never written to disk. Button shows CHANGE CLOTHES once scanned.
- `GameBootstrap` sets `Screen.sleepTimeout = NeverSleep` so the screen does not lock mid-match.
- `ProjectSettings`: version 1.0.0, product name "AR Laser Tag".
- All store/release files moved to `docs/production/` (README index, checklist, listing, release notes, privacy policy, `store-assets/`, `screenshots/README.md`). Privacy policy and listing updated: colour numbers are kept only while the app is open.
- Still owner decisions: package name, keystore, contact email, real screenshots.
- Test plan (NOT RUN): scan, finish a match, PLAY AGAIN: no new scan asked; close and reopen app: asked again; CHANGE CLOTHES replaces the saved scan; screen stays on for 5 min.

---

## 6. Current task details

### M2 defect follow-up — overlay alignment and startup delay

**Status:** IMPLEMENTED — Android device verification required (NOT RUN). Do not mark VERIFIED until the checks below are recorded.

**Defect 1 — multi-person boxes mispositioned. Root cause:** ARCore CPU images are in *sensor* orientation (landscape), not display orientation, and the AR background is scale-to-fill centre-cropped on screen. The previous pipeline fed the unrotated image to the detector (people sideways in portrait) and then treated the returned normalized boxes as screen coordinates, ignoring both the 90° rotation and the crop. The earlier overlay-only change (pixel rect / Y inversion) could not fix this.
- `DisplayFrameMapper` (new, engine-independent) rotates the frame into display orientation from `Screen.orientation` and computes the visible (cropped) region; `CameraFrameProvider` now converts with `Transformation.None` at the source aspect ratio, rotates, and raises `FrameInputReady` with a planar CHW RGB float buffer plus rotation and `VisibleRegion`. `TextureConverter` and the `mirrorY` / `inferenceImageSize` settings are no longer used.
- `PersonDetectionManager` runs NMS in detector space, then maps boxes through the frame's visible region. **`PersonDetection.NormalizedBox` is now viewport-normalized (0..1 over the AR camera pixel rect, origin top-left).** Boxes fully outside the visible area are dropped; partially visible ones are clipped.
- Assumption to verify: rear-camera sensor is upright in Unity `LandscapeLeft` (true for typical ARCore phones). If the on-screen *Detector input* preview shows people upside down, enable `Sensor Orientation Is 270` on `CameraFrameProvider`.
- Known limitation, not changed: detections come from a frame captured ~1/capture-FPS plus inference latency earlier, so boxes lag fast movement.

**Defect 2 — ~10 s startup delay. Findings:** `ModelLoader.Load` + `new Worker` (FP32 ~18 MB D-FINE, scene currently `preferGpu: 0` = CPU backend) ran synchronously in `Start()`, and the first inference paid lazy setup on a live frame. No other startup path (NetManager, TargetSpawner, UI) does heavy work. The dominant phase was never measured on device.
- Initialization is now a coroutine: waits `startupDeferFrames` frames so the camera feed and controls render first, then loads, creates the worker, and warms up via `Worker.ScheduleIterable` under a per-frame budget. Inference is gated until `modelReady`.
- `ModelLoader.Load` and `new Worker` remain single blocking calls and cannot be split. Expect one hitch of the same length as before, but after the UI is up, not before. If the measured hitch is still unacceptable, the next levers are (in order): read the `Init ms` line to find the dominant phase; try `preferGpu`; evaluate `model_quantized.onnx` (operator support unvalidated); consider a smaller/pre-optimized model.
- Device checks required: record `Init ms: load / worker / warm-up / ready @` from the diagnostics panel on each target phone; verify first camera frame and buttons appear before the model hitch; verify no first-inference spike.

**Device verification checklist (all NOT RUN):** portrait, both landscapes and upside-down portrait; 1, 2 and 3+ people spread across the frame including at the screen edges (boxes must track people, not mirror/shift); detector-input preview upright; rotate device while running.

### M2-001 — Inference runtime selection

**Status:** IMPLEMENTED — Unity import/build/device validation pending. Added `com.unity.ai.inference` 2.6.1 to `Packages/manifest.json`. The M2 implementation branch adds asynchronous camera RGB conversion, a Sentis inference worker, a D-FINE nano model output decoder, normalized person detections, confidence filtering/NMS and an on-screen debug overlay. Model weights are intentionally not committed: follow `Assets/Models/PersonDetection/README.md` to download/import the Apache-2.0 model and assign its ModelAsset in the Inspector. Model ONNX import compatibility, actual output names/shapes, camera orientation and Android performance are NOT RUN and must be validated before this is treated as working detection.

### UI presentation pass

**Status:** IMPLEMENTED — device visual review pending. Added `GamePresentationController.cs` and attached it to Main Camera. It restyles and responsively repositions existing HOST/JOIN/CALIBRATE/FIRE buttons without replacing their click handlers. Camera diagnostics are now opt-in and collapsible at the top-right. Unity compile and Android visual review NOT RUN.


### M1-001 — Camera frame acquisition component

**Status:** IMPLEMENTED — Android device verification pending  
**Implementation:** `Assets/Scripts/Detection/CameraFrameProvider.cs`  
**Scope:** subscribe to the existing ARCameraManager frame event, throttle CPU-image acquisition, capture width/height/frame count/time, dispose the acquired XRCpuImage in a finally block, and expose status for later diagnostics.  
**Not included yet:** pixel conversion, inference, model execution, scene wiring or proof of Android device behavior.  
**Verification evidence:** source added on the integration branch; no physical-device test has been run by this change.  
**Next task:** M1-002 wire the component into `Assets/Scenes/Main.unity` and expose status; then M1-003 physical Android validation.

---

## 7. Multi-agent collaboration rules (mandatory)

This repository may be used by ChatGPT, Claude Code, Codex, or other agents in unrelated sessions/accounts. Do not depend on chat memory. This file is the handoff.

### Before starting any task

1. Read `PROJECT_PLAN.md`, `AGENTS.md` and `CLAUDE.md` (the latter two point back to this canonical plan).
2. Fetch the latest integration branch. Do not assume a branch or local checkout is current.
3. Check this file's task table and recent commits/PRs.
4. Claim a task by changing its status to `IN_PROGRESS`, adding agent name/identifier, branch and date. If another agent owns it, choose a different unclaimed task or coordinate first.
5. Work only on the task's scope. Do not silently change product requirements or package versions.

### Branch and merge policy

- Integration branch: `feature/ar-laser-tag-foundation`.
- Production branch: `main`.
- Agents must not push directly to `main`.
- For parallel work, each agent creates a task branch from the latest integration branch, e.g. `agent/claude/M1-002-scene-wiring` or `agent/chatgpt/M2-001-model-evaluation`.
- Open a PR from the task branch into `feature/ar-laser-tag-foundation`.
- Do not merge another agent's branch automatically. The repository owner/coordinator reviews and merges.
- Avoid two agents editing the same file at the same time. In particular, only one coordinator should update this canonical plan at a time.
- Once integration branch is tested and approved, the repository owner creates/reviews a PR into `main`.

### Required task completion report

For every task, update the matching task entry in this file with:
- status (`IMPLEMENTED` or `VERIFIED`, never claim VERIFIED without evidence);
- agent/tool identity (e.g. Claude Code, ChatGPT, human);
- branch and PR/commit link;
- files changed;
- tests executed and exact result;
- Android device/model/Android version for device tests;
- known limitations and next task.

If you cannot run Unity or Android device tests, explicitly say **NOT RUN** and leave the task at IMPLEMENTED or IN_PROGRESS.

### Conflict and safety rules

- Never overwrite another agent's unmerged work.
- Before updating this plan, fetch the latest branch version and reconcile changes.
- Never mark a milestone complete while any required acceptance criterion is unverified.
- Do not add guessed package versions, fake test results, fake performance numbers or invented device evidence.
- Preserve existing working scene/gameplay behavior unless the task explicitly replaces it.
- Keep changes small, buildable and reviewable.
- No direct commits to `main`; no automatic merge to `main`.

### Status update format

Append a short entry under **Progress log** whenever a meaningful change is made:

`YYYY-MM-DD | Agent | Task ID | Status | Branch/PR | Summary | Tests/evidence`

---

## 8. Progress log

| Date | Agent | Task | Status | Branch / PR | Summary | Evidence |
|---|---|---|---|---|---|---|
| 2026-12-19 | ChatGPT | M0 | IMPLEMENTED | `feature/ar-laser-tag-foundation` | Inspected existing Unity settings, scene and scripts; added shared plan and agent workflow. | Repository source inspection; no Unity build run. |
| 2026-12-19 | ChatGPT | M1-001 | IMPLEMENTED | `feature/ar-laser-tag-foundation` | Added throttled AR camera CPU-image metadata acquisition component. | Source review only; Unity/device tests NOT RUN. |
| 2026-12-19 | ChatGPT | M1-002 | IMPLEMENTED | `feature/ar-laser-tag-foundation` | Attached provider to existing Main Camera. | Initial Android screenshot supplied. |
| 2026-12-19 | User | M1-003 | VERIFIED (user-reported) | `feature/ar-laser-tag-foundation` | Confirmed continuous frames, camera lifecycle, multiplayer and stability tests pass. | User report; device/build logs not attached. |
| 2026-12-19 | ChatGPT | UI-001 | IMPLEMENTED | `feature/ar-laser-tag-foundation` | Added responsive button styling/layout and compact collapsible diagnostics. | Source and scene changes committed; Unity/device visual test NOT RUN. |
| 2026-12-19 | ChatGPT | M2-001 | IMPLEMENTED | `feature/ar-laser-tag-foundation` | Added Sentis 2.6.1 dependency and initial detection boundary. | Package resolution/build NOT RUN. |
| 2026-12-19 | ChatGPT | M2 defect follow-up | IMPLEMENTED — device verification pending | `feature/m2-person-detection` | Corrected top-left normalized detection overlay mapping to the AR camera pixel viewport; added per-phase model initialization timing. | Source inspection only; Android startup and portrait/landscape overlay tests NOT RUN. Startup delay is not yet confirmed fixed. |
| 2026-12-19 | ChatGPT | M2-002–M2-005 | IMPLEMENTED | `feature/m2-person-detection` | Added async RGB camera conversion, Sentis inference worker, model output decoding, normalized person boxes, NMS and diagnostics; added model setup/license documentation. | Source changes only; ONNX import, Unity compile, Android runtime, orientation and performance tests NOT RUN. |
| 2026-12-19 | Claude | M2 defect follow-up (v2) | IMPLEMENTED — device verification pending | `feature/m2-person-detection` | Fixed multi-person box placement at the root (rotate frame to display orientation, map boxes through the visible crop; viewport-normalized contract) and moved model init off the launch path (deferred, staged, warmed up over frames). | `DisplayFrameMapper` rotation/crop/mapping math unit-tested outside Unity (20 checks pass, Mono); all three scripts type-checked against API stubs. Unity compile, Sentis API calls, Android device alignment and startup timing NOT RUN. |
| 2026-12-19 | Claude | Prototype merge (phase 3 shooting + tracking-loss + picture-scan calibration) | IMPLEMENTED — Unity compile and device test NOT RUN | `agent/claude/merge-phase3-into-m2` (from `main` @ 0a8bbf9) | Merged `claude-updates` into M2 detection code. Adds `Shooter` -> `NetManager.ReportHit` -> host-applied damage (UDP `SHOT\|targetId`), `PlayerAvatar`, tracking-loss flag (`POS` and `ST` entries carry a tracking bit), and `ImageCalibrator` (ARTrackedImageManager picture scan). Single conflict in `NetManager.cs` resolved by keeping main's instance helpers (`Inv`, `F`, `P`, `Entry`) and adding the `tracking` argument to `Entry`. Notes: foundation branch is behind `main` (contains none of the M2 work); `main` was used as the base. Hits are still raycast-vs-avatar-capsule, not detection-based, so M6 is not started. | Source merge only. Unity compile, Android run NOT RUN. Earlier phase 3 behaviour was reported working by the user on two phones before this merge. |
| 2026-12-19 | Claude | M5 prototype (shared reference from an ordinary room poster) | IMPLEMENTED — Unity compile and device test NOT RUN | `agent/claude/merge-phase3-into-m2` | Menu `LaserTag/5` now uses `Assets/Markers/RoomPoster_<width>cm.jpg\|png` if present (real width read from the file name; no width = size unknown, less accurate), else the printed `LaserTagMarker.png` (20 cm). `ImageCalibrator` unchanged in behaviour (works for wall posters: uses the image normal flattened to the floor plane). One reference picture gives one shared origin; multiple posters in different rooms would need known relative positions and are NOT implemented. Radar/enemy-in-other-room display is not built. | Source change only. Unity compile, ARCore image scoring (`arcoreimg`) and two-phone test NOT RUN. |
| 2026-12-20 | Claude | M5 prototype (poster chosen at game start and shared over Wi-Fi) | IMPLEMENTED — Unity compile and device test NOT RUN | `agent/claude/merge-phase3-into-m2` | New `Assets/Scripts/Poster/PosterCapture.cs` (still photo of the AR camera, rotated/cropped with `DisplayFrameMapper` maths, square on screen centre) and `PosterShare.cs` (host: SET POSTER -> photo -> ARCore validation via `MutableRuntimeReferenceImageLibrary.ScheduleAddImageWithValidationJob` -> served as JPEG chunks; clients pull it). `ImageCalibrator.AddPoster` swaps in a new runtime library on success. `NetManager` gains `ExtraMessage` event, `HostEndpoint` and `SendMessage` only; existing messages unchanged. New UDP messages `PREQ`, `PHDR`, `PNEED`, `PCH`, `PDONE` (clients pull, so a phone needs no registration before receiving the poster). Menu 5 adds SET POSTER / WIDTH / SCAN PICTURE buttons (bottom-left) and a square framing guide. Privacy: photo is held in memory only, sent only to phones on the local network that request it, never written to storage. Known limits: photo resolution is the ARCore CPU image (often 640x480, so the square is only a few hundred pixels); a width other than AUTO is only right if the poster's edges touch the square; one poster = one shared origin; UDP is unauthenticated (see M7). | Outside Unity: rotation index formulas checked against numpy clockwise rotation (4/4 match); chunk round trip of 83,417 bytes = 127 packets, max 899 chars, rebuilt byte-identical under 30% simulated packet loss. API signatures (`CreateRuntimeLibrary`, `ScheduleAddImageWithValidationJob`, `AddReferenceImageJobStatus`) checked against Unity AR Foundation 6.x docs. Unity compile, ARCore validation result and two-phone transfer NOT RUN. |
| 2026-12-20 | Claude | G1-G4 (game loop, camera combat, clothes scan, HUD) | IMPLEMENTED — Unity compile and device test NOT RUN | `feature/game-loop-person-combat` | Room code lobby, countdown, elimination, scoreboard; person-under-crosshair shots with 2-player direct identity and 3-10 player clothes-colour matching; HUD/menus built in code; editor menu 6; detection capture rate raised to 4/s. Section 5 > G has rules, limits and acceptance. | Brace balance of all C# files and Lab conversion maths checked outside Unity. Unity compile, UDP lobby, detection timing and all hit tests NOT RUN. |
| 2026-12-20 | Claude | M3 (partial), M4-001/005/006/007 | IMPLEMENTED — Unity compile and device test NOT RUN | `feature/m3-m4-tracking-identity` (from `main` after PR #4) | New `PersonTracker` (stable tracks, smoothed clothes colours, velocity, short occlusion tolerance) and `BodyShape` (fixed body outline instead of a full box). `PersonTargeting` now aims at the track whose outline holds the crosshair, moves boxes forward by the person's speed to cover detector delay, hysteresis on identity, one-player-one-person rule. Real segmentation (M3-001/003/005) deferred: no verified permissive model, CPU budget. Marker tasks M4-002..004 superseded by clothes colours. | Brace balance only. Tracking, aiming, identity tests NOT RUN. |
| 2026-12-20 | Claude | G7 (reconnect, host checks, respawn, teams) | IMPLEMENTED — Unity compile and device test NOT RUN | `feature/m3-m4-tracking-identity` | Device token + grace period reconnect, per-player secret and sequence numbers on shots, host-side range/age/rate/burst/team/protection checks, respawn mode, RED/BLUE teams, lobby toggles, connection banner, EXIT button. Details in section 5 > G7. | Brace balance only. All tests NOT RUN. Protocol changed: all phones need the same build. |
| 2026-12-21 | Claude | G8 (shared start point READY, position + colour identity, white balance) | IMPLEMENTED — Unity compile and device test NOT RUN | `feature/ready-sync-position-identity` (from `feature/m3-m4-tracking-identity`) | New START POINT guide screen, host READY broadcast (`RDY|n`), per-phone ack in `POS`, tracking flag in `GJOIN`, position mismatch score combined with colour in `PersonTargeting`, grey-world white balance in `ColourMath`/`ClothesScanner`, capsules off in game. | Brace balance only; Unity compile, Android run and accuracy NOT RUN. |
| 2026-12-21 | Claude | G8b (READY NOW feedback) | IMPLEMENTED — Unity compile and device test NOT RUN | `fix/ready-now-feedback` | Owner reported "nothing happens" on READY NOW. Button was greyed until 2+ players and all phones tracking, with no message. Now always tappable: shows the reason when blocked or "START POINT SENT"; camera falls back to `Camera.main` if the NetManager field is empty. | Brace balance only; NOT RUN. |
| 2026-12-21 | Claude | G9 (HP 200, headshot, regroup, radar) | IMPLEMENTED — Unity compile and device test NOT RUN | `feature/g9-hp-headshot-radar` | `maxHp` 200, head hit x2 via `SHOT|...|secret|head`, host REGROUP pause screen, radar from shared start point. Speed and colour zones not changed (see G9). | Brace balance only; NOT RUN. |
| 2026-12-21 | Claude | G10 (optional body mask, M3) | IMPLEMENTED (code only, no model) — Unity compile and device test NOT RUN | `feature/body-mask-segmentation` | `PersonMaskSegmenter` + use in `PersonTargeting.Fire`; model folder README. Idle until an ONNX model is installed. | Brace balance only; NOT RUN. |
| 2027-01-01 | Claude | G11 (head by neck, body-colour identity at fire) | IMPLEMENTED — Unity compile and device test NOT RUN | `fix/head-and-identity` | Neck-based head area in `PersonMaskSegmenter`; fire-time colour check from body pixels in `PersonTargeting`. | Brace balance only; NOT RUN. |
| 2027-01-01 | Claude | G12 (production candidate, guide animations, release tooling) | IMPLEMENTED — Unity compile, device test and Play upload NOT RUN | `release/production-v1` | Debug tools hidden in release, game bootstraps itself, permission/AR messages, 6-page animated guide, release menus 7-9, store docs and icon. Owner decisions open: package name, keystore, email. | Brace balance only; NOT RUN. |
| 2027-01-01 | Claude | G13 (face detection for headshots) | IMPLEMENTED (code only, no model) — Unity compile and device test NOT RUN | `feature/face-head-detection` | `FaceHeadDetector` (BlazeFace) used at FIRE for the head area; `requireClearColours` default off. Identity accuracy not changed. | Brace balance only; NOT RUN. |
| 2027-01-02 | Claude | G14 (saved clothes scan, screen-awake, `docs/production/` folder) | IMPLEMENTED — Unity compile and device test NOT RUN | `feature/keep-clothes-prod-folder` | Scan kept in memory until app closes, screen-awake, version/name, production files gathered in one folder. | Source review and brace check only. |
| 2027-01-02 | Claude | G15 (package name, keystore guide) | IMPLEMENTED — Unity compile and build NOT RUN | `feature/package-name-keystore` | Package name set to `com.vishnu.lasertag` in ProjectSettings and editor scripts; `docs/production/KEYSTORE.md` added. Keystore must be created by the owner on his own computer. | Source review only. |

---

## 9. Immediate next actions

0. Game track (owner): pull `feature/game-loop-person-combat`, open Main.unity, run `LaserTag/6 Add game`, confirm 0 red Console errors, build to two phones and run the G acceptance checks; record results in the progress log (then G can become VERIFIED).

1. Finish M1-004 error/status handling for camera permission denial, unavailable CPU images and unsupported devices.
2. Finish M1-005 Android acquisition FPS, CPU and memory measurements.
3. For M2, download/import the model described in `Assets/Models/PersonDetection/README.md`, assign the ModelAsset, then verify Sentis import and compile in Unity 6000.7.1f1.
4. Build and test on physical ARCore Android devices: one/multiple people, portrait/landscape alignment, partial occlusion, movement, low light, pause/resume and a 10-minute stability run.
5. Record measured inference latency/FPS/backend/memory and update M2-006/M2-007 only with evidence.

**Do not start body segmentation, marker identity or multiplayer hit processing until camera acquisition is verified on Android.**
