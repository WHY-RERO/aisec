using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AiSec;

internal sealed record PhoneIdentity(string Name, byte[] Key)
{
    public string Fingerprint => Convert.ToHexString(SHA256.HashData(Key));

    public static PhoneIdentity Verify(string challenge, string response) =>
        Verify(challenge, response, $"AISEC-PAIR-1.{challenge}.");

    internal static PhoneIdentity Verify(string challenge, string response, string context)
    {
        if (challenge.Length != 32 || response.Length > 1024) return null;
        var parts = response.Trim().Split('.');
        if (parts.Length != 3) return null;
        try
        {
            var nameBytes = Convert.FromBase64String(parts[0]);
            var name = new UTF8Encoding(false, true).GetString(nameBytes);
            if (name.Length is < 1 or > 60 || string.IsNullOrWhiteSpace(name) ||
                name.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format))
                return null;
            var publicKey = Convert.FromBase64String(parts[1]);
            using var signer = ECDsa.Create();
            signer.ImportSubjectPublicKeyInfo(publicKey, out var read);
            if (read != publicKey.Length || signer.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7")
                return null;
            var payload = Encoding.ASCII.GetBytes($"{context}{parts[0]}.{parts[1]}");
            return signer.VerifyData(payload, Convert.FromBase64String(parts[2]), HashAlgorithmName.SHA256,
                DSASignatureFormat.Rfc3279DerSequence) ? new(name, signer.ExportSubjectPublicKeyInfo()) : null;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return null;
        }
    }
}
