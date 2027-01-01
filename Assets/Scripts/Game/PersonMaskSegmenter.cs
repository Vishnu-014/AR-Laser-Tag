using System;
using UnityEngine;
using Unity.InferenceEngine;

// Optional real body mask (M3). Cuts one person out of the camera picture with a
// small segmentation model, so a shot only counts when the crosshair is really
// on the body (and a headshot only when it is on the top part of the body).
//
// How it is used: PersonTargeting finds the person under the crosshair with the
// normal detector box, then, only when FIRE is pressed, calls Segment() on a
// square crop around that one person. One small crop per shot keeps the cost low
// and avoids the "several people in one picture" problem of selfie models.
//
// No model, no problem: without a model file this component stays idle and the
// game keeps using the fixed body outline.
//
// Model: put an ONNX person/selfie segmentation file in
//   Assets/Resources/PersonMask/selfie_segmentation.onnx
// (e.g. MediaPipe Selfie Segmentation, Apache-2.0; see Assets/Resources/PersonMask/README.md).
// The file layout (NHWC or NCHW) and the output kind (1, 2 or 6 classes) are
// detected automatically. Pictures and masks stay in memory only.
[DisallowMultipleComponent]
public sealed class PersonMaskSegmenter : MonoBehaviour
{
    [SerializeField] private ModelAsset modelAsset;
    [Tooltip("Used when no model is assigned above (file name without .onnx, inside a Resources folder).")]
    [SerializeField] private string resourcePath = "PersonMask/selfie_segmentation";
    [Tooltip("CPU is the safe choice for a tiny model that runs once per shot.")]
    [SerializeField] private bool preferGpu = false;
    [SerializeField] private int inputSize = 256;
    [Tooltip("Extra space around the person box (fraction of the box) so arms and the head are not cut off.")]
    [Range(0f, 0.5f)] [SerializeField] private float cropMargin = 0.08f;
    [Tooltip("The crosshair may be this many mask pixels (of 256) outside the body and still count. Absorbs detector delay.")]
    [SerializeField] private int dilatePixels = 6;
    [Tooltip("The top part of the mask (fraction of its height) counts as the head.")]
    [Range(0.05f, 0.4f)] [SerializeField] private float headFraction = 0.17f;
    [SerializeField] private float startDelaySeconds = 3f;

    public bool Ready { get; private set; }
    public string Status { get; private set; } = "No mask model (see Assets/Resources/PersonMask/README.md)";
    public float LastMs { get; private set; }
    public int Uses { get; private set; }
    // True when the last run found a person-shaped mask (not an empty or broken result).
    public bool HasBody { get { return topRow >= 0f && bottomRow > topRow; } }

    Model model;
    Worker worker;
    bool nhwc = true;          // input layout that worked
    bool initStarted;
    string backendName = "";
    int failures;

    float[] input;
    byte[] mask;               // 1 = person, on a maskSide x maskSide grid over the crop
    int maskSide;
    float cropLeft, cropTop, cropSide, imageSize;   // crop square in image pixels
    float topRow, bottomRow;

    void Start()
    {
        if (modelAsset == null) modelAsset = Resources.Load<ModelAsset>(resourcePath);
        if (modelAsset == null) Status = "No mask model (see Assets/Resources/PersonMask/README.md)";
    }

    void Update()
    {
        // Load after the camera and detector have started, so start-up does not stall.
        if (initStarted || modelAsset == null || Time.realtimeSinceStartup < startDelaySeconds) return;
        initStarted = true;
        Initialise();
    }

    void Initialise()
    {
        try
        {
            model = ModelLoader.Load(modelAsset);
            BackendType backend = preferGpu && SystemInfo.supportsComputeShaders ? BackendType.GPUCompute : BackendType.CPU;
            worker = new Worker(model, backend);
            backendName = backend.ToString();

            // Find the input layout by trying one empty picture each way.
            float[] blank = new float[inputSize * inputSize * 3];
            if (!TryRun(blank, true) && !TryRun(blank, false))
                throw new InvalidOperationException("The model did not accept a 1x" + inputSize + "x" + inputSize + "x3 or 1x3x" + inputSize + "x" + inputSize + " picture.");

            Ready = true;
            Status = "Mask model ready (" + (nhwc ? "NHWC" : "NCHW") + ", " + backendName + ")";
            Debug.Log("[PersonMaskSegmenter] " + Status);
        }
        catch (Exception e)
        {
            Ready = false;
            Status = "Mask model failed: " + e.Message;
            Debug.LogError("[PersonMaskSegmenter] " + Status, this);
        }
    }

    // Runs the model once. On success keeps the layout that worked.
    bool TryRun(float[] data, bool asNhwc)
    {
        Tensor<float> t = null;
        try
        {
            t = new Tensor<float>(asNhwc ? new TensorShape(1, inputSize, inputSize, 3) : new TensorShape(1, 3, inputSize, inputSize), data);
            worker.Schedule(t);
            Tensor<float> o = worker.PeekOutput() as Tensor<float>;
            if (o == null) return false;
            float[] arr = o.DownloadToArray();
            if (arr == null || arr.Length == 0) return false;
            nhwc = asNhwc;
            Decode(arr);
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

    // Cut a square around the box out of the camera picture, run the model, keep the mask.
    // box is in 0..1 picture coordinates (origin top-left); chw is the 640x640 detector picture.
    public bool Segment(float[] chw, int size, Rect box)
    {
        if (!Ready || chw == null) return false;
        float t0 = Time.realtimeSinceStartup;
        try
        {
            imageSize = size;
            float cx = (box.x + box.width * 0.5f) * size;
            float cy = (box.y + box.height * 0.5f) * size;
            cropSide = Mathf.Max(32f, Mathf.Max(box.width, box.height) * size * (1f + 2f * cropMargin));
            cropLeft = cx - cropSide * 0.5f;
            cropTop = cy - cropSide * 0.5f;

            if (input == null || input.Length != inputSize * inputSize * 3) input = new float[inputSize * inputSize * 3];
            FillInput(chw, size);

            if (!TryRun(input, nhwc)) throw new InvalidOperationException("model run failed");
            LastMs = (Time.realtimeSinceStartup - t0) * 1000f;
            Uses++;
            failures = 0;
            return true;
        }
        catch (Exception e)
        {
            failures++;
            Status = "Mask error: " + e.Message;
            Debug.LogWarning("[PersonMaskSegmenter] " + Status, this);
            if (failures >= 3) { Ready = false; Status = "Mask turned off after repeated errors"; }
            return false;
        }
    }

    void FillInput(float[] chw, int size)
    {
        int plane = size * size;
        int s = inputSize;
        int sp = s * s;
        for (int oy = 0; oy < s; oy++)
        {
            int sy = Mathf.FloorToInt(cropTop + (oy + 0.5f) * cropSide / s);
            for (int ox = 0; ox < s; ox++)
            {
                int sx = Mathf.FloorToInt(cropLeft + (ox + 0.5f) * cropSide / s);
                float r = 0f, g = 0f, b = 0f;      // outside the picture = black
                if (sx >= 0 && sx < size && sy >= 0 && sy < size)
                {
                    int i = sy * size + sx;
                    r = chw[i]; g = chw[plane + i]; b = chw[2 * plane + i];
                }
                int o = oy * s + ox;
                if (nhwc) { input[o * 3] = r; input[o * 3 + 1] = g; input[o * 3 + 2] = b; }
                else { input[o] = r; input[sp + o] = g; input[2 * sp + o] = b; }
            }
        }
    }

    // Turn the model output into a person / not-person grid.
    void Decode(float[] arr)
    {
        int len = arr.Length;
        int side = inputSize, classes;
        if (len % (inputSize * inputSize) == 0) classes = len / (inputSize * inputSize);
        else
        {
            classes = 0;
            foreach (int c in new[] { 1, 2, 6, 3, 4 })
            {
                if (len % c != 0) continue;
                int sd = Mathf.RoundToInt(Mathf.Sqrt(len / (float)c));
                if (sd * sd * c == len) { classes = c; side = sd; break; }
            }
            if (classes == 0) throw new InvalidOperationException("unexpected mask output size " + len);
        }

        int plane = side * side;
        if (mask == null || mask.Length != plane) mask = new byte[plane];
        maskSide = side;

        if (classes == 1)
        {
            bool logits = false;
            for (int i = 0; i < len; i++) if (arr[i] < 0f || arr[i] > 1f) { logits = true; break; }
            float cut = logits ? 0f : 0.5f;       // sigmoid(0) = 0.5
            for (int i = 0; i < plane; i++) mask[i] = arr[i] > cut ? (byte)1 : (byte)0;
        }
        else
        {
            for (int i = 0; i < plane; i++)
            {
                int best = 0;
                float bv = float.MinValue;
                for (int k = 0; k < classes; k++)
                {
                    float v = nhwc ? arr[i * classes + k] : arr[k * plane + i];
                    if (v > bv) { bv = v; best = k; }
                }
                mask[i] = best != 0 ? (byte)1 : (byte)0;      // class 0 = background
            }
        }

        // vertical extent of the person, for the head test
        topRow = -1f; bottomRow = -1f;
        for (int y = 0; y < side; y++)
        {
            int count = 0;
            for (int x = 0; x < side; x++) count += mask[y * side + x];
            if (count >= 3)
            {
                if (topRow < 0f) topRow = y;
                bottomRow = y;
            }
        }
    }

    // Is this picture point (0..1 picture coordinates) on the body?
    public bool Contains(Vector2 imagePoint)
    {
        float mx, my;
        return ToMask(imagePoint, out mx, out my) && AnyNear(mx, my);
    }

    // On the head: on the body and within the top part of the person.
    public bool IsHead(Vector2 imagePoint)
    {
        float mx, my;
        if (!ToMask(imagePoint, out mx, out my) || topRow < 0f || bottomRow <= topRow) return false;
        if (!AnyNear(mx, my)) return false;
        float limit = topRow + headFraction * (bottomRow - topRow);
        return my <= limit + dilatePixels * maskSide / 256f;
    }

    bool ToMask(Vector2 imagePoint, out float mx, out float my)
    {
        mx = my = 0f;
        if (mask == null || maskSide <= 0 || cropSide <= 0f) return false;
        mx = (imagePoint.x * imageSize - cropLeft) / cropSide * maskSide;
        my = (imagePoint.y * imageSize - cropTop) / cropSide * maskSide;
        return mx >= -maskSide && my >= -maskSide && mx < 2 * maskSide && my < 2 * maskSide;
    }

    bool AnyNear(float mx, float my)
    {
        int r = Mathf.Max(0, Mathf.RoundToInt(dilatePixels * maskSide / 256f));
        int cx = Mathf.FloorToInt(mx), cy = Mathf.FloorToInt(my);
        for (int dy = -r; dy <= r; dy++)
        {
            int y = cy + dy;
            if (y < 0 || y >= maskSide) continue;
            for (int dx = -r; dx <= r; dx++)
            {
                int x = cx + dx;
                if (x < 0 || x >= maskSide) continue;
                if (mask[y * maskSide + x] != 0) return true;
            }
        }
        return false;
    }

    void OnDestroy()
    {
        if (worker != null) worker.Dispose();
    }
}
