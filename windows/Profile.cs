using System;
using System.IO;

namespace AiSec;

internal static class Profile
{
    private static readonly string Suffix = Sanitize(Environment.GetEnvironmentVariable("AISEC_PROFILE"));

    public static string RegistryPath => @"Software\AISEC" + Suffix;

    public static string KeyName => "AISEC-Computer-Identity-v1" + Suffix;

    public static string DataFolder
    {
        get
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AISEC" + Suffix);
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    private static string Sanitize(string value) =>
        string.IsNullOrWhiteSpace(value) ? "" : "-" + new string(Array.FindAll(value.ToCharArray(), char.IsAsciiLetterOrDigit));
}
