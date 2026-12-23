using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace CmdOps;

/// <summary>Reading the clipboard without throwing, for the Type clipboard button.</summary>
public static class ClipboardHelper
{
    /// <summary>False if the clipboard is busy. True with null text if it holds no text.</summary>
    public static bool TryGetText(out string? text)
    {
        text = null;
        try
        {
            if (Clipboard.ContainsText()) text = Clipboard.GetText();
            return true;
        }
        catch (ExternalException) { return false; }
    }
}

/// <summary>The clipboard as paste mode uses it. Faked in tests.</summary>
public interface IClipboardPort
{
    /// <summary>Saves what the clipboard holds. False if another app is holding the clipboard.</summary>
    bool TryCapture(out object? snapshot);

    bool TrySetText(string text);

    /// <summary>Puts back what TryCapture saved.</summary>
    void Restore(object? snapshot);
}

/// <summary>
/// The Windows clipboard, read and written format by format. Paste mode borrows the clipboard for a
/// moment; this saves everything that was on it (text, images, copied files) and puts it all back.
/// </summary>
public sealed class SystemClipboard : IClipboardPort, IDisposable
{
    /// <summary>Don't copy more than this; a huge clipboard would make every paste slow.</summary>
    const long MaxBytes = 64L * 1024 * 1024;

    // Formats that are handles to drawing objects rather than plain memory. Windows rebuilds the bitmap
    // ones from the DIB format, which is saved.
    const uint CF_BITMAP = 2, CF_METAFILEPICT = 3, CF_PALETTE = 9, CF_ENHMETAFILE = 14, CF_OWNERDISPLAY = 0x80;
    const uint CF_DSPBITMAP = 0x82, CF_DSPMETAFILEPICT = 0x83, CF_DSPENHMETAFILE = 0x8E;
    const uint CF_PRIVATEFIRST = 0x200, CF_GDIOBJLAST = 0x3FF;

    // These point at a live object inside the app that copied; a saved copy of the bytes would point nowhere.
    static readonly HashSet<string> LiveObjectFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        "DataObject", "Ole Private Data", "Embed Source", "Embedded Object", "Link Source",
        "Link Source Descriptor", "Object Descriptor", "ObjectLink", "OwnerLink", "Native",
    };

    sealed class Format
    {
        public uint Id;
        public byte[] Data = Array.Empty<byte>();
    }

    sealed class OwnerWindow : NativeWindow
    {
        // A message-only window: never shown, it only gives the clipboard an owner.
        public OwnerWindow() => CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
    }

    OwnerWindow? owner;

    // How programs, password managers above all, say "don't keep this in a history".
    static readonly uint ExcludeFormat = NativeMethods.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    static readonly uint IgnoreFormat = NativeMethods.RegisterClipboardFormat("Clipboard Viewer Ignore");
    static readonly uint HistoryFormat = NativeMethods.RegisterClipboardFormat("CanIncludeInClipboardHistory");

    /// <summary>
    /// The text for the clipboard history. False if another app holds the clipboard right now: try again in
    /// a moment. Null if there is no text, or its owner asked for it not to be kept. The mark and the text
    /// are read in one go, so a password can't slip in between the two.
    /// </summary>
    public static bool TryReadForHistory(IntPtr window, out string? text)
    {
        text = null;
        if (!NativeMethods.OpenClipboard(window)) return false;
        try
        {
            if (NativeMethods.IsClipboardFormatAvailable(ExcludeFormat) || NativeMethods.IsClipboardFormatAvailable(IgnoreFormat)) return true;
            if (NativeMethods.IsClipboardFormatAvailable(HistoryFormat))
            {
                var allowed = Read(HistoryFormat, 64);
                if (allowed == null || Array.TrueForAll(allowed, b => b == 0)) return true;
            }

            var bytes = Read(NativeMethods.CF_UNICODETEXT, 4 * 1024 * 1024);
            if (bytes == null) return true;
            var s = System.Text.Encoding.Unicode.GetString(bytes);
            var end = s.IndexOf('\0');
            text = end < 0 ? s : s.Substring(0, end);
            return true;
        }
        finally { NativeMethods.CloseClipboard(); }
    }

    public bool TryCapture(out object? snapshot)
    {
        snapshot = null;
        if (!Open()) return false;
        try
        {
            var formats = new List<Format>();
            long total = 0;
            for (var id = NativeMethods.EnumClipboardFormats(0); id != 0; id = NativeMethods.EnumClipboardFormats(id))
            {
                if (!IsPlainMemory(id)) continue;
                var data = Read(id, MaxBytes - total);
                if (data == null) continue;
                formats.Add(new Format { Id = id, Data = data });
                total += data.Length;
            }
            snapshot = formats;
            return true;
        }
        finally { NativeMethods.CloseClipboard(); }
    }

    public bool TrySetText(string text)
    {
        if (!Open()) return false;
        try
        {
            NativeMethods.EmptyClipboard();
            var bytes = new byte[(text.Length + 1) * 2]; // UTF-16 with its closing zero
            System.Text.Encoding.Unicode.GetBytes(text, 0, text.Length, bytes, 0);
            if (!Write(NativeMethods.CF_UNICODETEXT, bytes)) return false;

            // A command that only passes through shouldn't pile up in Win+V history or sync to other devices.
            Write(NativeMethods.RegisterClipboardFormat("CanIncludeInClipboardHistory"), new byte[4]);
            Write(NativeMethods.RegisterClipboardFormat("CanUploadToCloudClipboard"), new byte[4]);
            return true;
        }
        finally { NativeMethods.CloseClipboard(); }
    }

    public void Restore(object? snapshot)
    {
        if (snapshot is not List<Format> formats || !Open()) return;
        try
        {
            NativeMethods.EmptyClipboard();
            foreach (var format in formats) Write(format.Id, format.Data);
        }
        finally { NativeMethods.CloseClipboard(); }
    }

    // Windows lets one app open the clipboard at a time: retry for a moment before giving up.
    bool Open()
    {
        owner ??= new OwnerWindow();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (NativeMethods.OpenClipboard(owner.Handle)) return true;
            Thread.Sleep(30);
        }
        return false;
    }

    static bool IsPlainMemory(uint id)
    {
        if (id is CF_BITMAP or CF_METAFILEPICT or CF_PALETTE or CF_ENHMETAFILE or CF_OWNERDISPLAY
            or CF_DSPBITMAP or CF_DSPMETAFILEPICT or CF_DSPENHMETAFILE) return false;
        if (id >= CF_PRIVATEFIRST && id <= CF_GDIOBJLAST) return false;
        return id < 0xC000 || !LiveObjectFormats.Contains(NativeMethods.ClipboardFormatName(id));
    }

    static byte[]? Read(uint id, long room)
    {
        var memory = NativeMethods.GetClipboardData(id);
        if (memory == IntPtr.Zero) return null;
        var size = (long)NativeMethods.GlobalSize(memory).ToUInt64();
        if (size <= 0 || size > room) return null;

        var pointer = NativeMethods.GlobalLock(memory);
        if (pointer == IntPtr.Zero) return null;
        try
        {
            var data = new byte[size];
            Marshal.Copy(pointer, data, 0, data.Length);
            return data;
        }
        finally { NativeMethods.GlobalUnlock(memory); }
    }

    static bool Write(uint id, byte[] data)
    {
        if (id == 0) return false;
        var memory = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, new UIntPtr((uint)data.Length));
        if (memory == IntPtr.Zero) return false;

        var pointer = NativeMethods.GlobalLock(memory);
        if (pointer != IntPtr.Zero)
        {
            Marshal.Copy(data, 0, pointer, data.Length);
            NativeMethods.GlobalUnlock(memory);
            // On success the clipboard owns the memory; only free it if the clipboard didn't take it.
            if (NativeMethods.SetClipboardData(id, memory) != IntPtr.Zero) return true;
        }
        NativeMethods.GlobalFree(memory);
        return false;
    }

    public void Dispose()
    {
        owner?.DestroyHandle();
        owner = null;
    }
}
