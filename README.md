# CmdOps

A small always-on-top panel for Windows. Click a button and it types a command into whatever window you're working in. That might be a local terminal, or a Linux shell you're reaching through VDI or Remote Desktop.

I built it because I kept typing the same long commands into remote Linux boxes over VDI. Shell aliases aren't always an option there. Some machines get wiped, some are shared, and some you only touch once a month. Clipboard tools and hotkey apps usually don't help either, since the VDI client grabs the keyboard shortcuts before they ever reach them.

CmdOps doesn't care about any of that. It just types.

![The CmdOps panel: a search box, ten command buttons in two columns, Type clipboard and a page indicator](docs/images/panel.png)

## How to use it

1. Run `CmdOps.exe`. The panel opens in the bottom-right corner.
2. Click into your terminal or VDI window.
3. Click a command on the panel.

The command gets typed out, but Enter is never pressed. You read it, then run it yourself.

If the window in front is the desktop or the taskbar, nothing is typed and the header says *No target window*. Typing there would select desktop icons, and a space on the taskbar would open the Start menu.

Commands show 10 at a time, in two columns. Use ‹ › or the mouse wheel to turn pages.

Not using it for a while? Click **–** and the panel hides in the tray (the notification area next to the clock). Click the CmdOps icon there to bring it back where it was. Right-click the icon for **Exit**. Clicking the tray moves focus to the taskbar, so click into your terminal again before sending a command.

### Searching

Click the search box at the top and type. Every word you type has to appear in the button name or in the command, so `docker log` finds `docker logs -f` but not `docker ps`. Commands with all the words in their name come first. Case doesn't matter, and the Turkish `İ`, `ı` and `i` count as the same letter, so `LİST` with CapsLock on still finds `list`.

![Searching for "docker log" leaves three commands: Follow logs, Logs since 10m and Compose logs](docs/images/panel-search.png)

| Key | Does |
|---|---|
| ↑ ↓ | Move the selection (turns the page at the edges) |
| Enter | Type the selected command |
| PgUp PgDn | Turn the page |
| Esc | Clear the search and go back to your window |

You can also just click a result. Either way, the command goes to the window you were in before you clicked the search box: the panel hands focus back to it, checks that it really got it, and then types. If that window was closed in the meantime, or doesn't come back to the front, nothing is typed and the header tells you why.

The **Type clipboard** button types out whatever is on your local clipboard. That comes in handy when the VDI has clipboard sharing turned off.

## Getting the exe

Build it with the .NET SDK (8 or later):

```
dotnet build -c Release
```

Everything you need ends up in `src/CmdOps/bin/Release/net48/`: `CmdOps.exe`, `CmdOps.exe.config` and `commands.example.txt`. Copy those three files to any folder you can write to and run the exe from there.

The exe targets .NET Framework 4.8, which ships with Windows 10 and 11, so the machine you run it on doesn't need anything installed. The SDK is only needed to build it.

The exe isn't signed, so Windows SmartScreen may warn you the first time you run it. Click **More info**, then **Run anyway**.

Don't keep your commands in `bin/`: a clean build or `git clean` deletes that folder, and your `commands.txt` with it.

**Upgrading from the PowerShell version?** Your `commands.txt` used to sit in the repo folder, next to `CmdOps.ps1`. The exe doesn't look there. Copy it next to `CmdOps.exe`, or the panel will show the example commands instead.

## Adding your own commands

Your commands live in `commands.txt`, next to `CmdOps.exe`. Click ✎ on the panel to open it in Notepad. The first time, it's created as a copy of `commands.example.txt`. Until then, the panel shows the example commands.

`commands.txt` is never part of the repo (it's in `.gitignore`), so updating CmdOps never touches your list.

```
Disk usage = df -h
Containers = docker ps --format '{{.Names}}: {{.Status}}'
Follow logs = docker logs -f --tail 100 
```

The format is one command per line: the button name, then `=`, then the command. You don't need to escape anything. Quotes, `$`, pipes and braces all go through as they are.

A trailing space is kept. In `Follow logs` above, the cursor ends up right where you type the container name. Notepad keeps trailing spaces. If your editor is set to trim them, turn that off for this file.

Lines starting with `#` are ignored. Save the file and hit ↻ to reload the panel.

However long the list gets, the panel keeps its size: more commands just mean more pages.

## Settings

Create a `settings.ini` next to `CmdOps.exe` if you want to change the defaults:

```
Mode = Type      # Type or Paste
Delay = 5        # ms between characters in Type mode (0 to 1000)
Width = 280      # width of one column in pixels (240 to 2000)
```

- `Mode` sets how text is sent. `Type` (the default) types it character by character. `Paste` puts it on the clipboard and presses Ctrl+V instead.
- `Delay` is the delay between characters. If your VDI drops characters, try 15.
- `Width` is the width of one column. The panel is two columns wide.

Everything after `#` is a comment. A missing file, or a value that isn't valid, falls back to the default. Hit ↻ after editing it.

You can also switch the mode with the Type/Paste button on the panel. That lasts until you close the panel or hit ↻.

## How it works

It's a small C# WinForms app on .NET Framework 4.8.

The panel never takes focus. It's a `WS_EX_NOACTIVATE` window that also answers `WM_MOUSEACTIVATE` with `MA_NOACTIVATE`, and its buttons can't be focused either. So when you click it, your terminal or VDI window stays active. Dragging is handled by hand for the same reason, since the usual title-bar drag would activate the window.

The search box is the one exception, because typing needs focus. Clicking it is the only click that activates the panel, and just before that the panel notes which window had focus. When you then send a command, it gives focus back to that window, waits a tenth of a second, and types only if that window is really in front again.

Text is sent with `SendInput` using `KEYEVENTF_UNICODE`. Each character goes out as the character itself, not as a key on a layout. That's why `{`, `|` and `'` come out right even if your local keyboard is Turkish and the remote one is US.

To the VDI client this looks like normal typing, so it forwards it to the remote session like any other keystroke.

Typing runs on a background thread, so the panel stays responsive and you can still drag or hide it. While a command is being typed, the header shows *Typing…* and clicks on other commands, and on the search box, are ignored. That way two commands never get mixed together, and the rest of a command can't end up in the search box.

Warnings, like *Clipboard busy*, cover the header in orange for a couple of seconds. Click the warning to dismiss it early.

If a client doesn't handle Unicode input well, the paste mode is the fallback. It saves your clipboard text, pastes the command, waits half a second for the remote side to pick it up, then puts your old text back. If another app is holding the clipboard, it retries for a moment. If it still can't get it, the header shows *Clipboard busy* and nothing is sent.

## What it doesn't do

- **No keyboard hooks.** It never listens to what you type in other windows. The only input it reacts to is clicks and the mouse wheel on the panel itself, and the keys you type into its own search box.
- **No network access.** The only file it ever writes is `commands.txt`, once, when you first click ✎.
- **No autostart.** It only runs when you launch it.

Don't put passwords in the command list. It's a plain text file.

## Known limitations

- It can't type into windows running as administrator, because Windows blocks that. Run the panel as admin too if you need it.
- Paste mode only restores text on the clipboard. Images and files that were there get lost.
- Long commands take a moment in type mode. You can't start another one until it's done, and there's no way to stop one halfway.

## Tech stack

- **Language:** C#
- **Platform:** .NET Framework 4.8
- **UI:** WinForms
- **System access:** Win32 API (`user32.dll`)
- **Build:** `dotnet build`
- **Tests:** xUnit, 74 tests
- **Data:** `commands.txt` holds the commands, `settings.ini` holds the settings
- **Runtime packages:** none

## Development

```
dotnet test
```

- `src/CmdOps/` is the app. The window is in `PanelForm.cs`, sending text in `Keyboard.cs` and `TextSender.cs`. Search, paging, the search-box keys and the focus rules are in `CommandSearch.cs`, `ResultPager.cs`, `SearchKeys.cs` and `FocusRules.cs`.
- `tests/CmdOps.Tests/` has xUnit tests for parsing the command list, the settings, the typed text, search, paging, the focus rules and the panel layout.

## Requirements

Windows 10 or 11. To build it, the .NET SDK 8 or later.
