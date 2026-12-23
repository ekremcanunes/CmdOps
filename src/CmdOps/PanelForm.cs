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
/// Commands show 10 per page (2 columns × 5 rows); the search box and the group chips narrow them down.
/// </summary>
public sealed class PanelForm : ScaledForm
{
    const string Title = "CmdOps";
    const int Rows = 5;
    const int HandleWidth = 88;
    const double IdleOpacity = 0.6; // fades when the mouse is elsewhere

    readonly string baseDir;
    Settings settings; // re-read on reload
    readonly DarkToolTip tooltip;
    readonly GripLabel handle;
    readonly FieldBox searchField;
    readonly TextBox searchBox;
    readonly FlatButton modeButton, addButton, hideButton, closeButton;
    readonly FlatButton chipPrev, chipNext;
    readonly List<FlatButton> chips = new();
    readonly FlatButton[] tiles = new FlatButton[ResultPager.PageSize];
    readonly FlatButton noMatches, clipButton, clearButton, prevButton, nextButton;
    readonly Label pageLabel = new();
    readonly StatusBanner banner; // covers the whole header row while a warning shows
    readonly Timer statusTimer = new() { Interval = 2500 };
    readonly Timer uiTimer = new() { Interval = 100 };
    // After handing focus back to the target, wait a moment before checking that it really got it.
    readonly Timer focusTimer = new() { Interval = 100 };
    // A save from an editor arrives as several file events: wait until they stop.
    readonly Timer reloadTimer = new() { Interval = 250 };
    readonly TextSender sender;
    readonly ResultPager pager = new();
    readonly HotkeyManager hotkeys;
    readonly int ownProcessId;
    FileSystemWatcher? watcher;
    NotifyIcon? trayIcon;          // created when the panel first shows, so tests don't flash a tray icon
    ContextMenuStrip? trayMenu;
    readonly ToolStripMenuItem trayShowHide = new(), trayAdd = new(), trayReload = new(), trayLanguage = new(), trayExit = new();
    CommandEditorForm? editor;

    IReadOnlyList<CommandEntry> commands = Array.Empty<CommandEntry>();
    IReadOnlyList<CommandGroup> groups = Array.Empty<CommandGroup>();
    string selectedGroup = ""; // "" shows every group, ClipboardHistory.Group the clipboard tab
    readonly ClipboardHistory history = new();
    readonly Timer clipboardTimer = new() { Interval = 60 };
    readonly ContextMenuStrip clipboardMenu = new();
    bool historyOn, listening;
    int clipboardTries;
    int chipOffset;            // first chip shown, when they don't all fit
    Rectangle chipRow, tileArea; // tileArea: the first row of buttons, both columns
    IntPtr target;             // the window that had focus when the search box was clicked
    string? pendingText;       // waiting for focus to go back to the target
    bool pendingMarkers, pendingSecret;
    Language? pickedLanguage;  // null: follow Windows
    string? status;
    double progress;
    bool rounded;              // Windows rounds the corners and draws the border
    bool shown;
    int tick;
    IntPtr contextWindow;      // the window the group was last picked for
    string contextTitle = "", contextProcess = "";

    public PanelForm(string baseDir, Settings settings) : this(baseDir, settings, null) { }

    /// <param name="scale">A fixed display scale, for tests and screenshots.</param>
    internal PanelForm(string baseDir, Settings settings, float? scale) : base(scale)
    {
        this.baseDir = baseDir;
        this.settings = settings;
        sender = new TextSender(ShowStatus);
        tooltip = new DarkToolTip(() => Ui);
        hotkeys = new HotkeyManager(() => IsHandleCreated ? Handle : IntPtr.Zero);
        using (var self = Process.GetCurrentProcess()) ownProcessId = self.Id;

        Text = Title;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;

        // ----- Header: drag handle, search box, small buttons -----
        handle = new GripLabel(Ui, Title);
        handle.Clicked += (_, _) => { if (sender.IsTyping) sender.Stop(); };
        handle.DragEnded += (_, _) => SaveState();
        Controls.Add(handle);

        searchField = new FieldBox(Ui) { Glyph = Glyphs.Search };
        searchBox = searchField.Box;
        searchBox.TextChanged += (_, _) => RefreshResults();
        searchBox.KeyDown += (_, e) => OnSearchKey(e, keyUp: false);
        searchBox.KeyUp += (_, e) => OnSearchKey(e, keyUp: true);
        searchBox.GotFocus += (_, _) => RenderPage();  // the selection only shows while the keys can move it
        searchBox.LostFocus += (_, _) => RenderPage();
        searchBox.HandleCreated += (_, _) => UpdateSearchHint();
        Controls.Add(searchField);

        modeButton = AddButton(ButtonKind.Plain, "", CycleMode);
        addButton = AddButton(ButtonKind.Icon, Glyphs.Settings, () => OpenEditor(null));
        hideButton = AddButton(ButtonKind.Icon, Glyphs.Minimize, Hide);
        closeButton = AddButton(ButtonKind.Close, Glyphs.Close, Close);

        banner = new StatusBanner(Ui);
        banner.Click += (_, _) => HideStatus(); // click to get the header buttons back early
        Controls.Add(banner);

        // ----- Groups: one chip per [Group] in commands.txt, hidden when there are none -----
        chipPrev = AddButton(ButtonKind.Icon, Glyphs.ChevronLeft, () => StepGroup(-1));
        chipNext = AddButton(ButtonKind.Icon, Glyphs.ChevronRight, () => StepGroup(1));

        // ----- Body: 10 command buttons, reused on every page (2 columns × 5 rows, left column first) -----
        for (var i = 0; i < tiles.Length; i++)
        {
            var tile = new FlatButton(Ui, ButtonKind.Tile);
            tile.Pressed += (_, _) => { if (tile.Tag is CommandEntry e) SendEntry(e); };
            tile.RightPressed += (_, _) =>
            {
                if (tile.Tag is not CommandEntry e) return;
                if (ClipboardHistory.Owns(e)) ShowClipboardMenu(e);
                else OpenEditor(e);
            };
            tile.MouseWheel += OnWheel;
            tiles[i] = tile;
            Controls.Add(tile);
        }

        noMatches = AddButton(ButtonKind.Plain, Glyphs.Add, () =>
        {
            if (!OnClipboardTab) OpenEditor(null, newName: searchBox.Text.Trim());
            else if (!historyOn) SetClipboardHistory(true);
        });
        noMatches.MouseWheel += OnWheel;
        noMatches.Shown = false;

        // ----- Footer: Type clipboard + pager -----
        clipButton = AddButton(ButtonKind.Tinted, Glyphs.Paste, TypeClipboard);
        clearButton = AddButton(ButtonKind.Plain, Glyphs.Delete, ClearCopied);
        prevButton = AddButton(ButtonKind.Icon, Glyphs.ChevronLeft, () => { pager.ChangePage(-1); RenderPage(); });
        nextButton = AddButton(ButtonKind.Icon, Glyphs.ChevronRight, () => { pager.ChangePage(1); RenderPage(); });

        pageLabel.ForeColor = Theme.TextDim;
        pageLabel.BackColor = Theme.Window;
        pageLabel.AutoSize = false;
        pageLabel.TextAlign = ContentAlignment.MiddleCenter;
        pageLabel.MouseWheel += OnWheel;
        Controls.Add(pageLabel);

        MouseWheel += OnWheel;
        statusTimer.Tick += (_, _) => HideStatus();
        focusTimer.Tick += (_, _) => SendPendingText();
        reloadTimer.Tick += (_, _) => { reloadTimer.Stop(); Reload(); };
        uiTimer.Tick += (_, _) => OnUiTick();
        clipboardTimer.Tick += (_, _) => ReadClipboard();

        ApplySettings();
        LoadCommands();
        ApplyTexts();
        ApplyUi();
    }

    // ----- Language -----

    /// <summary>Every text on the panel that isn't set each time something is drawn.</summary>
    void ApplyTexts()
    {
        var t = Lang.T;
        tooltip.SetToolTip(handle, handle.Typing ? t.TypingClickToStop : t.DragToMove);
        tooltip.SetToolTip(addButton, t.AddTip);
        tooltip.SetToolTip(hideButton, t.HideTip);
        tooltip.SetToolTip(closeButton, t.CloseTip);
        tooltip.SetToolTip(chipPrev, t.PreviousGroup);
        tooltip.SetToolTip(chipNext, t.NextGroup);
        tooltip.SetToolTip(prevButton, t.PreviousPage);
        tooltip.SetToolTip(nextButton, t.NextPage);
        tooltip.SetToolTip(clipButton, t.TypeClipboardTip);
        clipButton.Text = t.TypeClipboard;
        clearButton.Text = t.Clear;
        tooltip.SetToolTip(clearButton, t.ClipClearTip);
        chips[0].Text = t.AllGroups;
        chips[chips.Count - 1].Text = t.ClipTab;
        tooltip.SetToolTip(chips[chips.Count - 1], t.ClipTabTip);
        UpdateModeButton();
        UpdateSearchHint();

        trayAdd.Text = t.TrayAdd;
        trayReload.Text = t.TrayReload;
        trayLanguage.Text = t.TrayLanguage;
        trayExit.Text = t.TrayExit;
        foreach (ToolStripMenuItem item in trayLanguage.DropDownItems) item.Checked = item.Tag is Language l && l == Lang.Current;
    }

    /// <summary>Switches the app to another language, and remembers it for next time.</summary>
    internal void SetLanguage(Language language)
    {
        Lang.Set(language);
        pickedLanguage = language;
        ApplyTexts();
        PlaceChips();
        RenderPage();
        if (editor != null && !editor.IsDisposed) editor.ApplyTexts();
        SaveState();
    }

    FlatButton AddButton(ButtonKind kind, string glyph, Action onPress)
    {
        var button = new FlatButton(Ui, kind) { Glyph = glyph };
        button.Pressed += (_, _) => onPress();
        Controls.Add(button);
        return button;
    }

    // ----- Layout: every position comes from here, scaled for the monitor -----

    protected override void ApplyUi()
    {
        var ui = Ui;
        SuspendLayout();
        Font = ui.Text;
        pageLabel.Font = ui.Text;
        handle.Ui = ui;
        banner.Ui = ui;
        searchField.Ui = ui;
        foreach (var button in Controls.OfType<FlatButton>()) button.Ui = ui;

        int pad = ui.Px(8), gap = ui.Px(4), rowGap = ui.Px(6), row = ui.Px(30), icon = ui.Px(28);
        var column = ui.Px(settings.Width);
        var inner = 2 * column + rowGap;
        var y = pad;

        // Header, from both ends towards the search box in the middle.
        handle.Bounds = new Rectangle(pad, y, ui.Px(HandleWidth), row);
        var right = pad + inner;
        foreach (var button in new[] { closeButton, hideButton, addButton })
        {
            button.Bounds = new Rectangle(right - icon, y, icon, row);
            right -= icon + gap;
        }
        modeButton.Bounds = new Rectangle(right - ui.Px(58), y, ui.Px(58), row);
        right = modeButton.Left - gap;
        searchField.Bounds = Rectangle.FromLTRB(handle.Right + gap, y, right, y + row);
        banner.Bounds = new Rectangle(pad, y, inner, row);
        y += row + rowGap;

        if (chips.Count > 0)
        {
            chipRow = new Rectangle(pad, y, inner, ui.Px(24));
            y += chipRow.Height + rowGap;
        }
        else chipRow = Rectangle.Empty;
        PlaceChips();

        tileArea = new Rectangle(pad, y, inner, row);
        PlaceTiles();
        var bodyHeight = Rows * row + (Rows - 1) * gap;
        noMatches.Bounds = new Rectangle(pad, y, inner, bodyHeight);
        y += bodyHeight + rowGap;

        clipButton.Bounds = new Rectangle(pad, y, column, row);
        PlaceClearButton();
        prevButton.Bounds = new Rectangle(pad + column + rowGap, y, icon, row);
        nextButton.Bounds = new Rectangle(pad + inner - icon, y, icon, row);
        pageLabel.Bounds = Rectangle.FromLTRB(prevButton.Right, y, nextButton.Left, y + row);
        y += row + pad;

        ClientSize = new Size(inner + 2 * pad, y);
        ResumeLayout(false);
        Invalidate();
    }

    // On the clipboard tab, Type clipboard makes room for Clear.
    void PlaceClearButton()
    {
        var column = (tileArea.Width - Ui.Px(6)) / 2;
        var width = Ui.Px(96);
        clearButton.Shown = OnClipboardTab;
        clearButton.Bounds = new Rectangle(tileArea.Left + column - width, clipButton.Top, width, clipButton.Height);
        clipButton.Width = OnClipboardTab ? column - width - Ui.Px(4) : column;
    }

    // Commands sit in two columns. A copied text has no name to go by, so it gets the whole width.
    void PlaceTiles()
    {
        var rowGap = Ui.Px(6);
        var column = OnClipboardTab ? tileArea.Width : (tileArea.Width - rowGap) / 2;
        for (var i = 0; i < tiles.Length; i++)
        {
            var bounds = new Rectangle(tileArea.Left + i / Rows * (column + rowGap),
                tileArea.Top + i % Rows * (tileArea.Height + Ui.Px(4)), column, tileArea.Height);
            if (tiles[i].Bounds != bounds) tiles[i].Bounds = bounds;
        }
    }

    // The chips that fit, starting at chipOffset and always including the selected one.
    void PlaceChips()
    {
        var ui = Ui;
        if (chips.Count == 0)
        {
            chipPrev.Shown = chipNext.Shown = false;
            return;
        }

        int gap = ui.Px(4), arrow = ui.Px(22);
        var widths = chips.Select(c => TextRenderer.MeasureText(c.Text, ui.Text).Width + ui.Px(14)).ToArray();
        var selected = Math.Max(0, chips.FindIndex(c => CommandDocument.SameGroup(GroupOf(c), selectedGroup)));
        var fitsAll = widths.Sum() + gap * (chips.Count - 1) <= chipRow.Width;

        var left = chipRow.Left;
        var room = chipRow.Width;
        if (fitsAll) chipOffset = 0;
        else
        {
            left += arrow + gap;
            room -= 2 * (arrow + gap);
            chipOffset = Math.Min(chipOffset, selected);
            while (LastFitting(widths, chipOffset, room, gap) < selected) chipOffset++;
        }

        var last = fitsAll ? chips.Count - 1 : LastFitting(widths, chipOffset, room, gap);
        var x = left;
        for (var i = 0; i < chips.Count; i++)
        {
            var visible = i >= chipOffset && i <= last;
            chips[i].Shown = visible;
            if (!visible) continue;
            chips[i].Bounds = new Rectangle(x, chipRow.Top, Math.Min(widths[i], room), chipRow.Height);
            x += widths[i] + gap;
        }

        chipPrev.Shown = chipNext.Shown = !fitsAll;
        chipPrev.Bounds = new Rectangle(chipRow.Left, chipRow.Top, arrow, chipRow.Height);
        chipNext.Bounds = new Rectangle(chipRow.Right - arrow, chipRow.Top, arrow, chipRow.Height);
        chipPrev.Enabled = selected > 0;
        chipNext.Enabled = selected < chips.Count - 1;
    }

    static int LastFitting(int[] widths, int first, int room, int gap)
    {
        var used = 0;
        var last = first; // the first one always shows, cut short if it must be
        for (var i = first; i < widths.Length; i++)
        {
            used += widths[i] + (i > first ? gap : 0);
            if (used > room && i > first) break;
            last = i;
        }
        return last;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        if (progress > 0)
        {
            // How far the command has been typed, along the top edge.
            using var brush = new SolidBrush(Theme.Accent);
            g.FillRectangle(brush, 0, 0, (int)(ClientSize.Width * progress), Ui.Px(2));
        }
        if (!rounded)
        {
            using var pen = new Pen(Theme.Border);
            g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
    }

    // ----- Warnings -----

    /// <summary>Shows a short warning in the header for 2.5 s.</summary>
    public void ShowStatus(string message)
    {
        status = message;
        banner.Text = message;
        banner.Shown = true;
        banner.BringToFront();
        statusTimer.Stop();
        statusTimer.Start();
    }

    void HideStatus()
    {
        statusTimer.Stop();
        status = null;
        banner.Shown = false;
    }

    // ----- Settings and commands -----

    void ApplySettings()
    {
        sender.Mode = settings.Mode;
        sender.Delay = settings.Delay;
        sender.PasteKey = settings.PasteKey;
        sender.Layout = settings.Layout;
        UpdateModeButton();
        UpdateSearchHint();
    }

    void CycleMode()
    {
        sender.Mode = sender.Mode switch
        {
            SendMode.Type => SendMode.Paste,
            SendMode.Paste => SendMode.Keys,
            _ => SendMode.Type,
        };
        UpdateModeButton();
    }

    void UpdateModeButton()
    {
        var t = Lang.T;
        modeButton.Text = sender.Mode switch
        {
            SendMode.Paste => t.ModePaste,
            SendMode.Keys => t.ModeKeys,
            _ => t.ModeType,
        };
        tooltip.SetToolTip(modeButton, string.Format(t.ModeTip, settings.PasteKey, settings.Layout));
    }

    void UpdateSearchHint()
    {
        var t = Lang.T;
        tooltip.SetToolTip(searchBox,
            t.SearchTip + (settings.Hotkey is { } hotkey ? "\n" + string.Format(t.SearchTipHotkey, hotkey) : ""));
        if (searchBox.IsHandleCreated)
            NativeMethods.SendMessage(searchBox.Handle, NativeMethods.EM_SETCUEBANNER, (IntPtr)1,
                settings.Hotkey is { } key ? string.Format(t.SearchWithKey, key) : t.Search);
    }

    /// <summary>Re-reads commands.txt and settings.ini in place. The panel stays where it is, the search is kept.</summary>
    internal void Reload()
    {
        try
        {
            settings = Settings.Load(baseDir);
            ApplySettings();
            LoadCommands();
        }
        catch (IOException)
        {
            // The file is still being written: try again in a moment.
            reloadTimer.Stop();
            reloadTimer.Start();
            return;
        }
        ApplyUi();
        ApplyHotkeys();
    }

    void LoadCommands()
    {
        var document = CommandFile.LoadDocument(baseDir);
        commands = document.Entries;
        groups = document.Groups;
        if (!OnClipboardTab && !groups.Any(g => CommandDocument.SameGroup(g.Name, selectedGroup))) selectedGroup = "";
        contextWindow = IntPtr.Zero; // the rules may have changed: look at the window in front again

        foreach (var chip in chips)
        {
            Controls.Remove(chip);
            chip.Dispose();
        }
        chips.Clear();
        AddChip(Lang.T.AllGroups, "");
        foreach (var group in groups) AddChip(group.Name, group.Name);
        AddChip(Lang.T.ClipTab, ClipboardHistory.Group);
        var clipboardChip = chips[chips.Count - 1];
        tooltip.SetToolTip(clipboardChip, Lang.T.ClipTabTip);
        clipboardChip.RightPressed += (_, _) => ShowClipboardMenu(null);
        RefreshResults();
    }

    void AddChip(string text, string group)
    {
        var chip = new FlatButton(Ui, ButtonKind.Chip) { Text = text, Tag = group };
        chip.Selected = CommandDocument.SameGroup(group, selectedGroup);
        chip.Pressed += (_, _) => SelectGroup(group);
        chip.MouseWheel += OnChipWheel;
        chips.Add(chip);
        Controls.Add(chip);
    }

    static string GroupOf(FlatButton chip) => chip.Tag as string ?? "";

    internal void SelectGroup(string group)
    {
        selectedGroup = group == ClipboardHistory.Group ? group
            : groups.FirstOrDefault(g => CommandDocument.SameGroup(g.Name, group))?.Name ?? "";
        foreach (var chip in chips) chip.Selected = CommandDocument.SameGroup(GroupOf(chip), selectedGroup);
        PlaceChips();
        RefreshResults();
    }

    void StepGroup(int delta)
    {
        if (chips.Count == 0) return;
        var index = Math.Max(0, chips.FindIndex(c => CommandDocument.SameGroup(GroupOf(c), selectedGroup)));
        SelectGroup(GroupOf(chips[Math.Min(Math.Max(index + delta, 0), chips.Count - 1)]));
    }

    void RefreshResults()
    {
        pager.PerPage = OnClipboardTab ? Rows : ResultPager.PageSize;
        PlaceTiles();
        PlaceClearButton();
        if (OnClipboardTab)
        {
            pager.SetResults(CommandSearch.Filter(history.Items, searchBox.Text));
            foreach (var chip in chips) chip.Selected = GroupOf(chip) == ClipboardHistory.Group;
            RenderPage();
            return;
        }

        // A search looks through every command; the chips only narrow the list while the box is empty.
        var searching = searchBox.Text.Trim().Length > 0;
        var source = searching || selectedGroup.Length == 0
            ? commands
            : commands.Where(c => CommandDocument.SameGroup(c.Group, selectedGroup)).ToList();
        pager.SetResults(CommandSearch.Filter(source, searchBox.Text));
        // No chip is lit while searching, so the results don't look limited to one group.
        foreach (var chip in chips) chip.Selected = !searching && CommandDocument.SameGroup(GroupOf(chip), selectedGroup);
        RenderPage();
    }

    void RenderPage()
    {
        // Closing takes the focus away from the search box, which lands here: by then there is nothing to draw on.
        if (Disposing || IsDisposed) return;

        var page = pager.CurrentPage;
        for (var i = 0; i < tiles.Length; i++)
        {
            var tile = tiles[i];
            if (i < page.Count)
            {
                var entry = page[i];
                tile.Text = entry.Name;
                var copied = ClipboardHistory.Owns(entry);
                tile.Detail = copied ? "" : entry.IsSecret ? SecretBox.Mask : entry.Text; // a copied text is its own name
                var lines = copied ? ClipboardHistory.LineCount(entry.Text) : 1;
                tile.Badge = lines > 1 ? string.Format(Lang.T.ClipLines, lines) : entry.Hotkey?.ToString() ?? "";
                tile.Tag = entry;
                tile.Selected = searchBox.Focused && i == pager.SelectedOnPage;
                tooltip.SetToolTip(tile, copied ? Shorten(entry.Text) + "\n\n" + Lang.T.ClipRightClick
                    : (entry.Description.Length > 0 ? entry.Description + "\n\n" : "")
                      + (entry.IsSecret ? Lang.T.SecretTip : entry.Text) + "\n\n" + Lang.T.RightClickToEdit);
                tile.Shown = true;
            }
            else
            {
                tile.Tag = null;
                tooltip.SetToolTip(tile, null);
                tile.Shown = false;
            }
        }

        clearButton.Enabled = history.Items.Count > 0;
        noMatches.Shown = page.Count == 0;
        var searching = searchBox.Text.Trim().Length > 0;
        noMatches.Glyph = OnClipboardTab ? Glyphs.Paste : Glyphs.Add;
        noMatches.Text = !OnClipboardTab ? (searching ? Lang.T.NoMatches : Lang.T.NoCommands)
            : !historyOn ? Lang.T.ClipOff
            : searching ? Lang.T.ClipNoMatches : Lang.T.ClipEmpty;
        pageLabel.Text = pager.PageLabel;
        prevButton.Enabled = pager.Page > 0;
        nextButton.Enabled = pager.Page < pager.PageCount - 1;
    }

    void OnWheel(object? s, MouseEventArgs e)
    {
        pager.ChangePage(e.Delta > 0 ? -1 : 1);
        RenderPage();
    }

    static string Shorten(string text) => text.Length <= 600 ? text : text.Substring(0, 600) + "…";

    void OnChipWheel(object? s, MouseEventArgs e) => StepGroup(e.Delta > 0 ? -1 : 1);

    // ----- For tests -----

    /// <summary>Is the current status message shown without being cut off?</summary>
    internal bool StatusFits => status != null && banner.Fits;
    internal bool TitleFits => handle.TitleFits;
    internal Size PanelPreferredSize => ClientSize;
    internal string PageLabelText => pageLabel.Text;
    internal string[] VisibleCommandNames => tiles.Where(t => t.Shown).Select(t => t.Text).ToArray();
    internal string[] VisibleDetails => tiles.Where(t => t.Shown).Select(t => t.Detail).ToArray();
    internal string[] VisibleTips => tiles.Where(t => t.Shown).Select(t => tooltip.GetToolTip(t)).ToArray();
    internal string ModeText => modeButton.Text;
    internal string[] GroupChips => chips.Select(c => c.Text).ToArray();
    internal string SelectedGroup => selectedGroup;
    internal void SetSearchText(string text) => searchBox.Text = text;
    internal string EmptyText => noMatches.Shown ? noMatches.Text : "";
    internal bool ClipboardHistoryOn => historyOn;
    internal bool ClearButtonEnabled => clearButton.Enabled;
    internal void StopTyping() => sender.Stop();
    internal void AddCopied(string text) { if (history.Add(text)) RefreshIfShown(); }

    /// <summary>Every control that is on show, with its place in the window.</summary>
    internal IEnumerable<KeyValuePair<string, Rectangle>> Places()
    {
        yield return new("handle", handle.Bounds);
        yield return new("search", searchField.Bounds);
        yield return new("mode", modeButton.Bounds);
        yield return new("add", addButton.Bounds);
        yield return new("hide", hideButton.Bounds);
        yield return new("close", closeButton.Bounds);
        foreach (var chip in chips.Where(c => c.Shown)) yield return new("chip " + chip.Text, chip.Bounds);
        if (chipPrev.Shown) yield return new("chips ‹", chipPrev.Bounds);
        if (chipNext.Shown) yield return new("chips ›", chipNext.Bounds);
        foreach (var tile in tiles.Where(t => t.Shown)) yield return new("tile " + tile.Text, tile.Bounds);
        yield return new("clipboard", clipButton.Bounds);
        if (clearButton.Shown) yield return new("clear", clearButton.Bounds);
        yield return new("page ‹", prevButton.Bounds);
        yield return new("page", pageLabel.Bounds);
        yield return new("page ›", nextButton.Bounds);
    }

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
            case SearchKeyAction.Send: if (pager.SelectedEntry is { } entry) SendEntry(entry); break;
            case SearchKeyAction.Clear: searchBox.Text = ""; ReturnFocus(); break;
        }
    }

    // ----- Sending -----

    void SendEntry(CommandEntry entry)
    {
        if (ClipboardHistory.Owns(entry)) SendText(entry.Text, markers: false);
        else if (!entry.IsSecret) SendText(entry.Text);
        else if (SecretBox.TryUnprotect(entry.Text, out var plain)) SendText(plain, markers: false, secret: true);
        else ShowStatus(Messages.CannotUnlock); // the file came from another PC or Windows account
    }

    /// <summary>
    /// Types the text into the target window. If the search box was used (the panel is active),
    /// focus goes back to the target first, and nothing is typed unless it really got it.
    /// </summary>
    void SendText(string text, bool markers = true, bool secret = false)
    {
        if (pendingText != null || sender.IsBusy) return; // still sending the previous one

        var foreground = NativeMethods.GetForegroundWindow();
        switch (FocusRules.Route(foreground == Handle, IsUsable(target), IsUsable(foreground)))
        {
            case SendRoute.Direct:
                sender.Send(text, foreground, markers, secret);
                break;
            case SendRoute.NoTarget:
                ShowStatus(Messages.NoTarget);
                break;
            case SendRoute.ReturnFocusFirst:
                pendingText = text;
                pendingMarkers = markers;
                pendingSecret = secret;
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
        if (FocusRules.FocusReturned(NativeMethods.GetForegroundWindow(), target)) sender.Send(text, target, pendingMarkers, pendingSecret);
        else ShowStatus(Messages.FocusNotReturned);
    }

    /// <summary>Esc: back to the target without typing anything.</summary>
    void ReturnFocus()
    {
        if (IsUsable(target)) NativeMethods.SetForegroundWindow(target);
    }

    /// <summary>A window we may type into: it exists, it isn't the desktop or the taskbar, and it isn't one of ours.</summary>
    bool IsUsable(IntPtr window)
    {
        if (window == IntPtr.Zero || !NativeMethods.IsWindow(window)) return false;
        if (FocusRules.IsShellWindow(NativeMethods.ClassNameOf(window))) return false;
        NativeMethods.GetWindowThreadProcessId(window, out var processId);
        return processId != ownProcessId; // the command editor is not a place to type commands into
    }

    internal void TypeClipboard()
    {
        NoteClipboard(); // what is typed from the clipboard belongs in its history, however it got there
        if (!ClipboardHelper.TryGetText(out var text)) ShowStatus(Messages.ClipboardBusy);
        else if (text != null) SendText(text, markers: false); // typed as it is: {cursor} means nothing here
    }

    // ----- Clipboard history -----

    bool OnClipboardTab => selectedGroup == ClipboardHistory.Group;

    /// <summary>Turning it off forgets everything, and Windows stops telling us about the clipboard.</summary>
    internal void SetClipboardHistory(bool on)
    {
        historyOn = on;
        if (!on)
        {
            clipboardTimer.Stop();
            history.Clear();
        }
        ListenToClipboard();
        NoteClipboard();
        RefreshIfShown();
        SaveState();
    }

    void ListenToClipboard()
    {
        var wanted = historyOn && IsHandleCreated;
        if (wanted == listening) return;
        if (wanted) listening = NativeMethods.AddClipboardFormatListener(Handle);
        else
        {
            if (IsHandleCreated) NativeMethods.RemoveClipboardFormatListener(Handle);
            listening = false;
        }
    }

    /// <summary>
    /// Takes in what is on the clipboard now: after each change, and also when the history is turned on or
    /// the clipboard is typed, so a text copied before that isn't missing.
    /// </summary>
    void NoteClipboard()
    {
        if (!listening) return; // off, or no window yet
        // Our own changes are not news: paste mode borrowing the clipboard, or a copy made in the editor.
        NativeMethods.GetWindowThreadProcessId(NativeMethods.GetClipboardOwner(), out var owner);
        if (owner == ownProcessId) return;
        clipboardTries = 0;
        clipboardTimer.Stop();
        clipboardTimer.Start(); // a moment later: some programs put their formats on it one by one
    }

    void ReadClipboard()
    {
        clipboardTimer.Stop();
        if (!historyOn) return;
        if (!SystemClipboard.TryReadForHistory(Handle, out var text))
        {
            if (++clipboardTries < 50) clipboardTimer.Start(); // another app has it open: keep trying for 3 s
            return;
        }
        if (history.Add(text)) RefreshIfShown();
    }

    /// <summary>Forgets the texts; the history stays on. The clipboard itself is left alone.</summary>
    internal void ClearCopied()
    {
        clipboardTimer.Stop();
        history.Clear();
        RefreshIfShown();
    }

    void RefreshIfShown()
    {
        if (OnClipboardTab) RefreshResults();
    }

    /// <param name="entry">The text that was right-clicked. Null: the tab itself.</param>
    void ShowClipboardMenu(CommandEntry? entry)
    {
        var t = Lang.T;
        clipboardMenu.Items.Clear();
        if (entry != null)
        {
            clipboardMenu.Items.Add(t.ClipKeep, null, (_, _) => OpenEditor(null, newText: entry.Text));
            clipboardMenu.Items.Add(t.ClipDelete, null, (_, _) => { history.Remove(entry); RefreshIfShown(); });
            clipboardMenu.Items.Add(new ToolStripSeparator());
        }
        if (historyOn) clipboardMenu.Items.Add(t.ClipClear, null, (_, _) => ClearCopied());
        clipboardMenu.Items.Add(historyOn ? t.ClipTurnOff : t.ClipTurnOn, null, (_, _) => SetClipboardHistory(!historyOn));
        clipboardMenu.Show(Cursor.Position);
    }

    // The panel is never the active window, so the menu isn't told about clicks elsewhere: look for them.
    void CloseMenuOnOutsideClick()
    {
        var clicked = NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) != 0 | NativeMethods.GetAsyncKeyState(NativeMethods.VK_RBUTTON) < 0;
        if (clicked && clipboardMenu.Visible && !clipboardMenu.Bounds.Contains(Cursor.Position)) clipboardMenu.Close();
    }

    // ----- Global shortcuts -----

    void ApplyHotkeys()
    {
        if (!IsHandleCreated) return;
        var bindings = HotkeyTable.Build(settings.Hotkey, commands, out var conflicts);
        var refused = hotkeys.Apply(bindings.Select(b => (b.Combo, (Action)(() => OnHotkey(b.Entry)))));
        var problem = conflicts.Concat(refused).FirstOrDefault();
        if (problem != null) ShowStatus(Messages.ShortcutInUse(problem));
    }

    void OnHotkey(CommandEntry? entry)
    {
        if (entry != null) SendEntry(entry);
        else OpenSearch();
    }

    /// <summary>The search-box shortcut: from any window to the search box, and back again if it is already open.</summary>
    void OpenSearch()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == Handle && searchBox.Focused)
        {
            searchBox.Text = "";
            ReturnFocus();
            return;
        }
        if (pendingText != null || sender.IsBusy) return;

        target = FocusRules.TargetAfterClick(foreground, Handle, target);
        if (!Visible) Show();
        HideStatus();
        ActivateForSearch();
        searchBox.SelectAll();
    }

    // ----- The command editor -----

    /// <param name="entry">The command to open. Null: a new one.</param>
    void OpenEditor(CommandEntry? entry, string? newName = null, string? newText = null)
    {
        if (editor == null || editor.IsDisposed)
        {
            editor = new CommandEditorForm(baseDir, settings.Hotkey, Reload) { LanguagePicked = SetLanguage };
            editor.Activated += (_, _) => hotkeys.Suspend();   // so a shortcut can be pressed into its box
            editor.Deactivate += (_, _) => hotkeys.Resume();
            editor.FormClosed += (_, _) => { hotkeys.Resume(); editor = null; };
            editor.PlaceNear(Bounds);
        }

        if (entry != null) editor.SelectEntry(entry);
        else editor.StartNew(newName, OnClipboardTab ? "" : selectedGroup, newText);
        editor.Show();
        editor.Activate();
        NativeMethods.SetForegroundWindow(editor.Handle);
    }

    // ----- Housekeeping, ten times a second -----

    void OnUiTick()
    {
        var typing = sender.IsTyping;
        var wanted = typing || searchBox.Focused || Bounds.Contains(Cursor.Position) ? 1.0 : IdleOpacity;
        if (Math.Abs(Opacity - wanted) > 0.001) Opacity = wanted;

        if (handle.Typing != typing)
        {
            handle.Typing = typing;
            tooltip.SetToolTip(handle, typing ? Lang.T.TypingClickToStop : Lang.T.DragToMove);
        }

        var done = typing ? sender.Progress : 0;
        if (Math.Abs(done - progress) > 0.0001)
        {
            progress = done;
            Invalidate(new Rectangle(0, 0, ClientSize.Width, Ui.Px(3)));
        }

        if (clipboardMenu.Visible) CloseMenuOnOutsideClick();
        if (++tick % 3 == 0) FollowWindow();
    }

    /// <summary>Shows the group that goes with the window in front, when a group has a rule for it.</summary>
    void FollowWindow()
    {
        // The clipboard tab stays: copying in one window and typing in another is what it is for.
        if (OnClipboardTab || !groups.Any(g => g.Match.Count > 0)) return;

        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == Handle || !IsUsable(foreground)) return;

        var title = NativeMethods.TitleOf(foreground);
        if (foreground == contextWindow && title == contextTitle) return; // only when the window changes: your own pick stays
        if (foreground != contextWindow) contextProcess = ProcessNameOf(foreground);
        contextWindow = foreground;
        contextTitle = title;

        var group = GroupRules.Pick(groups, title, contextProcess);
        if (group != null && !CommandDocument.SameGroup(group, selectedGroup)) SelectGroup(group);
    }

    static string ProcessNameOf(IntPtr window)
    {
        NativeMethods.GetWindowThreadProcessId(window, out var processId);
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException || e is InvalidOperationException
            || e is System.ComponentModel.Win32Exception) { return ""; }
    }

    // ----- Start-up: position, tray icon, watching the files -----

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        var state = PanelState.Load(baseDir);
        pickedLanguage = state.Language;
        historyOn = state.ClipboardHistory;
        ListenToClipboard();
        NoteClipboard();
        if (state.Group.Length > 0) SelectGroup(state.Group);
        if (state.Location is { } saved && PanelState.IsOnScreen(saved, Size, Screen.AllScreens.Select(s => s.WorkingArea)))
            Location = saved;
        else
        {
            var area = Screen.PrimaryScreen!.WorkingArea;
            Location = new Point(area.Right - Width - Ui.Px(12), area.Bottom - Height - Ui.Px(12));
        }

        shown = true;
        CreateTrayIcon();
        WatchFiles();
        uiTimer.Start();
    }

    void SaveState()
    {
        if (!shown) return;
        new PanelState
        {
            Location = Location,
            Group = OnClipboardTab ? "" : selectedGroup,
            Language = pickedLanguage,
            ClipboardHistory = historyOn,
        }.TrySave(baseDir);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        SaveState();
    }

    /// <summary>Reloads by itself when commands.txt or settings.ini is saved, in any editor.</summary>
    void WatchFiles()
    {
        try
        {
            watcher = new FileSystemWatcher(baseDir)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };
            watcher.Changed += OnFileEvent;
            watcher.Created += OnFileEvent;
            watcher.Deleted += OnFileEvent;
            watcher.Renamed += (s, e) => OnFileEvent(s, e);
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is ArgumentException || e is IOException || e is UnauthorizedAccessException)
        {
            watcher = null; // e.g. a folder that can't be watched: Reload in the tray menu still works
        }
    }

    // Runs on a background thread.
    void OnFileEvent(object source, FileSystemEventArgs e)
    {
        var name = Path.GetFileName(e.FullPath);
        var old = e is RenamedEventArgs renamed ? Path.GetFileName(renamed.OldFullPath) : null;
        if (!IsOurFile(name) && !IsOurFile(old)) return;
        try
        {
            if (IsHandleCreated) BeginInvoke((Action)(() => { reloadTimer.Stop(); reloadTimer.Start(); }));
        }
        catch (InvalidOperationException) { } // the panel closed in the meantime
    }

    static bool IsOurFile(string? name)
        => name != null && (Same(name, CommandFile.UserFileName) || Same(name, CommandFile.ExampleFileName) || Same(name, Settings.FileName));

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ----- Tray icon: hide the panel without closing it -----

    void CreateTrayIcon()
    {
        trayShowHide.Click += (_, _) => ToggleVisible();
        trayAdd.Click += (_, _) => OpenEditor(null);
        trayReload.Click += (_, _) => Reload();
        trayExit.Click += (_, _) => Close();
        foreach (var language in new[] { Language.English, Language.Turkish })
        {
            var item = new ToolStripMenuItem(Lang.NameOf(language)) { Tag = language };
            item.Click += (_, _) => SetLanguage(language);
            trayLanguage.DropDownItems.Add(item);
        }

        trayMenu = new ContextMenuStrip();
        trayMenu.Items.AddRange(new ToolStripItem[]
            { trayShowHide, trayAdd, trayReload, trayLanguage, new ToolStripSeparator(), trayExit });
        trayMenu.Opening += (_, _) => trayShowHide.Text = Visible ? Lang.T.TrayHide : Lang.T.TrayShow;
        trayShowHide.Text = Lang.T.TrayHide;
        ApplyTexts();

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

    bool IsOverSearchBox() => searchField.RectangleToScreen(searchField.ClientRectangle).Contains(Cursor.Position);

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

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Windows 11 rounds the corners and draws the border; elsewhere the panel draws a square border itself.
        rounded = NativeMethods.SetFrameAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, NativeMethods.DWMWCP_ROUND);
        if (rounded) NativeMethods.SetFrameAttribute(Handle, NativeMethods.DWMWA_BORDER_COLOR, Theme.ColorRef(Theme.Border));
        ApplyHotkeys();
        ListenToClipboard();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        hotkeys.Clear();
        if (listening) NativeMethods.RemoveClipboardFormatListener(Handle);
        listening = false;
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            var busy = pendingText != null || sender.IsBusy;
            if (FocusRules.ShouldActivate(IsOverSearchBox(), banner.Shown, busy))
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
        if (m.Msg == NativeMethods.WM_HOTKEY)
        {
            hotkeys.Handle(m.WParam.ToInt32());
            return;
        }
        if (m.Msg == NativeMethods.WM_CLIPBOARDUPDATE)
        {
            NoteClipboard();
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
            reloadTimer.Dispose();
            clipboardTimer.Dispose();
            clipboardMenu.Dispose();
            watcher?.Dispose();
            if (editor != null && !editor.IsDisposed) editor.Dispose();
            sender.Dispose();
            if (trayIcon != null)
            {
                trayIcon.Visible = false; // otherwise a ghost icon stays in the tray until the mouse passes over it
                trayIcon.Icon?.Dispose();
                trayIcon.Dispose();
            }
            trayMenu?.Dispose();
        }
        base.Dispose(disposing);
        if (disposing) tooltip.Dispose(); // after the controls it serves are gone
    }
}
