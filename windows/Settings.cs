using System;
using Microsoft.Win32;

namespace AiSec;

internal static class Settings
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static string RunName => "AISEC" + Profile.RegistryPath[@"Software\AISEC".Length..];

    public static bool AllowRemote
    {
        get => ReadFlag("AllowRemote", true);
        set => WriteFlag("AllowRemote", value);
    }

    public static bool RunAtSignIn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(RunName, $"\"{Environment.ProcessPath}\" --tray");
            else key.DeleteValue(RunName, false);
        }
    }

    private static bool ReadFlag(string name, bool fallback)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Profile.RegistryPath);
        return key?.GetValue(name) is int value ? value != 0 : fallback;
    }

    private static void WriteFlag(string name, bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Profile.RegistryPath);
        key.SetValue(name, on ? 1 : 0, RegistryValueKind.DWord);
    }
}
