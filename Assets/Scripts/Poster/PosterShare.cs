using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;

// Pick the shared picture at game start.
//
//   HOST:  tap SET POSTER, put any detailed poster or object inside the square,
//          tap CAPTURE. The photo is checked by ARCore, then shared.
//   OTHER PHONES: download it automatically after JOIN (nothing to tap).
//   EVERYONE: tap SCAN PICTURE and aim at the poster. All phones then use the
//          poster as the same zero point (see ImageCalibrator).
//
// The photo is kept in memory only. It is sent only to phones that asked the
// host for it over the local Wi-Fi, and it is never saved to storage.
//
// Messages (same UDP socket as NetManager):
//   PREQ|id                       client -> host: "do you have a poster? (I have id)"
//   PHDR|id|chunks|widthMm|bytes  host -> client: "this is the poster"
//   PNEED|id|i,j,k                client -> host: "send me these chunks"
//   PCH|id|index|base64           host -> client: one chunk of the JPEG
//   PDONE|id                      client -> host: "I have it and ARCore accepted it"
public class PosterShare : MonoBehaviour
{
    [Header("Scene references")]
    public NetManager net;
    public ImageCalibrator calibrator;
    public ARCameraManager cameraManager;
    public Camera viewCamera;
    public RectTransform frameGuide;   // square outline shown while framing
    public Text setPosterLabel;
    public Text widthLabel;

    [Header("Buttons")]
    // Off by default: calibrate with the CALIBRATE button (stand together and tap).
    // Tick this in the Inspector to show SET POSTER / WIDTH / SCAN PICTURE again.
    public bool showPosterTools = false;

    [Header("Photo")]
    public float frameFraction = 0.9f; // square side as a share of the screen's shorter side
    public int maxPhotoSide = 640;
    public int jpegQuality = 75;
    public int maxJpegBytes = 120000;
    public bool sensorOrientationIs270;

    const int ChunkBytes = 660;        // raw bytes per packet (about 880 characters as Base64)
    const int NeedPerRequest = 50;
    static readonly float[] WidthsMeters = { 0f, 0.3f, 0.4f, 0.5f, 0.6f, 0.8f, 1.0f, 1.5f };

    // ----- host: the poster being served -----
    int servedId;
    float servedWidth;
    int servedBytes;
    string[] servedChunks;
    readonly HashSet<string> readyClients = new HashSet<string>();

    // ----- client: the poster being received -----
    int rxId, rxTotal, rxBytes, rxCount;
    float rxWidth;
    string[] rxChunks;
    bool rxComplete;
    float pollTimer;

    int widthIndex;
    bool framing;
    bool busy;

    void OnEnable()
    {
        if (net != null) net.ExtraMessage += OnMessage;
    }

    void OnDisable()
    {
        if (net != null) net.ExtraMessage -= OnMessage;
    }

    void Start()
    {
        if (cameraManager == null) cameraManager = FindAnyObjectByType<ARCameraManager>();
        if (viewCamera == null && cameraManager != null) viewCamera = cameraManager.GetComponent<Camera>();
        if (frameGuide != null) frameGuide.gameObject.SetActive(false);
        RefreshLabels();

        if (!showPosterTools)
        {
            HideButton("ScanButton");
            HideButton("WidthButton");
            HideButton("SetPosterButton");
        }
    }

    static void HideButton(string objectName)
    {
        GameObject go = GameObject.Find(objectName);
        if (go != null) go.SetActive(false);
    }

    // ---------- buttons ----------

    // SET POSTER (host). First tap: show the square. Second tap: take the photo.
    public void OnSetPosterPressed()
    {
        if (net == null || calibrator == null) return;
        if (net.CurrentRole != NetManager.Role.Host)
        {
            net.extraStatus = "Only the HOST picks the poster. Tap HOST first.";
            return;
        }
        if (busy) return;

        if (!framing)
        {
            framing = true;
            ShowFrame(true);
            SetPosterText("CAPTURE");
            net.extraStatus = "Fit the poster inside the square, hold still, tap CAPTURE.";
            return;
        }

        framing = false;
        ShowFrame(false);
        SetPosterText("SET POSTER");
        Capture();
    }

    // WIDTH: cycles AUTO, 30, 40, 50, 60, 80, 100, 150 cm.
    // Choose a size only if the poster's real width equals the square's width
    // (poster edges touching the square). Otherwise leave AUTO.
    public void OnWidthPressed()
    {
        widthIndex = (widthIndex + 1) % WidthsMeters.Length;
        RefreshLabels();
    }

    // ---------- host: capture, check, serve ----------

    void Capture()
    {
        busy = true;
        string err;
        Texture2D photo = PosterCapture.CaptureSquare(cameraManager, ViewportRect(),
            sensorOrientationIs270, frameFraction, maxPhotoSide, out err);
        if (photo == null)
        {
            busy = false;
            net.extraStatus = err;
            return;
        }

        byte[] jpg = EncodeSmall(photo);
        Destroy(photo);

        // The host also uses the decoded JPEG, so every phone tracks identical pixels.
        var decoded = new Texture2D(2, 2, TextureFormat.RGB24, false);
        if (jpg == null || !decoded.LoadImage(jpg))
        {
            busy = false;
            Destroy(decoded);
            net.extraStatus = "Could not prepare the photo. Try again.";
            return;
        }

        float width = WidthsMeters[widthIndex];
        int newId = UnityEngine.Random.Range(1, int.MaxValue);
        net.extraStatus = "Checking the poster...";

        bool started = calibrator.AddPoster(decoded, width, "RoomPoster" + newId, (ok, why) =>
        {
            busy = false;
            Destroy(decoded);
            if (!ok)
            {
                net.extraStatus = "Poster not usable: " + why +
                                  " Move closer so it fills the square, or pick a more detailed one.";
                return;
            }
            StartServing(newId, width, jpg);
        });
        if (!started) busy = false;   // AddPoster already reported why
    }

    byte[] EncodeSmall(Texture2D tex)
    {
        int q = Mathf.Clamp(jpegQuality, 30, 95);
        byte[] bytes = tex.EncodeToJPG(q);
        while (bytes != null && bytes.Length > maxJpegBytes && q > 35)
        {
            q -= 10;
            bytes = tex.EncodeToJPG(q);
        }
        return bytes;
    }

    void StartServing(int id, float width, byte[] jpg)
    {
        int total = (jpg.Length + ChunkBytes - 1) / ChunkBytes;
        var chunks = new string[total];
        for (int i = 0; i < total; i++)
        {
            int start = i * ChunkBytes;
            int len = Mathf.Min(ChunkBytes, jpg.Length - start);
            chunks[i] = Convert.ToBase64String(jpg, start, len);
        }

        servedId = id;
        servedWidth = width;
        servedBytes = jpg.Length;
        servedChunks = chunks;
        readyClients.Clear();

        net.extraStatus = "Poster ready (" + (jpg.Length / 1024) + " KB). Other phones download it by themselves. " +
                          "Everyone tap SCAN PICTURE and aim at the poster.";
    }

    // ---------- messages ----------

    void OnMessage(string[] p, IPEndPoint from)
    {
        if (net == null || p.Length == 0) return;
        bool host = net.CurrentRole == NetManager.Role.Host;
        bool client = net.CurrentRole == NetManager.Role.Client &&
                      net.HostEndpoint != null && from.Equals(net.HostEndpoint);

        switch (p[0])
        {
            case "PREQ":
                if (host && servedChunks != null) SendHeader(from);
                break;

            case "PNEED":
                if (host && servedChunks != null && p.Length >= 3 && ParseInt(p[1]) == servedId)
                {
                    foreach (string s in p[2].Split(','))
                    {
                        int i;
                        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out i) &&
                            i >= 0 && i < servedChunks.Length)
                        {
                            net.SendMessage("PCH|" + servedId + "|" + i + "|" + servedChunks[i], from);
                        }
                    }
                }
                break;

            case "PDONE":
                if (host && p.Length >= 2 && ParseInt(p[1]) == servedId)
                {
                    readyClients.Add(from.ToString());
                    net.extraStatus = "Poster shared. Phones ready: " + readyClients.Count +
                                      ". Everyone tap SCAN PICTURE and aim at the poster.";
                }
                break;

            case "PHDR":
                if (client) HandleHeader(p);
                break;

            case "PCH":
                if (client) HandleChunk(p);
                break;
        }
    }

    void SendHeader(IPEndPoint to)
    {
        net.SendMessage("PHDR|" + servedId + "|" + servedChunks.Length + "|" +
                        Mathf.RoundToInt(servedWidth * 1000f) + "|" + servedBytes, to);
    }

    // ---------- client: download ----------

    void HandleHeader(string[] p)
    {
        if (p.Length < 5) return;
        int id = ParseInt(p[1]), total = ParseInt(p[2]), widthMm = ParseInt(p[3]), bytes = ParseInt(p[4]);
        if (id <= 0 || total <= 0 || total > 2000 || bytes <= 0 || bytes > 400000 || widthMm < 0) return;
        if (id == rxId) return;   // already downloading or finished this one

        rxId = id;
        rxTotal = total;
        rxBytes = bytes;
        rxWidth = widthMm / 1000f;
        rxChunks = new string[total];
        rxCount = 0;
        rxComplete = false;
        net.extraStatus = "Downloading the poster...";
        SendNeed();
        pollTimer = 0.3f;
    }

    void HandleChunk(string[] p)
    {
        if (p.Length < 4 || rxChunks == null || rxComplete) return;
        int id = ParseInt(p[1]), idx = ParseInt(p[2]);
        if (id != rxId || idx < 0 || idx >= rxChunks.Length || rxChunks[idx] != null) return;

        rxChunks[idx] = p[3];
        rxCount++;
        if (rxCount < rxTotal)
        {
            net.extraStatus = "Downloading the poster " + rxCount + "/" + rxTotal;
            return;
        }
        Assemble();
    }

    void Assemble()
    {
        rxComplete = true;
        byte[] jpg;
        try
        {
            using (var ms = new MemoryStream())
            {
                foreach (string c in rxChunks)
                {
                    byte[] b = Convert.FromBase64String(c);
                    ms.Write(b, 0, b.Length);
                }
                jpg = ms.ToArray();
            }
        }
        catch (FormatException)
        {
            RestartDownload("Poster download was damaged. Trying again...");
            return;
        }
        if (jpg.Length != rxBytes)
        {
            RestartDownload("Poster download was incomplete. Trying again...");
            return;
        }

        var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
        if (!tex.LoadImage(jpg))
        {
            Destroy(tex);
            RestartDownload("Could not read the poster. Trying again...");
            return;
        }

        int id = rxId;
        net.extraStatus = "Checking the poster...";
        bool started = calibrator.AddPoster(tex, rxWidth, "RoomPoster" + id, (ok, why) =>
        {
            Destroy(tex);
            if (!ok)
            {
                net.extraStatus = "This phone cannot use the poster: " + why;
                return;
            }
            net.extraStatus = "Poster ready. Tap SCAN PICTURE and aim at the poster.";
            net.SendMessage("PDONE|" + id, net.HostEndpoint);
        });
        if (!started) Destroy(tex);
    }

    void RestartDownload(string status)
    {
        rxId = 0;   // the next PREQ fetches the header again
        rxChunks = null;
        rxComplete = false;
        net.extraStatus = status;
    }

    void SendNeed()
    {
        if (rxChunks == null || net.HostEndpoint == null) return;
        var sb = new StringBuilder();
        int n = 0;
        for (int i = 0; i < rxChunks.Length && n < NeedPerRequest; i++)
        {
            if (rxChunks[i] != null) continue;
            if (n > 0) sb.Append(',');
            sb.Append(i);
            n++;
        }
        if (n == 0) return;
        net.SendMessage("PNEED|" + rxId + "|" + sb, net.HostEndpoint);
    }

    void Update()
    {
        if (net == null || net.CurrentRole != NetManager.Role.Client || net.HostEndpoint == null) return;

        pollTimer -= Time.deltaTime;
        if (pollTimer > 0f) return;

        if (rxId == 0)
        {
            pollTimer = 1f;
            net.SendMessage("PREQ|0", net.HostEndpoint);   // is there a poster yet?
        }
        else if (!rxComplete)
        {
            pollTimer = 0.3f;
            SendNeed();                                    // ask for missing pieces
        }
        else
        {
            pollTimer = 3f;
            net.SendMessage("PREQ|" + rxId, net.HostEndpoint);   // host picked a new one?
        }
    }

    // ---------- helpers ----------

    Rect ViewportRect()
    {
        return viewCamera != null ? viewCamera.pixelRect : new Rect(0f, 0f, Screen.width, Screen.height);
    }

    void ShowFrame(bool on)
    {
        if (frameGuide == null) return;
        frameGuide.gameObject.SetActive(on);
        if (!on) return;

        Rect vp = ViewportRect();
        float side = frameFraction * Mathf.Min(vp.width, vp.height);
        Canvas canvas = frameGuide.GetComponentInParent<Canvas>();
        float scale = canvas != null && canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
        frameGuide.anchoredPosition = Vector2.zero;
        frameGuide.sizeDelta = new Vector2(side / scale, side / scale);
    }

    void SetPosterText(string text)
    {
        if (setPosterLabel != null) setPosterLabel.text = text;
    }

    void RefreshLabels()
    {
        if (widthLabel == null) return;
        float w = WidthsMeters[widthIndex];
        widthLabel.text = "WIDTH: " + (w <= 0f ? "AUTO" : Mathf.RoundToInt(w * 100f) + " cm");
    }

    static int ParseInt(string s)
    {
        int v;
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : -1;
    }
}
