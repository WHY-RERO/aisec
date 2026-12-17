using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AiSec;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public InputUnion U; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyboardInput Keyboard; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool LockWorkStation();

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    [DllImport("user32.dll")]
    public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    public static extern bool UnregisterHotKey(IntPtr window, int id);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

    private const uint MouseMove = 0x1, LeftDown = 0x2, LeftUp = 0x4, RightDown = 0x8, RightUp = 0x10,
        MiddleDown = 0x20, MiddleUp = 0x40, Wheel = 0x800, HWheel = 0x1000, Absolute = 0x8000, VirtualDesk = 0x4000;
    private const uint KeyExtended = 0x1, KeyUp = 0x2, KeyUnicode = 0x4;

    private static void Send(params Input[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

    private static Input Mouse(uint flags, int x = 0, int y = 0, int data = 0) =>
        new() { Type = 0, U = new InputUnion { Mouse = new MouseInput { X = x, Y = y, Data = unchecked((uint)data), Flags = flags } } };

    private static Input Key(ushort vk, ushort scan, uint flags) =>
        new() { Type = 1, U = new InputUnion { Keyboard = new KeyboardInput { Vk = vk, Scan = scan, Flags = flags } } };

    public static void MoveTo(int x, int y)
    {
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79);
        var nx = (int)Math.Round((x - left) * 65535.0 / Math.Max(1, width - 1));
        var ny = (int)Math.Round((y - top) * 65535.0 / Math.Max(1, height - 1));
        Send(Mouse(MouseMove | Absolute | VirtualDesk, nx, ny));
    }

    public static void Button(int button, bool down) => Send(Mouse(button switch
    {
        1 => down ? RightDown : RightUp,
        2 => down ? MiddleDown : MiddleUp,
        _ => down ? LeftDown : LeftUp,
    }));

    public static void Scroll(int vertical, int horizontal)
    {
        if (vertical != 0) Send(Mouse(Wheel, data: Math.Clamp(vertical, -1200, 1200)));
        if (horizontal != 0) Send(Mouse(HWheel, data: Math.Clamp(horizontal, -1200, 1200)));
    }

    public static void Type(string text)
    {
        var inputs = new List<Input>();
        foreach (var c in text)
        {
            inputs.Add(Key(0, c, KeyUnicode));
            inputs.Add(Key(0, c, KeyUnicode | KeyUp));
        }
        if (inputs.Count > 0) Send(inputs.ToArray());
    }

    private static readonly Dictionary<string, (ushort Vk, bool Extended)> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Enter"] = (0x0D, false), ["Backspace"] = (0x08, false), ["Tab"] = (0x09, false), ["Escape"] = (0x1B, false),
        ["Space"] = (0x20, false), ["Delete"] = (0x2E, true), ["Insert"] = (0x2D, true), ["Home"] = (0x24, true),
        ["End"] = (0x23, true), ["PageUp"] = (0x21, true), ["PageDown"] = (0x22, true), ["Left"] = (0x25, true),
        ["Up"] = (0x26, true), ["Right"] = (0x27, true), ["Down"] = (0x28, true), ["PrintScreen"] = (0x2C, true),
        ["Ctrl"] = (0x11, false), ["Alt"] = (0x12, false), ["Shift"] = (0x10, false), ["Win"] = (0x5B, true),
        ["VolumeMute"] = (0xAD, false), ["VolumeDown"] = (0xAE, false), ["VolumeUp"] = (0xAF, false),
    };

    public static bool Press(string name, IReadOnlyCollection<string> modifiers)
    {
        if (!TryKey(name, out var key)) return false;
        var mods = new List<(ushort Vk, bool Extended)>();
        foreach (var m in modifiers)
            if (m is "Ctrl" or "Alt" or "Shift" or "Win" && TryKey(m, out var mod)) mods.Add(mod);
        var inputs = new List<Input>();
        foreach (var m in mods) inputs.Add(Key(m.Vk, 0, m.Extended ? KeyExtended : 0));
        inputs.Add(Key(key.Vk, 0, key.Extended ? KeyExtended : 0));
        inputs.Add(Key(key.Vk, 0, (key.Extended ? KeyExtended : 0) | KeyUp));
        for (var i = mods.Count - 1; i >= 0; i--) inputs.Add(Key(mods[i].Vk, 0, (mods[i].Extended ? KeyExtended : 0) | KeyUp));
        Send(inputs.ToArray());
        return true;
    }

    private static bool TryKey(string name, out (ushort Vk, bool Extended) key)
    {
        if (Keys.TryGetValue(name, out key)) return true;
        if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0])) { key = (char.ToUpperInvariant(name[0]), false); return true; }
        if (name.Length is 2 or 3 && name[0] is 'F' or 'f' && int.TryParse(name[1..], out var f) && f is >= 1 and <= 12)
        { key = ((ushort)(0x6F + f), false); return true; }
        return false;
    }

    public static void KeepAwake(bool on) => SetThreadExecutionState(on ? 0x80000001u : 0x80000000u);

    public static void DisplayOff() => PostMessage(new IntPtr(0xFFFF), 0x0112, new IntPtr(0xF170), new IntPtr(2));
}
