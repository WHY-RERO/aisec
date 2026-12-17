using System;
using AiSec;
using System.Security.Cryptography;
using System.Text;

var clock = new TestClock();
var invitation = new PairingInvitation(clock);
void Check(bool valid, string name)
{
    if (!valid) throw new Exception(name);
    Console.WriteLine(name);
}
var oldCode = invitation.Issue();
var code = invitation.Issue();
Check(!invitation.TryConsume(oldCode), "Önceki kod kapandı.");
Check(!invitation.TryConsume(new string('Z',32)), "Bozuk kod reddedildi.");
Check(invitation.TryConsume(code) && !invitation.TryConsume(code), "Kod tek kullanımlık.");
code = invitation.Issue();
invitation.Cancel();
Check(!invitation.TryConsume(code), "İptal geçerli.");
code = invitation.Issue();
clock.Now = PairingInvitation.Lifetime.Ticks - 1;
Check(invitation.Remaining == TimeSpan.FromTicks(1), "Süre sınırından önce açık.");
clock.Now++;
Check(!invitation.TryConsume(code), "Süre sınırında kapalı.");

using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var fields = Convert.ToBase64String(Encoding.UTF8.GetBytes("Test telefonu")) + "." + Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
code = invitation.Issue();
var signed = key.SignData(Encoding.ASCII.GetBytes("AISEC-PAIR-1." + code + "." + fields),
    HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
var response = fields + "." + Convert.ToBase64String(signed);
var phone = PhoneIdentity.Verify(code, response);
Check(phone?.Name == "Test telefonu" && phone.Fingerprint == Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo())), "İmza ve telefon kimliği doğrulandı.");
Check(PhoneIdentity.Verify(code, "QQ==" + response[response.IndexOf('.')..]) == null, "Değiştirilmiş ad reddedildi.");
Check(PhoneIdentity.Verify(invitation.Issue(), response) == null, "Başka davette imza reddedildi.");
Check(PhoneIdentity.Verify(code, "QQ==.AA==.AA==") == null, "Bozuk anahtar reddedildi.");

using var computerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var acceptance = PairingAcceptance.Create(computerKey, code, phone, "Çalışma masası");
var computer = PairingAcceptance.Verify(code, phone.Fingerprint, acceptance);
Check(computer?.Name == "Çalışma masası" &&
      computer.Key.AsSpan().SequenceEqual(computerKey.ExportSubjectPublicKeyInfo()), "Bilgisayar kabulü doğrulandı.");
Check(PairingAcceptance.Verify(code, new string('0', 64), acceptance) == null, "Başka telefon için kabul reddedildi.");
Check(PairingAcceptance.Verify(invitation.Issue(), phone.Fingerprint, acceptance) == null, "Başka davette kabul reddedildi.");
Check(PhoneIdentity.Verify(code, acceptance) == null && PairingAcceptance.Verify(code, phone.Fingerprint, response) == null,
    "Telefon yanıtı ve bilgisayar kabulü birbirinin yerine geçmiyor.");
Check(Rendezvous.Room("00112233445566778899AABBCCDDEEFF") == "B67E14EE87084FA265772C6CE418D5A6", "Oda adı test vektörü eşleşti.");

clock.Now = 0;
var mailbox = new PairingMailbox(clock);
var room = Rendezvous.Room(code);
Check(mailbox.Read(room, "response") == null, "Boş oda yanıt vermiyor.");
Check(mailbox.Write(room, "response", response) == PairingMailbox.Result.Stored &&
      mailbox.Write(room, "response", "başka") == PairingMailbox.Result.Exists &&
      mailbox.Read(room, "response") == response, "Yanıt bir kez yazılıyor.");
Check(mailbox.Write(room, "other", "x") == PairingMailbox.Result.Invalid &&
      mailbox.Write(room, "accept", new string('a', PairingMailbox.MaxMessage + 1)) == PairingMailbox.Result.Invalid &&
      mailbox.Write(room, "accept", "") == PairingMailbox.Result.Invalid, "Geçersiz alan ve boyut reddedildi.");
Check(mailbox.Write(room, "accept", acceptance) == PairingMailbox.Result.Stored &&
      mailbox.Read(room, "accept") == acceptance && mailbox.Read(room, "response") == null, "Kabul okununca oda kapanıyor.");
mailbox.Write(room, "response", response);
clock.Now = PairingMailbox.Lifetime.Ticks;
Check(mailbox.Read(room, "response") == null && mailbox.Count == 0, "Süresi dolan oda siliniyor.");
for (var i = 0; i < PairingMailbox.MaxRooms; i++) mailbox.Write(i.ToString("X32"), "response", "x");
Check(mailbox.Write(room, "response", response) == PairingMailbox.Result.Full, "Oda sınırı uygulanıyor.");
clock.Now += PairingMailbox.Lifetime.Ticks;
Check(mailbox.Write(room, "response", response) == PairingMailbox.Result.Stored && mailbox.Count == 1, "Süresi dolan odalar yer açıyor.");

using var releaseKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var releasePublic = Convert.ToBase64String(releaseKey.ExportSubjectPublicKeyInfo());
var site = new Uri("https://baglanti.evacore-ai.com");
byte[] Manifest(string platform, string version, string url) => Encoding.UTF8.GetBytes(
    $"{{\"platform\":\"{platform}\",\"version\":\"{version}\",\"build\":3,\"url\":\"{url}\",\"size\":10,\"sha256\":\"{new string('A', 64)}\",\"notes\":\"n\"}}");
string Sign(byte[] m) => Convert.ToBase64String(releaseKey.SignData(m, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
var good = Manifest("windows", "0.2.1", "https://baglanti.evacore-ai.com/updates/a.exe");
Check(Updater.Parse(site, good, Sign(good), new Version(0, 2, 0), releasePublic)?.Version == new Version(0, 2, 1), "Güncelleme: imzalı yeni sürüm kabul edildi.");
Check(Updater.Parse(site, good, Sign(good), new Version(0, 2, 1), releasePublic) == null, "Güncelleme: aynı sürüm kurulmuyor.");
bool Rejected(Func<UpdateInfo> parse) { try { parse(); return false; } catch (CryptographicException) { return true; } }
var tampered = (byte[])good.Clone(); tampered[^3] ^= 1;
Check(Rejected(() => Updater.Parse(site, tampered, Sign(good), new Version(0, 2, 0), releasePublic)), "Güncelleme: değiştirilmiş bildirim reddedildi.");
Check(Rejected(() => Updater.Parse(site, good, Sign(good), new Version(0, 2, 0))), "Güncelleme: başka anahtarın imzası reddedildi.");
var android = Manifest("android", "0.2.1", "https://baglanti.evacore-ai.com/updates/a.apk");
Check(Rejected(() => Updater.Parse(site, android, Sign(android), new Version(0, 2, 0), releasePublic)), "Güncelleme: başka platformun bildirimi reddedildi.");
var elsewhere = Manifest("windows", "0.2.1", "https://example.com/a.exe");
Check(Rejected(() => Updater.Parse(site, elsewhere, Sign(elsewhere), new Version(0, 2, 0), releasePublic)), "Güncelleme: başka sunucudaki dosya reddedildi.");

var request = new System.Text.Json.Nodes.JsonObject { ["type"] = "connect", ["session"] = new string('A', 32), ["time"] = 5L };
var sealedRequest = SessionProtocol.Seal(key, SessionProtocol.RequestContext, request);
var opened = SessionProtocol.Open(sealedRequest, SessionProtocol.RequestContext, key.ExportSubjectPublicKeyInfo());
Check(opened?.Text("type") == "connect" && opened.Number("time") == 5 && SessionProtocol.Peek(sealedRequest)?.Text("session") == new string('A', 32),
    "Oturum: imzalı istek açıldı.");
Check(SessionProtocol.Open(sealedRequest, SessionProtocol.AnswerContext, key.ExportSubjectPublicKeyInfo()) == null,
    "Oturum: istek, yanıt yerine kullanılamıyor.");
Check(SessionProtocol.Open(sealedRequest, SessionProtocol.RequestContext, computerKey.ExportSubjectPublicKeyInfo()) == null,
    "Oturum: başka anahtarla imzalı istek reddedildi.");
var parts = sealedRequest.Split('.');
var altered = Convert.ToBase64String(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Convert.FromBase64String(parts[0])).Replace("connect", "revoke")));
Check(SessionProtocol.Open(altered + "." + parts[1], SessionProtocol.RequestContext, key.ExportSubjectPublicKeyInfo()) == null,
    "Oturum: değiştirilmiş istek reddedildi.");
Check(SessionProtocol.IsSessionId(new string('F', 32)) && !SessionProtocol.IsSessionId(new string('f', 32)) && !SessionProtocol.IsSessionId("AB"),
    "Oturum: kimlik biçimi denetleniyor.");
Check(SessionProtocol.BellRoom(new string('0', 64)) == Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes("AISEC-BELL-1." + new string('0', 64))))[..32],
    "Oturum: zil odası adı.");

clock.Now = 0;
var doorbell = new Doorbell(clock);
var bellRoom = SessionProtocol.BellRoom(new string('0', 64));
Check(doorbell.SinceSeen(bellRoom) == null && doorbell.Drain(bellRoom).Count == 0 && doorbell.SinceSeen(bellRoom) == TimeSpan.Zero,
    "Zil: boşaltma çevrimiçi bilgisini güncelliyor.");
for (var i = 0; i < Doorbell.MaxQueued; i++) doorbell.Ring(bellRoom, "m" + i);
Check(doorbell.Ring(bellRoom, "fazla") == Doorbell.Result.Full && doorbell.Ring(bellRoom, "a\nb") == Doorbell.Result.Invalid,
    "Zil: kuyruk sınırı ve satır sonu reddi.");
Check(doorbell.Drain(bellRoom).Count == Doorbell.MaxQueued && doorbell.Drain(bellRoom).Count == 0, "Zil: mesajlar bir kez teslim ediliyor.");
doorbell.Ring(bellRoom, "eski");
clock.Now += Doorbell.MessageLifetime.Ticks;
Check(doorbell.Drain(bellRoom).Count == 0 && doorbell.SinceSeen(bellRoom) == TimeSpan.Zero, "Zil: süresi dolan istek teslim edilmiyor.");

var capacityRoom = new string('F', 32);
for (var i = 0; i < Doorbell.MaxBells; i++) doorbell.Drain(i.ToString("X32"));
Check(doorbell.Ring(capacityRoom, "sınır") == Doorbell.Result.Full, "Zil: okuma yolu da oda sınırına uyar.");
clock.Now += TimeSpan.FromDays(1).Ticks;
Check(doorbell.Ring(capacityRoom, "yeni") == Doorbell.Result.Stored, "Zil: eski odalar kapasiteyi serbest bırakır.");

if (Environment.GetEnvironmentVariable("AISEC_TEST_SERVICE") is { Length: > 0 } address)
{
    var service = Rendezvous.ServiceUri(address) ?? throw new Exception("AISEC_TEST_SERVICE geçersiz.");
    var live = new PairingInvitation(TimeProvider.System);
    var liveCode = live.Issue();
    var stop = System.Threading.CancellationToken.None;
    Check(await Rendezvous.Read(service, liveCode, "response", stop) == null, "Servis: yanıt henüz yok.");
    var liveSigned = key.SignData(Encoding.ASCII.GetBytes("AISEC-PAIR-1." + liveCode + "." + fields),
        HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    await Rendezvous.Write(service, liveCode, "response", fields + "." + Convert.ToBase64String(liveSigned), stop);
    var livePhone = PhoneIdentity.Verify(liveCode, await Rendezvous.Read(service, liveCode, "response", stop));
    Check(livePhone != null && live.TryConsume(liveCode), "Servis: telefon yanıtı iletildi ve doğrulandı.");
    await Rendezvous.Write(service, liveCode, "accept", PairingAcceptance.Create(computerKey, liveCode, livePhone, "Test"), stop);
    var liveComputer = PairingAcceptance.Verify(liveCode, livePhone.Fingerprint, await Rendezvous.Read(service, liveCode, "accept", stop));
    Check(liveComputer?.Name == "Test" && await Rendezvous.Read(service, liveCode, "accept", stop) == null,
        "Servis: kabul iletildi, doğrulandı ve oda kapandı.");
}

sealed class TestClock : TimeProvider
{
    public long Now;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Now;
}
