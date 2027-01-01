# Optional body mask model (M3)

The game works without this. With a model file here, a shot only counts when the
crosshair is on the person's body (not on the empty corner of the detector box),
and a headshot is the top part of the body mask.

## Install

1. Download a person / selfie segmentation model in ONNX format. First choice:
   MediaPipe Selfie Segmentation (256x256, about 250 KB, Apache-2.0), for example the
   ONNX copy `onnx-community/mediapipe_selfie_segmentation` on Hugging Face.
2. Check the licence on that model card and record file name, version and licence in
   `PROJECT_PLAN.md` (rule: document every new dependency).
3. Rename the file to `selfie_segmentation.onnx` and put it in this folder
   (`Assets/Resources/PersonMask/`). Unity imports it as a model asset.
4. Run the game. In the Console you should see `[PersonMaskSegmenter] Mask model ready (...)`.
   A shot then says `HIT <name> (mask)`.

The input layout (NHWC or NCHW) and the output (1, 2 or 6 classes; class 0 = background)
are detected automatically. If the model fails 3 times it turns itself off and the game
uses the fixed outline again. Turn the mask off on purpose with `PersonTargeting.useMask`.

## Notes

- Uses CPU by default (tiny model, one run per shot).
- Pictures and masks stay in memory only; nothing is saved or sent.
- Unity's Inference Engine supports most ONNX models with opset 7 to 15; others may
  import with unpredictable results, so check the file's opset if import fails.
