using System;
using System.Collections.Generic;
using System.Linq;

namespace CmdOps;

/// <summary>One global shortcut and what it does.</summary>
public sealed class HotkeyBinding
{
    public HotkeyBinding(KeyCombo combo, CommandEntry? entry)
    {
        Combo = combo;
        Entry = entry;
    }

    public KeyCombo Combo { get; }

    /// <summary>The command to type. Null: open the search box.</summary>
    public CommandEntry? Entry { get; }
}

/// <summary>Works out which shortcuts to register from the settings and the command list.</summary>
public static class HotkeyTable
{
    /// <summary>
    /// The search-box shortcut first, then the commands in file order. A combination can only do one thing:
    /// the first use wins and the later ones are reported in <paramref name="conflicts"/>.
    /// </summary>
    public static IReadOnlyList<HotkeyBinding> Build(KeyCombo? search, IReadOnlyList<CommandEntry> commands,
        out IReadOnlyList<string> conflicts)
    {
        var bindings = new List<HotkeyBinding>();
        var clashes = new List<string>();
        var taken = new HashSet<KeyCombo>();

        if (search is { } s && taken.Add(s)) bindings.Add(new HotkeyBinding(s, null));
        foreach (var command in commands)
        {
            if (command.Hotkey is not { } combo) continue;
            if (taken.Add(combo)) bindings.Add(new HotkeyBinding(combo, command));
            else clashes.Add(combo.ToString());
        }

        conflicts = clashes;
        return bindings;
    }
}

/// <summary>
/// Registers the shortcuts with Windows (RegisterHotKey). Windows then reports those combinations and
/// nothing else: this is not a keyboard hook, and no other typing is ever seen.
/// </summary>
internal sealed class HotkeyManager
{
    readonly Func<IntPtr> window;
    readonly Dictionary<int, Action> registered = new();
    List<(KeyCombo combo, Action action)> wanted = new();
    bool suspended;

    /// <param name="window">The window that receives WM_HOTKEY. Zero while it doesn't exist yet.</param>
    public HotkeyManager(Func<IntPtr> window) => this.window = window;

    /// <summary>Replaces all shortcuts. Returns the ones Windows refused, usually because another app has them.</summary>
    public IReadOnlyList<string> Apply(IEnumerable<(KeyCombo combo, Action action)> bindings)
    {
        Unregister();
        wanted = bindings.ToList();
        return suspended ? Array.Empty<string>() : Register();
    }

    /// <summary>Lets the keys through again, e.g. while a shortcut is being chosen in the editor.</summary>
    public void Suspend()
    {
        if (suspended) return;
        suspended = true;
        Unregister();
    }

    public void Resume()
    {
        if (!suspended) return;
        suspended = false;
        Register();
    }

    /// <summary>Call from WM_HOTKEY with wParam.</summary>
    public bool Handle(int id)
    {
        if (!registered.TryGetValue(id, out var action)) return false;
        action();
        return true;
    }

    public void Clear()
    {
        Unregister();
        wanted.Clear();
    }

    List<string> Register()
    {
        var refused = new List<string>();
        var hWnd = window();
        if (hWnd == IntPtr.Zero) return refused;

        var id = 1;
        foreach (var (combo, action) in wanted)
        {
            var mods = NativeMethods.MOD_NOREPEAT;
            if ((combo.Mods & KeyMods.Ctrl) != 0) mods |= NativeMethods.MOD_CONTROL;
            if ((combo.Mods & KeyMods.Alt) != 0) mods |= NativeMethods.MOD_ALT;
            if ((combo.Mods & KeyMods.Shift) != 0) mods |= NativeMethods.MOD_SHIFT;
            if ((combo.Mods & KeyMods.Win) != 0) mods |= NativeMethods.MOD_WIN;

            if (NativeMethods.RegisterHotKey(hWnd, id, mods, combo.Key)) registered[id] = action;
            else refused.Add(combo.ToString());
            id++;
        }
        return refused;
    }

    void Unregister()
    {
        var hWnd = window();
        if (hWnd != IntPtr.Zero)
            foreach (var id in registered.Keys) NativeMethods.UnregisterHotKey(hWnd, id);
        registered.Clear();
    }
}
