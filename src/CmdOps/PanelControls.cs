using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CmdOps;

/// <summary>
/// The panel's title: drag it to move the panel. While a command is being typed it turns into a Stop button.
/// The move is done by hand, since the usual title-bar drag would activate the window.
/// </summary>
internal sealed class GripLabel : Control
{
    const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine
        | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;

    Ui ui;
    Point mouseStart, formStart;
    bool pressed, dragging, typing;

    public GripLabel(Ui ui, string title)
    {
        this.ui = ui;
        Title = title;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Cursor = Cursors.SizeAll;
    }

    public string Title { get; }

    /// <summary>Released without having moved.</summary>
    public event EventHandler? Clicked;
    /// <summary>Released after a move.</summary>
    public event EventHandler? DragEnded;

    public Ui Ui { get => ui; set { ui = value; Invalidate(); } }

    public bool Typing
    {
        get => typing;
        set
        {
            if (typing == value) return;
            typing = value;
            Cursor = value ? Cursors.Hand : Cursors.SizeAll;
            Invalidate();
        }
    }

    /// <summary>Is the title shown without being cut off?</summary>
    public bool TitleFits => ui.Px(22) + TextRenderer.MeasureText(Title, ui.Bold, Size, Flags).Width <= Width;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || FindForm() is not { } form) return;
        pressed = true;
        dragging = false;
        mouseStart = Cursor.Position;
        formStart = form.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!pressed || e.Button != MouseButtons.Left || FindForm() is not { } form) return;

        var p = Cursor.Position;
        var dx = p.X - mouseStart.X;
        var dy = p.Y - mouseStart.Y;
        if (!dragging && Math.Abs(dx) < 4 && Math.Abs(dy) < 4) return; // a click with a shaky hand is still a click
        dragging = true;
        form.Location = new Point(formStart.X + dx, formStart.Y + dy);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!pressed || e.Button != MouseButtons.Left) return;
        pressed = false;
        (dragging ? DragEnded : Clicked)?.Invoke(this, EventArgs.Empty);
        dragging = false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Window);

        var icon = new Rectangle(0, 0, ui.Px(20), Height);
        var text = new Rectangle(ui.Px(22), 0, Math.Max(0, Width - ui.Px(22)), Height);
        if (typing)
        {
            Ui.DrawGlyph(g, Glyphs.Stop, ui.Icons, icon, Theme.Accent);
            TextRenderer.DrawText(g, Lang.T.Stop, ui.Bold, text, Theme.Accent, Flags);
        }
        else
        {
            Ui.DrawGlyph(g, Glyphs.Menu, ui.Icons, icon, Theme.TextDim);
            TextRenderer.DrawText(g, Title, ui.Bold, text, Theme.Text, Flags);
        }
    }
}

/// <summary>A warning that covers the header for a moment. A MessageBox would take focus from the terminal.</summary>
internal sealed class StatusBanner : Control
{
    const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine
        | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

    Ui ui;
    bool shown;

    public StatusBanner(Ui ui)
    {
        this.ui = ui;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Cursor = Cursors.Hand;
        Visible = false;
    }

    public Ui Ui { get => ui; set { ui = value; Invalidate(); } }

    /// <summary>Like Visible, but readable before the window is shown.</summary>
    public bool Shown { get => shown; set { shown = value; Visible = value; } }

    int TextLeft => ui.Px(32);

    /// <summary>Is the message shown without being cut off?</summary>
    public bool Fits => TextLeft + TextRenderer.MeasureText(Text, ui.Text, Size, Flags).Width + ui.Px(8) <= Width;

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var area = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Ui.Round(area, ui.Px(6)))
        using (var brush = new SolidBrush(Theme.WarningBack))
        using (var pen = new Pen(Color.FromArgb(120, Theme.Warning)))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }

        Ui.DrawGlyph(g, Glyphs.Warning, ui.Icons, new Rectangle(0, 0, TextLeft, Height), Theme.Warning);
        TextRenderer.DrawText(g, Text, ui.Text, new Rectangle(TextLeft, 0, Math.Max(0, Width - TextLeft - ui.Px(8)), Height),
            Theme.Warning, Flags);
    }
}
