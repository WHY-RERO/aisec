using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "aisec-release");
var keyFile = Path.Combine(folder, "update-key.bin");

ECDsa LoadKey()
{
    var key = ECDsa.Create();
    var pkcs8 = ProtectedData.Unprotect(File.ReadAllBytes(keyFile), null, DataProtectionScope.CurrentUser);
    try { key.ImportPkcs8PrivateKey(pkcs8, out _); }
    finally { CryptographicOperations.ZeroMemory(pkcs8); }
    return key;
}

switch (args.FirstOrDefault())
{
    case "keygen":
        if (File.Exists(keyFile)) { Console.Error.WriteLine("Anahtar zaten var: " + keyFile); return 1; }
        Directory.CreateDirectory(folder);
        using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            var pkcs8 = key.ExportPkcs8PrivateKey();
            File.WriteAllBytes(keyFile, ProtectedData.Protect(pkcs8, null, DataProtectionScope.CurrentUser));
            CryptographicOperations.ZeroMemory(pkcs8);
            Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        }
        return 0;
    case "pubkey":
        using (var key = LoadKey()) Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        return 0;
    case "sign" when args.Length == 8:
        var (platform, version, build, file, url, notes, outDir) = (args[1], args[2], int.Parse(args[3]), args[4], args[5], args[6], args[7]);
        var bytes = File.ReadAllBytes(file);
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            platform, version, build, url, size = bytes.LongLength,
            sha256 = Convert.ToHexString(SHA256.HashData(bytes)), notes,
        });
        using (var key = LoadKey())
        {
            var signature = key.SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            Directory.CreateDirectory(outDir);
            File.WriteAllBytes(Path.Combine(outDir, platform + ".json"), manifest);
            File.WriteAllText(Path.Combine(outDir, platform + ".json.sig"), Convert.ToBase64String(signature));
        }
        Console.WriteLine(Encoding.UTF8.GetString(manifest));
        return 0;
    default:
        Console.Error.WriteLine("Kullanım: keygen | pubkey | sign <platform> <sürüm> <yapı> <dosya> <url> <notlar> <çıktı>");
        return 2;
}
