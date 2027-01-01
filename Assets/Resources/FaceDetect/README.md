# Face model (optional, for real headshots)

The game works without this. With it, HEADSHOT means "the crosshair is on the person's real head" (found by a small face detector) instead of "on the top part of the body".

The detector only finds WHERE a face is. It does not recognise who it is, and it keeps no picture and no face data.

## Files to add

Source: Unity's `unity/inference-engine-blaze-face` page on Hugging Face (model card says Apache-2.0: check it yourself before shipping).

1. `models/blaze_face_short_range.onnx` (about 418 kB) -> save in this folder as exactly `blaze_face_short_range.onnx`.
2. Optional: `data/anchors.csv` -> save in this folder as exactly `anchors.csv`. If it is missing the game builds the same 896 anchors itself.

Let Unity import them, then commit the files and their `.meta` files.

## Check it works

About 3.5 seconds after the game starts the Unity Console should say:
`[FaceHeadDetector] Face model ready (NHWC, CPU)`
If you see `Face model failed: ...`, send that line.

In a game, a headshot on a found face says `HEADSHOT Name (face)`. If no face is found (back turned, too far) it falls back to the body mask (`neck`/`fallback`) or the outline, as before.

Switch it off without removing the file: `PersonTargeting.useFace`.
