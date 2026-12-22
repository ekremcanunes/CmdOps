using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace CmdOps;

/// <summary>
/// The window for adding and changing commands, so commands.txt never has to be opened by hand. The list
/// on the left shows every command; the fields on the right edit one. Saving rewrites only the lines that
/// changed: comments and the order of the file stay as they are.
/// </summary>
public sealed class CommandEditorForm : ScaledForm
{
    const TextFormatFlags RowFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine
        | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

    /// <summary>One line of the list: a command, a group heading, or "New command" at the top.</summary>
    sealed class Row
    {
        public CommandEntry? Entry;
        public string? Header;
        public bool IsNew;
    }

    /// <summary>A box that takes a key combination instead of text: click it, then press the keys.</summary>
    sealed class HotkeyBox : TextBox
    {
        KeyCombo? combo;

        public HotkeyBox()
        {
            ShortcutsEnabled = false; // no paste, no context menu: only key presses get in
            Cursor = Cursors.Hand;
        }

        // Not read-only (a read-only box hides its hint text); typed characters are simply dropped.
        protected override void OnKeyPress(KeyPressEventArgs e) => e.Handled = true;

        public event EventHandler? ComboChanged;

        public KeyCombo? Combo
        {
            get => combo;
            set { combo = value; Text = value?.ToString() ?? ""; }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            var key = keyData & Keys.KeyCode;
            var bare = (keyData & Keys.Modifiers) == 0;
            // Tab, Esc and Enter keep their usual meaning in the window.
            if (key == Keys.Tab || (bare && (key == Keys.Escape || key == Keys.Enter)))
                return base.ProcessCmdKey(ref msg, keyData);

            if (bare && (key == Keys.Back || key == Keys.Delete)) Set(null);
            else if (key is Keys.ShiftKey or Keys.ControlKey or Keys.Menu or Keys.LWin or Keys.RWin) { } // wait for the key itself
            else if (KeyCombo.TryFromKeys(keyData, out var pressed)) Set(pressed);
            return true;
        }

        void Set(KeyCombo? value)
        {
            Combo = value;
            ComboChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    readonly string baseDir;
    readonly KeyCombo? searchHotkey;
    readonly Action onSaved;

    readonly FieldBox filterField, nameField, commandField, groupField, matchField, hotkeyField;
    readonly TextBox filterBox, nameBox, commandBox, groupBox, matchBox;
    readonly HotkeyBox hotkeyBox = new();
    readonly ListBox list = new();
    readonly Label nameLabel, commandLabel, hintLabel, groupLabel, matchLabel, hotkeyLabel, statusLabel;
    readonly FlatButton cursorButton, clearHotkeyButton, saveButton, deleteButton, upButton, downButton, notepadButton;
    readonly List<FlatButton> groupChips = new();
    readonly ToolTip tooltip = new();
    readonly Timer statusTimer = new() { Interval = 3500 };
    Rectangle groupChipArea;

    CommandDocument document = CommandDocument.Parse("");
    DateTime stamp;             // commands.txt as it was when last read or written here
    CommandEntry? editing;      // null: a new command
    string loadedName = "", loadedText = "", loadedGroup = "", loadedMatch = "";
    KeyCombo? loadedHotkey;
    bool loading, confirmDelete, closeArmed;

    /// <param name="searchHotkey">The shortcut that opens the search box; a command can't have the same one.</param>
    /// <param name="onSaved">Called after every change to commands.txt.</param>
    public CommandEditorForm(string baseDir, KeyCombo? searchHotkey, Action onSaved)
        : this(baseDir, searchHotkey, onSaved, null) { }

    /// <param name="scale">A fixed display scale, for tests and screenshots.</param>
    internal CommandEditorForm(string baseDir, KeyCombo? searchHotkey, Action onSaved, float? scale) : base(scale)
    {
        this.baseDir = baseDir;
        this.searchHotkey = searchHotkey;
        this.onSaved = onSaved;

        Text = "CmdOps commands";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true; // the panel is always on top; its editor must not end up underneath it
        KeyPreview = true;
        Icon = AppIcon.Create(32);

        // ----- Left: the list -----
        filterField = AddField(out filterBox, hint: "Filter");
        filterField.Glyph = Glyphs.Search;
        filterBox.TextChanged += (_, _) => RebuildList(editing);

        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.BorderStyle = BorderStyle.None;
        list.BackColor = Theme.Field;
        list.ForeColor = Theme.Text;
        list.IntegralHeight = false;
        list.DrawItem += DrawRow;
        list.SelectedIndexChanged += (_, _) => OnRowSelected();
        list.HandleCreated += (_, _) => NativeMethods.UseDarkScrollBars(list.Handle);
        Controls.Add(list);

        upButton = AddButton(ButtonKind.Icon, "", Glyphs.Up, "Move up within its group", () => MoveEntry(-1));
        downButton = AddButton(ButtonKind.Icon, "", Glyphs.Down, "Move down within its group", () => MoveEntry(1));
        notepadButton = AddButton(ButtonKind.Plain, "Open in Notepad", "", "Edit commands.txt as text", OpenNotepad);

        // ----- Right: one command -----
        nameLabel = AddLabel("Name on the button");
        nameField = AddField(out nameBox, hint: "Follow logs");

        commandLabel = AddLabel("Command");
        cursorButton = AddButton(ButtonKind.Plain, "Insert {cursor}", "",
            "After the command is typed, the cursor goes back to this spot", InsertCursorMarker);
        commandField = AddField(out commandBox, mono: true);
        commandBox.Multiline = true;   // long commands wrap; a line break is still never part of a command
        commandBox.WordWrap = true;
        commandBox.AcceptsReturn = false;
        hintLabel = AddLabel("");

        groupLabel = AddLabel("Group (optional)");
        groupField = AddField(out groupBox, hint: "Docker");
        groupBox.TextChanged += (_, _) => OnGroupTyped();

        matchLabel = AddLabel("Show this group when the window title contains");
        matchField = AddField(out matchBox, hint: "prod; staging");

        hotkeyLabel = AddLabel("Shortcut (optional): types the command from any window");
        hotkeyField = AddField(out _, hotkeyBox, hint: "Click here, then press the keys");
        hotkeyBox.ComboChanged += (_, _) => OnEdited();
        clearHotkeyButton = AddButton(ButtonKind.Plain, "Clear", "", "Remove the shortcut",
            () => { hotkeyBox.Combo = null; OnEdited(); });

        statusLabel = AddLabel("");
        deleteButton = AddButton(ButtonKind.Danger, "Delete", "", "", Delete, focusable: true);
        saveButton = AddButton(ButtonKind.Accent, "Add", "", "Ctrl+S", () => Save(), focusable: true);

        foreach (var box in new[] { nameBox, commandBox, groupBox, matchBox }) box.TextChanged += (_, _) => OnEdited();
        statusTimer.Tick += (_, _) => { statusTimer.Stop(); statusLabel.Text = ""; };

        // Tab order: the fields in reading order, then Save.
        var order = new Control[] { nameField, commandField, groupField, matchField, hotkeyField, saveButton, deleteButton, filterField, list };
        for (var i = 0; i < order.Length; i++) order[i].TabIndex = i;

        ReadDocument();
        RebuildGroupChips();
        RebuildList(null);
        BeginNew(null, null);
        ApplyUi();
    }

    // ----- Building blocks -----

    FieldBox AddField(out TextBox box, TextBox? custom = null, bool mono = false, string hint = "")
    {
        var field = new FieldBox(Ui, custom, mono);
        box = field.Box;
        if (hint.Length > 0)
        {
            var target = field.Box;
            target.HandleCreated += (_, _) => NativeMethods.SendMessage(target.Handle, NativeMethods.EM_SETCUEBANNER, (IntPtr)1, hint);
        }
        Controls.Add(field);
        return field;
    }

    Label AddLabel(string text)
    {
        var label = new Label
        {
            Text = text,
            AutoSize = false,
            UseMnemonic = false,
            ForeColor = Theme.TextDim,
            BackColor = Theme.Window,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        Controls.Add(label);
        return label;
    }

    FlatButton AddButton(ButtonKind kind, string text, string glyph, string tip, Action onPress, bool focusable = false)
    {
        var button = new FlatButton(Ui, kind, focusable) { Text = text, Glyph = glyph };
        if (tip.Length > 0) tooltip.SetToolTip(button, tip);
        button.Pressed += (_, _) => onPress();
        Controls.Add(button);
        return button;
    }

    // ----- Layout -----

    protected override void ApplyUi()
    {
        var ui = Ui;
        SuspendLayout();
        Font = ui.Text;
        foreach (var button in Controls.OfType<FlatButton>()) button.Ui = ui;
        foreach (var box in Controls.OfType<FieldBox>()) box.Ui = ui;
        foreach (var caption in Controls.OfType<Label>()) caption.Font = ui.Text;
        hintLabel.Font = ui.Small;
        list.Font = ui.Text;
        list.ItemHeight = ui.Px(26);

        int pad = ui.Px(14), gap = ui.Px(8), field = ui.Px(30), label = ui.Px(18), section = ui.Px(12);
        var leftWidth = ui.Px(280);
        var rightX = pad + leftWidth + ui.Px(18);
        var rightWidth = ui.Px(480);
        var width = rightX + rightWidth + pad;

        // Right column first: it decides the height.
        var y = pad;
        nameLabel.Bounds = new Rectangle(rightX, y, rightWidth, label);
        y += label + ui.Px(2);
        nameField.Bounds = new Rectangle(rightX, y, rightWidth, field);
        y += field + section;

        var cursorWidth = ui.Px(116);
        commandLabel.Bounds = new Rectangle(rightX, y, rightWidth - cursorWidth - gap, label);
        cursorButton.Bounds = new Rectangle(rightX + rightWidth - cursorWidth, y - ui.Px(4), cursorWidth, ui.Px(22));
        y += label + ui.Px(2);
        commandField.Bounds = new Rectangle(rightX, y, rightWidth, ui.Px(76));
        y += commandField.Height + ui.Px(4);
        hintLabel.Bounds = new Rectangle(rightX, y, rightWidth, label);
        y += label + section;

        groupLabel.Bounds = new Rectangle(rightX, y, rightWidth, label);
        y += label + ui.Px(2);
        groupField.Bounds = new Rectangle(rightX, y, ui.Px(190), field);
        groupChipArea = Rectangle.FromLTRB(groupField.Right + gap, y + ui.Px(3), rightX + rightWidth, y + ui.Px(27));
        PlaceGroupChips();
        y += field + section;

        matchLabel.Bounds = new Rectangle(rightX, y, rightWidth, label);
        y += label + ui.Px(2);
        matchField.Bounds = new Rectangle(rightX, y, rightWidth, field);
        y += field + section;

        hotkeyLabel.Bounds = new Rectangle(rightX, y, rightWidth, label);
        y += label + ui.Px(2);
        hotkeyField.Bounds = new Rectangle(rightX, y, ui.Px(240), field);
        clearHotkeyButton.Bounds = new Rectangle(hotkeyField.Right + gap, y, ui.Px(64), field);
        y += field + section;

        statusLabel.Bounds = new Rectangle(rightX, y, rightWidth, ui.Px(22));
        y += statusLabel.Height + ui.Px(10);
        deleteButton.Bounds = new Rectangle(rightX, y, ui.Px(124), ui.Px(32));
        saveButton.Bounds = new Rectangle(rightX + rightWidth - ui.Px(124), y, ui.Px(124), ui.Px(32));
        y += saveButton.Height + pad;
        var height = y;

        // Left column: filter, list, and the row of small buttons under it.
        var small = ui.Px(28);
        filterField.Bounds = new Rectangle(pad, pad, leftWidth, field);
        var bottomRow = height - pad - small;
        list.Bounds = Rectangle.FromLTRB(pad, filterField.Bottom + gap, pad + leftWidth, bottomRow - gap);
        upButton.Bounds = new Rectangle(pad, bottomRow, small, small);
        downButton.Bounds = new Rectangle(upButton.Right + ui.Px(4), bottomRow, small, small);
        notepadButton.Bounds = Rectangle.FromLTRB(downButton.Right + gap, bottomRow, pad + leftWidth, bottomRow + small);

        ClientSize = new Size(width, height);
        ResumeLayout(false);
        Invalidate();
    }

    void PlaceGroupChips()
    {
        var ui = Ui;
        var x = groupChipArea.Left;
        foreach (var chip in groupChips)
        {
            var width = TextRenderer.MeasureText(chip.Text, ui.Text).Width + ui.Px(14);
            chip.Shown = x + width <= groupChipArea.Right; // the ones that don't fit can still be typed
            if (!chip.Shown) continue;
            chip.Bounds = new Rectangle(x, groupChipArea.Top, width, groupChipArea.Height);
            x += width + ui.Px(4);
        }
    }

    /// <summary>Above the panel when there is room, otherwise below it; always fully on that screen.</summary>
    internal void PlaceNear(Rectangle panel)
    {
        var area = Screen.FromRectangle(panel).WorkingArea;
        var x = Math.Max(area.Left, Math.Min(panel.Right - Width, area.Right - Width));
        var y = panel.Top - Height - Ui.Px(8);
        if (y < area.Top) y = Math.Min(panel.Bottom + Ui.Px(8), area.Bottom - Height);
        Location = new Point(x, Math.Max(area.Top, y));
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.SetFrameAttribute(Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, 1); // dark title bar
    }

    // ----- The file -----

    string UserFile => Path.Combine(baseDir, CommandFile.UserFileName);

    DateTime Stamp() => File.Exists(UserFile) ? File.GetLastWriteTimeUtc(UserFile) : DateTime.MinValue;

    void ReadDocument()
    {
        try
        {
            document = CommandFile.LoadDocument(baseDir);
            stamp = Stamp();
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // keep what we had
    }

    /// <summary>commands.txt was changed elsewhere (Notepad, another editor): work from the new version.</summary>
    void FollowOutsideChanges()
    {
        if (Stamp() == stamp) return;
        var old = editing;
        ReadDocument();
        editing = old == null ? null : FindSame(old);
        RebuildGroupChips();
        RebuildList(editing);
        if (IsDirty) return;                 // typing in progress stays
        if (editing != null) LoadFields(editing);
        else BeginNew(null, null);
    }

    CommandEntry? FindSame(CommandEntry like)
        => document.Entries.FirstOrDefault(e => e.Name == like.Name && e.Text == like.Text && CommandDocument.SameGroup(e.Group, like.Group))
        ?? document.Entries.FirstOrDefault(e => e.Name == like.Name && CommandDocument.SameGroup(e.Group, like.Group));

    bool Write()
    {
        try
        {
            CommandFile.Save(baseDir, document);
            stamp = Stamp();
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            // The list on screen must match the file, not a change that never reached it.
            ReadDocument();
            editing = null;
            RebuildGroupChips();
            RebuildList(null);
            ShowStatus(Messages.CannotSave, Theme.Warning);
            return false;
        }
        onSaved();
        return true;
    }

    // ----- The list -----

    void RebuildList(CommandEntry? select)
    {
        loading = true;
        list.BeginUpdate();
        list.Items.Clear();
        list.Items.Add(new Row { IsNew = true });

        if (filterBox.Text.Trim().Length > 0)
        {
            foreach (var entry in CommandSearch.Filter(document.Entries, filterBox.Text)) list.Items.Add(new Row { Entry = entry });
        }
        else
        {
            string? group = null;
            foreach (var entry in document.Entries)
            {
                if (group == null || !CommandDocument.SameGroup(group, entry.Group))
                {
                    if (entry.Group.Length > 0) list.Items.Add(new Row { Header = entry.Group });
                    group = entry.Group;
                }
                list.Items.Add(new Row { Entry = entry });
            }
        }

        var index = 0;
        for (var i = 0; i < list.Items.Count; i++)
            if (select != null && list.Items[i] is Row row && ReferenceEquals(row.Entry, select)) index = i;
        list.SelectedIndex = index;
        list.EndUpdate();
        loading = false;
    }

    void DrawRow(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= list.Items.Count || list.Items[e.Index] is not Row row) return;
        var ui = Ui;
        var g = e.Graphics;
        var selected = (e.State & DrawItemState.Selected) != 0 && row.Header == null;
        using (var brush = new SolidBrush(selected ? Theme.TileSelected : Theme.Field)) g.FillRectangle(brush, e.Bounds);

        var x = e.Bounds.Left + ui.Px(10);
        var width = e.Bounds.Width - ui.Px(18);
        if (row.Header != null)
        {
            TextRenderer.DrawText(g, row.Header, ui.Small, new Rectangle(x, e.Bounds.Top + ui.Px(4), width, e.Bounds.Height - ui.Px(4)),
                Theme.Accent, RowFlags);
        }
        else if (row.IsNew)
        {
            Ui.DrawGlyph(g, Glyphs.Add, ui.IconsSmall, new Rectangle(x, e.Bounds.Top, ui.Px(16), e.Bounds.Height), Theme.Accent);
            TextRenderer.DrawText(g, "New command", ui.Text, new Rectangle(x + ui.Px(20), e.Bounds.Top, width - ui.Px(20), e.Bounds.Height),
                Theme.Accent, RowFlags);
        }
        else if (row.Entry is { } entry)
        {
            var nameWidth = width * 45 / 100;
            TextRenderer.DrawText(g, entry.Name, ui.Text, new Rectangle(x, e.Bounds.Top, nameWidth, e.Bounds.Height), Theme.Text, RowFlags);
            TextRenderer.DrawText(g, entry.Text, ui.Mono,
                new Rectangle(x + nameWidth + ui.Px(8), e.Bounds.Top, width - nameWidth - ui.Px(8), e.Bounds.Height), Theme.TextDim, RowFlags);
        }
    }

    void OnRowSelected()
    {
        if (loading || list.SelectedItem is not Row row) return;

        if (row.Header != null)
        {
            // A heading can't be edited: land on the command under it.
            if (list.SelectedIndex + 1 < list.Items.Count) list.SelectedIndex++;
            return;
        }

        // Moving on keeps what was typed, when it can be saved as it is.
        if (IsDirty && Commit(out _) == null)
        {
            RebuildGroupChips();
            RebuildList(row.Entry);
        }

        if (row.Entry != null) LoadFields(row.Entry);
        else BeginNew(null, null);
    }

    // ----- The fields -----

    void BeginNew(string? name, string? group)
    {
        editing = null;
        LoadValues(name ?? "", "", group ?? "", null);
    }

    void LoadFields(CommandEntry entry)
    {
        editing = entry;
        LoadValues(entry.Name, entry.Text, entry.Group, entry.Hotkey);
    }

    void LoadValues(string name, string text, string group, KeyCombo? hotkey)
    {
        loading = true;
        nameBox.Text = loadedName = name;
        commandBox.Text = loadedText = text;
        groupBox.Text = loadedGroup = group;
        matchBox.Text = loadedMatch = MatchOf(group);
        hotkeyBox.Combo = loadedHotkey = hotkey;
        loading = false;

        closeArmed = false;
        ResetDeleteConfirm();
        deleteButton.Enabled = upButton.Enabled = downButton.Enabled = editing != null;
        saveButton.Text = editing == null ? "Add" : "Save";
        UpdateHint();
    }

    string MatchOf(string group)
        => document.Groups.FirstOrDefault(g => CommandDocument.SameGroup(g.Name, group.Trim()))?.MatchText ?? "";

    bool IsDirty
        => nameBox.Text.Trim() != loadedName
        || CommandEditing.CleanText(commandBox.Text) != loadedText
        || groupBox.Text.Trim() != loadedGroup
        || matchBox.Text.Trim() != loadedMatch
        || !Nullable.Equals(hotkeyBox.Combo, loadedHotkey);

    void OnEdited()
    {
        if (loading) return;
        closeArmed = false;
        ResetDeleteConfirm();
        UpdateHint();
    }

    void OnGroupTyped()
    {
        if (loading) return;
        // Picking a group that already has a rule shows that rule, so saving doesn't wipe it.
        loading = true;
        matchBox.Text = loadedMatch = MatchOf(groupBox.Text);
        loading = false;
        OnEdited();
    }

    void UpdateHint()
    {
        var text = commandBox.Text;
        hintLabel.Text = text.EndsWith(" ", StringComparison.Ordinal) ? "Ends with a space: the cursor waits there for the next word."
            : text.Contains(TypedText.CursorMarker) ? "The cursor goes back to {cursor} after the command is typed."
            : "Typed exactly as written. Enter is never pressed.";
        matchBox.ReadOnly = groupBox.Text.Trim().Length == 0;
        matchBox.BackColor = Theme.Field;
        matchBox.ForeColor = matchBox.ReadOnly ? Theme.TextDim : Theme.Text;
    }

    void InsertCursorMarker()
    {
        var start = commandBox.SelectionStart;
        var text = commandBox.Text.Replace(TypedText.CursorMarker, ""); // there is only one cursor
        start = Math.Min(start, text.Length);
        commandBox.Text = text.Substring(0, start) + TypedText.CursorMarker + text.Substring(start);
        commandBox.SelectionStart = start + TypedText.CursorMarker.Length;
        commandBox.Focus();
    }

    void RebuildGroupChips()
    {
        foreach (var chip in groupChips)
        {
            Controls.Remove(chip);
            chip.Dispose();
        }
        groupChips.Clear();
        foreach (var group in document.Groups)
        {
            var name = group.Name;
            var chip = new FlatButton(Ui, ButtonKind.Chip) { Text = name };
            chip.Pressed += (_, _) => { groupBox.Text = name; };
            groupChips.Add(chip);
            Controls.Add(chip);
        }
        PlaceGroupChips();
    }

    // ----- Actions -----

    /// <summary>Checks the fields and writes the file. Null when it worked, otherwise what is wrong.</summary>
    string? Commit(out CommandEntry? saved)
    {
        saved = null;
        var name = nameBox.Text.Trim();
        var text = CommandEditing.CleanText(commandBox.Text);
        var group = groupBox.Text.Trim();
        var hotkey = hotkeyBox.Combo;

        if (Stamp() != stamp)
        {
            // The file changed elsewhere since we read it: apply this edit to the new version, not over it.
            var old = editing;
            ReadDocument();
            editing = old == null ? null : FindSame(old);
        }

        var others = document.Entries.Where(e => !ReferenceEquals(e, editing)).ToList();
        var error = CommandEditing.Validate(name, text, group, hotkey, others, searchHotkey);
        if (error != null) return error;

        var entry = editing == null ? document.Add(name, text, group, hotkey) : document.Update(editing, name, text, group, hotkey);
        if (entry.Group.Length > 0) document.SetGroupMatch(entry.Group, matchBox.Text);
        if (!Write()) return Messages.CannotSave;

        saved = entry;
        return null;
    }

    /// <summary>Saves the fields. A new command is added and the fields clear for the next one.</summary>
    internal bool Save()
    {
        var wasNew = editing == null;
        var error = Commit(out var saved);
        if (error != null || saved == null)
        {
            ShowStatus(error ?? Messages.CannotSave, Theme.Warning);
            return false;
        }

        RebuildGroupChips();
        if (wasNew)
        {
            RebuildList(null);
            BeginNew(null, saved.Group); // the next one most likely goes in the same group
            ShowStatus("Added: " + saved.Name, Theme.Success);
            nameBox.Focus();
        }
        else
        {
            RebuildList(saved);
            LoadFields(saved);
            ShowStatus("Saved", Theme.Success);
        }
        return true;
    }

    /// <summary>Two presses: the first one asks, the second one deletes.</summary>
    internal void Delete()
    {
        if (editing == null) return;
        if (!confirmDelete)
        {
            confirmDelete = true;
            deleteButton.Text = "Really delete?";
            return;
        }

        var name = editing.Name;
        document.Remove(editing);
        if (!Write()) return;
        RebuildGroupChips();
        RebuildList(null);
        BeginNew(null, null);
        ShowStatus("Deleted: " + name, Theme.Success);
    }

    void ResetDeleteConfirm()
    {
        confirmDelete = false;
        deleteButton.Text = "Delete";
    }

    void MoveEntry(int delta)
    {
        if (editing == null || !document.Move(editing, delta) || !Write()) return;
        RebuildList(editing);
    }

    void OpenNotepad()
    {
        string path;
        try { path = CommandFile.EnsureUserFile(baseDir); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            ShowStatus(Messages.CannotCreate, Theme.Warning); // e.g. the exe sits in a read-only folder
            return;
        }
        Process.Start("notepad.exe", "\"" + path + "\"");
    }

    void ShowStatus(string message, Color color)
    {
        statusLabel.ForeColor = color;
        statusLabel.Text = message;
        statusTimer.Stop();
        statusTimer.Start();
    }

    // ----- Opening from the panel -----

    /// <summary>A blank command, ready to type. Unsaved typing is left alone.</summary>
    public void StartNew(string? name, string? group)
    {
        FollowOutsideChanges();
        if (IsDirty) return;
        RebuildList(null);
        BeginNew(name, group);
        nameBox.Select();
    }

    /// <summary>Opens the given command (matched by name, text and group: the panel has its own copy of the list).</summary>
    public void SelectEntry(CommandEntry like)
    {
        FollowOutsideChanges();
        if (FindSame(like) is not { } entry) return;
        RebuildList(entry);
        LoadFields(entry);
        commandBox.Select();
        commandBox.Select(commandBox.TextLength, 0); // cursor at the end, nothing selected: a stray key must not replace the command
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        FollowOutsideChanges(); // back from Notepad
    }

    // ----- Keys -----

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.S:
                Save();
                return true;
            case Keys.Control | Keys.N:
                if (!IsDirty || Save()) { RebuildList(null); BeginNew(null, null); nameBox.Focus(); }
                return true;
            case Keys.Enter when nameBox.Focused:
                commandBox.Focus();
                return true;
            case Keys.Enter when commandBox.Focused || groupBox.Focused || matchBox.Focused || hotkeyBox.Focused:
                Save();
                return true;
            case Keys.Escape:
                if (IsDirty && !closeArmed)
                {
                    closeArmed = true;
                    ShowStatus("Unsaved changes: press Esc again to close", Theme.Warning);
                }
                else Close();
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ----- For tests -----

    internal void SetFields(string name, string text, string group = "", string match = "", KeyCombo? hotkey = null)
    {
        nameBox.Text = name;
        commandBox.Text = text;
        groupBox.Text = group;
        matchBox.Text = match;
        hotkeyBox.Combo = hotkey;
    }

    internal string StatusText => statusLabel.Text;
    internal string NameText => nameBox.Text;
    internal string CommandText => commandBox.Text;
    internal string MatchText => matchBox.Text;
    internal string[] ListedNames => list.Items.Cast<Row>().Where(r => r.Entry != null).Select(r => r.Entry!.Name).ToArray();
    internal string[] ListedGroups => list.Items.Cast<Row>().Where(r => r.Header != null).Select(r => r.Header!).ToArray();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            statusTimer.Dispose();
            tooltip.Dispose();
            Icon?.Dispose();
        }
        base.Dispose(disposing);
    }
}
