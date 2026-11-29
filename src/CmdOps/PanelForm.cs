using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace CmdOps;

/// <summary>
/// The always-on-top panel. It never activates when clicked (WS_EX_NOACTIVATE + MA_NOACTIVATE, and its
/// buttons can't take focus), so the terminal or VDI window you were typing in stays active.
/// Commands show 10 per page (2 columns × 5 rows); the search box narrows them down.
/// </summary>
public sealed class PanelForm : Form
{
    static readonly Color PanelBack = Color.FromArgb(30, 30, 30);
    static readonly Color SearchBack = Color.FromArgb(45, 45, 45);
    static readonly Color SelectedBack = Color.FromArgb(80, 80, 80);
    static readonly Color ClipboardBack = Color.FromArgb(40, 70, 110);
    static readonly Color HeaderText = Color.Gainsboro;
    static readonly Color WarningText = Color.Orange;
    const string Title = "≡ CmdOps";
    const int HandleWidth = 84;
    const int HeaderButtonsWidth = 196; // mode (72) + 4 small buttons (26), each with 4 px of margin
    const int Rows = 5;
    const int RowHeight = 32;           // 28 px button + 4 px margin

    readonly string baseDir;
    Settings settings; // re-read on reload
    readonly ToolTip tooltip = new() { ShowAlways = true };
    readonly FlowLayoutPanel root = NewPanel(FlowDirection.TopDown);
    readonly FlowLayoutPanel header = NewPanel(FlowDirection.LeftToRight);
    readonly FlowLayoutPanel body = NewPanel(FlowDirection.TopDown);
    readonly FlowLayoutPanel footer = NewPanel(FlowDirection.LeftToRight);
    readonly Label statusLabel = new(); // covers the whole header row while a warning shows
    readonly Label handle = new();
    readonly TextBox searchBox = new();
    readonly Label noMatches = new();
    readonly NoFocusButton[] commandButtons = new NoFocusButton[ResultPager.PageSize];
    readonly NoFocusButton modeButton, clipButton, prevButton, nextButton;
    readonly Label pageLabel = new();
    readonly Timer statusTimer = new() { Interval = 2500 };
    readonly Timer uiTimer = new() { Interval = 300 };
    // After handing focus back to the target, wait a moment before checking that it really got it.
    readonly Timer focusTimer = new() { Interval = 100 };
    readonly TextSender sender;
    readonly ResultPager pager = new();
    NotifyIcon? trayIcon;          // created when the panel first shows, so tests don't flash a tray icon
    ContextMenuStrip? trayMenu;

    IReadOnlyList<CommandEntry> commands = Array.Empty<CommandEntry>();
    IntPtr target;          // the window that had focus when the search box was clicked
    string? pendingText;    // waiting for focus to go back to the target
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
        root.Controls.Add(footer);

        // ----- Header: drag handle, search box, small buttons -----
        handle.Text = Title;
        handle.ForeColor = HeaderText;
        handle.AutoSize = false;
        handle.AutoEllipsis = true;
        handle.TextAlign = ContentAlignment.MiddleLeft;
        handle.Size = new Size(HandleWidth, 28);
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

        searchBox.BorderStyle = BorderStyle.FixedSingle;
        searchBox.BackColor = SearchBack;
        searchBox.ForeColor = Color.White;
        searchBox.Margin = new Padding(2, 4, 2, 2);
        tooltip.SetToolTip(searchBox,
            "Search: every word must appear in the name or the command\n↑↓ select · Enter type it · PgUp/PgDn page · Esc clear");
        searchBox.TextChanged += (_, _) => RefreshResults();
        searchBox.KeyDown += (_, e) => OnSearchKey(e, keyUp: false);
        searchBox.KeyUp += (_, e) => OnSearchKey(e, keyUp: true);
        header.Controls.Add(searchBox);

        modeButton = AddHeaderButton("", 72,
            "Send mode (click to switch)\nType: types character by character, no clipboard needed\nPaste: puts it on the clipboard and presses Ctrl+V",
            () => { sender.Mode = sender.Mode == SendMode.Type ? SendMode.Paste : SendMode.Type; UpdateModeLabel(); });
        AddHeaderButton("✎", 26, "Edit commands (Notepad)", EditCommands);
        AddHeaderButton("↻", 26, "Reload (after saving your changes)", Reload);
        AddHeaderButton("–", 26, "Hide to the tray (click the CmdOps tray icon to bring it back)", Hide);
        AddHeaderButton("✕", 26, "Close", Close);
        UpdateModeLabel();

        // ----- Body: 10 command buttons, reused on every page (2 columns × 5 rows, left column first) -----
        body.WrapContents = true;
        body.AutoSize = false;
        body.MouseWheel += OnWheel;

        noMatches.Text = "No matches";
        noMatches.ForeColor = Color.Gray;
        noMatches.AutoSize = false;
        noMatches.TextAlign = ContentAlignment.MiddleCenter;
        noMatches.Margin = new Padding(0);
        noMatches.MouseWheel += OnWheel;
        body.Controls.Add(noMatches);

        for (var i = 0; i < commandButtons.Length; i++)
        {
            var b = new NoFocusButton("", settings.Width);
            b.Click += (_, _) => { if (b.Tag is CommandEntry e) SendText(e.Text); };
            b.MouseWheel += OnWheel;
            commandButtons[i] = b;
            body.Controls.Add(b);
        }

        // ----- Footer: Type clipboard + pager -----
        clipButton = new NoFocusButton("Type clipboard", settings.Width) { BackColor = ClipboardBack };
        tooltip.SetToolTip(clipButton, "Types the text on your local clipboard into the active window");
        clipButton.Click += (_, _) => TypeClipboard();
        footer.Controls.Add(clipButton);

        prevButton = new NoFocusButton("‹", 26);
        prevButton.Click += (_, _) => { pager.ChangePage(-1); RenderPage(); };
        footer.Controls.Add(prevButton);

        pageLabel.ForeColor = HeaderText;
        pageLabel.AutoSize = false;
        pageLabel.TextAlign = ContentAlignment.MiddleCenter;
        pageLabel.Margin = new Padding(2);
        footer.Controls.Add(pageLabel);

        nextButton = new NoFocusButton("›", 26);
        nextButton.Click += (_, _) => { pager.ChangePage(1); RenderPage(); };
        footer.Controls.Add(nextButton);

        ApplyWidth();
        LoadCommands();

        statusTimer.Tick += (_, _) => HideStatus();
        focusTimer.Tick += (_, _) => SendPendingText();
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

    /// <summary>Re-reads commands.txt and settings.ini in place. The panel stays where it is, the search is kept.</summary>
    internal void Reload()
    {
        settings = Settings.Load(baseDir);
        sender.Mode = settings.Mode;
        sender.Delay = settings.Delay;
        UpdateModeLabel();
        ApplyWidth();
        LoadCommands();
    }

    /// <summary>Sizes everything from Width, which is the width of one column.</summary>
    void ApplyWidth()
    {
        var w = settings.Width;
        var inner = 2 * (w + 4); // two columns, each a button plus its margin
        searchBox.Width = inner - (HandleWidth + 4) - HeaderButtonsWidth - 4;
        body.Size = new Size(inner, Rows * RowHeight);
        noMatches.Size = body.Size;
        foreach (var b in commandButtons) b.Width = w;
        clipButton.Width = w;
        pageLabel.Size = new Size(w - 60, 28); // footer: clip (w+4) + ‹ (30) + label + › (30) = inner
    }

    void LoadCommands()
    {
        commands = CommandFile.Load(baseDir);
        RefreshResults();
    }

    void RefreshResults()
    {
        pager.SetResults(CommandSearch.Filter(commands, searchBox.Text));
        RenderPage();
    }

    void RenderPage()
    {
        var page = pager.CurrentPage;
        for (var i = 0; i < commandButtons.Length; i++)
        {
            var b = commandButtons[i];
            if (i < page.Count)
            {
                b.Text = page[i].Name;
                b.Tag = page[i];
                b.BackColor = i == pager.SelectedOnPage ? SelectedBack : NoFocusButton.DefaultBack;
                tooltip.SetToolTip(b, page[i].Text);
                b.Visible = true;
            }
            else
            {
                b.Tag = null;
                tooltip.SetToolTip(b, null);
                b.Visible = false;
            }
        }
        noMatches.Visible = page.Count == 0 && searchBox.Text.Trim().Length > 0;
        pageLabel.Text = pager.PageLabel;
        prevButton.Enabled = pager.Page > 0;
        nextButton.Enabled = pager.Page < pager.PageCount - 1;
    }

    void OnWheel(object? s, MouseEventArgs e)
    {
        pager.ChangePage(e.Delta > 0 ? -1 : 1);
        RenderPage();
    }

    // ----- For tests -----

    /// <summary>Is the current status message shown without being cut off?</summary>
    internal bool StatusFits => status != null
        && TextRenderer.MeasureText(statusLabel.Text, statusLabel.Font).Width <= statusLabel.Width;

    internal bool TitleFits => TextRenderer.MeasureText(Title, handle.Font).Width <= handle.Width;
    internal Size PanelPreferredSize => GetPreferredSize(Size.Empty);
    internal string PageLabelText => pageLabel.Text;
    internal string[] VisibleCommandNames => commandButtons.Where(b => b.Tag != null).Select(b => b.Text).ToArray();
    internal void SetSearchText(string text) => searchBox.Text = text;

    // ----- Search box keys (only while the search box has focus: no keyboard hook) -----

    void OnSearchKey(KeyEventArgs e, bool keyUp)
    {
        if (!SearchKeys.IsOurs(e.KeyCode)) return; // ←/→ and typing stay in the box
        e.Handled = true;
        e.SuppressKeyPress = true; // no "ding" for Enter / Esc

        switch (SearchKeys.Map(e.KeyCode, keyUp))
        {
            case SearchKeyAction.Up: pager.MoveSelection(-1); RenderPage(); break;
            case SearchKeyAction.Down: pager.MoveSelection(1); RenderPage(); break;
            case SearchKeyAction.PageUp: pager.ChangePage(-1); RenderPage(); break;
            case SearchKeyAction.PageDown: pager.ChangePage(1); RenderPage(); break;
            case SearchKeyAction.Send: if (pager.SelectedEntry is { } entry) SendText(entry.Text); break;
            case SearchKeyAction.Clear: searchBox.Text = ""; ReturnFocus(); break;
        }
    }

    // ----- Sending -----

    /// <summary>
    /// Types the text into the target window. If the search box was used (the panel is active),
    /// focus goes back to the target first, and nothing is typed unless it really got it.
    /// </summary>
    void SendText(string text)
    {
        if (pendingText != null || sender.IsBusy) return; // still sending the previous one

        var foreground = NativeMethods.GetForegroundWindow();
        switch (FocusRules.Route(foreground == Handle, IsUsable(target), IsUsable(foreground)))
        {
            case SendRoute.Direct:
                sender.Send(text);
                break;
            case SendRoute.NoTarget:
                ShowStatus("No target window");
                break;
            case SendRoute.ReturnFocusFirst:
                pendingText = text;
                NativeMethods.SetForegroundWindow(target);
                focusTimer.Start();
                break;
        }
    }

    void SendPendingText()
    {
        focusTimer.Stop();
        var text = pendingText;
        pendingText = null;
        if (text == null) return;
        if (FocusRules.FocusReturned(NativeMethods.GetForegroundWindow(), target)) sender.Send(text);
        else ShowStatus("Focus not returned");
    }

    /// <summary>Esc: back to the target without typing anything.</summary>
    void ReturnFocus()
    {
        if (IsUsable(target)) NativeMethods.SetForegroundWindow(target);
    }

    /// <summary>A window we may type into: it exists, and it isn't the desktop or the taskbar.</summary>
    static bool IsUsable(IntPtr window)
        => window != IntPtr.Zero
        && NativeMethods.IsWindow(window)
        && !FocusRules.IsShellWindow(NativeMethods.ClassNameOf(window));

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

    NoFocusButton AddHeaderButton(string text, int width, string tip, Action onClick)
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

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(area.Right - Width - 12, area.Bottom - Height - 12);
        CreateTrayIcon();
    }

    // ----- Tray icon: hide the panel without closing it -----

    void CreateTrayIcon()
    {
        var showHide = new ToolStripMenuItem("Hide", null, (_, _) => ToggleVisible());
        trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add(showHide);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => Close()));
        trayMenu.Opening += (_, _) => showHide.Text = Visible ? "Hide" : "Show";

        trayIcon = new NotifyIcon
        {
            Icon = AppIcon.Create(SystemInformation.SmallIconSize.Width),
            Text = "CmdOps",
            ContextMenuStrip = trayMenu,
            Visible = true,
        };
        trayIcon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ToggleVisible(); };
    }

    /// <summary>Show comes back where it was, without taking focus (ShowWithoutActivation).</summary>
    void ToggleVisible()
    {
        if (Visible) Hide();
        else Show();
    }

    // ----- Never take focus (except for the search box) -----

    protected override bool ShowWithoutActivation => true;

    bool IsOverSearchBox() => searchBox.RectangleToScreen(searchBox.ClientRectangle).Contains(Cursor.Position);

    /// <summary>The search box was clicked: become the active window so it can take typing.</summary>
    void ActivateForSearch()
    {
        NativeMethods.SetForegroundWindow(Handle);
        Activate();
        searchBox.Focus();
    }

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
            var busy = pendingText != null || sender.IsBusy;
            if (FocusRules.ShouldActivate(IsOverSearchBox(), statusLabel.Visible, busy))
            {
                // Remember who had focus before we take it: that's where commands go.
                target = FocusRules.TargetAfterClick(NativeMethods.GetForegroundWindow(), Handle, target);
                m.Result = (IntPtr)NativeMethods.MA_ACTIVATE;
                BeginInvoke((Action)ActivateForSearch);
                return;
            }
            m.Result = (IntPtr)NativeMethods.MA_NOACTIVATE;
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
            focusTimer.Dispose();
            sender.Dispose();
            tooltip.Dispose();
            if (trayIcon != null)
            {
                trayIcon.Visible = false; // otherwise a ghost icon stays in the tray until the mouse passes over it
                trayIcon.Icon?.Dispose();
                trayIcon.Dispose();
            }
            trayMenu?.Dispose();
        }
        base.Dispose(disposing);
    }
}
