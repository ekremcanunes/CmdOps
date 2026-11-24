# CmdOps

A small always-on-top panel for Windows. Click a button and it types a command into whatever window you're working in. That might be a local terminal, or a Linux shell you're reaching through VDI or Remote Desktop.

I built it because I kept typing the same long commands into remote Linux boxes over VDI. Shell aliases aren't always an option there. Some machines get wiped, some are shared, and some you only touch once a month. Clipboard tools and hotkey apps usually don't help either, since the VDI client grabs the keyboard shortcuts before they ever reach them.

CmdOps doesn't care about any of that. It just types.

## How to use it

1. Double-click `CmdOps.bat`. The panel opens in the bottom-right corner.
2. Click into your terminal or VDI window.
3. Click a command on the panel.

The command gets typed out, but Enter is never pressed. You read it, then run it yourself.

The **Type clipboard** button types out whatever is on your local clipboard. That comes in handy when the VDI has clipboard sharing turned off.

## Adding your own commands

Your commands live in `commands.txt`, next to the script. Click ✎ on the panel to open it in Notepad. The first time, it's created as a copy of `commands.example.txt`. Until then, the panel shows the example commands.

`commands.txt` is in `.gitignore`, so your list stays yours and `git pull` never touches it.

```
Disk usage = df -h
Containers = docker ps --format '{{.Names}}: {{.Status}}'
Follow logs = docker logs -f --tail 100 
```

The format is one command per line: the button name, then `=`, then the command. You don't need to escape anything. Quotes, `$`, pipes and braces all go through as they are.

A trailing space is kept. In `Follow logs` above, the cursor ends up right where you type the container name. Notepad keeps trailing spaces. If your editor is set to trim them, the included `.editorconfig` tells it not to for this file.

Lines starting with `#` are ignored. Save the file and hit ↻ to reload the panel.

If the list gets taller than your screen, the panel stops growing and the commands scroll.

## Settings

Three variables near the top of `CmdOps.ps1` (open it in any editor):

- `$Mode` sets how text is sent. `Type` (the default) types it character by character. `Paste` puts it on the clipboard and presses Ctrl+V instead.
- `$Delay` is the delay between characters in ms, 5 by default. If your VDI drops characters, try 15.
- `$Width` is the panel width in pixels.

You can also switch the mode with the Type/Paste button on the panel.

## How it works

It's a single PowerShell script with a bit of inline C#. Nothing gets installed: it runs on Windows PowerShell 5.1 and WinForms, both of which ship with Windows.

The panel never takes focus. It's a `WS_EX_NOACTIVATE` window that also answers `WM_MOUSEACTIVATE` with `MA_NOACTIVATE`, and its buttons can't be focused either. So when you click it, your terminal or VDI window stays active. Dragging is handled by hand for the same reason, since the usual title-bar drag would activate the window.

Text is sent with `SendInput` using `KEYEVENTF_UNICODE`. Each character goes out as the character itself, not as a key on a layout. That's why `{`, `|` and `'` come out right even if your local keyboard is Turkish and the remote one is US.

To the VDI client this looks like normal typing, so it forwards it to the remote session like any other keystroke.

Typing runs on a background thread, so the panel stays responsive and you can still drag or collapse it. While a command is being typed, the header shows *Typing…* and clicks on other commands are ignored, so two commands never get mixed together.

If a client doesn't handle Unicode input well, the paste mode is the fallback. It saves your clipboard text, pastes the command, waits half a second for the remote side to pick it up, then puts your old text back. If another app is holding the clipboard, it retries for a moment. If it still can't get it, the header shows *Clipboard busy* and nothing is sent.

## What it doesn't do

- **No keyboard hooks.** It never listens to your keystrokes. The only input it reacts to is clicks on its own buttons.
- **No network access.** The only file it ever writes is `commands.txt`, once, when you first click ✎.
- **No autostart.** It only runs when you launch it.
- **`-ExecutionPolicy Bypass` in the launcher** only applies to that one PowerShell process. Your system policy stays as it is.

Don't put passwords in the command list. It's a plain text file.

## Known limitations

- It can't type into windows running as administrator, because Windows blocks that. Run the panel as admin too if you need it.
- Paste mode only restores text on the clipboard. Images and files that were there get lost.
- Long commands take a moment in type mode. You can't start another one until it's done, and there's no way to stop one halfway.

## Requirements

Windows 10 or 11. That's it.
