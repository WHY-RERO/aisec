using System.Security.Cryptography;

namespace AiSec;

internal static class ComputerIdentity
{
    private static string KeyName => Profile.KeyName;

    public static ECDsa Open()
    {
        var key = CngKey.Exists(KeyName)
            ? CngKey.Open(KeyName)
            : CngKey.Create(CngAlgorithm.ECDsaP256, KeyName,
                new CngKeyCreationParameters { ExportPolicy = CngExportPolicies.None });
        return new ECDsaCng(key);
    }
}
