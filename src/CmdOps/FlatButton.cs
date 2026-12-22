using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CmdOps;

public enum ButtonKind
{
    /// <summary>A command: its name, a preview of what it types, and its shortcut.</summary>
    Tile,
    /// <summary>A small icon-only button.</summary>
    Icon,
    /// <summary>The close button: an icon that turns red.</summary>
    Close,
    /// <summary>A plain button with centred text.</summary>
    Plain,
    /// <summary>A quiet blue button.</summary>
    Tinted,
    /// <summary>The main action of a window.</summary>
    Accent,
    /// <summary>A destructive action.</summary>
    Danger,
    /// <summary>A pill that can be switched on.</summary>
    Chip,
}

/// <summary>
/// A flat button drawn by the app. On the panel it can never take keyboard focus, so focus stays in the
/// terminal; in the editor window it is created focusable and works with Tab, Space and Enter.
/// </summary>
public sealed class FlatButton : Control
{
    const TextFormatFlags TextFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine
        | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

    readonly ButtonKind kind;
    readonly bool focusable;
    Ui ui;
    bool hover, down, selected, shown = true;
    string glyph = "", detail = "", badge = "";

    public FlatButton(Ui ui, ButtonKind kind, bool focusable = false)
    {
        this.ui = ui;
        this.kind = kind;
        this.focusable = focusable;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, focusable);
        // Presses are raised here, so a quick double click counts as two presses (paging with ‹ ›).
        SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
        TabStop = focusable;
    }

    /// <summary>Left click, or Space/Enter when focusable.</summary>
    public event EventHandler? Pressed;
    public event EventHandler? RightPressed;

    public Ui Ui { get => ui; set { ui = value; Invalidate(); } }

    /// <summary>An icon from <see cref="Glyphs"/>, shown alone or before the text.</summary>
    public string Glyph { get => glyph; set { glyph = value; Invalidate(); } }

    /// <summary>Tile: the command text, shown dimmed after the name.</summary>
    public string Detail { get => detail; set { detail = value; Invalidate(); } }

    /// <summary>Tile: the shortcut, shown at the right edge.</summary>
    public string Badge { get => badge; set { badge = value; Invalidate(); } }

    /// <summary>Tile: the keyboard selection. Chip: switched on.</summary>
    public bool Selected { get => selected; set { if (selected != value) { selected = value; Invalidate(); } } }

    /// <summary>
    /// Like Visible, but readable before the window is shown (Visible reports false until then).
    /// </summary>
    public bool Shown { get => shown; set { shown = value; Visible = value; } }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = down = false; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        down = true;
        if (focusable) Focus();
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var inside = ClientRectangle.Contains(e.Location);
        if (e.Button == MouseButtons.Left)
        {
            var wasDown = down;
            down = false;
            Invalidate();
            if (wasDown && inside) Pressed?.Invoke(this, EventArgs.Empty);
        }
        else if (e.Button == MouseButtons.Right && inside) RightPressed?.Invoke(this, EventArgs.Empty);
    }

    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Enter || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!focusable || (e.KeyCode != Keys.Space && e.KeyCode != Keys.Enter)) return;
        e.Handled = true;
        Pressed?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var area = new Rectangle(0, 0, Width - 1, Height - 1);
        var radius = kind == ButtonKind.Chip ? Height / 2 : ui.Px(6);
        Colors(out var back, out var fore);

        if (back != Color.Empty)
        {
            using var path = Ui.Round(area, radius);
            using var brush = new SolidBrush(back);
            g.FillPath(brush, path);
        }
        if (kind == ButtonKind.Danger && !hover)
        {
            using var path = Ui.Round(area, radius);
            using var pen = new Pen(Theme.Border);
            g.DrawPath(pen, path);
        }
        if (focusable && Focused)
        {
            using var path = Ui.Round(area, radius);
            using var pen = new Pen(Theme.Accent);
            g.DrawPath(pen, path);
        }

        if (kind == ButtonKind.Tile) PaintTile(g, fore);
        else PaintCentred(g, fore);
    }

    void Colors(out Color back, out Color fore)
    {
        fore = Theme.Text;
        switch (kind)
        {
            case ButtonKind.Icon:
                back = down ? Theme.TilePressed : hover ? Theme.TileHover : Color.Empty;
                fore = hover ? Theme.Text : Theme.TextDim;
                break;
            case ButtonKind.Close:
                back = hover ? Theme.Danger : Color.Empty;
                fore = hover ? Color.White : Theme.TextDim;
                break;
            case ButtonKind.Tinted:
                back = down ? Theme.TilePressed : hover ? Theme.TileSelectedHover : Theme.TileSelected;
                break;
            case ButtonKind.Accent:
                back = hover ? Theme.AccentHover : Theme.Accent;
                fore = Color.White;
                break;
            case ButtonKind.Danger:
                back = hover ? Theme.Danger : Color.Empty;
                fore = hover ? Color.White : Theme.Danger;
                break;
            case ButtonKind.Chip:
                back = selected ? Theme.Accent : hover ? Theme.TileHover : Theme.Tile;
                fore = selected ? Color.White : hover ? Theme.Text : Theme.TextDim;
                break;
            case ButtonKind.Tile when selected:
                back = hover ? Theme.TileSelectedHover : Theme.TileSelected;
                break;
            default:
                back = down ? Theme.TilePressed : hover ? Theme.TileHover : Theme.Tile;
                break;
        }
        if (!Enabled) fore = Color.FromArgb(90, 96, 108);
    }

    // Icon and text side by side, in the middle.
    void PaintCentred(Graphics g, Color fore)
    {
        var icons = kind is ButtonKind.Icon or ButtonKind.Close ? ui.Icons : ui.IconsSmall;
        var glyphWidth = glyph.Length > 0 ? Ui.GlyphWidth(icons) : 0;
        var textWidth = Text.Length > 0 ? TextRenderer.MeasureText(g, Text, ui.Text, Size, TextFlags).Width : 0;
        var gap = glyphWidth > 0 && textWidth > 0 ? ui.Px(6) : 0;
        var room = Width - ui.Px(8);
        textWidth = Math.Min(textWidth, Math.Max(0, room - glyphWidth - gap));

        var x = (Width - glyphWidth - gap - textWidth) / 2;
        if (glyphWidth > 0)
            Ui.DrawGlyph(g, glyph, icons, new Rectangle(x, 0, glyphWidth, Height), fore);
        if (textWidth > 0)
            TextRenderer.DrawText(g, Text, ui.Text, new Rectangle(x + glyphWidth + gap, 0, textWidth, Height), fore, TextFlags);
    }

    // Name on the left, then the command it types in a dimmed fixed-width font, then the shortcut.
    void PaintTile(Graphics g, Color fore)
    {
        var pad = ui.Px(10);
        var left = pad;
        var right = Width - pad;

        if (selected)
        {
            var bar = new Rectangle(ui.Px(3), ui.Px(8), ui.Px(3), Height - ui.Px(16));
            using var path = Ui.Round(bar, ui.Px(2));
            using var brush = new SolidBrush(Theme.Accent);
            g.FillPath(brush, path);
        }

        if (badge.Length > 0)
        {
            var size = TextRenderer.MeasureText(g, badge, ui.Small, Size, TextFlags);
            var width = size.Width + ui.Px(10);
            if (width < (right - left) / 2)
            {
                var box = new Rectangle(right - width, (Height - ui.Px(18)) / 2, width, ui.Px(18));
                using (var path = Ui.Round(box, ui.Px(4)))
                using (var brush = new SolidBrush(Theme.Border))
                    g.FillPath(brush, path);
                TextRenderer.DrawText(g, badge, ui.Small, box, Theme.TextDim,
                    TextFlags | TextFormatFlags.HorizontalCenter);
                right = box.Left - ui.Px(6);
            }
        }

        var room = right - left;
        if (room <= 0) return;

        var nameWidth = TextRenderer.MeasureText(g, Text, ui.Text, Size, TextFlags).Width;
        if (detail.Length == 0 || room < ui.Px(120))
        {
            TextRenderer.DrawText(g, Text, ui.Text, new Rectangle(left, 0, room, Height), fore, TextFlags);
            return;
        }

        // A steady column for the names, so the previews line up; a long name may take a bit more.
        var column = Math.Min(Math.Max(nameWidth, room * 42 / 100), room * 68 / 100);
        TextRenderer.DrawText(g, Text, ui.Text, new Rectangle(left, 0, column, Height), fore, TextFlags);
        var detailLeft = left + column + ui.Px(10);
        if (right - detailLeft > ui.Px(24))
            TextRenderer.DrawText(g, detail, ui.Mono, new Rectangle(detailLeft, 0, right - detailLeft, Height), Theme.TextDim, TextFlags);
    }
}

/// <summary>A text box in a rounded field, with an optional icon. The border lights up while it has focus.</summary>
public sealed class FieldBox : Control
{
    readonly bool mono;
    Ui ui;
    string glyph = "";

    public FieldBox(Ui ui, TextBox? box = null, bool mono = false)
    {
        this.ui = ui;
        this.mono = mono;
        Box = box ?? new TextBox();
        Box.BorderStyle = BorderStyle.None;
        Box.BackColor = Theme.Field;
        Box.ForeColor = Theme.Text;
        Box.Font = mono ? ui.Mono : ui.Text;
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();

        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Cursor = Cursors.IBeam;
        Controls.Add(Box);
    }

    public TextBox Box { get; }

    public Ui Ui
    {
        get => ui;
        set
        {
            ui = value;
            Box.Font = mono ? value.Mono : value.Text;
            PlaceBox();
            Invalidate();
        }
    }

    public string Glyph { get => glyph; set { glyph = value; PlaceBox(); Invalidate(); } }

    protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceBox(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Box.Focus(); }

    void PlaceBox()
    {
        var left = ui.Px(glyph.Length > 0 ? 28 : 9);
        var width = Math.Max(0, Width - left - ui.Px(9));
        if (Box.Multiline) Box.Bounds = new Rectangle(left, ui.Px(6), width, Math.Max(0, Height - ui.Px(12)));
        else Box.Bounds = new Rectangle(left, Math.Max(0, (Height - Box.PreferredHeight) / 2), width, Box.PreferredHeight);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Window);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var area = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Ui.Round(area, ui.Px(6)))
        using (var brush = new SolidBrush(Theme.Field))
        using (var pen = new Pen(Box.Focused ? Theme.Accent : Theme.Border))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }

        if (glyph.Length > 0)
            Ui.DrawGlyph(g, glyph, ui.Icons, new Rectangle(0, 0, ui.Px(28), Height), Theme.TextDim);
    }
}
