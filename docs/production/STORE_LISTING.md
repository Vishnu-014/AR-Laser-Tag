# Google Play store listing (draft text)

Copy these into Play Console > Grow > Store presence > Main store listing.
Everything here matches what the app does today. If you change the game, change this too.

## App name (max 30 characters)
AR Laser Tag

## Short description (max 80 characters)
Laser tag with real friends. Aim your phone camera and shoot. No server needed.

## Full description (max 4000 characters)
AR Laser Tag turns your phone into a laser blaster and your living room, garden or park into the arena.

Play with up to 10 friends in the same place. One player hosts and shows a 4-digit code. Everyone else types the code and joins. All phones use the same Wi-Fi, or the host's phone hotspot. There is no account, no sign-up and no server.

HOW IT WORKS
- Point your phone camera at another player, put the crosshair on them and tap FIRE.
- The game finds people in the camera picture and works out who they are from their clothes colour and where they stand.
- Body hits take 20 health, headshots take 40. Everyone starts with 200.
- A round radar shows where the others are.

MODES
- Elimination: last player standing wins.
- Respawn: come back after a short wait. The most tags when time runs out wins.
- Teams: play together against another team.

FAIR AND SIMPLE
- Scan your shirt and trousers once so the game can tell players apart. The scan is remembered until you close the app.
- Players set a shared start point together, so positions line up.
- If the phones drift, the host can pause and set the start point again (REGROUP).
- If the Wi-Fi drops for a moment, you can rejoin your game.

PRIVACY
- No photos or video are saved or sent anywhere.
- Clothes colours are kept only as a few numbers, only while the app is open, and are gone when you close the app.
- No ads. No tracking.

SAFETY
This is a game of looking, not running. Play only in a safe, open place, walk, and watch for stairs, roads, walls and people. Only play with people who agreed to play. The phone is the only blaster.

Needs an Android phone with Google Play Services for AR (ARCore), a camera, and 2 or more players in the same place.

## Category
Games > Action (or Games > Casual)

## Tags / keywords to choose
Augmented reality, Multiplayer, Shooter, Action

## Graphics (already in docs/production/store-assets/)
- App icon 512 x 512: `docs/production/store-assets/icon-512.png`
- Feature graphic 1024 x 500: `docs/production/store-assets/feature-graphic-1024x500.png`
- Phone screenshots: you must take these yourself from a real game. See `docs/production/screenshots/README.md`.

## Privacy policy URL
Use GitHub Pages (free): in the repository go to Settings > Pages > Source: "Deploy from a branch", Branch: `main`, Folder: `/docs`.
The page will be at `https://vishnu-014.github.io/AR-Laser-Tag/production/privacy-policy.html`.
First put your real email address into `docs/production/privacy-policy.html` (search for `[YOUR CONTACT EMAIL]`).

## Content rating (IARC questionnaire)
Answer honestly in Play Console. What the game has: pretend laser tag between real players (no blood, no realistic weapon art, cartoon sci-fi blaster), players in the same game can see each other's callsigns, no chat, no purchases, no ads, no location sharing. Let the questionnaire calculate the rating.

## Target audience
Suggested: 13 and older (teens and adults). Do not choose "under 13": the game uses the camera to look at real people.

## Data safety form (Play Console > App content)
Suggested answers, based on how the app works today. Read Google's definitions in the form and confirm them yourself:
- Does the app collect or share user data? The app sends no data to the developer or any third party. Data only goes phone to phone on the local network between the players of one game (callsign, clothes colour numbers, relative position, game events). Decide in the form whether that counts as "shared" for you; if unsure, declare callsign and app activity as shared with other users of the game, not collected by you.
- Is data encrypted in transit? No (plain UDP on the local network). Answer "No" honestly.
- Can users ask to delete their data? Nothing is kept by the developer; data on the phone goes when the app is uninstalled.
- Photos and videos: processed on the phone only, never stored or sent.
- Ads: no. In-app purchases: no. Account required: no.

## Permissions to explain if Google asks
- CAMERA: shows the room in AR and finds other players.
- INTERNET / network state: the game talks to other phones on the local network. It does not use the internet.
