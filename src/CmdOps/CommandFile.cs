using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CmdOps;

/// <summary>One button on the panel: its label and the text it types.</summary>
public sealed class CommandEntry
{
    public CommandEntry(string name, string text)
    {
        Name = name;
        Text = text;
    }

    public string Name { get; }
    public string Text { get; }
}

/// <summary>
/// Reads the command list. Format, one per line:  Button name = command
/// Lines starting with # are comments. Everything after the first "=" is the command, sent as written
/// (leading spaces trimmed, trailing spaces kept so the cursor can stop there).
/// </summary>
public static class CommandFile
{
    public const string UserFileName = "commands.txt";
    public const string ExampleFileName = "commands.example.txt";

    public static IReadOnlyList<CommandEntry> Parse(string content)
    {
        var list = new List<CommandEntry>();
        foreach (var line in Regex.Split(content, "\r?\n"))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("#")) continue;

            var s = line.TrimStart();
            var i = s.IndexOf('=');
            if (i < 1) continue;

            list.Add(new CommandEntry(s.Substring(0, i).Trim(), s.Substring(i + 1).TrimStart()));
        }
        return list;
    }

    /// <summary>commands.txt if it exists, otherwise commands.example.txt, otherwise an empty list.</summary>
    public static IReadOnlyList<CommandEntry> Load(string baseDir)
    {
        foreach (var name in new[] { UserFileName, ExampleFileName })
        {
            var path = Path.Combine(baseDir, name);
            // UTF8 here reads the file correctly with or without a BOM, and drops the BOM itself.
            if (File.Exists(path)) return Parse(File.ReadAllText(path, Encoding.UTF8));
        }
        return new List<CommandEntry>();
    }

    /// <summary>
    /// Makes sure commands.txt exists by copying the example, without ever overwriting it.
    /// Returns its path. Copy errors (read-only folder) are left to the caller.
    /// </summary>
    public static string EnsureUserFile(string baseDir)
    {
        var user = Path.Combine(baseDir, UserFileName);
        var example = Path.Combine(baseDir, ExampleFileName);
        if (!File.Exists(user) && File.Exists(example)) File.Copy(example, user, overwrite: false);
        return user;
    }
}
