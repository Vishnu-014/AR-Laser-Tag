using UnityEngine;

// Lobby step for games with 3 or more players: point the centre ring at the
// player's shirt and tap CAPTURE, then the same for the trousers. Only six
// numbers (two colours) are kept. No picture is stored or sent. The numbers
// stay in memory while the app is open (so the scan is not repeated for every
// match) and are gone when the app is closed. They are never written to disk.
[DisallowMultipleComponent]
public sealed class ClothesScanner : MonoBehaviour
{
    public enum Step { Idle, Shirt, Pants, Done }

    public CameraFrameRing frameRing;
    public GameManager game;

    // Square in the middle of the screen (viewport, origin top-left).
    public Rect scanArea = new Rect(0.44f, 0.46f, 0.12f, 0.08f);

    [Tooltip("0 = off, 1 = full. Must match PersonTargeting.whiteBalance so scan and live colours are corrected the same way.")]
    [Range(0f, 1f)] public float whiteBalance = 0.7f;

    public Step CurrentStep { get; private set; } = Step.Idle;
    public string Message { get; private set; } = "";

    Vector3 shirt;

    void Awake()
    {
        if (frameRing == null) frameRing = FindAnyObjectByType<CameraFrameRing>();
        if (game == null) game = FindAnyObjectByType<GameManager>();
    }

    public void Begin()
    {
        CurrentStep = Step.Shirt;
        Message = "Point the ring at the SHIRT";
    }

    public void Cancel()
    {
        CurrentStep = Step.Idle;
        Message = "";
    }

    public void Capture()
    {
        if (CurrentStep != Step.Shirt && CurrentStep != Step.Pants) return;
        if (frameRing == null || game == null) return;

        float[] chw; Rect visible; float age;
        if (!frameRing.TryGet(-1, out chw, out visible, out age) || age > 2f)
        {
            Message = "Camera not ready. Wait a second and try again.";
            return;
        }

        Vector3 lab;
        Vector3 gain = ColourMath.FrameGains(chw, frameRing.Size, whiteBalance);
        if (!ColourMath.MedianLab(chw, frameRing.Size,
                CameraFrameRing.ViewportToImage(scanArea, visible), gain, out lab))
        {
            Message = "Could not read the colour. Try again.";
            return;
        }

        if (CurrentStep == Step.Shirt)
        {
            shirt = lab;
            CurrentStep = Step.Pants;
            Message = "Now point the ring at the TROUSERS";
            return;
        }

        var sig = new float[] { shirt.x, shirt.y, shirt.z, lab.x, lab.y, lab.z };
        game.SetMySignature(sig);
        CurrentStep = Step.Done;
        Message = "Clothes saved";
    }
}
