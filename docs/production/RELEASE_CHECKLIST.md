# Release checklist: from this repo to Google Play

Do the steps in order. Tick each one. Nothing on this list has been run by Claude (no Unity, no phone, no Play Console in its workspace).

## 0. What to know first

- **Cost:** Google Play needs a one-time developer registration fee (US$25 at the time of writing). Everything else in this project is free.
- **New personal accounts need a closed test first.** If your developer account is a personal account created after 13 November 2023, Google requires a closed test with at least 12 testers opted in for 14 days in a row before you can apply for production access. Organization accounts are exempt. Plan about 3 weeks. Because this is a multiplayer game, ask 12+ friends with Android phones to opt in, and have them play at least once. Source: Google Play Console Help, "App testing requirements for new personal developer accounts".
- **Target Android version:** since 31 August 2026 new apps must target Android 16 (API level 36) or higher. Install Android SDK Platform 36 (Unity Hub > your editor > Add modules > Android, or Unity > Preferences > External Tools). The production script uses "highest installed".
- **Testing status:** versions G8 to G12 were written without a compiler or a phone. Do section 1 before you upload anything.

## 1. Test on real phones (must pass)

Use 3 or more Android phones, all with the SAME build (install an APK with "Development Build" ON for testing, so the DBG panel is available).

- [ ] The screen never dims or locks during a 5 minute match.
- [ ] Every phone opens: safety screen, then the how-to-play guide (first time only), then the menu.
- [ ] Menu > HOW TO PLAY opens the guide; NEXT/BACK/SKIP work; the animations move.
- [ ] Host, join with the code, everyone appears in the lobby.
- [ ] Scan clothes works. Play a match, then PLAY AGAIN: the lobby still shows your clothes as saved (button says CHANGE CLOTHES) and you are not asked to scan again. Close the app fully and reopen it: it asks again. START POINT > SHOW ME opens the start point page of the guide.
- [ ] READY NOW: every name shows START POINT SET. BACK. START GAME. 5 second countdown.
- [ ] Body hit takes 20 HP (200 HP total). Shot beside the shoulder says NOT ON THE BODY.
- [ ] Headshot says HEADSHOT (mask, neck) and takes 40. Note any HEADSHOT on the chest.
- [ ] Three players in different clothes: each hit goes to the right person. Note wrong hits.
- [ ] Radar dots match reality; left and right are not mirrored.
- [ ] REGROUP (host, two taps) pauses, READY NOW + BACK resumes.
- [ ] Camera permission: deny it (Settings > Apps > AR Laser Tag > Permissions), start the app. A message with OPEN SETTINGS appears.
- [ ] Switch Wi-Fi off and on for one phone: it rejoins.
- [ ] Release build (step 3) shows NO DBG button, no green boxes, no debug panels; only a small version number at the bottom of menu and lobby.

Write the results in `PROJECT_PLAN.md` (test evidence). Only then can items be marked VERIFIED.

## 2. One-time setup on your Mac (Unity)

1. `git checkout main && git pull`
2. Open the project in Unity 6. Open `Assets/Scenes/Main`. (You no longer need menu "6 Add game": the game now creates itself at start-up. Running it is harmless.)
3. Add the body-mask model (the detector models are already in git, this one is not). Download `onnx/model.onnx` from `onnx-community/mediapipe_selfie_segmentation` on Hugging Face (Apache-2.0 according to the earlier research: check the licence on the model card yourself), rename it `selfie_segmentation.onnx`, put it in `Assets/Resources/PersonMask/`, let Unity import it, and commit the file and its `.meta`. Without it the build still works, but the neck-based headshot and the body-colour identity check are switched off (the game falls back to the body outline).
4. Choose your package name. Open `Assets/Editor/LaserTagReleaseSetup.cs`, set `PackageName` (for example `com.yourname.arlasertag`) and save. It can NEVER change after your first upload. It must not start with `com.example`.
5. Menu **LaserTag > 7 Production settings (Play Store)**. Read the Console: it lists anything still missing.
6. Make your signing key (once). Player Settings > Publishing Settings > Custom Keystore > Keystore Manager > Create New. Save the `.keystore` file OUTSIDE the project folder (it is git-ignored, but keep it out anyway). Type the passwords in the Unity fields. **Back up the keystore and both passwords in two places. If you lose them you cannot update the app.** (Play App Signing, offered when you create the app in Play Console, adds a safety net.)
7. Make sure the Project's Android SDK is API 36 or newer.

## 3. Build the bundle

1. Menu **LaserTag > 8 Build Play Store bundle (.aab)**. It stops with a list if anything is missing.
2. The file appears in `Builds/ARLaserTag-<version>-<code>.aab`.
3. For every later upload run **LaserTag > 9 Next version number** first (Google needs a higher version code each time).
4. Also install a release build on a phone (Build Profiles > Android > Build And Run, Development Build OFF) and repeat the last test item in section 1.

## 4. Play Console

1. Create a developer account (fee above). Verify your identity.
2. Create app: name "AR Laser Tag", game, free.
3. Store listing: text from `docs/production/STORE_LISTING.md`, icon `docs/production/store-assets/icon-512.png`, feature graphic `docs/production/store-assets/feature-graphic-1024x500.png`, your own phone screenshots.
4. Privacy policy: enable GitHub Pages (steps in `docs/production/STORE_LISTING.md`), put your real email in `docs/production/privacy-policy.html` first, paste the URL.
5. App content: privacy policy, ads (no), app access (no login needed), content rating questionnaire, target audience (13+), data safety (suggestions in `docs/production/STORE_LISTING.md`).
6. Testing > Internal testing: upload the `.aab`, add your own email, install from the test link. Check that it installs and starts.
7. Personal account after Nov 2023: Testing > Closed testing: upload the same `.aab`, add 12+ testers, wait 14 days, then apply for production access.
8. Production: create a release, upload, review, roll out.

## 5. After release

- Read Play Console > Quality > Android vitals for crashes.
- Keep `PROJECT_PLAN.md` up to date. Anything you add later that collects data, shows ads or uses new permissions: update the privacy policy and the Data safety form first.
