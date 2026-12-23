using System;
using System.Drawing;
using System.Windows.Forms;

namespace CmdOps;

/// <summary>
/// A tooltip in the app's own colours that wraps long text. The standard one puts every paragraph on a
/// single line, however long it is.
/// </summary>
internal sealed class DarkToolTip : ToolTip
{
    const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding
        | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl; // the last one also breaks very long words

    readonly Func<Ui> ui;

    /// <param name="ui">The current scale; asked each time, since the window can move to another monitor.</param>
    public DarkToolTip(Func<Ui> ui)
    {
        this.ui = ui;
        OwnerDraw = true;
        UseFading = false;    // readable at once, not see-through for the first moments
        UseAnimation = false;
        ShowAlways = true;    // the panel is never the active window
        AutoPopDelay = 30000; // long enough to read an explanation
        Popup += OnPopup;
        Draw += OnDraw;
    }

    int PadX => ui().Px(10);
    int PadY => ui().Px(8);

    /// <summary>The size of the text once it is wrapped.</summary>
    internal static Size Measure(string text, Ui ui)
        => TextRenderer.MeasureText(text, ui.Text, new Size(ui.Px(340), int.MaxValue), Flags);

    void OnPopup(object? sender, PopupEventArgs e)
    {
        var size = Measure(GetToolTip(e.AssociatedControl), ui());
        e.ToolTipSize = new Size(size.Width + 2 * PadX, size.Height + 2 * PadY);
    }

    void OnDraw(object? sender, DrawToolTipEventArgs e)
    {
        using (var back = new SolidBrush(Theme.Field)) e.Graphics.FillRectangle(back, e.Bounds);
        using (var pen = new Pen(Theme.Border)) e.Graphics.DrawRectangle(pen, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
        TextRenderer.DrawText(e.Graphics, e.ToolTipText, ui().Text,
            new Rectangle(PadX, PadY, e.Bounds.Width - 2 * PadX, e.Bounds.Height - 2 * PadY), Theme.Text, Flags);
    }
}
