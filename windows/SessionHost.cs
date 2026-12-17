using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace AiSec;

internal sealed class SessionHost
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2.5);
    private readonly Uri service;
    private readonly Dictionary<string, DateTime> seenRequests = new();
    private string fingerprint;
    private CancellationTokenSource listening;

    public static SessionHost Current { get; private set; }
    public RemoteSession Active { get; private set; }
    public string Status { get; private set; } = "Servise bağlanılıyor…";

    public event Action Changed;

    public SessionHost(Uri service) => this.service = service;

    public void Start()
    {
        Current = this;
        if (!Settings.AllowRemote) { SetStatus("Uzaktan erişim durduruldu."); return; }
        if (listening != null) return;
        listening = new CancellationTokenSource();
        _ = Loop(listening.Token);
    }

    private async Task Loop(CancellationToken stop)
    {
        string room;
        try
        {
            using var key = ComputerIdentity.Open();
            fingerprint = SessionProtocol.Fingerprint(key.ExportSubjectPublicKeyInfo());
            room = SessionProtocol.BellRoom(fingerprint);
        }
        catch (CryptographicException) { SetStatus("Bilgisayar anahtarı açılamadı; uzaktan bağlantı kullanılamaz."); return; }

        while (!stop.IsCancellationRequested)
        {
            try
            {
                foreach (var line in await Rendezvous.Drain(service, room, stop))
                {
                    if (stop.IsCancellationRequested) return;
                    await Handle(line, stop);
                }
                if (stop.IsCancellationRequested) return;
                SetStatus(Settings.AllowRemote ? "Telefon bağlantılarını bekliyor." : "Uzaktan bağlantı kapalı.");
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            { if (stop.IsCancellationRequested) return; SetStatus("Servise ulaşılamıyor. Yeniden deneniyor…"); }
            try { await Task.Delay(PollInterval, stop); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task Handle(string message, CancellationToken stop)
    {
        var peek = SessionProtocol.Peek(message);
        var phone = ApprovedPhones.Find(peek?.Text("phone"));
        if (phone == null) return;
        var request = SessionProtocol.Open(message, SessionProtocol.RequestContext, phone.Key);
        if (request == null) { History.Add("İmzası doğrulanamayan istek yok sayıldı", phone.Name); return; }
        var id = request.Text("session");
        var sent = request.Number("time");
        if (request.Text("computer") != fingerprint || !SessionProtocol.IsSessionId(id) || seenRequests.ContainsKey(id) ||
            sent == null || Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - sent.Value) > SessionProtocol.MaxClockSkew.TotalSeconds)
            return;
        foreach (var old in seenRequests.Where(p => DateTime.UtcNow - p.Value > TimeSpan.FromMinutes(30)).Select(p => p.Key).ToList())
            seenRequests.Remove(old);
        seenRequests[id] = DateTime.UtcNow;

        switch (request.Text("type"))
        {
            case "revoke":
                ApprovedPhones.Remove(phone.Fingerprint);
                History.Add("Telefon eşleşmeyi kendisi kaldırdı", phone.Name);
                EndIfPhone(phone.Fingerprint, "Telefon eşleşmeyi kaldırdı.");
                break;
            case "connect":
                await Connect(id, phone, request.Text("offer"), stop);
                break;
        }
    }

    private async Task Connect(string id, PhoneIdentity phone, string offer, CancellationToken stop)
    {
        if (!Settings.AllowRemote)
        {
            History.Add("Bağlantı isteği reddedildi (uzaktan erişim kapalı)", phone.Name);
            await Reply(id, phone, "denied", null);
            return;
        }
        if (Active != null)
        {
            await Reply(id, phone, "busy", null);
            return;
        }
        var session = new RemoteSession(id, phone);
        string answer;
        try { answer = await session.Answer(offer ?? ""); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException)
        {
            session.Dispose();
            History.Add("Bağlantı teklifi işlenemedi", phone.Name);
            await Reply(id, phone, "error", null);
            return;
        }
        if (stop.IsCancellationRequested || !Settings.AllowRemote || ApprovedPhones.Find(phone.Fingerprint) == null)
        {
            session.Dispose();
            return;
        }
        Active = session;
        var ui = System.Windows.Application.Current.Dispatcher;
        session.Connected += () => ui.BeginInvoke(() => { History.Add("Uzak oturum bağlandı", phone.Name); Changed?.Invoke(); });
        session.Ended += reason => ui.BeginInvoke(() =>
        {
            if (Active != session) return;
            Active = null;
            if (session.IsConnected) PauseListener();
            Native.KeepAwake(false);
            History.Add("Uzak oturum sona erdi: " + reason, phone.Name);
            Changed?.Invoke();
        });
        History.Add("Uzak oturum isteği kabul edildi", phone.Name);
        Native.KeepAwake(true);
        Changed?.Invoke();
        try { await Reply(id, phone, "answer", answer); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or CryptographicException)
        { session.End("Yanıt telefona iletilemedi."); }
    }

    private async Task Reply(string id, PhoneIdentity phone, string type, string answer)
    {
        var payload = new JsonObject
        {
            ["type"] = type, ["session"] = id, ["phone"] = phone.Fingerprint, ["computer"] = fingerprint,
            ["name"] = PairingAcceptance.ComputerName(),
        };
        if (answer != null) payload["answer"] = answer;
        string sealedReply;
        using (var key = ComputerIdentity.Open()) sealedReply = SessionProtocol.Seal(key, SessionProtocol.AnswerContext, payload);
        await Rendezvous.Write(service, id, "accept", sealedReply, CancellationToken.None);
    }

    public void Disconnect(string reason)
    {
        PauseListener();
        Active?.End(reason);
    }

    public void Stop()
    {
        listening?.Cancel();
        listening = null;
        Active?.End("Bilgisayardaki uygulama kapatıldı.");
        Native.KeepAwake(false);
    }

    private void PauseListener()
    {
        Settings.AllowRemote = false;
        listening?.Cancel();
        listening = null;
        SetStatus("Uzaktan erişim durduruldu. Yeni bağlantı için erişimi açın.");
    }

    public void EndIfPhone(string phoneFingerprint, string reason)
    {
        if (Active?.Phone.Fingerprint == phoneFingerprint) Active.End(reason);
    }

    private void SetStatus(string status)
    {
        if (Status == status) return;
        Status = status;
        Changed?.Invoke();
    }
}
