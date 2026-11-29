using System;
using System.Drawing;

namespace CmdOps;

/// <summary>The CmdOps icon, drawn in code (blue square with three white lines, like "≡"), so no .ico file is needed.</summary>
public static class AppIcon
{
    static readonly Color Background = Color.FromArgb(40, 70, 110);

    public static Icon Create(int size)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Background);
            var thickness = Math.Max(1, size / 8);
            var left = (int)Math.Round(size * 0.19);
            var right = size - left;
            foreach (var at in new[] { 0.25, 0.47, 0.69 })
                g.FillRectangle(Brushes.White, left, (int)(size * at), right - left, thickness);
        }

        // GetHicon hands out a Windows icon handle that .NET won't free. Keep a copy that owns its own
        // handle, and free the original right away.
        var handle = bmp.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally { NativeMethods.DestroyIcon(handle); }
    }
}
