using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AiSec;

internal static class SessionProtocol
{
    public const string RequestContext = "AISEC-SESSION-1";
    public const string AnswerContext = "AISEC-ANSWER-1";
    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(10);

    public static string Fingerprint(byte[] publicKey) => Convert.ToHexString(SHA256.HashData(publicKey));

    public static string BellRoom(string computerFingerprint) =>
        Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes("AISEC-BELL-1." + computerFingerprint)), 0, 16);

    public static string Seal(ECDsa key, string context, JsonObject payload)
    {
        var body = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(payload));
        var signature = key.SignData(Encoding.ASCII.GetBytes(context + "." + body), HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);
        return body + "." + Convert.ToBase64String(signature);
    }

    public static JsonObject Peek(string message)
    {
        var parts = message.Trim().Split('.');
        if (parts.Length != 2 || message.Length > 16 * 1024) return null;
        try { return JsonNode.Parse(Convert.FromBase64String(parts[0])) as JsonObject; }
        catch (Exception e) when (e is FormatException or JsonException) { return null; }
    }

    public static JsonObject Open(string message, string context, byte[] publicKey)
    {
        var parts = message.Trim().Split('.');
        if (parts.Length != 2) return null;
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(publicKey, out _);
            if (!key.VerifyData(Encoding.ASCII.GetBytes(context + "." + parts[0]), Convert.FromBase64String(parts[1]),
                    HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)) return null;
            return JsonNode.Parse(Convert.FromBase64String(parts[0])) as JsonObject;
        }
        catch (Exception e) when (e is FormatException or JsonException or CryptographicException) { return null; }
    }

    public static string Text(this JsonObject payload, string name) =>
        payload.TryGetPropertyValue(name, out var value) && value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static long? Number(this JsonObject payload, string name) =>
        payload.TryGetPropertyValue(name, out var value) && value is JsonValue v && v.TryGetValue<long>(out var n) ? n : null;

    public static bool IsSessionId(string id) => id is { Length: 32 } && id.All(c => char.IsAsciiDigit(c) || char.IsAsciiHexDigitUpper(c));
}
