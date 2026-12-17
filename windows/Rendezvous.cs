using System;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AiSec;

internal static class Rendezvous
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 256 * 1024 };

    public static string Room(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes("AISEC-RID-1." + code)), 0, 16);

    public static Uri ServiceUri(string address)
    {
        if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0 ||
            !(uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback))) return null;
        return uri;
    }

    private static Uri Slot(Uri service, string code, string slot) => new(service, $"/v1/pair/{Room(code)}/{slot}");

    public static async Task<string> Read(Uri service, string code, string slot, CancellationToken stop)
    {
        using var reply = await Client.GetAsync(Slot(service, code, slot), stop);
        if (reply.StatusCode == HttpStatusCode.NotFound) return null;
        reply.EnsureSuccessStatusCode();
        return await reply.Content.ReadAsStringAsync(stop);
    }

    public static async Task<string[]> Drain(Uri service, string bellRoom, CancellationToken stop)
    {
        var text = await Client.GetStringAsync(new Uri(service, $"/v1/bell/{bellRoom}"), stop);
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public static async Task Write(Uri service, string code, string slot, string message, CancellationToken stop)
    {
        using var body = new StringContent(message, Encoding.UTF8, "text/plain");
        using var reply = await Client.PutAsync(Slot(service, code, slot), body, stop);
        reply.EnsureSuccessStatusCode();
    }
}
