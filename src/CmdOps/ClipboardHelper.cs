using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CmdOps;

/// <summary>
/// Clipboard access that doesn't throw. Windows lets one app open the clipboard at a time,
/// so a call can fail while another app holds it; these retry briefly and then report false.
/// </summary>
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

    public static bool TrySetText(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, copy: true, retryTimes: 10, retryDelay: 50);
            return true;
        }
        catch (ExternalException) { return false; }
    }
}
