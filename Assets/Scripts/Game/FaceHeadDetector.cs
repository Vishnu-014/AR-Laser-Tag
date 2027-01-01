using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Unity.InferenceEngine;

// Finds the real head of the person you aim at, so a HEADSHOT means "the crosshair
// is on the head", not "on the top part of the body outline".
//
// This only DETECTS a face (where is it?). It does not recognise who it is, does not
// keep a picture and does not make a face template. The crop lives in memory for one
// shot and is thrown away.
//
// How it is used: when FIRE is pressed, PersonTargeting gives this component the
// camera picture and the box of the person under the crosshair. A square crop of the
// upper body is scaled to 128 x 128 and run through BlazeFace (short range). If a face
// is found, the head area is the face box grown a little (hair, forehead). If no face
// is found (back turned, too far, too small) the game keeps using the body mask or the
// fixed body outline, exactly as before.
//
// Model (NOT bundled): put it in
//   Assets/Resources/FaceDetect/blaze_face_short_range.onnx
// from Unity's Apache-2.0 "inference-engine-blaze-face" model page (see
// Assets/Resources/FaceDetect/README.md). Optional: data/anchors.csv from the same page
// as Assets/Resources/FaceDetect/anchors.csv (the game builds the same 896 anchors
// itself when the file is missing).
[DisallowMultipleComponent]
public sealed class FaceHeadDetector : MonoBehaviour
{
    [SerializeField] private ModelAsset modelAsset;
    [Tooltip("Used when no model is assigned above (file name without .onnx, inside a Resources folder).")]
    [SerializeField] private string resourcePath = "FaceDetect/blaze_face_short_range";
    [Tooltip("Optional anchors file (TextAsset, 896 lines of 4 numbers), same folder. Built in code when missing.")]
    [SerializeField] private string anchorsResourcePath = "FaceDetect/anchors";
    [Tooltip("A face counts when its score is at least this.")]
    [Range(0.2f, 0.95f)] [SerializeField] private float scoreThreshold = 0.5f;
    [Tooltip("The head area is the face box grown by this (sideways).")]
    [SerializeField] private float headWidthScale = 1.45f;
    [Tooltip("Extra head height above the face box (fraction of the face height), for hair.")]
    [SerializeField] private float headUpScale = 0.45f;
    [Tooltip("Extra head height below the face box (fraction of the face height), for the chin and jaw.")]
    [SerializeField] private float headDownScale = 0.15f;
    [Tooltip("Aiming forgiveness around the head area, as a fraction of the whole picture.")]
    [SerializeField] private float aimForgiveness = 0.006f;
    [SerializeField] private float startDelaySeconds = 3.5f;

    const int InputSize = 128;
    const int AnchorCount = 896;

    public bool Ready { get; private set; }
    public string Status { get; private set; } = "No face model (see Assets/Resources/FaceDetect/README.md)";
    public float LastMs { get; private set; }
    public int Uses { get; private set; }
    // True when the last Detect() call found a face of the person.
    public bool FaceFound { get; private set; }

    Model model;
    Worker worker;
    bool initStarted;
    bool nhwc = true;
    string backendName = "";
    int failures;
    Vector2[] anchors;
    float[] input = new float[InputSize * InputSize * 3];

    Rect headRect;    // head area of the last face, picture coordinates 0..1 (origin top-left)

    void Start()
    {
        if (modelAsset == null) modelAsset = Resources.Load<ModelAsset>(resourcePath);
    }

    void Update()
    {
        if (initStarted || modelAsset == null || Time.realtimeSinceStartup < startDelaySeconds) return;
        initStarted = true;
        Initialise();
    }

    void Initialise()
    {
        try
        {
            anchors = LoadAnchors();
            model = ModelLoader.Load(modelAsset);
            worker = new Worker(model, BackendType.CPU);       // tiny model, once per shot: CPU is the safe choice
            backendName = "CPU";

            float[] blank = new float[InputSize * InputSize * 3];
            float s, ign;
            if (!TryRun(blank, true, out s, out ign) && !TryRun(blank, false, out s, out ign))
                throw new InvalidOperationException("the model did not accept a 1x128x128x3 or 1x3x128x128 picture, or its outputs were not recognised");

            Ready = true;
            Status = "Face model ready (" + (nhwc ? "NHWC" : "NCHW") + ", " + backendName + ")";
            Debug.Log("[FaceHeadDetector] " + Status);
        }
        catch (Exception e)
        {
            Ready = false;
            Status = "Face model failed: " + e.Message;
            Debug.LogError("[FaceHeadDetector] " + Status, this);
        }
    }

    // ---------- anchors ----------

    Vector2[] LoadAnchors()
    {
        TextAsset csv = Resources.Load<TextAsset>(anchorsResourcePath);
        if (csv != null)
        {
            var list = new List<Vector2>(AnchorCount);
            foreach (string line in csv.text.Split('\n'))
            {
                string[] p = line.Trim().Split(',');
                if (p.Length < 2) continue;
                float x, y;
                if (float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
                    float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y))
                    list.Add(new Vector2(x, y));
            }
            if (list.Count == AnchorCount) return list.ToArray();
            Debug.LogWarning("[FaceHeadDetector] anchors file has " + list.Count + " rows, expected " + AnchorCount + ". Building the anchors in code instead.");
        }

        // BlazeFace short range: a 16x16 grid with 2 anchors per cell, then an 8x8 grid with 6 anchors per cell.
        var a = new List<Vector2>(AnchorCount);
        AddGrid(a, 16, 2);
        AddGrid(a, 8, 6);
        return a.ToArray();
    }

    static void AddGrid(List<Vector2> list, int n, int perCell)
    {
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                for (int k = 0; k < perCell; k++)
                    list.Add(new Vector2((x + 0.5f) / n, (y + 0.5f) / n));
    }

    // ---------- running the model ----------

    // Runs the model once and reads the best face: its score and the face box in crop units (0..1).
    bool TryRun(float[] data, bool asNhwc, out float bestScore, out float unused)
    {
        unused = 0f;
        bestScore = 0f;
        Tensor<float> t = null;
        try
        {
            t = new Tensor<float>(asNhwc ? new TensorShape(1, InputSize, InputSize, 3) : new TensorShape(1, 3, InputSize, InputSize), data);
            worker.Schedule(t);

            // Read every output; the one with 896 x 16 numbers is the boxes, the one with 896 numbers the scores.
            float[] boxes = null, scores = null;
            for (int i = 0; i < 4; i++)
            {
                Tensor o = null;
                try { o = worker.PeekOutput(i); } catch (Exception) { break; }
                Tensor<float> f = o as Tensor<float>;
                if (f == null) continue;
                float[] arr = f.DownloadToArray();
                if (arr == null) continue;
                if (arr.Length == AnchorCount * 16) boxes = arr;
                else if (arr.Length == AnchorCount) scores = arr;
            }
            if (boxes == null || scores == null) return false;

            bool logits = false;
            for (int i = 0; i < scores.Length; i++) if (scores[i] < 0f || scores[i] > 1f) { logits = true; break; }

            float best = -1f;
            int bestIdx = -1;
            for (int i = 0; i < AnchorCount; i++)
            {
                float sc = logits ? 1f / (1f + Mathf.Exp(-Mathf.Clamp(scores[i], -100f, 100f))) : scores[i];
                if (sc > best) { best = sc; bestIdx = i; }
            }
            nhwc = asNhwc;
            bestScore = best;
            lastBoxes = boxes;
            lastBestIdx = bestIdx;
            lastScores = scores;
            lastLogits = logits;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (t != null) t.Dispose();
        }
    }

    float[] lastBoxes, lastScores;
    int lastBestIdx;
    bool lastLogits;

    // Looks for the face of the person whose box is given (picture coordinates 0..1, origin top-left).
    // chw = the 640 x 640 planar camera picture the box refers to. Returns true when a face was found.
    public bool Detect(float[] chw, int size, Rect personBox)
    {
        FaceFound = false;
        if (!Ready || chw == null) return false;
        float t0 = Time.realtimeSinceStartup;
        try
        {
            // Upper body crop: wide enough for the shoulders, tall enough for head and chest.
            float bw = personBox.width * size, bh = personBox.height * size;
            float side = Mathf.Max(bw * 1.3f, bh * 0.42f);
            side = Mathf.Max(24f, side);
            float cx = (personBox.x + personBox.width * 0.5f) * size;
            float cropLeft = cx - side * 0.5f;
            float cropTop = personBox.y * size - side * 0.08f;
            FillInput(chw, size, cropLeft, cropTop, side);

            float score, ign;
            if (!TryRun(input, nhwc, out score, out ign)) throw new InvalidOperationException("model run failed");
            LastMs = (Time.realtimeSinceStartup - t0) * 1000f;
            Uses++;
            failures = 0;

            if (lastBestIdx < 0 || score < scoreThreshold) return false;

            // Decode the best anchor. Box numbers are in 128-pixel units around the anchor centre:
            // [centre x offset, centre y offset, width, height, 6 keypoints ...].
            int o = lastBestIdx * 16;
            Vector2 a = anchors[lastBestIdx];
            float fx = a.x + lastBoxes[o + 0] / InputSize;
            float fy = a.y + lastBoxes[o + 1] / InputSize;
            float fw = Mathf.Abs(lastBoxes[o + 2]) / InputSize;
            float fh = Mathf.Abs(lastBoxes[o + 3]) / InputSize;

            // Sanity: a real face is a reasonable size and lies inside the crop, over the person.
            if (fw < 0.05f || fh < 0.05f || fw > 0.9f || fh > 0.9f) return false;
            if (fx < 0f || fx > 1f || fy < 0f || fy > 1f) return false;
            float faceCx = cropLeft + fx * side;
            if (faceCx < personBox.x * size - 0.1f * bw || faceCx > personBox.xMax * size + 0.1f * bw) return false;

            // Face box in picture coordinates 0..1, then grown into a head area.
            float centreX = (cropLeft + fx * side) / size;
            float centreY = (cropTop + fy * side) / size;
            float w = fw * side / size, h = fh * side / size;
            float headW = w * headWidthScale;
            float top = centreY - h * 0.5f - h * headUpScale;
            float bottom = centreY + h * 0.5f + h * headDownScale;
            headRect = new Rect(centreX - headW * 0.5f, top, headW, bottom - top);
            FaceFound = true;
            return true;
        }
        catch (Exception e)
        {
            failures++;
            Status = "Face error: " + e.Message;
            Debug.LogWarning("[FaceHeadDetector] " + Status, this);
            if (failures >= 3) { Ready = false; Status = "Face detection turned off after repeated errors"; }
            return false;
        }
    }

    // Crop square (in picture pixels) -> 128 x 128 input, values from -1 to 1. Outside the picture = black.
    void FillInput(float[] chw, int size, float cropLeft, float cropTop, float side)
    {
        int plane = size * size;
        int s = InputSize, sp = s * s;
        for (int oy = 0; oy < s; oy++)
        {
            int sy = Mathf.FloorToInt(cropTop + (oy + 0.5f) * side / s);
            for (int ox = 0; ox < s; ox++)
            {
                int sx = Mathf.FloorToInt(cropLeft + (ox + 0.5f) * side / s);
                float r = 0f, g = 0f, b = 0f;
                if (sx >= 0 && sx < size && sy >= 0 && sy < size)
                {
                    int i = sy * size + sx;
                    r = chw[i]; g = chw[plane + i]; b = chw[2 * plane + i];
                }
                r = 2f * r - 1f; g = 2f * g - 1f; b = 2f * b - 1f;
                int o = oy * s + ox;
                if (nhwc) { input[o * 3] = r; input[o * 3 + 1] = g; input[o * 3 + 2] = b; }
                else { input[o] = r; input[sp + o] = g; input[2 * sp + o] = b; }
            }
        }
    }

    // Is this picture point (0..1 picture coordinates) on the head found by the last Detect()?
    public bool HeadContains(Vector2 imagePoint)
    {
        if (!FaceFound) return false;
        Rect r = headRect;
        float m = aimForgiveness;
        return imagePoint.x >= r.xMin - m && imagePoint.x <= r.xMax + m &&
               imagePoint.y >= r.yMin - m && imagePoint.y <= r.yMax + m;
    }

    void OnDestroy()
    {
        if (worker != null) worker.Dispose();
    }
}
