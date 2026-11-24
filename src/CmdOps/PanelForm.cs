using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace CmdOps;

/// <summary>
/// The always-on-top panel. It never activates when clicked (WS_EX_NOACTIVATE + MA_NOACTIVATE, and its
/// buttons can't take focus), so the terminal or VDI window you were typing in stays active.
/// </summary>
public sealed class PanelForm : Form
{
    static readonly Color PanelBack = Color.FromArgb(30, 30, 30);
    static readonly Color ClipboardBack = Color.FromArgb(40, 70, 110);
    static readonly Color HeaderText = Color.Gainsboro;
    static readonly Color WarningText = Color.Orange;
    const string Title = "≡ CmdOps";
    const int HeaderButtonsWidth = 196; // mode (72) + 4 small buttons (26) + margins

    readonly string baseDir;
    Settings settings; // re-read on reload
    readonly ToolTip tooltip = new() { ShowAlways = true };
    readonly FlowLayoutPanel root = NewPanel(FlowDirection.TopDown);
    readonly FlowLayoutPanel header = NewPanel(FlowDirection.LeftToRight);
    readonly Label statusLabel = new(); // covers the whole header row while a warning shows
    readonly FlowLayoutPanel body = NewPanel(FlowDirection.TopDown);
    readonly Label handle = new();
    readonly NoFocusButton modeButton;
    readonly Timer statusTimer = new() { Interval = 2500 };
    readonly Timer uiTimer = new() { Interval = 300 };
    readonly TextSender sender;

    string? status;
    Point dragMouseStart, dragFormStart;

    public PanelForm(string baseDir, Settings settings)
    {
        this.baseDir = baseDir;
        this.settings = settings;
        sender = new TextSender(ShowStatus) { Mode = settings.Mode, Delay = settings.Delay };

        Text = "CmdOps";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = PanelBack;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(4);
        Font = new Font("Segoe UI", 9f);

        Controls.Add(root);

        // Warnings get the full header width: the drag handle alone is too narrow to read them.
        statusLabel.Visible = false;
        statusLabel.AutoSize = false;
        statusLabel.AutoEllipsis = true;
        statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        statusLabel.BackColor = PanelBack;
        statusLabel.ForeColor = WarningText;
        statusLabel.Click += (_, _) => HideStatus(); // click to get the header buttons back early
        Controls.Add(statusLabel);
        root.Controls.Add(header);
        root.Controls.Add(body);

        // Header: drag handle + small buttons
        handle.Text = Title;
        handle.ForeColor = HeaderText;
        handle.AutoSize = false;
        handle.AutoEllipsis = true;
        handle.TextAlign = ContentAlignment.MiddleLeft;
        handle.Size = new Size(settings.Width - HeaderButtonsWidth, 28);
        handle.Margin = new Padding(2);
        handle.Cursor = Cursors.SizeAll;
        tooltip.SetToolTip(handle, "Drag to move");
        handle.MouseDown += (_, _) => { dragMouseStart = Cursor.Position; dragFormStart = Location; };
        handle.MouseMove += (_, e) =>
        {
            // Moved by hand: the usual title-bar drag would activate the window.
            if (e.Button != MouseButtons.Left) return;
            var p = Cursor.Position;
            Location = new Point(dragFormStart.X + p.X - dragMouseStart.X, dragFormStart.Y + p.Y - dragMouseStart.Y);
        };
        header.Controls.Add(handle);

        modeButton = AddHeaderButton("", 72,
            "Send mode (click to switch)\nType: types character by character, no clipboard needed\nPaste: puts it on the clipboard and presses Ctrl+V",
            () => { sender.Mode = sender.Mode == SendMode.Type ? SendMode.Paste : SendMode.Type; UpdateModeLabel(); });
        AddHeaderButton("✎", 26, "Edit commands (Notepad)", EditCommands);
        AddHeaderButton("↻", 26, "Reload (after saving your changes)", Reload);
        AddHeaderButton("–", 26, "Collapse / expand", () => body.Visible = !body.Visible);
        AddHeaderButton("✕", 26, "Close", Close);
        UpdateModeLabel();

        RebuildCommands();

        statusTimer.Tick += (_, _) => HideStatus();
        uiTimer.Tick += (_, _) =>
        {
            Opacity = Bounds.Contains(Cursor.Position) ? 1 : 0.6; // fades when the mouse is elsewhere
            UpdateHeader();
        };
        uiTimer.Start();
    }

    /// <summary>Shows a short warning in the header for 2.5 s (a MessageBox would take focus from the terminal).</summary>
    public void ShowStatus(string message)
    {
        status = message;
        statusLabel.Text = "⚠ " + message;
        var size = header.PreferredSize;
        statusLabel.Bounds = new Rectangle(root.Left + header.Left, root.Top + header.Top, size.Width, size.Height);
        statusLabel.Visible = true;
        statusLabel.BringToFront();
        statusTimer.Stop();
        statusTimer.Start();
    }

    void HideStatus()
    {
        statusTimer.Stop();
        status = null;
        statusLabel.Visible = false;
    }

    void EditCommands()
    {
        string path;
        try { path = CommandFile.EnsureUserFile(baseDir); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            ShowStatus("Cannot create commands.txt"); // e.g. the exe sits in a read-only folder
            return;
        }
        Process.Start("notepad.exe", "\"" + path + "\"");
    }

    /// <summary>Re-reads commands.txt and settings.ini in place. The panel stays where it is.</summary>
    void Reload()
    {
        settings = Settings.Load(baseDir);
        sender.Mode = settings.Mode;
        sender.Delay = settings.Delay;
        UpdateModeLabel();
        handle.Width = settings.Width - HeaderButtonsWidth;
        RebuildCommands();
    }

    void RebuildCommands()
    {
        while (body.Controls.Count > 0) body.Controls[0].Dispose();
        body.AutoScroll = false;
        body.AutoSize = true;

        foreach (var c in CommandFile.Load(baseDir))
        {
            var text = c.Text;
            var b = new NoFocusButton(c.Name, settings.Width);
            tooltip.SetToolTip(b, text);
            b.Click += (_, _) => SendText(text);
            body.Controls.Add(b);
        }

        var clip = new NoFocusButton("Type clipboard", settings.Width) { BackColor = ClipboardBack };
        tooltip.SetToolTip(clip, "Types the text on your local clipboard into the active window");
        clip.Click += (_, _) => TypeClipboard();
        body.Controls.Add(clip);

        LimitToScreenHeight();
    }

    /// <summary>A long list stops the panel at the screen height and scrolls instead.</summary>
    void LimitToScreenHeight()
    {
        var maxHeight = Screen.FromControl(this).WorkingArea.Height - header.PreferredSize.Height - 40;
        var size = body.PreferredSize;
        if (size.Height <= maxHeight) return;

        var scrollBar = SystemInformation.VerticalScrollBarWidth;
        foreach (Control b in body.Controls) b.Width -= scrollBar; // make room so the panel keeps its width
        body.AutoSize = false;
        body.AutoScroll = true;
        body.Size = new Size(size.Width, maxHeight);
    }

    /// <summary>For tests: is the current status message shown without being cut off?</summary>
    internal bool StatusFits => status != null
        && TextRenderer.MeasureText(statusLabel.Text, statusLabel.Font).Width <= statusLabel.Width;

    void SendText(string text) => sender.Send(text);

    void TypeClipboard()
    {
        if (!ClipboardHelper.TryGetText(out var text)) ShowStatus("Clipboard busy");
        else if (text != null) SendText(text);
    }

    void UpdateModeLabel() => modeButton.Text = sender.Mode.ToString();

    void UpdateHeader()
    {
        var text = Keyboard.Busy ? "Typing…" : Title; // warnings show in statusLabel instead
        if (handle.Text != text) handle.Text = text;
    }

    NoFocusButton AddHeaderButton(string text, int width, string tip, System.Action onClick)
    {
        var b = new NoFocusButton(text, width);
        tooltip.SetToolTip(b, tip);
        b.Click += (_, _) => onClick();
        header.Controls.Add(b);
        return b;
    }

    static FlowLayoutPanel NewPanel(FlowDirection direction) => new()
    {
        FlowDirection = direction,
        WrapContents = false,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Margin = new Padding(0),
    };

    protected override void OnLoad(System.EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(area.Right - Width - 12, area.Bottom - Height - 12);
    }

    // ----- Never take focus -----

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            m.Result = (System.IntPtr)NativeMethods.MA_NOACTIVATE;
            return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            uiTimer.Dispose();
            statusTimer.Dispose();
            sender.Dispose();
            tooltip.Dispose();
        }
        base.Dispose(disposing);
    }
}
