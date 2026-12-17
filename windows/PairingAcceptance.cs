using System;
using System.Security.Cryptography;
using System.Text;

namespace AiSec;

internal static class PairingAcceptance
{
    public static string Create(ECDsa computer, string challenge, PhoneIdentity phone, string computerName)
    {
        var fields = Convert.ToBase64String(Encoding.UTF8.GetBytes(computerName)) + "." +
                     Convert.ToBase64String(computer.ExportSubjectPublicKeyInfo());
        var signature = computer.SignData(Encoding.ASCII.GetBytes($"AISEC-ACCEPT-1.{challenge}.{phone.Fingerprint}.{fields}"),
            HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return fields + "." + Convert.ToBase64String(signature);
    }

    public static PhoneIdentity Verify(string challenge, string phoneFingerprint, string acceptance) =>
        PhoneIdentity.Verify(challenge, acceptance, $"AISEC-ACCEPT-1.{challenge}.{phoneFingerprint}.");

    public static string ComputerName()
    {
        var name = Environment.MachineName.Trim();
        return name.Length is > 0 and <= 60 ? name : "Windows";
    }
}
