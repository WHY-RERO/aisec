using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AiSec;

internal static class History
{
    private static readonly object Gate = new();
    private static string File => Path.Combine(Profile.DataFolder, "history.log");

    public static event Action Changed;

    public static void Add(string what, string who = "")
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{Clean(what)}\t{Clean(who)}";
        try { lock (Gate) System.IO.File.AppendAllLines(File, [line]); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        Changed?.Invoke();
    }

    public static IReadOnlyList<string> Recent(int count)
    {
        try
        {
            lock (Gate)
                return System.IO.File.Exists(File)
                    ? System.IO.File.ReadLines(File).TakeLast(count).Reverse().Select(l => l.Replace('\t', ' ')).ToList()
                    : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static string Clean(string text) => new((text ?? "").Where(c => !char.IsControl(c)).Take(120).ToArray());
}
