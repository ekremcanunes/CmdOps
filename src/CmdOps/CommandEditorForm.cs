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

    readonly FieldBox filterField, nameField, descriptionField, commandField, secretField, groupField, matchField, hotkeyField;
    readonly TextBox filterBox, nameBox, descriptionBox, commandBox, secretBox, groupBox, matchBox;
    readonly HotkeyBox hotkeyBox = new();
    readonly ListBox list = new();
    readonly Label headingLabel, nameLabel, descriptionLabel, commandLabel, hintLabel, groupLabel, matchLabel, hotkeyLabel, statusLabel;
    readonly FlatButton secretButton, eyeButton, cursorButton, clearHotkeyButton, saveButton, deleteButton, deleteAllButton, backButton;
    readonly FlatButton upButton, downButton, notepadButton, languageButton;
    readonly FlatButton nameInfo, descriptionInfo, commandInfo, secretInfo, cursorInfo, groupInfo, matchInfo, hotkeyInfo;
    readonly List<FlatButton> groupChips = new();
    readonly Dictionary<TextBox, Func<string>> cues = new(); // the grey hint in an empty box
    readonly Dictionary<FlatButton, Func<Texts, string>> infos = new();
    readonly DarkToolTip tooltip, infoTip;
    readonly Timer statusTimer = new() { Interval = 3500 };
    Rectangle groupChipArea;

    CommandDocument document = CommandDocument.Parse("");
    DateTime stamp;             // commands.txt as it was when last read or written here
    CommandEntry? editing;      // null: a new command
    string loadedName = "", loadedDescription = "", loadedText = "", loadedGroup = "", loadedMatch = "";
    KeyCombo? loadedHotkey;
    bool isSecret, loadedIsSecret;
    bool secretUnreadable;      // stored on another PC or account: kept as it is unless a new one is typed
    bool loading, confirmDelete, confirmDeleteAll, closeArmed;

    /// <summary>Called when a language is picked here. Null: only this window changes.</summary>
    public Action<Language>? LanguagePicked { get; set; }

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

        tooltip = new DarkToolTip(() => Ui);
        infoTip = new DarkToolTip(() => Ui) { InitialDelay = 150, ReshowDelay = 50 };

        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true; // the panel is always on top; its editor must not end up underneath it
        KeyPreview = true;
        Icon = AppIcon.Create(32);

        // ----- Left: the list -----
        filterField = AddField(out filterBox, cue: () => Lang.T.Filter);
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

        upButton = AddButton(ButtonKind.Icon, Glyphs.Up, () => MoveEntry(-1));
        downButton = AddButton(ButtonKind.Icon, Glyphs.Down, () => MoveEntry(1));
        notepadButton = AddButton(ButtonKind.Plain, "", OpenNotepad);
        languageButton = AddButton(ButtonKind.Plain, "", SwitchLanguage);

        // ----- Right: one command. Every field has an (i) that says what it is for. -----
        headingLabel = AddLabel();
        headingLabel.ForeColor = Theme.Text;
        headingLabel.AutoEllipsis = true;

        nameLabel = AddLabel();
        nameInfo = AddInfo(t => t.NameInfo);
        nameField = AddField(out nameBox, cue: () => Lang.T.NameHint);

        descriptionLabel = AddLabel();
        descriptionInfo = AddInfo(t => t.DescriptionInfo);
        descriptionField = AddField(out descriptionBox, cue: () => Lang.T.DescriptionHint);

        commandLabel = AddLabel();
        commandInfo = AddInfo(t => t.CommandInfo);
        secretButton = AddButton(ButtonKind.Chip, "", ToggleSecret, focusable: true);
        secretInfo = AddInfo(t => t.SecretInfo);
        cursorButton = AddButton(ButtonKind.Plain, "", InsertCursorMarker);
        cursorInfo = AddInfo(t => t.InsertCursorTip);
        commandField = AddField(out commandBox, mono: true);
        commandBox.Multiline = true;   // long commands wrap; a line break is still never part of a command
        commandBox.WordWrap = true;
        commandBox.AcceptsReturn = false;

        // A secret has its own box in the same place: one line, shown as dots until the eye is clicked.
        secretField = AddField(out secretBox, mono: true, cue: () => secretUnreadable ? Lang.T.SecretUnreadableCue : Lang.T.SecretNewCue);
        eyeButton = AddButton(ButtonKind.Icon, Glyphs.Show, () => ShowSecret(secretBox.PasswordChar != '\0'));
        hintLabel = AddLabel();

        groupLabel = AddLabel();
        groupInfo = AddInfo(t => t.GroupInfo);
        groupField = AddField(out groupBox, cue: () => Lang.T.GroupHint);
        groupBox.TextChanged += (_, _) => OnGroupTyped();

        matchLabel = AddLabel();
        matchInfo = AddInfo(t => t.MatchInfo);
        matchField = AddField(out matchBox, cue: () => Lang.T.MatchHint);

        hotkeyLabel = AddLabel();
        hotkeyInfo = AddInfo(t => t.HotkeyInfo);
        hotkeyField = AddField(out _, hotkeyBox, cue: () => Lang.T.HotkeyCue);
        hotkeyBox.ComboChanged += (_, _) => OnEdited();
        clearHotkeyButton = AddButton(ButtonKind.Plain, "", () => { hotkeyBox.Combo = null; OnEdited(); });

        statusLabel = AddLabel();
        deleteButton = AddButton(ButtonKind.Danger, "", Delete, focusable: true);
        deleteAllButton = AddButton(ButtonKind.Danger, "", DeleteAll, focusable: true);
        backButton = AddButton(ButtonKind.Plain, Glyphs.Back, GoBack);
        saveButton = AddButton(ButtonKind.Accent, "", () => Save(), focusable: true);
        tooltip.SetToolTip(saveButton, "Ctrl+S");

        foreach (var box in new[] { nameBox, descriptionBox, commandBox, secretBox, groupBox, matchBox }) box.TextChanged += (_, _) => OnEdited();
        statusTimer.Tick += (_, _) => { statusTimer.Stop(); statusLabel.Text = ""; };

        // Tab order: the fields in reading order, then Save.
        var order = new Control[] { nameField, descriptionField, commandField, secretField, secretButton, groupField, matchField, hotkeyField, saveButton, deleteButton, deleteAllButton, filterField, list };
        for (var i = 0; i < order.Length; i++) order[i].TabIndex = i;

        ReadDocument();
        RebuildGroupChips();
        RebuildList(null);
        BeginNew(null, null);
        ApplyTexts();
    }

    // ----- Building blocks -----

    FieldBox AddField(out TextBox box, TextBox? custom = null, bool mono = false, Func<string>? cue = null)
    {
        var field = new FieldBox(Ui, custom, mono);
        box = field.Box;
        if (cue != null)
        {
            var target = field.Box;
            cues[target] = cue;
            target.HandleCreated += (_, _) => UpdateCue(target);
        }
        Controls.Add(field);
        return field;
    }

    void UpdateCue(TextBox box)
    {
        if (box.IsHandleCreated)
            NativeMethods.SendMessage(box.Handle, NativeMethods.EM_SETCUEBANNER, (IntPtr)1, cues[box]());
    }

    Label AddLabel()
    {
        var label = new Label
        {
            AutoSize = false,
            UseMnemonic = false,
            UseCompatibleTextRendering = false, // drawn the way PlaceLabel measures it
            ForeColor = Theme.TextDim,
            BackColor = Theme.Window,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        Controls.Add(label);
        return label;
    }

    FlatButton AddButton(ButtonKind kind, string glyph, Action onPress, bool focusable = false)
    {
        var button = new FlatButton(Ui, kind, focusable) { Glyph = glyph };
        button.Pressed += (_, _) => onPress();
        Controls.Add(button);
        return button;
    }

    /// <summary>A small (i) that explains a field when the mouse is over it, or when it is clicked.</summary>
    FlatButton AddInfo(Func<Texts, string> text)
    {
        var clicked = false;
        var info = AddButton(ButtonKind.Icon, Glyphs.Info, () => { });
        infos[info] = text;
        info.Pressed += (_, _) =>
        {
            // Windows takes a tooltip away on a click; here a click asks for it.
            clicked = true;
            infoTip.Show(text(Lang.T), info, 0, info.Height + Ui.Px(4), 30000);
        };
        info.MouseLeave += (_, _) =>
        {
            if (!clicked) return;
            clicked = false;
            infoTip.Hide(info);
            infoTip.SetToolTip(info, null); // registered again, or it would stop appearing by itself
            infoTip.SetToolTip(info, text(Lang.T));
        };
        return info;
    }

    // ----- Language -----

    void SwitchLanguage()
    {
        var next = Lang.Current == Language.Turkish ? Language.English : Language.Turkish;
        if (LanguagePicked != null) LanguagePicked(next); // the panel switches, and this window with it
        else
        {
            Lang.Set(next);
            ApplyTexts();
        }
    }

    /// <summary>Puts every text in the current language. What is typed in the fields stays.</summary>
    internal void ApplyTexts()
    {
        var t = Lang.T;
        Text = t.EditorTitle;
        nameLabel.Text = t.NameLabel;
        descriptionLabel.Text = t.DescriptionLabel;
        commandLabel.Text = t.CommandLabel;
        groupLabel.Text = t.GroupLabel;
        matchLabel.Text = t.MatchLabel;
        hotkeyLabel.Text = t.HotkeyLabel;
        secretButton.Text = t.SecretToggle;
        cursorButton.Text = t.InsertCursor;
        clearHotkeyButton.Text = t.Clear;
        notepadButton.Text = t.OpenInNotepad;
        languageButton.Text = Lang.NameOf(Lang.Current == Language.Turkish ? Language.English : Language.Turkish);
        deleteButton.Text = confirmDelete ? t.ReallyDelete : t.Delete;
        UpdateDeleteAll();
        backButton.Text = t.Back;
        tooltip.SetToolTip(backButton, t.BackTip);

        tooltip.SetToolTip(upButton, t.MoveUpTip);
        tooltip.SetToolTip(downButton, t.MoveDownTip);
        tooltip.SetToolTip(notepadButton, t.OpenInNotepadTip);
        tooltip.SetToolTip(languageButton, t.LanguageTip);
        tooltip.SetToolTip(clearHotkeyButton, t.ClearTip);
        foreach (var info in infos) infoTip.SetToolTip(info.Key, info.Value(t));
        foreach (var box in cues.Keys) UpdateCue(box);

        UpdateHeading();
        UpdateEye();
        UpdateHint();
        list.Invalidate();
        ApplyUi(); // the labels are as wide as their text
    }

    void UpdateHeading()
    {
        var t = Lang.T;
        headingLabel.Text = editing == null ? t.NewCommand : string.Format(t.EditHeading, editing.Name);
        saveButton.Text = editing == null ? t.Add : t.Save;
    }

    // ----- Layout -----

    protected override void ApplyUi()
    {
        var ui = Ui;
        SuspendLayout();
        Font = ui.Text;
        foreach (var control in Controls.OfType<FlatButton>()) control.Ui = ui;
        foreach (var box in Controls.OfType<FieldBox>()) box.Ui = ui;
        foreach (var caption in Controls.OfType<Label>()) caption.Font = ui.Text;
        hintLabel.Font = ui.Small;
        headingLabel.Font = ui.Bold;

        // A new font makes the list select its row again. That is not the user moving to another command,
        // which would save what is typed so far.
        var wasLoading = loading;
        loading = true;
        list.Font = ui.Text;
        list.ItemHeight = ui.Px(26);
        loading = wasLoading;

        int pad = ui.Px(14), gap = ui.Px(8), field = ui.Px(30), label = ui.Px(18), section = ui.Px(12);
        var leftWidth = ui.Px(280);
        var rightX = pad + leftWidth + ui.Px(18);
        var rightWidth = ui.Px(480);
        var width = rightX + rightWidth + pad;

        // Right column first: it decides the height.
        var y = pad;
        headingLabel.Bounds = new Rectangle(rightX, y, rightWidth, ui.Px(20));
        y += headingLabel.Height + ui.Px(10);

        // Side by side: another row would push Save off a small screen at a high scale.
        var descriptionX = rightX + ui.Px(190) + gap;
        PlaceLabel(nameLabel, nameInfo, rightX, y, label);
        PlaceLabel(descriptionLabel, descriptionInfo, descriptionX, y, label);
        y += label + ui.Px(2);
        nameField.Bounds = new Rectangle(rightX, y, ui.Px(190), field);
        descriptionField.Bounds = Rectangle.FromLTRB(descriptionX, y, rightX + rightWidth, y + field);
        y += field + section;

        // Command, with its two helpers at the right end of the same row.
        PlaceLabel(commandLabel, commandInfo, rightX, y, label);
        int info = ui.Px(20), small = ui.Px(22), top = y - ui.Px(4);
        var x = rightX + rightWidth - info;
        cursorInfo.Bounds = new Rectangle(x, y, info, label);
        x -= ui.Px(112) + ui.Px(2);
        cursorButton.Bounds = new Rectangle(x, top, ui.Px(112), small);
        x -= ui.Px(10) + info;
        secretInfo.Bounds = new Rectangle(x, y, info, label);
        x -= ui.Px(62) + ui.Px(2);
        secretButton.Bounds = new Rectangle(x, top, ui.Px(62), small);
        y += label + ui.Px(2);
        commandField.Bounds = new Rectangle(rightX, y, rightWidth, ui.Px(76));
        eyeButton.Bounds = new Rectangle(rightX + rightWidth - field, y, field, field);
        secretField.Bounds = new Rectangle(rightX, y, rightWidth - field - ui.Px(4), field);
        y += commandField.Height + ui.Px(4);
        hintLabel.Bounds = new Rectangle(rightX, y, rightWidth, label);
        PlaceHint();
        y += label + section;

        PlaceLabel(groupLabel, groupInfo, rightX, y, label);
        y += label + ui.Px(2);
        groupField.Bounds = new Rectangle(rightX, y, ui.Px(190), field);
        groupChipArea = Rectangle.FromLTRB(groupField.Right + gap, y + ui.Px(3), rightX + rightWidth, y + ui.Px(27));
        PlaceGroupChips();
        y += field + section;

        PlaceLabel(matchLabel, matchInfo, rightX, y, label);
        y += label + ui.Px(2);
        matchField.Bounds = new Rectangle(rightX, y, rightWidth, field);
        y += field + section;

        PlaceLabel(hotkeyLabel, hotkeyInfo, rightX, y, label);
        y += label + ui.Px(2);
        hotkeyField.Bounds = new Rectangle(rightX, y, ui.Px(240), field);
        clearHotkeyButton.Bounds = new Rectangle(hotkeyField.Right + gap, y, ui.Px(64), field);
        y += field + section;

        statusLabel.Bounds = new Rectangle(rightX, y, rightWidth, ui.Px(22));
        y += statusLabel.Height + ui.Px(10);
        deleteButton.Bounds = new Rectangle(rightX, y, ui.Px(124), ui.Px(32));
        deleteAllButton.Bounds = new Rectangle(deleteButton.Right + gap, y, ui.Px(160), ui.Px(32));
        saveButton.Bounds = new Rectangle(rightX + rightWidth - ui.Px(124), y, ui.Px(124), ui.Px(32));
        y += saveButton.Height + pad;
        var height = y;

        // Left column: filter, list, and the row of small buttons under it.
        var button = ui.Px(28);
        backButton.Bounds = new Rectangle(pad, pad, ui.Px(70), field);
        filterField.Bounds = Rectangle.FromLTRB(backButton.Right + gap, pad, pad + leftWidth, pad + field);
        var bottomRow = height - pad - button;
        list.Bounds = Rectangle.FromLTRB(pad, filterField.Bottom + gap, pad + leftWidth, bottomRow - gap);
        upButton.Bounds = new Rectangle(pad, bottomRow, button, button);
        downButton.Bounds = new Rectangle(upButton.Right + ui.Px(4), bottomRow, button, button);
        languageButton.Bounds = new Rectangle(pad + leftWidth - ui.Px(64), bottomRow, ui.Px(64), button);
        notepadButton.Bounds = Rectangle.FromLTRB(downButton.Right + gap, bottomRow, languageButton.Left - ui.Px(4), bottomRow + button);

        ClientSize = new Size(width, height);
        ResumeLayout(false);
        Invalidate();
    }

    // Right under the box that is showing; the one for a secret is lower than the one for a command.
    void PlaceHint() => hintLabel.Top = (isSecret ? secretField : commandField).Bottom + Ui.Px(4);

    // The label is as wide as its text, with the (i) right after it.
    void PlaceLabel(Label label, FlatButton info, int x, int y, int height)
    {
        label.Bounds = new Rectangle(x, y, TextRenderer.MeasureText(label.Text, Ui.Text).Width + Ui.Px(6), height);
        info.Bounds = new Rectangle(label.Right, y, Ui.Px(20), height);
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
            document.SealSecrets(); // one written by hand is encrypted with the next save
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
            TextRenderer.DrawText(g, Lang.T.NewCommand, ui.Text, new Rectangle(x + ui.Px(20), e.Bounds.Top, width - ui.Px(20), e.Bounds.Height),
                Theme.Accent, RowFlags);
        }
        else if (row.Entry is { } entry)
        {
            var nameWidth = width * 45 / 100;
            TextRenderer.DrawText(g, entry.Name, ui.Text, new Rectangle(x, e.Bounds.Top, nameWidth, e.Bounds.Height), Theme.Text, RowFlags);
            TextRenderer.DrawText(g, entry.IsSecret ? SecretBox.Mask : entry.Text, ui.Mono,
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
        LoadValues(name ?? "", "", "", group ?? "", null, secret: false);
    }

    void LoadFields(CommandEntry entry)
    {
        editing = entry;
        LoadValues(entry.Name, entry.Description, entry.Text, entry.Group, entry.Hotkey, entry.IsSecret);
    }

    void LoadValues(string name, string description, string text, string group, KeyCombo? hotkey, bool secret)
    {
        loading = true;
        isSecret = loadedIsSecret = secret;
        secretUnreadable = false;
        if (secret) secretUnreadable = !SecretBox.TryUnprotect(text, out text);
        loadedText = text;
        commandBox.Text = secret ? "" : text;
        secretBox.Text = secret ? text : "";
        nameBox.Text = loadedName = name;
        descriptionBox.Text = loadedDescription = description;
        groupBox.Text = loadedGroup = group;
        matchBox.Text = loadedMatch = MatchOf(group);
        hotkeyBox.Combo = loadedHotkey = hotkey;
        loading = false;

        closeArmed = false;
        ResetDeleteConfirm();
        deleteButton.Enabled = upButton.Enabled = downButton.Enabled = editing != null;
        ShowSecret(false); // hidden again for every command that is opened
        UpdateCue(secretBox);
        UpdateHeading();
        UpdateHint();
    }

    // ----- Secret -----

    /// <summary>The box the command is typed in: the ordinary one, or the one with dots.</summary>
    TextBox ActiveBox => isSecret ? secretBox : commandBox;

    /// <summary>The command as typed. A secret is taken literally, spaces included.</summary>
    string TypedCommand => isSecret ? secretBox.Text : CommandEditing.CleanText(commandBox.Text);

    string TypedDescription => CommandEditing.CleanText(descriptionBox.Text).TrimEnd();

    void ToggleSecret()
    {
        loading = true;
        if (isSecret) commandBox.Text = secretBox.Text;
        else secretBox.Text = CommandEditing.CleanText(commandBox.Text);
        (isSecret ? secretBox : commandBox).Text = "";
        isSecret = !isSecret;
        loading = false;
        ShowSecret(false);
        OnEdited();
        ActiveBox.Focus();
    }

    void ShowSecret(bool visible)
    {
        secretBox.PasswordChar = visible ? '\0' : '●';
        UpdateEye();
    }

    void UpdateEye()
    {
        var hidden = secretBox.PasswordChar != '\0';
        eyeButton.Glyph = hidden ? Glyphs.Show : Glyphs.Hide;
        tooltip.SetToolTip(eyeButton, hidden ? Lang.T.ShowSecretTip : Lang.T.HideSecretTip);
    }

    string MatchOf(string group)
        => document.Groups.FirstOrDefault(g => CommandDocument.SameGroup(g.Name, group.Trim()))?.MatchText ?? "";

    bool IsDirty
        => nameBox.Text.Trim() != loadedName
        || TypedDescription != loadedDescription
        || isSecret != loadedIsSecret
        || TypedCommand != loadedText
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
        var t = Lang.T;
        var text = commandBox.Text;
        hintLabel.Text = isSecret ? t.HintSecret
            : text.EndsWith(" ", StringComparison.Ordinal) ? t.HintTrailingSpace
            : text.Contains(TypedText.CursorMarker) ? t.HintCursor
            : t.HintPlain;

        secretButton.Selected = isSecret;
        commandField.Visible = !isSecret;
        secretField.Visible = isSecret;
        eyeButton.Shown = isSecret;
        PlaceHint();
        cursorButton.Enabled = !isSecret; // {cursor} means nothing inside a password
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
        var text = TypedCommand;
        var group = groupBox.Text.Trim();
        var hotkey = hotkeyBox.Combo;

        if (Stamp() != stamp)
        {
            // The file changed elsewhere since we read it: apply this edit to the new version, not over it.
            var old = editing;
            ReadDocument();
            editing = old == null ? null : FindSame(old);
        }

        if (isSecret)
        {
            // Not retyped: keep the stored value, which may be one that can't be read on this PC.
            var untouched = loadedIsSecret && editing is { IsSecret: true } && text == loadedText;
            text = untouched ? editing!.Text : text.Length == 0 ? "" : SecretBox.Protect(text);
        }

        var others = document.Entries.Where(e => !ReferenceEquals(e, editing)).ToList();
        var error = CommandEditing.Validate(name, text, group, hotkey, others, searchHotkey, isSecret);
        if (error != null) return error;

        var entry = editing == null
            ? document.Add(name, text, group, hotkey, isSecret, TypedDescription)
            : document.Update(editing, name, text, group, hotkey, isSecret, TypedDescription);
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
            ShowStatus(string.Format(Lang.T.Added, saved.Name), Theme.Success);
            nameBox.Focus();
        }
        else
        {
            RebuildList(saved);
            LoadFields(saved);
            ShowStatus(Lang.T.Saved, Theme.Success);
        }
        return true;
    }

    /// <summary>Two presses: the first one asks, the second one deletes.</summary>
    internal void Delete()
    {
        if (editing == null) return;
        if (!confirmDelete)
        {
            ResetDeleteConfirm();
            confirmDelete = true;
            deleteButton.Text = Lang.T.ReallyDelete;
            return;
        }

        var name = editing.Name;
        document.Remove(editing);
        if (!Write()) return;
        RebuildGroupChips();
        RebuildList(null);
        BeginNew(null, null);
        ShowStatus(string.Format(Lang.T.Deleted, name), Theme.Success);
    }

    /// <summary>Two presses, like Delete. The list as it was stays in commands.txt.bak.</summary>
    internal void DeleteAll()
    {
        if (!confirmDeleteAll)
        {
            ResetDeleteConfirm();
            confirmDeleteAll = true;
            UpdateDeleteAll();
            return;
        }

        document.RemoveAll();
        if (!Write()) return;
        RebuildGroupChips();
        RebuildList(null);
        BeginNew(null, null);
        ShowStatus(Lang.T.AllDeleted, Theme.Success);
    }

    void UpdateDeleteAll()
    {
        var count = document.Entries.Count;
        deleteAllButton.Enabled = count > 0;
        deleteAllButton.Text = confirmDeleteAll ? string.Format(Lang.T.ReallyDeleteAll, count) : Lang.T.DeleteAll;
    }

    /// <summary>Back to the panel. Unsaved changes need a second press.</summary>
    internal void GoBack()
    {
        if (IsDirty && !closeArmed)
        {
            closeArmed = true;
            ShowStatus(Lang.T.UnsavedEsc, Theme.Warning);
        }
        else Close();
    }

    void ResetDeleteConfirm()
    {
        confirmDeleteAll = false;
        UpdateDeleteAll();
        confirmDelete = false;
        deleteButton.Text = Lang.T.Delete;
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
    /// <param name="text">Fills in the command, e.g. from the clipboard history. Counts as typed, so it isn't lost.</param>
    public void StartNew(string? name, string? group, string? text = null)
    {
        FollowOutsideChanges();
        if (IsDirty) return;
        RebuildList(null);
        BeginNew(name, group);
        if (text != null) commandBox.Text = CommandEditing.CleanText(text);
        nameBox.Select();
    }

    /// <summary>Opens the given command (matched by name, text and group: the panel has its own copy of the list).</summary>
    public void SelectEntry(CommandEntry like)
    {
        FollowOutsideChanges();
        if (FindSame(like) is not { } entry) return;
        if (IsDirty)
        {
            if (ReferenceEquals(entry, editing)) return; // already open, with changes: leave them
            if (Commit(out _) is { } error)
            {
                ShowStatus(error, Theme.Warning);        // can't be saved as it is: don't throw it away either
                return;
            }
            RebuildGroupChips();
            if (FindSame(like) is not { } again) return;
            entry = again;
        }

        RebuildList(entry);
        LoadFields(entry);
        ActiveBox.Select();
        ActiveBox.Select(ActiveBox.TextLength, 0); // cursor at the end, nothing selected: a stray key must not replace the command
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
            case Keys.Enter when nameBox.Focused || descriptionBox.Focused:
                ActiveBox.Focus();
                return true;
            case Keys.Enter when ActiveBox.Focused || groupBox.Focused || matchBox.Focused || hotkeyBox.Focused:
                Save();
                return true;
            case Keys.Escape:
                GoBack();
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ----- For tests -----

    internal void SetFields(string name, string text, string group = "", string match = "", KeyCombo? hotkey = null, bool secret = false,
        string description = "")
    {
        if (secret != isSecret) ToggleSecret();
        nameBox.Text = name;
        descriptionBox.Text = description;
        ActiveBox.Text = text;
        groupBox.Text = group;
        matchBox.Text = match;
        hotkeyBox.Combo = hotkey;
    }

    internal void PressEye() => ShowSecret(secretBox.PasswordChar != '\0');
    internal string DeleteAllText => deleteAllButton.Text;
    internal bool SecretIsHidden => secretBox.PasswordChar != '\0';
    internal string SecretText => secretBox.Text;
    internal bool IsSecret => isSecret;
    internal string Heading => headingLabel.Text;

    /// <summary>Every label, button and field that is on show, with its place in the window.</summary>
    internal IEnumerable<KeyValuePair<string, Rectangle>> Places()
    {
        foreach (Control c in Controls)
        {
            var hidden = c is FlatButton { Shown: false } || (isSecret ? c == commandField : c == secretField);
            if (!hidden) yield return new(c.GetType().Name + " \"" + c.Text + "\"", c.Bounds);
        }
    }

    /// <summary>The buttons whose text doesn't fit.</summary>
    internal string[] CutOffButtons => Controls.OfType<FlatButton>()
        .Where(b => b.Text.Length > 0 && TextRenderer.MeasureText(b.Text, Ui.Text, b.Size, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width > b.Width - Ui.Px(8))
        .Select(b => b.Text).ToArray();

    internal string StatusText => statusLabel.Text;
    internal string NameText => nameBox.Text;
    internal string DescriptionText => descriptionBox.Text;
    internal string CommandText => commandBox.Text;
    internal string MatchText => matchBox.Text;
    internal string[] ListedNames => list.Items.Cast<Row>().Where(r => r.Entry != null).Select(r => r.Entry!.Name).ToArray();
    internal string[] ListedGroups => list.Items.Cast<Row>().Where(r => r.Header != null).Select(r => r.Header!).ToArray();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            statusTimer.Dispose();
            Icon?.Dispose();
        }
        base.Dispose(disposing);
        if (disposing)
        {
            tooltip.Dispose(); // after the controls they serve are gone
            infoTip.Dispose();
        }
    }
}
