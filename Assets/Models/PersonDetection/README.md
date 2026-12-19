# M2 Person Detection model setup

## Selected baseline model

- Repository: https://huggingface.co/tinylens/face-hand-person-detector-small
- Architecture: D-FINE nano, 3.7M parameters
- Model file: onnx/model.onnx (FP32, approximately 18 MB)
- License: Apache-2.0 for model weights and code
- Input: pixel_values, float RGB, shape [1, 3, 640, 640], values in [0, 1]
- Outputs: scores shape [1, 300, 3] for face/hand/person and boxes shape [1, 300, 4] in normalized center-x/center-y/width/height format.
- Person class index: 2.

The model card reports person AP 51.80 on its Open Images evaluation. This is a model-card result, not an ARCore-phone benchmark. The card says images are stretched to 640x640 without preserving aspect ratio and warns that small/distant people can be missed. It detects people; it does not identify players.

## Add the model to Unity

1. Download onnx/model.onnx from the model repository above. Start with FP32 because Sentis operator support and runtime behavior need to be validated before trying quantized weights.
2. Put the file at Assets/Models/PersonDetection/face-hand-person-detector-small.onnx.
3. Wait for Unity to import it as a Sentis ModelAsset.
4. Select the Main Camera (which owns PersonDetectionManager) and assign the imported model to Model Asset.
5. Keep output names as scores and boxes. If Unity's importer changes output names, inspect the imported model and update the fields to match.
6. Run first in Editor with a recorded/still test image if available, then build to an ARCore Android device.

Do not commit the downloaded binary unless the repository owner has decided how model binaries are stored (Git LFS or release assets). Keep the source URL and license attribution with the project.

## Current runtime contract

`CameraFrameProvider` converts the ARCore CPU image to RGB24, rotates it into display orientation (`DisplayFrameMapper`) and stretches the whole rotated frame to 640x640, matching the model card's preprocessing. RGB values are normalized to [0,1] in planar CHW layout and uploaded as the input tensor directly (no `TextureConverter`). Returned boxes are mapped through the visible (centre-cropped) screen region into viewport-normalized coordinates. The detector selects class index 2 (person), filters by confidence, and applies IoU non-maximum suppression.

## Known validation gates

- Confirm Sentis 2.6.1 imports this exact ONNX graph without unsupported operators.
- Confirm the imported input/output names, shapes and dtypes in Unity.
- Confirm the on-screen detector-input preview shows people upright with correct colours in every screen orientation.
- Confirm overlay boxes line up with people on portrait, landscape and upside-down orientations. The GUI overlay is a debug overlay; alignment remains a device verification task.
- Measure GPUCompute and CPU backend stability and performance on target Android phones. GPUCompute is attempted first with CPU fallback, but model operator compatibility can differ by device.
- Test one person, multiple people, partial occlusion, movement, backlighting and low light. Do not use detector output for player identity or hit validation until M4/M6.

## License notes

The model repository declares Apache-2.0 for its model weights and code. Its training/evaluation data comes from Open Images; see the upstream model card for dataset licensing and attribution details. Retain the model card and license with any distributed model artifact.
