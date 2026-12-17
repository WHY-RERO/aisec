using System;
using System.Security.Cryptography;
using AiSec;
using Microsoft.Win32;

if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AISEC_PROFILE"))) { Console.Error.WriteLine("AISEC_PROFILE gerekli."); return 2; }
switch (args[0])
{
    case "setup":
        using (var key = ComputerIdentity.Open()) Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        var spki = Convert.FromBase64String(args[2]);
        using (var store = Registry.CurrentUser.CreateSubKey(Profile.RegistryPath + @"\ApprovedPhones"))
            store.SetValue(Convert.ToHexString(SHA256.HashData(spki)), new[] { args[1], args[2] }, RegistryValueKind.MultiString);
        return 0;
    case "cleanup":
        Registry.CurrentUser.DeleteSubKeyTree(Profile.RegistryPath, false);
        if (CngKey.Exists(Profile.KeyName)) CngKey.Open(Profile.KeyName).Delete();
        return 0;
}
return 2;
