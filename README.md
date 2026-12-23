# CmdOps

A small always-on-top panel for Windows. Click a button and it types a command into whatever window you're working in. That might be a local terminal, or a Linux shell you're reaching through VDI or Remote Desktop.

I built it because I kept typing the same long commands into remote Linux boxes over VDI. Shell aliases aren't always an option there. Some machines get wiped, some are shared, and some you only touch once a month. Clipboard tools and hotkey apps usually don't help either, since the VDI client grabs the keyboard shortcuts before they ever reach them.

CmdOps doesn't care about any of that. It just types.

![The CmdOps panel: a search box, group chips, ten commands in two columns with a preview of what each one types, Type clipboard and a page indicator](docs/images/panel.png)

## How to use it

1. Run `CmdOps.exe`. The panel opens in the bottom-right corner.
2. Click into your terminal or VDI window.
3. Click a command on the panel.

The command gets typed out, but Enter is never pressed. You read it, then run it yourself.

Each button shows its name and, dimmed, the start of what it types. Hover for its description, if it has one, and the whole command.

If the window in front is the desktop or the taskbar, nothing is typed and the header says *No target window*. Typing there would select desktop icons, and a space on the taskbar would open the Start menu.

Commands show 10 at a time, in two columns. Use ‹ › or the mouse wheel to turn pages.

Drag the panel by its title. It comes back where you left it the next time you start it.

Not using it for a while? Click **–** and the panel hides in the tray (the notification area next to the clock). Click the CmdOps icon there to bring it back where it was. Right-click the icon for **Add a command**, **Reload**, **Language** and **Exit**. Clicking the tray moves focus to the taskbar, so click into your terminal again before sending a command.

### While a command is being typed

A line along the top of the panel shows how far it has got, and the title turns into **Stop**. Click it to stop there.

CmdOps checks before every character that your window is still the one in front. If another window takes over halfway, a chat popping up for example, typing stops and the header says *Window changed: typing stopped*. The rest of the command never lands somewhere else.

### Searching

Click the search box at the top and type, or press **Alt+Shift+Space** from any window to jump straight into it. Every word you type has to appear in the button name, the description or the command, so `docker log` finds `docker logs -f` but not `docker ps`. Commands with all the words in their name come first. Case doesn't matter, and the Turkish `İ`, `ı` and `i` count as the same letter, so `LİST` with CapsLock on still finds `list`.

![Searching for "docker log" leaves three commands: Follow logs, Logs since 10m and Compose logs](docs/images/panel-search.png)

| Key | Does |
|---|---|
| ↑ ↓ | Move the selection (turns the page at the edges) |
| Enter | Type the selected command |
| PgUp PgDn | Turn the page |
| Esc | Clear the search and go back to your window |

You can also just click a result. Either way, the command goes to the window you were in before you went to the search box: the panel hands focus back to it, checks that it really got it, and then types. If that window was closed in the meantime, or doesn't come back to the front, nothing is typed and the header tells you why.

So the whole thing works without the mouse: Alt+Shift+Space, a few letters, Enter, and you're back in your terminal with the command typed.

A search always looks through every group.

The **Type clipboard** button types out whatever is on your local clipboard. That comes in handy when the VDI has clipboard sharing turned off.

### Clipboard history

The **Clipboard** tab lists the last 20 texts you copied, newest first. A text with several lines shows ⏎ where each one ends, and how many there are. Click one and it is typed into your window, so it also gets into a VDI that has clipboard sharing turned off. Line breaks become spaces and Enter is never pressed.

![The Clipboard tab with four copied texts](docs/images/clipboard.png)

It is on from the start. Right-click the tab to turn it off, and CmdOps remembers that. Right-click a text to add it as a command or delete it. **Clear** at the bottom empties the list. The clipboard itself is left alone.

- The texts are kept in memory only. They are never written to disk, and they are gone when you close CmdOps or turn the history off. Only the on/off choice is remembered.
- Texts that a password manager marks as private are left out, and so is anything you copy inside CmdOps itself.
- A password copied from somewhere that doesn't mark it, like a web page or a text file, **does** show up in the list. Delete it, or keep the history off.
- While the tab is open, the search box searches the copied texts. They never show up in a search from the other tabs.

### Groups

The chips under the search box are the tabs: **All**, one for each group in your list, and **Clipboard**. Click a chip to see only that group. The mouse wheel over the chips steps through them.

A group can follow the window you're in. Give it a piece of the window title (or the program name) and the panel switches to that group whenever such a window comes to the front. `prod` could bring up your production commands as soon as you click into a terminal titled `root@prod-db-01`. Picking a chip yourself still works; your pick stays until you switch windows.

### Shortcuts

Any command can have its own shortcut, like Ctrl+Alt+L. Press it in any window and the command is typed there, no panel click needed. The shortcut shows on the command's button.

A shortcut needs Ctrl, Alt or Win in it, so it can't swallow normal typing. If another program already has the combination, the header says *Shortcut in use* when the panel starts.

Shortcuts are plain Windows hotkeys. A VDI client that takes over the whole keyboard (usually in full-screen mode) keeps them for the remote machine; clicking the panel still works there.

### Language

CmdOps speaks English and Turkish. It starts in the language Windows is shown in. To change it, use the button at the bottom left of the command window, or **Language** in the tray menu. The choice is remembered.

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

Click the gear on the panel. A window opens with two things to fill in: the name on the button and the command. Press Enter and it's on the panel. The window stays open and clears, ready for the next one.

![The command editor: the list of commands on the left; name, command, group, window rule and shortcut on the right](docs/images/editor.png)

To change a command, right-click it on the panel. To see the whole list, click the gear and pick one on the left. The heading says whether you're adding a new command or editing one.

Every field has a small ⓘ next to it. Point at it, or click it, to see what the field is for. The same window lets you:

- write a **description** of what the command does. It shows when you point at the button and is never typed
- put the command in a **group**: type a new name or click one of the existing ones
- say which **windows** the group goes with (see [Groups](#groups))
- give the command a **shortcut**: click the box and press the keys
- mark where the cursor should end up, with **Insert {cursor}**
- mark it as a **secret** (see [Passwords](#passwords))
- **delete** it, or delete all commands at once (the button asks once more before it does; the old list stays in `commands.txt.bak`)
- move it up or down within its group with ↑ ↓

| Key | Does |
|---|---|
| Enter | Save (in the name box: go on to the command) |
| Ctrl+S | Save |
| Ctrl+N | Start a new command |
| Esc | Back to the panel, like the **Back** button (asks once if you have unsaved changes) |

### Where the cursor ends up

A trailing space is kept. `docker logs -f --tail 100 ` leaves the cursor right where you type the container name.

When the gap is in the middle, put `{cursor}` there:

```
docker exec -it {cursor} bash
```

CmdOps types `docker exec -it  bash` and then presses ← five times, so the cursor sits where the container name goes. It works in anything where ← moves the cursor, which includes every common shell.

### Passwords

Turn on **Secret** in the command window for a password or token. Then:

- The panel, its tooltips and the list show dots instead of the text. Search finds a secret by its name and description only.
- The command window hides it too. Click the eye to see it.
- It is typed character by character, even in Paste mode, so it never touches the clipboard. `{cursor}` has no meaning in it.
- In `commands.txt` it is encrypted by Windows for your user account (DPAPI). Someone who opens or copies the file can't read it. Neither can you on another PC: type it in again there.
- When you turn an existing command into a secret, `commands.txt.bak` is removed, since it would still show the old text.

What it doesn't do: hide what the far end shows. A password prompt shows nothing while you type, but on an ordinary command line the text appears on the screen like any other. Anyone using your unlocked Windows session can also click the eye. For more than a few passwords, use a password manager.

### The file behind it

Your commands live in `commands.txt`, next to `CmdOps.exe`. The first time you add or edit a command it is created as a copy of `commands.example.txt`. Until then, the panel shows the example commands.

You never have to open the file, but you can: it is plain text, and **Open in Notepad** in the editor window gets you there. The panel reloads by itself when the file is saved, in any editor.

```
# a line starting with # is a comment

Disk usage = df -h

[Docker]
Containers = docker ps --format '{{.Names}}: {{.Status}}'
#: The last 100 lines, then live
Follow logs | Ctrl+Alt+L = docker logs -f --tail 100 
Shell in container = docker exec -it {cursor} bash

[Production] @ prod; live
Uptime = uptime
DB password | secret = dpapi:AQAAANCMnd8BFdERjHoAwE...
```

- One command per line: the button name, then `=`, then the command. You don't need to escape anything. Quotes, `$`, pipes and braces all go through as they are.
- `#: text` right above a command is its description. It is readable in the file, so don't put a password there.
- `[Name]` starts a group. Commands above the first group belong to none.
- `[Name] @ text; other text` also tells the group which windows it goes with.
- `Name | Ctrl+Alt+L = ...` gives the command a shortcut.
- `Name | secret = ...` is a password or token. If you write one by hand it is shown as dots right away, but it stays readable in the file until the next time you save something in the command window.
- Notepad keeps trailing spaces. If your editor is set to trim them, turn that off for this file.

When the app saves the file it changes only the lines you edited. Comments, blank lines and the order stay as they were, and the version before the change is kept as `commands.txt.bak` (except when a secret would be readable in it).

`commands.txt` is never part of the repo (it's in `.gitignore`), so updating CmdOps never touches your list.

However long the list gets, the panel keeps its size: more commands just mean more pages.

## Settings

Create a `settings.ini` next to `CmdOps.exe` if you want to change the defaults:

```
Mode = Type                  # Type, Paste or Keys
Delay = 5                    # ms between characters (0 to 1000)
Width = 280                  # width of one column in pixels (240 to 2000)
Hotkey = Alt+Shift+Space     # opens the search box from any window; None turns it off
PasteKey = Ctrl+V            # what Paste mode presses
Layout = US                  # Keys mode: the keyboard at the other end, US or Local
```

- `Mode` sets how text is sent. `Type` (the default) types it character by character. `Paste` puts it on the clipboard and presses the paste key instead. `Keys` presses real keys; see below.
- `Delay` is the delay between characters. If your VDI drops characters, try 15.
- `Width` is the width of one column, at 100% display scaling. The panel is two columns wide.
- `Hotkey` is the shortcut for the search box. It needs Ctrl, Alt or Win.
- `PasteKey` is for terminals where Ctrl+V doesn't paste. Most Linux terminals want `Ctrl+Shift+V` or `Shift+Insert`.
- `Layout` only matters in `Keys` mode.

Everything after `#` is a comment. A missing file, or a value that isn't valid, falls back to the default. The panel picks up changes as soon as you save the file.

You can also switch the mode with the Type/Paste/Keys button on the panel. That lasts until you close the panel or the settings are reloaded.

### Keys mode

`Type` sends each character as itself. Almost everything accepts that, but a few things only understand real key presses: the console of a virtual machine, a server's remote management screen (iLO, iDRAC), some KVM viewers. For those, `Keys` mode presses the keys a keyboard would.

Which keys depends on the keyboard at the other end, since the same key gives `;` on one layout and `ş` on another:

- `Layout = US` (the default): the far end has a US keyboard. This is what consoles and freshly installed servers expect.
- `Layout = Local`: the far end has the same layout as the window you're typing into. Characters that need AltGr, and accents that wait for a letter, are handled.

If the keyboard has no key for a character (`ş` on a US layout), nothing is typed and the header names the character.

## How it works

It's a small C# WinForms app on .NET Framework 4.8.

The panel never takes focus. It's a `WS_EX_NOACTIVATE` window that also answers `WM_MOUSEACTIVATE` with `MA_NOACTIVATE`, and its buttons can't be focused either. So when you click it, your terminal or VDI window stays active. Dragging is handled by hand for the same reason, since the usual title-bar drag would activate the window.

The search box is the one exception, because typing needs focus. Going to it, by click or by shortcut, is the only thing that activates the panel, and just before that the panel notes which window had focus. When you then send a command, it gives focus back to that window, waits a tenth of a second, and types only if that window is really in front again.

Text is sent with `SendInput` using `KEYEVENTF_UNICODE`. Each character goes out as the character itself, not as a key on a layout. That's why `{`, `|` and `'` come out right even if your local keyboard is Turkish and the remote one is US.

To the VDI client this looks like normal typing, so it forwards it to the remote session like any other keystroke.

Before the first key goes out, the whole command is turned into a plan: every key press, in order. If something can't work (a character the keyboard doesn't have, a window that runs as administrator), nothing is typed at all. Then the plan is sent on a background thread, so the panel stays responsive and you can still drag or hide it. Before each step it checks two things: that you haven't clicked Stop, and that the target window is still in front. While a command is being typed, clicks on other commands and on the search box are ignored. That way two commands never get mixed together, and the rest of a command can't end up in the search box.

A shortcut is still held down at the moment its command starts. Typing with Ctrl or Alt down would set off other shortcuts, so CmdOps waits until you've let go of the keys.

Warnings, like *Clipboard busy*, cover the header in amber for a couple of seconds. Click the warning to dismiss it early.

If a client doesn't handle Unicode input well, the paste mode is the fallback. It saves everything on your clipboard (text, images, copied files), pastes the command, waits half a second for the remote side to pick it up, then puts it all back. It also asks Windows to leave the command out of the clipboard history (Win+V). If another app is holding the clipboard, it retries for a moment. If it still can't get it, the header shows *Clipboard busy* and nothing is sent.

The shortcuts use `RegisterHotKey`: Windows tells CmdOps when one of those exact combinations is pressed, and nothing else.

The windows are drawn for the scale of the monitor they're on (per-monitor DPI), so they stay sharp at 125% or 150% instead of being stretched.

## What it doesn't do

- **No keyboard hooks.** It never listens to what you type in other windows. The only input it reacts to is clicks and the mouse wheel on the panel itself, the keys you type into its own windows, and the shortcuts you've set, which Windows reports one combination at a time.
- **No reading the clipboard behind your back.** It looks at the clipboard when you click **Type clipboard** or use Paste mode. It only follows what you copy while the [clipboard history](#clipboard-history) is on.
- **No network access.** The only files it writes are next to the exe: `commands.txt` and `commands.txt.bak` when you add or change a command, and `state.ini`, which remembers where the panel was, the language and whether the clipboard history is on. `settings.ini` is yours; it is read, never written.
- **No autostart.** It only runs when you launch it.

The command list is a plain text file. Mark passwords as [secret](#passwords), so they are encrypted in it.

## Known limitations

- It can't type into windows running as administrator, because Windows blocks that. The header says so instead of typing nothing. Run the panel as admin too if you need it.
- Shortcuts don't reach CmdOps while a VDI client has taken over the whole keyboard.
- Paste mode puts back everything it could copy, up to 64 MB. Something that only exists inside the program you copied it from, like an embedded spreadsheet object, comes back as its text or picture.
- Long commands take a moment in type mode. You can't start another one until it's done, but you can stop it.
- `{cursor}` counts on ← moving one character. In a program where it doesn't, the cursor ends up somewhere else.

## Tech stack

- **Language:** C#
- **Platform:** .NET Framework 4.8
- **UI:** WinForms, with the controls drawn by the app
- **System access:** Win32 API (`user32.dll`, `dwmapi.dll`)
- **Build:** `dotnet build`
- **Tests:** xUnit
- **Data:** `commands.txt` holds the commands, `settings.ini` holds the settings
- **Runtime packages:** none

## Development

```
dotnet test
```

- `src/CmdOps/` is the app. The panel is in `PanelForm.cs`, the command editor in `CommandEditorForm.cs`.
- Sending text: `TypingPlan.cs` works out the key presses, `Typist.cs` sends them and guards the focus, `TextSender.cs` picks the mode and looks after the clipboard. Keyboard layouts for Keys mode are in `KeyLayout.cs`.
- The command file: `CommandDocument.cs` reads it, changes it and writes it back without disturbing the rest. `SecretBox.cs` encrypts the secrets.
- Every text on the screen is in `Texts.cs`, in English and Turkish. A test fails if one is missing in either.
- Search, paging, the search-box keys and the focus rules are in `CommandSearch.cs`, `ResultPager.cs`, `SearchKeys.cs` and `FocusRules.cs`.
- `tests/CmdOps.Tests/` has xUnit tests for all of the above, and for the layout of the panel at different display scales.

Some tests are for real: they open a window, type into it with the same code the app uses, and compare what arrived; one starts the built exe and drives it with its shortcuts. They take the keyboard focus for a few seconds and borrow the clipboard, so they only run when you ask:

```
set CMDOPS_E2E=1
dotnet test
```

Leave the mouse and keyboard alone while they run. Nothing is typed unless the test's own window is in front, so if another window takes over, a test fails instead of typing there.

## Requirements

Windows 10 or 11. To build it, the .NET SDK 8 or later.
