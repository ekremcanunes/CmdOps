using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CmdOps;

/// <summary>
/// What the panel remembers between runs: where it was, which group it showed and the language. Kept in state.ini next
/// to the exe, written by the app (settings.ini stays yours and is never rewritten).
/// </summary>
public sealed class PanelState
{
    public const string FileName = "state.ini";

    public Point? Location { get; set; }
    public string Group { get; set; } = "";
    /// <summary>The language picked in the app. Null until one is picked: then it follows Windows.</summary>
    public Language? Language { get; set; }
    /// <summary>The clipboard history is on, unless it was turned off. Only the switch is remembered, never what was copied.</summary>
    public bool ClipboardHistory { get; set; } = true;

    public static PanelState Parse(string content)
    {
        var state = new PanelState();
        int? x = null, y = null;
        foreach (var line in Regex.Split(content, "\r?\n"))
        {
            var eq = line.IndexOf('=');
            if (eq < 1) continue;

            var key = line.Substring(0, eq).Trim();
            var value = line.Substring(eq + 1).Trim();
            if (Is(key, "X") && TryInt(value, out var parsedX)) x = parsedX;
            else if (Is(key, "Y") && TryInt(value, out var parsedY)) y = parsedY;
            else if (Is(key, "Group")) state.Group = value;
            else if (Is(key, "ClipboardHistory")) state.ClipboardHistory = !Is(value, "Off");
            else if (Is(key, "Language") && Lang.TryParse(value, out var language)) state.Language = language;
        }
        if (x.HasValue && y.HasValue) state.Location = new Point(x.Value, y.Value);
        return state;
    }

    public string Format()
    {
        var text = new StringBuilder("# Written by CmdOps. Delete this file to put the panel back in the corner.\r\n");
        if (Location is { } p)
        {
            text.Append("X = ").Append(p.X.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            text.Append("Y = ").Append(p.Y.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        }
        if (Group.Length > 0) text.Append("Group = ").Append(Group).Append("\r\n");
        text.Append("ClipboardHistory = ").Append(ClipboardHistory ? "On" : "Off").Append("\r\n");
        if (Language is { } language) text.Append("Language = ").Append(Lang.Code(language)).Append("\r\n");
        return text.ToString();
    }

    /// <summary>A missing or unreadable file is an empty state.</summary>
    public static PanelState Load(string baseDir)
    {
        try
        {
            var path = Path.Combine(baseDir, FileName);
            return File.Exists(path) ? Parse(File.ReadAllText(path, Encoding.UTF8)) : new PanelState();
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return new PanelState(); }
    }

    /// <summary>False when the folder can't be written to; the panel then simply starts in the corner next time.</summary>
    public bool TrySave(string baseDir)
    {
        try
        {
            File.WriteAllText(Path.Combine(baseDir, FileName), Format(), new UTF8Encoding(false));
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Is a panel at this spot reachable? Its drag handle (the top-left corner) has to be on one of the
    /// screens; a monitor that was unplugged since last time must not leave the panel out of sight.
    /// </summary>
    public static bool IsOnScreen(Point location, Size size, IEnumerable<Rectangle> workingAreas)
    {
        var grip = new Rectangle(location, new Size(Math.Min(size.Width, 100), Math.Min(size.Height, 30)));
        return workingAreas.Any(area => area.Contains(grip));
    }

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    static bool TryInt(string s, out int value)
        => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
}
