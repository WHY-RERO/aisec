using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;

namespace AiSec;

internal sealed record Display(int Index, string Name, Rectangle Bounds, bool Primary);

internal sealed class ScreenCapture : IDisposable
{
    private Bitmap target;
    private static readonly System.Threading.Tasks.ParallelOptions Workers = new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };

    public static IReadOnlyList<Display> Displays() =>
        System.Windows.Forms.Screen.AllScreens
            .Select((s, i) => new Display(i, $"Ekran {i + 1}" + (s.Primary ? " (ana)" : ""), s.Bounds, s.Primary)).ToList();

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr previous);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dst, int dx, int dy, int dw, int dh, IntPtr src, int sx, int sy, int sw, int sh, int rop);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int dx, int dy, int dw, int dh, IntPtr src, int sx, int sy, int rop);



    public byte[] CaptureI420(Rectangle bounds, int maxWidth, ref byte[] i420, out int width, out int height)
    {
        width = Math.Min(bounds.Width, maxWidth) & ~1;
        height = (int)Math.Round(bounds.Height * (double)width / bounds.Width) & ~1;
        if (target?.Width != width || target.Height != height)
        {
            target?.Dispose();
            target = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        }
        using (var g = Graphics.FromImage(target))
        {
            var screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return null;
            var dc = g.GetHdc();
            bool copied;
            try
            {
                const int SourceCopy = 0x00CC0020, ColorOnColor = 3;
                if (width == bounds.Width) copied = BitBlt(dc, 0, 0, width, height, screen, bounds.X, bounds.Y, SourceCopy);
                else
                {
                    SetStretchBltMode(dc, ColorOnColor);
                    copied = StretchBlt(dc, 0, 0, width, height, screen, bounds.X, bounds.Y, bounds.Width, bounds.Height, SourceCopy);
                }
                if (copied) DrawCursor(dc, bounds, (double)width / bounds.Width);
            }
            finally
            {
                g.ReleaseHdc(dc);
                ReleaseDC(IntPtr.Zero, screen);
            }
            if (!copied) return null;
        }
        var size = width * height * 3 / 2;
        if (i420.Length != size) i420 = new byte[size];
        var data = target.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try { ToI420(data.Scan0, data.Stride, width, height, i420); }
        finally { target.UnlockBits(data); }
        return i420;
    }

    private static unsafe void ToI420(IntPtr scan0, int stride, int width, int height, byte[] output)
    {
        var source = (byte*)scan0;
        fixed (byte* o = output)
        {
            var yPlane = o;
            var uPlane = o + width * height;
            var vPlane = uPlane + width * height / 4;
            var y0 = (nint)yPlane; var u0 = (nint)uPlane; var v0 = (nint)vPlane; var s0 = (nint)source;
            System.Threading.Tasks.Parallel.For(0, height / 2, Workers, row =>
            {
                var top = (byte*)s0 + row * 2 * stride;
                var bottom = top + stride;
                var yTop = (byte*)y0 + row * 2 * width;
                var yBottom = yTop + width;
                var u = (byte*)u0 + row * (width / 2);
                var v = (byte*)v0 + row * (width / 2);
                for (var x = 0; x < width; x += 2)
                {
                    int r = 0, g = 0, b = 0;
                    for (var i = 0; i < 2; i++)
                    {
                        var p = top + (x + i) * 4;
                        yTop[x + i] = (byte)(((66 * p[2] + 129 * p[1] + 25 * p[0] + 128) >> 8) + 16);
                        b += p[0]; g += p[1]; r += p[2];
                        p = bottom + (x + i) * 4;
                        yBottom[x + i] = (byte)(((66 * p[2] + 129 * p[1] + 25 * p[0] + 128) >> 8) + 16);
                        b += p[0]; g += p[1]; r += p[2];
                    }
                    r >>= 2; g >>= 2; b >>= 2;
                    u[x / 2] = (byte)(((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128);
                    v[x / 2] = (byte)(((112 * r - 94 * g - 18 * b + 128) >> 8) + 128);
                }
            });
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo { public int Size, Flags; public IntPtr Cursor; public Point Position; }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo { public bool IsIcon; public int HotX, HotY; public IntPtr Mask, Color; }

    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);

    private static void DrawCursor(IntPtr dc, Rectangle bounds, double scale)
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info) || (info.Flags & 1) == 0 || !bounds.Contains(info.Position)) return;
        int hotX = 0, hotY = 0;
        if (GetIconInfo(info.Cursor, out var icon))
        {
            hotX = icon.HotX;
            hotY = icon.HotY;
            if (icon.Mask != IntPtr.Zero) DeleteObject(icon.Mask);
            if (icon.Color != IntPtr.Zero) DeleteObject(icon.Color);
        }
        var x = (int)Math.Round((info.Position.X - bounds.X) * scale) - hotX;
        var y = (int)Math.Round((info.Position.Y - bounds.Y) * scale) - hotY;
        DrawIconEx(dc, x, y, info.Cursor, 0, 0, 0, IntPtr.Zero, 3);
    }

    public void Dispose() => target?.Dispose();
}
