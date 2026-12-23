using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CmdOps;

/// <summary>One button on the panel: its label, the text it types, and optionally a group and a shortcut.</summary>
public sealed class CommandEntry
{
    public CommandEntry(string name, string text, string group = "", KeyCombo? hotkey = null, bool secret = false,
        string description = "")
    {
        Name = name;
        Text = text;
        Group = group;
        Hotkey = hotkey;
        IsSecret = secret;
        Description = description;
    }

    public string Name { get; }

    /// <summary>What is typed. For a secret: the encrypted value as it stands in the file (see <see cref="SecretBox"/>).</summary>
    public string Text { get; }

    /// <summary>A password or token: never shown, never searched, never put on the clipboard.</summary>
    public bool IsSecret { get; }
    /// <summary>The [Group] header the command sits under. Empty when it comes before any header.</summary>
    public string Group { get; }
    /// <summary>What the command is for, from the "#:" line above it. Shown, never typed. Empty when there is none.</summary>
    public string Description { get; }
    /// <summary>Types the command from any window.</summary>
    public KeyCombo? Hotkey { get; }
}

/// <summary>A [Group] of commands, and the windows it belongs to.</summary>
public sealed class CommandGroup
{
    public CommandGroup(string name, IReadOnlyList<string> match)
    {
        Name = name;
        Match = match;
    }

    public string Name { get; }

    /// <summary>The group is picked when the window in front has one of these in its title or program name.</summary>
    public IReadOnlyList<string> Match { get; }

    public string MatchText => string.Join("; ", Match);
}

/// <summary>
/// Reads and writes the command list. The format is described on <see cref="CommandDocument"/>.
/// </summary>
public static class CommandFile
{
    public const string UserFileName = "commands.txt";
    public const string ExampleFileName = "commands.example.txt";
    public const string BackupFileName = "commands.txt.bak";

    public static IReadOnlyList<CommandEntry> Parse(string content) => CommandDocument.Parse(content).Entries;

    /// <summary>commands.txt if it exists, otherwise commands.example.txt, otherwise an empty list.</summary>
    public static IReadOnlyList<CommandEntry> Load(string baseDir) => LoadDocument(baseDir).Entries;

    /// <summary>The whole file, comments and all, ready to be edited and saved back.</summary>
    public static CommandDocument LoadDocument(string baseDir)
    {
        foreach (var name in new[] { UserFileName, ExampleFileName })
        {
            var path = Path.Combine(baseDir, name);
            if (!File.Exists(path)) continue;

            // Shared access: an editor that is saving the file at this moment must not make us fail.
            byte[] bytes;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bytes = new byte[stream.Length];
                var read = 0;
                while (read < bytes.Length)
                {
                    var n = stream.Read(bytes, read, bytes.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
            }

            var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            var document = CommandDocument.Parse(Encoding.UTF8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)));
            document.HasBom = bom;
            return document;
        }
        return CommandDocument.Parse("");
    }

    /// <summary>
    /// Writes commands.txt. The new text goes to a temporary file first and then takes the old one's place,
    /// so a crash halfway can't leave a broken list; the previous version stays as commands.txt.bak.
    /// The exception is a save that turns readable text into a secret: the previous version still shows it,
    /// so no copy of that is kept and an older backup is removed as well.
    /// </summary>
    public static void Save(string baseDir, CommandDocument document)
    {
        document.SealSecrets();
        var keepBackup = !document.ForgetPrevious;
        var path = Path.Combine(baseDir, UserFileName);
        var temp = path + ".tmp";
        var backup = Path.Combine(baseDir, BackupFileName);
        File.WriteAllText(temp, document.ToString(), new UTF8Encoding(document.HasBom));

        if (!keepBackup && File.Exists(backup)) File.Delete(backup);

        if (!File.Exists(path)) File.Move(temp, path);
        else if (!TryReplace(temp, path, keepBackup ? backup : null))
        {
            if (keepBackup) File.Copy(path, backup, overwrite: true);
            File.Copy(temp, path, overwrite: true);
            File.Delete(temp);
        }
        document.ForgetPrevious = false;
    }

    static bool TryReplace(string source, string destination, string? backup)
    {
        try
        {
            File.Replace(source, destination, backup);
            return true;
        }
        catch (IOException) { return false; }    // some network and FAT drives can't swap files in place
        catch (System.PlatformNotSupportedException) { return false; }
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
