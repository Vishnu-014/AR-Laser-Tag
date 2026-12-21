using System.Collections.Generic;
using UnityEngine;

// M4: stable person tracks over time.
//
// The detector gives a fresh list of boxes a few times a second with no memory.
// This class gives each person a track number that stays the same from one
// detection to the next, smooths the colour numbers of their clothes over
// several detections, estimates how fast they move (to cover the detector's
// delay when aiming) and keeps a track alive for a short time when the person
// is briefly hidden (cover, another person in front).
//
// Plain C# class (no scene object). Boxes are viewport-normalised (0..1,
// origin top-left), the same as PersonDetectionManager.
public sealed class PersonTracker
{
    public sealed class Track
    {
        public int id;
        public Rect box;                 // last detected box
        public Vector2 velocity;         // box centre, viewport units per second
        public float firstSeen, lastSeen;
        public int updates;              // how many detections matched this track

        // clothes: running average of shirt + trousers Lab numbers
        public float[] sig = new float[6];
        public int sigCount;

        // identity (who this person is), decided by PersonTargeting
        public int identityId = -1;      // -1 = unknown
        public float identityDistance = float.MaxValue;
        public int pendingId = -1;
        public int pendingCount;
        public int unknownCount;
        public string reason = "";       // why unknown / refused
    }

    public float matchIoU = 0.25f;       // minimum overlap to call it the same person
    public float maxMissingSeconds = 1.2f;   // track survives this long without a detection
    public float sigSmoothing = 0.35f;   // weight of the newest colour reading

    readonly List<Track> tracks = new List<Track>();
    int nextId = 1;

    public List<Track> Tracks { get { return tracks; } }

    public void Clear()
    {
        tracks.Clear();
    }

    // boxes: this detection round. sigs[i] is the six colour numbers for box i, or null.
    public void Update(IList<Rect> boxes, IList<float[]> sigs, float now)
    {
        // 1. drop tracks that were missing for too long
        for (int i = tracks.Count - 1; i >= 0; i--)
            if (now - tracks[i].lastSeen > maxMissingSeconds) tracks.RemoveAt(i);

        // 2. greedy matching: best overlaps first
        var pairs = new List<KeyValuePair<float, int>>();   // (iou, trackIndex * 1000 + boxIndex)
        for (int t = 0; t < tracks.Count; t++)
        {
            Rect predicted = Predict(tracks[t], now);
            for (int b = 0; b < boxes.Count; b++)
            {
                float iou = IoU(predicted, boxes[b]);
                if (iou >= matchIoU) pairs.Add(new KeyValuePair<float, int>(iou, t * 1000 + b));
            }
        }
        pairs.Sort((x, y) => y.Key.CompareTo(x.Key));

        var trackUsed = new bool[tracks.Count];
        var boxUsed = new bool[boxes.Count];
        foreach (var p in pairs)
        {
            int t = p.Value / 1000, b = p.Value % 1000;
            if (trackUsed[t] || boxUsed[b]) continue;
            trackUsed[t] = boxUsed[b] = true;
            Apply(tracks[t], boxes[b], sigs != null ? sigs[b] : null, now);
        }

        // 3. unmatched boxes become new tracks
        for (int b = 0; b < boxes.Count; b++)
        {
            if (boxUsed[b]) continue;
            var tr = new Track { id = nextId++, box = boxes[b], firstSeen = now, lastSeen = now, updates = 1 };
            if (sigs != null && sigs[b] != null) { System.Array.Copy(sigs[b], tr.sig, 6); tr.sigCount = 1; }
            tracks.Add(tr);
        }
    }

    void Apply(Track t, Rect newBox, float[] sig, float now)
    {
        float dt = Mathf.Max(0.05f, now - t.lastSeen);
        Vector2 v = (newBox.center - t.box.center) / dt;
        v = Vector2.ClampMagnitude(v, 1.5f);   // at most 1.5 screens per second
        t.velocity = t.updates > 1 ? Vector2.Lerp(t.velocity, v, 0.5f) : v * 0.5f;
        t.box = newBox;
        t.lastSeen = now;
        t.updates++;

        if (sig != null)
        {
            if (t.sigCount == 0) System.Array.Copy(sig, t.sig, 6);
            else for (int k = 0; k < 6; k++) t.sig[k] = Mathf.Lerp(t.sig[k], sig[k], sigSmoothing);
            t.sigCount++;
        }
    }

    // Where the person probably is now: last box moved along its velocity.
    public static Rect Predict(Track t, float now)
    {
        float dt = Mathf.Clamp(now - t.lastSeen, 0f, 1.0f);
        Vector2 shift = Vector2.ClampMagnitude(t.velocity * dt, 0.35f);
        return new Rect(t.box.x + shift.x, t.box.y + shift.y, t.box.width, t.box.height);
    }

    public static float IoU(Rect a, Rect b)
    {
        float xMin = Mathf.Max(a.xMin, b.xMin), yMin = Mathf.Max(a.yMin, b.yMin);
        float xMax = Mathf.Min(a.xMax, b.xMax), yMax = Mathf.Min(a.yMax, b.yMax);
        float inter = Mathf.Max(0f, xMax - xMin) * Mathf.Max(0f, yMax - yMin);
        float union = a.width * a.height + b.width * b.height - inter;
        return union > 0f ? inter / union : 0f;
    }
}

// M3 (approximate): which points inside a person box are really "body".
//
// A person box is a rectangle, but a person is not: the top corners (beside
// the head) and the gaps beside the legs are background. This describes a
// body outline (head, shoulders/torso, legs) in box coordinates, so a shot at
// the empty corner of a box is a miss. It is a fixed outline, NOT a measured
// mask: it does not know about arms out to the side, crouching, or cover. A
// real segmentation model (see PROJECT_PLAN.md, M3) would replace this.
public static class BodyShape
{
    // u, v: position inside the box, 0..1, origin top-left.
    // forgiveness: grows the outline (fraction of box size) to absorb detector delay.
    public static bool Contains(float u, float v, float forgiveness)
    {
        if (u < -forgiveness || u > 1f + forgiveness || v < -forgiveness || v > 1f + forgiveness) return false;
        float dx = Mathf.Abs(u - 0.5f);

        if (v < 0.18f)           // head: an ellipse
        {
            float ex = dx / (0.20f + forgiveness);
            float ey = (v - 0.09f) / (0.09f + forgiveness);
            return ex * ex + ey * ey <= 1f;
        }
        if (v < 0.22f) return dx <= 0.12f + forgiveness;      // neck
        if (v < 0.58f) return dx <= 0.46f + forgiveness;      // shoulders, arms, torso
        return dx <= 0.30f + forgiveness;                     // legs
    }

    // Is the point on the head? Same head ellipse as the body outline.
    public static bool HeadContainsPoint(Rect box, Vector2 point, float forgiveness)
    {
        if (box.width <= 0f || box.height <= 0f) return false;
        float u = (point.x - box.xMin) / box.width, v = (point.y - box.yMin) / box.height;
        float ex = Mathf.Abs(u - 0.5f) / (0.20f + forgiveness);
        float ey = (v - 0.09f) / (0.09f + forgiveness);
        return ex * ex + ey * ey <= 1f;
    }

    public static bool ContainsPoint(Rect box, Vector2 point, float forgiveness)
    {
        if (box.width <= 0f || box.height <= 0f) return false;
        return Contains((point.x - box.xMin) / box.width, (point.y - box.yMin) / box.height, forgiveness);
    }
}
