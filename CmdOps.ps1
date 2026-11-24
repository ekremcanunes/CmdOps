# CmdOps - a small always-on-top command panel.
# Click a button and the command is typed into the active window (local terminal, VDI, RDP).
# It never presses Enter and never listens to the keyboard; it only reacts to clicks on its own buttons.
# Start it by double-clicking CmdOps.bat.
param([int]$X, [int]$Y)
# Only set on reload. Checked by "was it passed?", not by value: a monitor left of the primary has negative X.
$HasPosition = $PSBoundParameters.ContainsKey('X') -and $PSBoundParameters.ContainsKey('Y')

# Commands live in commands.txt next to this script (your own list, not tracked by git).
# If it doesn't exist yet, commands.example.txt is used. The edit button creates commands.txt from it.

# ===== SETTINGS =====
$Mode  = 'Type'   # 'Type': types character by character, no clipboard needed | 'Paste': clipboard + Ctrl+V
$Delay = 5        # delay between characters in Type mode (ms). Raise it if your VDI drops characters.
$Width = 280      # panel width in pixels

# ---------------------------------------------------------------------------------------------
$ScriptPath  = $PSCommandPath
$CommandFile = Join-Path $PSScriptRoot 'commands.txt'
$ExampleFile = Join-Path $PSScriptRoot 'commands.example.txt'
$mutex = New-Object System.Threading.Mutex($false, 'Local\CmdOps')
if (-not $mutex.WaitOne(0)) { exit }   # already running

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
trap { [Windows.Forms.MessageBox]::Show("CmdOps error: $_") | Out-Null; exit 1 }

Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// A window that doesn't activate when clicked, so focus stays in the terminal / VDI.
public class CmdOpsForm : Form {
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x80 | 0x8; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST
            return cp;
        }
    }
    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE -> MA_NOACTIVATE
        base.WndProc(ref m);
    }
}

// A button that never takes keyboard focus.
public class CmdOpsButton : Button {
    public CmdOpsButton() { SetStyle(ControlStyles.Selectable, false); }
}

public static class CmdOpsKeyboard {
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);

    static INPUT Key(ushort vk, ushort scan, uint flags) {
        INPUT i = new INPUT(); i.type = 1; // INPUT_KEYBOARD
        i.u.ki.wVk = vk; i.u.ki.wScan = scan; i.u.ki.dwFlags = flags;
        return i;
    }
    static void Send(params INPUT[] keys) { SendInput((uint)keys.Length, keys, Marshal.SizeOf(typeof(INPUT))); }

    // Types text as Unicode characters, independent of keyboard layout. Newlines become spaces, never Enter.
    public static void Type(string text, int delay) {
        foreach (char c in text) {
            if (c == '\r') continue;
            ushort ch = (c == '\n') ? (ushort)' ' : (ushort)c;
            Send(Key(0, ch, 4), Key(0, ch, 4 | 2)); // KEYEVENTF_UNICODE, + KEYUP
            if (delay > 0) Thread.Sleep(delay);
        }
    }

    // Types on a background thread so the panel stays responsive. Busy is true until it's done.
    // No callback into PowerShell here: a script block run from another thread can crash the process.
    static volatile bool busy;
    public static bool Busy { get { return busy; } }
    public static void TypeAsync(string text, int delay) {
        busy = true;
        Thread t = new Thread(() => { try { Type(text, delay); } finally { busy = false; } });
        t.IsBackground = true;
        t.Start();
    }

    public static void CtrlV() {
        Send(Key(0x11, 0, 0), Key(0x56, 0, 0), Key(0x56, 0, 2), Key(0x11, 0, 2));
    }
}
'@

# Read and parse the command list. UTF8 here reads the file correctly with or without a BOM.
$source = if (Test-Path $CommandFile) { $CommandFile } elseif (Test-Path $ExampleFile) { $ExampleFile }
$Commands = if ($source) { [IO.File]::ReadAllText($source, [Text.Encoding]::UTF8) } else { '' }
$list = foreach ($line in $Commands -split "`r?`n") {
    if (-not $line.Trim() -or $line.Trim().StartsWith('#')) { continue }
    $s = $line.TrimStart()
    $i = $s.IndexOf('=')
    if ($i -lt 1) { continue }
    [pscustomobject]@{ Name = $s.Substring(0, $i).Trim(); Command = $s.Substring($i + 1).TrimStart() }
}

# Short message in the header (instead of a MessageBox, which would take focus from the terminal)
$statusTimer = New-Object Windows.Forms.Timer
$statusTimer.Interval = 2500
$statusTimer.Add_Tick({ $statusTimer.Stop(); $script:status = $null })
function Show-Status([string]$message) { $script:status = $message; $statusTimer.Stop(); $statusTimer.Start() }

# Clipboard calls throw if another app holds the clipboard. These retry 10 times, 50 ms apart.
function Get-ClipboardText {
    try { if ([Windows.Forms.Clipboard]::ContainsText()) { return [Windows.Forms.Clipboard]::GetText() } }
    catch { Show-Status 'Clipboard busy'; throw }
}
function Set-ClipboardText([string]$text) {
    try { [Windows.Forms.Clipboard]::SetDataObject($text, $true, 10, 50) } catch { Show-Status 'Clipboard busy'; throw }
}

# Paste mode: puts the old clipboard text back 500 ms later, giving the VDI client time to read it
$restoreTimer = New-Object Windows.Forms.Timer
$restoreTimer.Interval = 500
$restoreTimer.Add_Tick({
    $restoreTimer.Stop()
    if ($script:oldClipboard) { try { Set-ClipboardText $script:oldClipboard } catch { } }
})

function Send-Text([string]$text) {
    if (-not $text) { return }
    if ([CmdOpsKeyboard]::Busy -or $restoreTimer.Enabled) { return }   # still sending the previous one
    if ($script:Mode -eq 'Type') { [CmdOpsKeyboard]::TypeAsync($text, $Delay); return }
    # Paste: keep the current clipboard text, paste the command, then put the old text back (text only)
    try {
        $script:oldClipboard = Get-ClipboardText
        Set-ClipboardText $text
    } catch { return }
    [CmdOpsKeyboard]::CtrlV()
    $restoreTimer.Start()
}

# ===== UI =====
[Windows.Forms.Application]::EnableVisualStyles()
$colorBack   = [Drawing.Color]::FromArgb(30, 30, 30)
$colorButton = [Drawing.Color]::FromArgb(55, 55, 55)
$tooltip = New-Object Windows.Forms.ToolTip
$tooltip.ShowAlways = $true

function New-Button($text, $width, $tip, $onClick) {
    $b = New-Object CmdOpsButton
    $b.Text = $text; $b.UseMnemonic = $false; $b.TabStop = $false
    $b.Size = New-Object Drawing.Size($width, 28)
    $b.Margin = New-Object Windows.Forms.Padding(2)
    $b.FlatStyle = 'Flat'; $b.FlatAppearance.BorderSize = 0
    $b.BackColor = $colorButton; $b.ForeColor = [Drawing.Color]::White
    if ($tip) { $tooltip.SetToolTip($b, $tip) }
    $b.Add_Click($onClick)
    $b
}

function New-Panel($direction) {
    $p = New-Object Windows.Forms.FlowLayoutPanel
    $p.FlowDirection = $direction; $p.WrapContents = $false
    $p.AutoSize = $true; $p.AutoSizeMode = 'GrowAndShrink'
    $p.Margin = New-Object Windows.Forms.Padding(0)
    $p
}

$form = New-Object CmdOpsForm
$form.Text = 'CmdOps'
$form.FormBorderStyle = 'None'; $form.ShowInTaskbar = $false
$form.StartPosition = 'Manual'; $form.BackColor = $colorBack
$form.AutoSize = $true; $form.AutoSizeMode = 'GrowAndShrink'
$form.Padding = New-Object Windows.Forms.Padding(4)
$form.Font = New-Object Drawing.Font('Segoe UI', 9)

$root = New-Panel 'TopDown'
$header = New-Panel 'LeftToRight'
$body = New-Panel 'TopDown'
$form.Controls.Add($root)
$root.Controls.Add($header)
$root.Controls.Add($body)

# Header: drag handle + small buttons
$handle = New-Object Windows.Forms.Label
$handle.Text = '≡ CmdOps'; $handle.ForeColor = [Drawing.Color]::Gainsboro
$handle.AutoSize = $false; $handle.AutoEllipsis = $true; $handle.TextAlign = 'MiddleLeft'
$handle.Size = New-Object Drawing.Size(($Width - 196), 28)
$handle.Margin = New-Object Windows.Forms.Padding(2)
$handle.Cursor = [Windows.Forms.Cursors]::SizeAll
$tooltip.SetToolTip($handle, 'Drag to move')
$handle.Add_MouseDown({ $script:mouseStart = [Windows.Forms.Cursor]::Position; $script:formStart = $form.Location })
$handle.Add_MouseMove({
    if ($_.Button -eq 'Left') {
        $p = [Windows.Forms.Cursor]::Position
        $form.Location = New-Object Drawing.Point(($script:formStart.X + $p.X - $script:mouseStart.X), ($script:formStart.Y + $p.Y - $script:mouseStart.Y))
    }
})

function Update-ModeLabel { $modeButton.Text = $script:Mode }
$modeButton = New-Button '' 72 "Send mode (click to switch)`nType: types character by character, no clipboard needed`nPaste: puts it on the clipboard and presses Ctrl+V" {
    $script:Mode = if ($script:Mode -eq 'Type') { 'Paste' } else { 'Type' }
    Update-ModeLabel
}

$headerItems = @(
    $handle,
    $modeButton,
    (New-Button '✎' 26 'Edit commands (Notepad)' {
        if (-not (Test-Path $CommandFile) -and (Test-Path $ExampleFile)) { Copy-Item $ExampleFile $CommandFile }
        Start-Process notepad.exe -ArgumentList "`"$CommandFile`""
    }),
    (New-Button '↻' 26 'Reload (after saving your changes)' { $script:position = $form.Location; $script:reload = $true; $form.Close() }),
    (New-Button '–' 26 'Collapse / expand' { $body.Visible = -not $body.Visible }),
    (New-Button '✕' 26 'Close' { $form.Close() })
)
foreach ($item in $headerItems) { $header.Controls.Add($item) }

# Command buttons
foreach ($c in $list) {
    $b = New-Button $c.Name $Width $c.Command { Send-Text $this.Tag }
    $b.Tag = $c.Command
    $body.Controls.Add($b)
}
$clip = New-Button 'Type clipboard' $Width 'Types the text on your local clipboard into the active window' {
    try { $text = Get-ClipboardText } catch { return }
    Send-Text $text
}
$clip.BackColor = [Drawing.Color]::FromArgb(40, 70, 110)
$body.Controls.Add($clip)

# Long lists: keep the panel within the screen height and scroll the commands instead
$screen = if ($HasPosition) { [Windows.Forms.Screen]::FromPoint((New-Object Drawing.Point($X, $Y))) } else { [Windows.Forms.Screen]::PrimaryScreen }
$maxBodyHeight = $screen.WorkingArea.Height - $header.PreferredSize.Height - 40
$bodySize = $body.PreferredSize
if ($bodySize.Height -gt $maxBodyHeight) {
    $scrollBar = [Windows.Forms.SystemInformation]::VerticalScrollBarWidth
    foreach ($b in $body.Controls) { $b.Width -= $scrollBar }   # make room so the panel keeps its width
    $body.AutoSize = $false
    $body.AutoScroll = $true
    $body.Size = New-Object Drawing.Size($bodySize.Width, $maxBodyHeight)
}

# Semi-transparent when the mouse isn't over the panel. The header shows a status while typing or on errors.
$timer = New-Object Windows.Forms.Timer
$timer.Interval = 300
$timer.Add_Tick({
    $form.Opacity = if ($form.Bounds.Contains([Windows.Forms.Cursor]::Position)) { 1 } else { 0.6 }
    $text  = if ($script:status) { "⚠ $script:status" } elseif ([CmdOpsKeyboard]::Busy) { 'Typing…' } else { '≡ CmdOps' }
    $color = if ($script:status) { [Drawing.Color]::Orange } else { [Drawing.Color]::Gainsboro }
    if ($handle.Text -ne $text) { $handle.Text = $text; $handle.ForeColor = $color }
})
$timer.Start()

# Start in the bottom-right corner (or where it was before a reload)
$form.Add_Load({
    if (-not $HasPosition) {
        $area = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
        $script:X = $area.Right - $form.Width - 12
        $script:Y = $area.Bottom - $form.Height - 12
    }
    $form.Location = New-Object Drawing.Point($X, $Y)
})

Update-ModeLabel
[Windows.Forms.Application]::Run($form)
$mutex.ReleaseMutex()

if ($script:reload) {
    Start-Process powershell.exe -WindowStyle Hidden -ArgumentList "-NoProfile -STA -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$ScriptPath`" -X $($position.X) -Y $($position.Y)"
}
