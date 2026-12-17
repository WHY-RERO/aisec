using System;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;
using SIPSorceryMedia.Encoders.Codecs;

namespace AiSec;

internal sealed class RemoteSession : IDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan KeyFrameInterval = TimeSpan.FromSeconds(2);
    private static readonly string[] Stun = ["stun:stun.l.google.com:19302", "stun:stun.cloudflare.com:3478"];

    private readonly RTCPeerConnection connection;
    private readonly CancellationTokenSource stop = new();
    private readonly ScreenCapture capture = new();
    private readonly object inputGate = new();
    private RTCDataChannel control;
    private int heldButtons, started;
    private long lastContact;
    private int display = -1, maxWidth = 1280, kbps = 1500, fps = 20, ended;
    private volatile bool reconfigure, keyFrameRequested;

    private static readonly string TracePath = Environment.GetEnvironmentVariable("AISEC_TRACE");
    private static void Trace(string line)
    {
        if (TracePath == null) return;
        try { System.IO.File.AppendAllText(TracePath, $"{DateTime.Now:HH:mm:ss.fff} {line}\n"); } catch (System.IO.IOException) { }
    }

    public string Id { get; }
    public PhoneIdentity Phone { get; }
    public bool IsConnected { get; private set; }

    public event Action<string> Ended;
    public event Action Connected;

    public RemoteSession(string id, PhoneIdentity phone)
    {
        Id = id;
        Phone = phone;
        var servers = Stun.Select(url => new RTCIceServer { urls = url }).ToList();
        var relay = Environment.GetEnvironmentVariable("TURN_URL")?.Trim();
        var user = Environment.GetEnvironmentVariable("TURN_USER");
        var password = Environment.GetEnvironmentVariable("TURN_PASSWORD");
        if (Uri.TryCreate(relay, UriKind.Absolute, out var uri) && uri.Scheme is "turn" or "turns" &&
            !string.IsNullOrWhiteSpace(user) && !string.IsNullOrEmpty(password))
            servers.Add(new RTCIceServer { urls = relay, username = user, credential = password });
        connection = new RTCPeerConnection(new RTCConfiguration
        {
            iceServers = servers,
        });
        connection.addTrack(new MediaStreamTrack(new VideoFormat(VideoCodecsEnum.VP8, 96), MediaStreamStatusEnum.SendOnly));
        connection.ondatachannel += OnChannel;
        connection.onconnectionstatechange += state =>
        {
            Trace("connection " + state);
            if (state is RTCPeerConnectionState.failed or RTCPeerConnectionState.closed) End("Bağlantı koptu.");
            else if (state == RTCPeerConnectionState.disconnected) _ = EndUnlessRecovered();
        };
        connection.OnReceiveReport += (_, media, report) =>
        {
            if (media == SDPMediaTypesEnum.video &&
                report.Feedback?.Header?.PayloadFeedbackMessageType is PSFBFeedbackTypesEnum.PLI or PSFBFeedbackTypesEnum.FIR)
                keyFrameRequested = true;
        };
        _ = Task.Delay(ConnectTimeout, stop.Token).ContinueWith(t =>
        {
            if (!t.IsCanceled && !IsConnected) End("Telefonla doğrudan bağlantı kurulamadı.");
        }, TaskScheduler.Default);
    }

    public async Task<string> Answer(string offer)
    {
        var result = connection.setRemoteDescription(new RTCSessionDescriptionInit { type = RTCSdpType.offer, sdp = offer });
        if (result != SetDescriptionResultEnum.OK) throw new InvalidOperationException("Teklif geçersiz: " + result);
        var gathered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.onicegatheringstatechange += state => { if (state == RTCIceGatheringState.complete) gathered.TrySetResult(); };
        await connection.setLocalDescription(connection.createAnswer());
        if (connection.iceGatheringState != RTCIceGatheringState.complete)
            await Task.WhenAny(gathered.Task, Task.Delay(TimeSpan.FromSeconds(12), stop.Token));
        return connection.createAnswer().sdp;
    }

    private async Task EndUnlessRecovered()
    {
        await Task.Delay(TimeSpan.FromSeconds(12));
        if (connection.connectionState == RTCPeerConnectionState.disconnected) End("Bağlantı koptu.");
    }

    private void OnChannel(RTCDataChannel opened)
    {
        control = opened;
        opened.onmessage += (_, protocol, data) => OnMessage(protocol, data);
        opened.onclose += () => { Trace("control closed"); End("Telefon bağlantıyı kapattı."); };
        if (opened.readyState == RTCDataChannelState.open) Start();
        else opened.onopen += Start;
    }

    private void Start()
    {
        if (Interlocked.Exchange(ref started, 1) != 0 || Volatile.Read(ref ended) != 0) return;
        Interlocked.Exchange(ref lastContact, Environment.TickCount64);
        IsConnected = true;
        Connected?.Invoke();
        SendHello();
        _ = Task.Run(VideoLoop);
    }

    private void SendHello()
    {
        var displays = ScreenCapture.Displays();
        if (display < 0 || display >= displays.Count) display = displays.FirstOrDefault(d => d.Primary)?.Index ?? 0;
        var list = new JsonArray();
        foreach (var d in displays)
            list.Add(new JsonObject { ["i"] = d.Index, ["name"] = d.Name, ["w"] = d.Bounds.Width, ["h"] = d.Bounds.Height });
        SendJson(new JsonObject
        {
            ["t"] = "hello", ["name"] = PairingAcceptance.ComputerName(), ["version"] = Updater.Current.ToString(),
            ["displays"] = list, ["display"] = display,
        });
    }

    private async Task VideoLoop()
    {
        Vp8Codec encoder = null;
        int encodedWidth = 0, encodedHeight = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var lastFrame = TimeSpan.Zero;
        var lastKey = -KeyFrameInterval;
        byte[] previous = [], scratch = [];
        var wasLocked = false;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                if (Environment.TickCount64 - Interlocked.Read(ref lastContact) >= 15000)
                {
                    End("Telefondan yanıt alınamadı.");
                    break;
                }
                var frameStart = clock.Elapsed;
                try
                {
                    var displays = ScreenCapture.Displays();
                    var bounds = displays[Math.Clamp(display, 0, displays.Count - 1)].Bounds;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var pixels = capture.CaptureI420(bounds, maxWidth, ref scratch, out var width, out var height);
                    var captureMs = watch.ElapsedMilliseconds;
                    if (pixels == null)
                    {
                        if (!wasLocked) SendJson(new JsonObject { ["t"] = "state", ["locked"] = true });
                        wasLocked = true;
                        await Task.Delay(1000, stop.Token);
                        continue;
                    }
                    if (wasLocked) { SendJson(new JsonObject { ["t"] = "state", ["locked"] = false }); keyFrameRequested = true; }
                    wasLocked = false;
                    if (encoder == null || reconfigure || width != encodedWidth || height != encodedHeight)
                    {
                        encoder?.Dispose();
                        encoder = new Vp8Codec();
                        encoder.InitialiseEncoder((uint)width, (uint)height, (uint)kbps);
                        (encodedWidth, encodedHeight, reconfigure) = (width, height, false);
                        keyFrameRequested = true;
                    }
                    var key = keyFrameRequested || frameStart - lastKey >= KeyFrameInterval;
                    if (!key && pixels.AsSpan().SequenceEqual(previous))
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1.0 / fps), stop.Token);
                        continue;
                    }
                    (scratch, previous) = (previous, scratch);
                    watch.Restart();
                    var encoded = encoder.Encode(pixels, vpxmd.VpxImgFmt.VPX_IMG_FMT_I420, key);
                    var encodeMs = watch.ElapsedMilliseconds;
                    if (key) { lastKey = frameStart; keyFrameRequested = false; }
                    if (!stop.IsCancellationRequested && encoded is { Length: > 0 })
                    {
                        var elapsed = lastFrame == TimeSpan.Zero ? TimeSpan.FromSeconds(1.0 / fps) : frameStart - lastFrame;
                        connection.SendVideo((uint)Math.Max(1, elapsed.TotalSeconds * 90000), encoded);
                        lastFrame = frameStart;
                    }
                    Trace($"video {width}x{height} {encoded?.Length / 1024}KB capture {captureMs}ms encode {encodeMs}ms key {key}");
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or ApplicationException or AccessViolationException)
                {
                    Trace("video error " + e.Message);
                    encoder?.Dispose();
                    encoder = null;
                }
                var wait = TimeSpan.FromSeconds(1.0 / fps) - (clock.Elapsed - frameStart);
                await Task.Delay(wait > TimeSpan.FromMilliseconds(4) ? wait : TimeSpan.FromMilliseconds(4), stop.Token);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            encoder?.Dispose();
            capture.Dispose();
        }
    }

    private void SendJson(JsonObject message)
    {
        if (control?.readyState == RTCDataChannelState.open) control.send(message.ToJsonString());
    }

    private void OnMessage(DataChannelPayloadProtocols protocol, byte[] data)
    {
        if (ended != 0 || protocol != DataChannelPayloadProtocols.WebRTC_String || data.Length > 8192) return;
        JsonObject m;
        try { m = JsonNode.Parse(Encoding.UTF8.GetString(data)) as JsonObject; }
        catch (System.Text.Json.JsonException) { return; }
        if (m == null) return;
        
        lock (inputGate)
        {
            if (Volatile.Read(ref ended) != 0) return;
            Interlocked.Exchange(ref lastContact, Environment.TickCount64);
            switch (m.Text("t"))
            {
                case "ping":
                    SendJson(new JsonObject { ["t"] = "pong", ["id"] = m.Number("id") ?? 0 });
                    break;
                case "move":
                    MoveTo(CurrentBounds(), m);
                    break;
                case "button":
                    var button = (int)(m.Number("b") ?? 0);
                    if (button is < 0 or > 2) break;
                    var down = m["down"]?.GetValue<bool>() == true;
                    Native.Button(button, down);
                    if (down) heldButtons |= 1 << button;
                    else heldButtons &= ~(1 << button);
                    break;
                case "click":
                    MoveTo(CurrentBounds(), m);
                    for (var i = 0; i < Math.Clamp(m.Number("n") ?? 1, 1, 3); i++)
                    {
                        Native.Button((int)(m.Number("b") ?? 0), true);
                        Native.Button((int)(m.Number("b") ?? 0), false);
                    }
                    break;
                case "scroll":
                    Native.Scroll((int)(m.Number("dy") ?? 0), (int)(m.Number("dx") ?? 0));
                    break;
                case "text":
                    if (m.Text("s") is { Length: <= 1000 } text) Native.Type(text);
                    break;
                case "key":
                    var mods = (m["mods"] as JsonArray)?.Select(x => x?.GetValue<string>()).Where(x => x != null).ToList() ?? [];
                    Native.Press(m.Text("k") ?? "", mods);
                    break;
                case "display":
                    display = (int)(m.Number("i") ?? 0);
                    keyFrameRequested = true;
                    SendHello();
                    break;
                case "quality":
                    maxWidth = (int)Math.Clamp(m.Number("w") ?? 1280, 480, 2560);
                    var q = m.Number("q") ?? 55;
                    (kbps, fps) = q <= 40 ? (600, 15) : q <= 60 ? (1500, 20) : (q >= 85 ? 6500 : 4200, 16);
                    reconfigure = true;
                    break;
                case "lock":
                    History.Add("Uzaktan kilitlendi", Phone.Name);
                    Native.LockWorkStation();
                    break;
                case "displayoff":
                    History.Add("Ekran uzaktan kapatıldı", Phone.Name);
                    End("Ekran kapatıldı; oturum sona erdi.");
                    Native.DisplayOff();
                    break;
                case "mute":
                    History.Add("Ses uzaktan kapatıldı/açıldı", Phone.Name);
                    Native.Press("VolumeMute", []);
                    break;
                case "bye":
                    End("Telefon bağlantıyı kesti.");
                    break;
            }
        }
    }

    private System.Drawing.Rectangle CurrentBounds()
    {
        var displays = ScreenCapture.Displays();
        return displays[Math.Clamp(display, 0, displays.Count - 1)].Bounds;
    }

    private static void MoveTo(System.Drawing.Rectangle bounds, JsonObject m)
    {
        if (m["x"] is not JsonValue xv || m["y"] is not JsonValue yv ||
            !xv.TryGetValue<double>(out var x) || !yv.TryGetValue<double>(out var y)) return;
        Native.MoveTo(bounds.X + (int)Math.Round(Math.Clamp(x, 0, 1) * (bounds.Width - 1)),
            bounds.Y + (int)Math.Round(Math.Clamp(y, 0, 1) * (bounds.Height - 1)));
    }

    public void End(string reason)
    {
        if (Interlocked.Exchange(ref ended, 1) != 0) return;
        stop.Cancel();
        lock (inputGate)
        {
            for (int button = 0; button < 3; button++)
                if ((heldButtons & (1 << button)) != 0) Native.Button(button, false);
            heldButtons = 0;
        }
        try { SendJson(new JsonObject { ["t"] = "bye", ["reason"] = reason }); } catch (Exception) { }
        try { control?.close(); } catch (Exception) { }
        try { connection.close(); } catch (Exception) { }
        Ended?.Invoke(reason);
    }

    public void Dispose() => End("Oturum kapatıldı.");
}
