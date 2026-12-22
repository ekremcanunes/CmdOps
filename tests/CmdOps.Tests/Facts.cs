using System;
using System.Linq;
using Xunit;

namespace CmdOps.Tests;

/// <summary>
/// A test that types into a real window or uses the real clipboard. It takes the keyboard focus for a
/// moment, so it only runs when asked for:  set CMDOPS_E2E=1  before  dotnet test.
/// </summary>
public sealed class EndToEndFactAttribute : FactAttribute
{
    public EndToEndFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("CMDOPS_E2E") != "1")
            Skip = "Types into a real window. Set CMDOPS_E2E=1 to run it.";
    }
}

/// <summary>A test that needs a keyboard layout to be installed in Windows (it is never installed by the test).</summary>
public sealed class InstalledLayoutFactAttribute : FactAttribute
{
    /// <param name="keyboard">The id of the keyboard, e.g. 0x0409 for US, 0x041F for Turkish Q.</param>
    public InstalledLayoutFactAttribute(int keyboard)
    {
        if (Find(keyboard) == IntPtr.Zero) Skip = $"Keyboard layout {keyboard:X4} is not installed on this machine.";
    }

    /// <summary>
    /// An installed layout with the given keyboard, whatever language it is listed under. Windows packs
    /// both into one handle: 0x041F0409 is the Turkish Q keyboard (upper half) under English (lower half).
    /// Zero if there is none.
    /// </summary>
    public static IntPtr Find(int keyboard)
    {
        var count = NativeMethods.GetKeyboardLayoutList(0, null);
        var list = new IntPtr[count];
        NativeMethods.GetKeyboardLayoutList(count, list);
        return list.FirstOrDefault(h => ((h.ToInt64() >> 16) & 0xFFFF) == keyboard);
    }
}
