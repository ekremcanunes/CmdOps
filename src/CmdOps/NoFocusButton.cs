using System.Drawing;
using System.Windows.Forms;

namespace CmdOps;

/// <summary>A flat dark button that can never take keyboard focus, so focus stays in the terminal.</summary>
public sealed class NoFocusButton : Button
{
    public static readonly Color DefaultBack = Color.FromArgb(55, 55, 55);

    public NoFocusButton(string text, int width)
    {
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        UseMnemonic = false; // "&" in a command name is shown, not turned into a shortcut
        Text = text;
        Size = new Size(width, 28);
        Margin = new Padding(2);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = DefaultBack;
        ForeColor = Color.White;
    }
}
