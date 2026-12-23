using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CmdOps;

/// <summary>
/// commands.txt as a document that can be changed and written back. Lines the app doesn't touch
/// (comments, blank lines, other commands) come out exactly as they went in.
///
/// One command per line:   Button name = command
/// With a shortcut:        Button name | Ctrl+Alt+D = command
/// A password or token:    Button name | secret = dpapi:...
/// A description:          #: what it does            on the line right above the command
/// A group starts with:    [Group name]              or   [Group name] @ text in the window title
/// Lines starting with # are comments. Everything after the first "=" is the command, sent as written
/// (leading spaces trimmed, trailing spaces kept so the cursor can stop there).
/// </summary>
public sealed class CommandDocument
{
    sealed class Line
    {
        public string Raw = "";
        public string[] Notes = Array.Empty<string>();  // the "#:" lines right above a command; they go where it goes
        public CommandEntry? Entry;
        public string? Header;                          // the group name, on a [Group] line
        public string[] Match = Array.Empty<string>();

        public bool IsBlank => Entry == null && Header == null && Raw.Trim().Length == 0;
    }

    // "[Docker]" or "[Docker] @ prod; staging". Not "[x] = y" or "[x] name = y": those are commands.
    static readonly Regex HeaderPattern = new(@"^\[([^\]=]+)\]\s*(?:@\s*(.*))?$");

    readonly List<Line> lines = new();
    string newline = "\r\n";
    bool endsWithNewline = true;

    /// <summary>The file started with a UTF-8 byte order mark; it is written back the same way.</summary>
    public bool HasBom { get; set; }

    /// <summary>
    /// Text that used to be readable in the file has become a secret. The version on disk still shows it, so
    /// the next save must not keep that version as a backup.
    /// </summary>
    public bool ForgetPrevious { get; set; }

    public static CommandDocument Parse(string content)
    {
        var document = new CommandDocument
        {
            newline = content.Contains("\r\n") ? "\r\n" : content.Contains("\n") ? "\n" : "\r\n",
            endsWithNewline = content.Length == 0 || content.EndsWith("\n", StringComparison.Ordinal),
        };

        var parts = Regex.Split(content, "\r?\n");
        var count = parts.Length;
        if (parts[count - 1].Length == 0) count--; // what follows the last line break is not a line

        var group = "";
        var notes = new List<string>(); // "#:" lines waiting for the command under them
        for (var i = 0; i < count; i++)
        {
            if (parts[i].TrimStart().StartsWith(NoteMark, StringComparison.Ordinal))
            {
                notes.Add(parts[i]);
                continue;
            }

            var line = ParseLine(parts[i], ref group);
            if (line.Entry is { } e && notes.Count > 0)
            {
                line.Notes = notes.ToArray();
                line.Entry = new CommandEntry(e.Name, e.Text, e.Group, e.Hotkey, e.IsSecret, DescriptionOf(notes));
            }
            else document.AddComments(notes);
            notes.Clear();
            document.lines.Add(line);
        }
        document.AddComments(notes);
        return document;
    }

    const string NoteMark = "#:";

    // Not right above a command: an ordinary comment.
    void AddComments(IEnumerable<string> raw) => lines.AddRange(raw.Select(r => new Line { Raw = r }));

    static string DescriptionOf(IEnumerable<string> notes)
        => string.Join(" ", notes.Select(n => n.TrimStart().Substring(NoteMark.Length).Trim()).Where(n => n.Length > 0));

    static string[] NotesFor(string description)
        => description.Length == 0 ? Array.Empty<string>() : new[] { NoteMark + " " + description };

    static Line ParseLine(string raw, ref string group)
    {
        var line = new Line { Raw = raw };
        var trimmed = raw.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal)) return line;

        var header = HeaderPattern.Match(trimmed);
        if (header.Success && header.Groups[1].Value.Trim().Length > 0)
        {
            line.Header = group = header.Groups[1].Value.Trim();
            line.Match = SplitMatch(header.Groups[2].Value);
            return line;
        }

        var s = raw.TrimStart();
        var eq = s.IndexOf('=');
        if (eq < 1) return line; // not a command: left alone

        SplitAttributes(s.Substring(0, eq).Trim(), out var name, out var hotkey, out var secret);
        var text = s.Substring(eq + 1).TrimStart();
        if (secret && SecretBox.IsProtected(text)) text = text.TrimEnd();
        line.Entry = new CommandEntry(name, text, group, hotkey, secret);
        return line;
    }

    /// <summary>
    /// "Name | Ctrl+Alt+D | secret" is a name, a shortcut and the secret mark (either may be missing, in any
    /// order). Any other text after a "|" is part of the name.
    /// </summary>
    internal static void SplitAttributes(string left, out string name, out KeyCombo? hotkey, out bool secret)
    {
        name = left;
        hotkey = null;
        secret = false;
        while (true)
        {
            var bar = name.LastIndexOf('|');
            var head = bar < 1 ? "" : name.Substring(0, bar).Trim();
            if (head.Length == 0) return;

            var last = name.Substring(bar + 1).Trim();
            if (!secret && string.Equals(last, SecretMark, StringComparison.OrdinalIgnoreCase)) secret = true;
            else if (hotkey == null && KeyCombo.TryParse(last, out var combo) && combo.IsGlobal) hotkey = combo;
            else return;
            name = head;
        }
    }

    const string SecretMark = "secret";

    static string[] SplitMatch(string text)
        => text.Split(';').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();

    public static bool SameGroup(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The commands, in file order.</summary>
    public IReadOnlyList<CommandEntry> Entries => lines.Where(l => l.Entry != null).Select(l => l.Entry!).ToList();

    /// <summary>The groups, in file order. A group whose header appears twice counts once.</summary>
    public IReadOnlyList<CommandGroup> Groups
    {
        get
        {
            var names = new List<string>();
            var match = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines)
            {
                if (line.Header == null) continue;
                if (!match.TryGetValue(line.Header, out var patterns))
                {
                    names.Add(line.Header);
                    match[line.Header] = patterns = new List<string>();
                }
                patterns.AddRange(line.Match);
            }
            return names.Select(n => new CommandGroup(n, match[n])).ToList();
        }
    }

    /// <summary>Adds a command at the end of its group. A group that doesn't exist yet is started at the end of the file.</summary>
    public CommandEntry Add(string name, string text, string group, KeyCombo? hotkey, bool secret = false, string description = "")
    {
        group = group.Trim();
        var existing = Groups.FirstOrDefault(g => SameGroup(g.Name, group));
        var entry = new CommandEntry(name, text, existing?.Name ?? group, hotkey, secret, description);
        Insert(new Line { Raw = Format(entry), Entry = entry, Notes = NotesFor(description) });
        endsWithNewline = true;
        return entry;
    }

    /// <summary>Changes a command where it stands. A new group moves it to the end of that group.</summary>
    public CommandEntry Update(CommandEntry old, string name, string text, string group, KeyCombo? hotkey, bool secret = false,
        string description = "")
    {
        var index = IndexOf(old);
        if (index < 0) throw new ArgumentException("The command is not in this file.", nameof(old));

        if (secret && !old.IsSecret) ForgetPrevious = true;

        group = group.Trim();
        if (!SameGroup(old.Group, group))
        {
            RemoveAt(index);
            return Add(name, text, group, hotkey, secret, description);
        }

        var entry = new CommandEntry(name, text, old.Group, hotkey, secret, description);
        var line = lines[index];
        if (old.Name != name || old.Text != text || old.IsSecret != secret || !Nullable.Equals(old.Hotkey, hotkey))
            line.Raw = Format(entry);
        if (old.Description != description) line.Notes = NotesFor(description);
        line.Entry = entry;
        return entry;
    }

    /// <summary>Encrypts secrets that were written into the file by hand and are still readable.</summary>
    public void SealSecrets()
    {
        foreach (var line in lines)
        {
            if (line.Entry is not { IsSecret: true } entry || entry.Text.Length == 0 || SecretBox.IsProtected(entry.Text)) continue;
            line.Entry = new CommandEntry(entry.Name, SecretBox.Protect(entry.Text), entry.Group, entry.Hotkey, secret: true,
                entry.Description);
            line.Raw = Format(line.Entry);
            ForgetPrevious = true;
        }
    }

    /// <summary>Removes a command. A group left without commands or comments goes with it.</summary>
    public void Remove(CommandEntry entry)
    {
        var index = IndexOf(entry);
        if (index >= 0) RemoveAt(index);
    }

    /// <summary>Removes every command and group. Comments stay.</summary>
    public void RemoveAll() => lines.RemoveAll(l => l.Entry != null || l.Header != null || l.IsBlank);

    /// <summary>Swaps a command with the one above (-1) or below (+1) in the same group. False at the edge.</summary>
    public bool Move(CommandEntry entry, int delta)
    {
        var index = IndexOf(entry);
        if (index < 0 || delta == 0) return false;

        var step = delta > 0 ? 1 : -1;
        for (var i = index + step; i >= 0 && i < lines.Count; i += step)
        {
            if (lines[i].Header != null) return false;
            if (lines[i].Entry == null) continue;
            (lines[index], lines[i]) = (lines[i], lines[index]);
            return true;
        }
        return false;
    }

    /// <summary>Sets which windows a group belongs to: texts separated by ";". Empty removes the rule.</summary>
    public bool SetGroupMatch(string group, string match)
    {
        var patterns = SplitMatch(match);
        var found = false;
        foreach (var line in lines)
        {
            if (line.Header == null || !SameGroup(line.Header, group)) continue;

            var wanted = found ? Array.Empty<string>() : patterns; // the rule lives on the group's first header
            found = true;
            if (line.Match.SequenceEqual(wanted)) continue;
            line.Match = wanted;
            line.Raw = "[" + line.Header + "]" + (wanted.Length > 0 ? " @ " + string.Join("; ", wanted) : "");
        }
        return found;
    }

    public override string ToString()
        => lines.Count == 0 ? "" : string.Join(newline, lines.SelectMany(l => l.Notes.Concat(new[] { l.Raw }))) + (endsWithNewline ? newline : "");

    static string Format(CommandEntry entry)
        => entry.Name + (entry.Hotkey is { } hotkey ? " | " + hotkey : "") + (entry.IsSecret ? " | " + SecretMark : "")
         + " = " + entry.Text;

    int IndexOf(CommandEntry entry) => lines.FindIndex(l => ReferenceEquals(l.Entry, entry));

    void Insert(Line line)
    {
        var group = line.Entry!.Group;
        if (group.Length == 0)
        {
            // Commands without a group live above the first header.
            var firstHeader = lines.FindIndex(l => l.Header != null);
            if (firstHeader < 0) firstHeader = lines.Count;

            for (var i = firstHeader - 1; i >= 0; i--)
            {
                if (lines[i].Entry == null) continue;
                lines.Insert(i + 1, line);
                return;
            }

            var at = firstHeader;
            while (at > 0 && lines[at - 1].IsBlank) at--;
            lines.Insert(at, line);
            if (at + 1 < lines.Count && lines[at + 1].Header != null) lines.Insert(at + 1, new Line());
            return;
        }

        var header = lines.FindLastIndex(l => l.Header != null && SameGroup(l.Header, group));
        if (header < 0)
        {
            if (lines.Count > 0 && !lines[lines.Count - 1].IsBlank) lines.Add(new Line());
            lines.Add(new Line { Raw = "[" + group + "]", Header = group });
            lines.Add(line);
            return;
        }

        var last = header;
        for (var i = header + 1; i < lines.Count && lines[i].Header == null; i++)
            if (lines[i].Entry != null) last = i;
        lines.Insert(last + 1, line);
    }

    void RemoveAt(int index)
    {
        lines.RemoveAt(index);

        var header = -1;
        for (var i = Math.Min(index, lines.Count) - 1; i >= 0; i--)
        {
            if (lines[i].Header == null) continue;
            header = i;
            break;
        }
        if (header < 0) return;

        var end = lines.FindIndex(header + 1, l => l.Header != null);
        if (end < 0) end = lines.Count;
        for (var i = header + 1; i < end; i++)
            if (!lines[i].IsBlank) return; // commands or comments are still there

        lines.RemoveRange(header, end - header);
        if (header >= lines.Count)
            while (lines.Count > 0 && lines[lines.Count - 1].IsBlank) lines.RemoveAt(lines.Count - 1);
    }
}
