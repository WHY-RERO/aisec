using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AiSec;

internal sealed record UpdateInfo(Version Version, string Url, long Size, string Sha256, string Notes);

internal static class Updater
{
    internal const string PublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEeoRS2pY3hvGh0/4QEwAcux/nc92PX7HBHpGfqvksyGWmaduVDYGI9hCQXPQ4BObUH2NzAUQiTVyVZ9dHi3EQJQ==";
    private const long MaxSize = 300L * 1024 * 1024;
    private const string ReadyEvent = @"Local\AISEC-Update-Ready";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromMinutes(10) };

    public static Version Current
    {
        get
        {
            var v = typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
        }
    }

    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AISEC", "updates");

    public static async Task<UpdateInfo> Check(Uri service, CancellationToken stop)
    {
        var manifest = await Client.GetByteArrayAsync(new Uri(service, "/updates/windows.json"), stop);
        var signature = await Client.GetStringAsync(new Uri(service, "/updates/windows.json.sig"), stop);
        return Parse(service, manifest, signature, Current);
    }

    internal static UpdateInfo Parse(Uri service, byte[] manifest, string signature, Version current, string publicKey = PublicKey)
    {
        using (var key = ECDsa.Create())
        {
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            byte[] sig;
            try { sig = Convert.FromBase64String(signature.Trim()); }
            catch (FormatException) { throw new CryptographicException("İmza biçimi geçersiz."); }
            if (!key.VerifyData(manifest, sig, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
                throw new CryptographicException("Güncelleme imzası geçersiz.");
        }
        using var doc = JsonDocument.Parse(manifest);
        var root = doc.RootElement;
        if (root.GetProperty("platform").GetString() != "windows") throw new CryptographicException("Başka platformun güncellemesi.");
        var version = Version.Parse(root.GetProperty("version").GetString()!);
        var url = root.GetProperty("url").GetString();
        var size = root.GetProperty("size").GetInt64();
        var hash = root.GetProperty("sha256").GetString();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var target) || target.Host != service.Host ||
            !(target.Scheme == "https" || (target.Scheme == "http" && target.IsLoopback)) ||
            size is <= 0 or > MaxSize || hash is not { Length: 64 })
            throw new CryptographicException("Güncelleme bilgisi geçersiz.");
        return version > current
            ? new UpdateInfo(version, url, size, hash, root.TryGetProperty("notes", out var n) ? n.GetString() ?? "" : "")
            : null;
    }

    public static async Task<string> Download(UpdateInfo update, IProgress<double> progress, CancellationToken stop)
    {
        Directory.CreateDirectory(Folder);
        var target = Path.Combine(Folder, $"AISEC-{update.Version}.exe");
        var partial = target + ".part";
        using (var reply = await Client.GetAsync(update.Url, HttpCompletionOption.ResponseHeadersRead, stop))
        {
            reply.EnsureSuccessStatusCode();
            await using var source = await reply.Content.ReadAsStreamAsync(stop);
            await using var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            long total = 0;
            int n;
            while ((n = await source.ReadAsync(buffer, stop)) > 0)
            {
                total += n;
                if (total > update.Size) throw new InvalidDataException("Dosya beklenenden büyük.");
                hash.AppendData(buffer, 0, n);
                await file.WriteAsync(buffer.AsMemory(0, n), stop);
                progress.Report((double)total / update.Size);
            }
            if (total != update.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("İndirilen dosya doğrulanamadı.");
        }
        File.Move(partial, target, true);
        return target;
    }

    public static async Task<bool> Install(string downloaded)
    {
        var current = Environment.ProcessPath!;
        var old = current + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(current, old);
        try { File.Copy(downloaded, current); }
        catch { File.Move(old, current); throw; }

        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyEvent);
        Process started = null;
        try { started = Process.Start(new ProcessStartInfo(current, "--updated") { UseShellExecute = false }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { }
        if (started != null && await Task.Run(() => ready.WaitOne(TimeSpan.FromSeconds(30)))) return true;

        try { started?.Kill(); started?.WaitForExit(5000); } catch (InvalidOperationException) { }
        File.Delete(current);
        File.Move(old, current);
        return false;
    }

    public static void ReportStarted()
    {
        if (EventWaitHandle.TryOpenExisting(ReadyEvent, out var ready)) using (ready) ready.Set();
    }

    public static async Task Cleanup()
    {
        var old = Environment.ProcessPath + ".old";
        for (var attempt = 0; attempt < 20 && File.Exists(old); attempt++)
        {
            try { File.Delete(old); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(1000); }
        }
        try { if (Directory.Exists(Folder)) foreach (var f in Directory.GetFiles(Folder)) File.Delete(f); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
