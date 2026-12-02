<#
.SYNOPSIS
  Makes a narrated demo video of Publication Readiness and Publication Readiness (several projects)
  (MP4, 1920x1080), following tools\demo_video\Demo_Video_Standard.md.
  1. Copies the repository's PDT15 into the work folder (one whole copy, plus made-up variants
     PDT15-NT and PDT15-Draft for the several-projects part: no other team's project is shown),
     opens the plugins' windows in the test host (form and projects modes) and drives them with
     posted messages and tree-view messages. The mouse and the keyboard are never used. Story: the
     steps, Basic checks > Chapter/Verse and its what-to-do line, Go to, finished parallel passages
     that changed, a fix + Scan again (the last run), Export HTML and the report; then several
     projects: ticking them, the progress line, and the spreadsheet in Excel (closed, then step 2
     opened with +).
  2. Draws each frame: a headline, the window with orange boxes round the controls used and a
     pointer, and the narration as subtitles.
  3. Speaks the narration (Azure AI Speech, see azure_tts.ps1) and joins the steps with ffmpeg.
  The text is in narration.json (UTF-8). This file stays ASCII.

.EXAMPLE
  .\make_demo.ps1 -Lang en -NoVoice
#>
param(
    [string]$Lang = 'en',
    [string]$Work = '',
    # The project the demo copies are made from (the repository's PDT15).
    [string]$Source = 'C:\ClaudeCode Projects\TestProject\PDT15',
    # The plugins' test host (it opens the same windows as the plugins).
    [string]$Exe = '',
    # An Azure voice (a name ending in 'Neural', e.g. en-US-JennyNeural; key and region from
    # AZURE_SPEECH_KEY / AZURE_SPEECH_REGION, see azure_tts.ps1) or a Windows voice (System.Speech).
    [string]$Voice = '',
    [int]$Rate = -1,                 # Windows voices: -10..10
    [string]$AzureRate = '0%',       # Azure voices: e.g. '-5%'
    # ffmpeg.exe to use; by default a newer GPL build in C:\ffmpeg-*, else the one on PATH.
    [string]$FFmpeg = '',
    # Use the screenshots of the last capture in $Work (no window is driven): for a voiced build or
    # a narration change after a -NoVoice test.
    [switch]$Reuse,
    # Only capture the window (then build with -Reuse).
    [switch]$CaptureOnly,
    # Zoom into the boxed controls in steps without cues (written as ..._zoom.mp4).
    [switch]$Zoom,
    # No narration: each step stays up as long as its subtitle takes to read (for testing).
    [switch]$NoVoice,
    # Background music (looped, kept soft; lowered further while the voice speaks). '' = none.
    [string]$Music = 'C:\Users\Pleckrone\Dropbox\Camtasia work\Background Music Files\Aetheric - Coconut Kind of Love (freetouse.com).mp3',
    [double]$MusicVolume = 0.30,        # the music on its own, at the start (the standard)
    [double]$MusicUnderVoice = 0.025,    # from the narration on (the standard)
    [double]$CoverIntro = 3.5,          # seconds of music alone on the cover before the narration
    # The cover's second line, under the plugin's name (narration.json, step "title").
    [string]$Series = 'Plugins by Phil',
    # Dissolve between steps, wipe between steps listing the same number of verses, and dip to
    # black round the slides (seconds; the standard, section 6).
    [double]$Dissolve = 1.0,
    [double]$Wipe = 2.0,
    [double]$Dip = 1.4,
    # How many steps each pass of the video join takes (fewer = less memory).
    [int]$JoinSteps = 6
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
if (-not $Exe) { $Exe = Join-Path (Split-Path $here) 'tests\TestHost\bin\Release\PublicationReadinessTestHost.exe' }
if (-not $Work) { $Work = Join-Path $env:TEMP "publicationreadiness_demo_$Lang" }
if (-not $Voice) { $Voice = @{ 'en' = 'en-US-JennyNeural'; 'es' = 'es-MX-JorgeNeural'; 'fr' = 'fr-FR-RemyMultilingualNeural' }[$Lang] }   # the standard's voices
$azure = $Voice -match 'Neural$'
$musicOn = $Music -and (Test-Path -LiteralPath $Music)
if ($Music -and -not $musicOn) { "music file not found, none used: $Music" }
$es = $Lang -like 'es*'; $isFr = $Lang -like 'fr*'
# The window's (and the slides') text in the video's language: English, Spanish, French
# (the windows' own words are in ReadinessPlugin\Strings.cs).
function T($en, $sp, $frText) { if ($es) { $sp } elseif ($isFr -and $null -ne $frText) { $frText } else { $en } }

$narr = Get-Content -LiteralPath (Join-Path $here 'narration.json') -Raw -Encoding UTF8 | ConvertFrom-Json
function Text($id) {
    $t = ($narr.steps | Where-Object { $_.id -eq $id } | Select-Object -First 1).$Lang
    if (-not $t) { throw "narration.json has no '$Lang' text for step $id" }
    $t
}
# Box cues in the narration (the standard, section 8). "{1}" before a phrase shows box 1 (the
# step's boxes, in order) from there on, "{0,2}" boxes 0 and 2, "{}" none; the pointer goes on the
# first box named. Before the first cue no box is shown. A text without cues shows all its boxes
# the whole time. Cues are left out of the subtitles and the voice.
$cueRx = '\{\s*(\d+(\s*,\s*\d+)*)?\s*\}'
function Clean($raw) { if ($raw) { [regex]::Replace($raw, $cueRx, '') } else { $raw } }
# The parts of a step: @{ Pos (in the clean text); Show (box numbers) }, or none without cues.
function Cues($raw) {
    $clean = ''; $marks = @(); $last = 0
    if (-not $raw) { return , @() }
    foreach ($m in [regex]::Matches($raw, $cueRx)) {
        $clean += $raw.Substring($last, $m.Index - $last)
        $show = @()
        if ($m.Groups[1].Success) { $show = @($m.Groups[1].Value -split '\s*,\s*' | ForEach-Object { [int]$_ }) }
        $marks += [pscustomobject]@{ Pos = $clean.Length; Show = $show }
        $last = $m.Index + $m.Length
    }
    if ($marks.Count -and $marks[0].Pos -gt 0) { $marks = @([pscustomobject]@{ Pos = 0; Show = @() }) + $marks }
    , $marks
}
# Subtitles of at most two lines (the user's rule, 2026-11-30): the clean text cut into pages, at
# sentence ends when possible, else at commas, else between words, each page measured with the
# subtitle font in the subtitle width. Returns @{ Pos (in the clean text); Text }.
$script:measure = $null
function LinesOf($text) {
    if (-not $script:measure) {
        $script:measureBmp = New-Object Drawing.Bitmap 10, 10
        $script:measure = [Drawing.Graphics]::FromImage($script:measureBmp)
        $script:measure.TextRenderingHint = 'AntiAliasGridFit'
        $script:subFont = New-Object Drawing.Font 'Segoe UI', 27
        $script:subLine = $script:measure.MeasureString('Xg', $script:subFont).Height
    }
    $sz = $script:measure.MeasureString($text, $script:subFont, [int](1920 - 140))
    [int][Math]::Ceiling($sz.Height / $script:subLine - 0.2)
}
function Pages($clean, [int]$maxLines = 2) {
    $pages = @()
    if (-not $clean) { return , $pages }
    # Pieces: sentences; a sentence too long for one page is cut at commas, then between words.
    $pieces = @()
    foreach ($m in [regex]::Matches($clean, '[^.!?]+(?:[.!?]+[\x22\x27\u201D\u2019)]*|$)\s*')) {
        if (-not $m.Value.Trim()) { continue }
        if ((LinesOf $m.Value.Trim()) -le $maxLines) { $pieces += [pscustomobject]@{ Pos = $m.Index; Text = $m.Value }; continue }
        $parts = [regex]::Matches($m.Value, '[^,;]+(?:[,;]\s*|$)')
        foreach ($p in $parts) {
            if (-not $p.Value) { continue }
            if ((LinesOf $p.Value.Trim()) -le $maxLines) { $pieces += [pscustomobject]@{ Pos = $m.Index + $p.Index; Text = $p.Value }; continue }
            foreach ($wm in [regex]::Matches($p.Value, '\S+\s*')) { $pieces += [pscustomobject]@{ Pos = $m.Index + $p.Index + $wm.Index; Text = $wm.Value } }
        }
    }
    # Pieces joined greedily while the page still fits.
    $cur = ''; $curPos = 0
    foreach ($pc in $pieces) {
        $try = $cur + $pc.Text
        if ($cur -and (LinesOf $try.Trim()) -gt $maxLines) {
            $pages += [pscustomobject]@{ Pos = $curPos; Text = $cur.Trim() }
            $cur = $pc.Text; $curPos = $pc.Pos
        }
        else { if (-not $cur) { $curPos = $pc.Pos }; $cur = $try }
    }
    if ($cur.Trim()) { $pages += [pscustomobject]@{ Pos = $curPos; Text = $cur.Trim() } }
    , $pages
}
# The parts of a step for its frames: each cue and each caption page starts a part. Show = the boxes
# shown ($null = all of them, for a text without cues); Caption = the page shown.
function Parts($raw) {
    $clean = Clean $raw
    $cues = Cues $raw
    $pages = Pages $clean
    $at = @(@($cues | ForEach-Object { $_.Pos }) + @($pages | ForEach-Object { $_.Pos }) + 0 | Sort-Object -Unique)
    $parts = @()
    foreach ($pos in $at) {
        $show = $null
        if ($cues.Count) { $show = @(); foreach ($c in $cues) { if ($c.Pos -le $pos) { $show = $c.Show } } }
        $cap = ''
        foreach ($pg in $pages) { if ($pg.Pos -le $pos) { $cap = $pg.Text } }
        $parts += [pscustomobject]@{ Pos = $pos; Show = $show; Caption = $cap }
    }
    , $parts
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms, System.Speech
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DmWin {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr c);
    /// <summary>Per-monitor aware, so window rectangles, DWM frames and screen copies all use
    /// physical pixels on monitors with different scales.</summary>
    public static void BeAware() { try { if (SetProcessDpiAwarenessContext((IntPtr)(-4))) return; } catch { } SetProcessDPIAware(); }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out Rect r, int size);
    /// <summary>The visible frame (without the invisible resize borders), in screen pixels.</summary>
    public static Rect Frame(IntPtr h) {
        Rect r;
        if (DwmGetWindowAttribute(h, 9, out r, Marshal.SizeOf(typeof(Rect))) != 0) GetWindowRect(h, out r);
        return r;
    }
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, int flags);
    /// <summary>Keeps a window above all others (no move, no size), so screen copies show it.</summary>
    public static void TopMost(IntPtr h) { SetWindowPos(h, (IntPtr)(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); }
    /// <summary>Moves a window (no size change, no activation).</summary>
    public static void MoveTo(IntPtr h, int x, int y) { SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010); }
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo {
        public int cb; public string lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInfo { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(string app, System.Text.StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, int flags, IntPtr env, string dir, ref StartupInfo si, out ProcessInfo pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    /// <summary>Starts a program whose first window is shown without being activated
    /// (SW_SHOWNOACTIVATE), so it does not take the keyboard from whatever the user is typing in.</summary>
    public static int StartNoActivate(string exe, string args) {
        var si = new StartupInfo(); si.cb = Marshal.SizeOf(typeof(StartupInfo));
        si.dwFlags = 1; si.wShowWindow = 4;
        ProcessInfo pi;
        if (!CreateProcess(exe, new System.Text.StringBuilder("\"" + exe + "\" " + args), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref si, out pi))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
        return pi.dwProcessId;
    }
}
'@
[DmWin]::BeAware()
$AE = [Windows.Automation.AutomationElement]
$Scope = [Windows.Automation.TreeScope]
$CT = [Windows.Automation.ControlType]
$root = $AE::RootElement



# ------------------------------------------------------------ the demo projects
$shots = Join-Path $Work 'shots'
$frames = Join-Path $Work 'frames'
$stepsFile = Join-Path $Work 'steps.xml'
if ($Reuse) {
    if (-not (Test-Path -LiteralPath $stepsFile)) { throw "-Reuse: no capture in $Work (run once without -Reuse)" }
    $script:steps = @(Import-Clixml -LiteralPath $stepsFile)
    if (Test-Path $frames) { Remove-Item -Recurse -Force $frames }
    New-Item -ItemType Directory -Force $frames | Out-Null
    Get-ChildItem -LiteralPath $Work -File | Where-Object { $_.Name -notin 'steps.xml' } | Remove-Item -Force
    "reusing the capture of $((Get-Item -LiteralPath $stepsFile).LastWriteTime): $(($script:steps | ForEach-Object { $_.Id }) -join ' ')"
}
else {
if (Test-Path $Work) { Remove-Item -Recurse -Force $Work }
New-Item -ItemType Directory -Force $shots, $frames | Out-Null
# The demo projects, all made from the repository's PDT15 (the video is public: no other team's
# project is shown). The window shows no path, so they stay in the work folder.
#   one\PDT15          the whole project, for the one-project window
#   multi\PDT15        the same
#   multi\PDT15-NT     the New Testament only, no parallel passages marked
#   multi\PDT15-Draft  GEN, MRK and JHN only; checks, spelling, renderings and passages never done
# Notes files (they hold people's names and comments) and local\ are left out.
$utf8 = New-Object Text.UTF8Encoding($false)
function CopyProject($to, [scriptblock]$keepBook) {
    New-Item -ItemType Directory -Force $to | Out-Null
    foreach ($f in Get-ChildItem -LiteralPath $Source -File) {
        if ($f.Name -like 'Notes_*' -or $f.Extension -eq '.bak' -or $f.Name -like 'ProjectUserAccess*') { continue }
        if ($f.Name -like '*PDT15.SFM') { if (& $keepBook $f.Name) { Copy-Item -LiteralPath $f.FullName -Destination $to } ; continue }
        if ($f.Extension -in '.xml', '.ldml', '.sty', '.vrs', '.txt', '.json') { Copy-Item -LiteralPath $f.FullName -Destination $to }
    }
}
$one = Join-Path $Work 'one'; $multi = Join-Path $Work 'multi'
$sty = Join-Path (Split-Path $Source) 'usfm.sty'
foreach ($d in $one, $multi) { New-Item -ItemType Directory -Force $d | Out-Null; if (Test-Path -LiteralPath $sty) { Copy-Item -LiteralPath $sty -Destination $d } }
$all = { param($n) $true }
CopyProject (Join-Path $one 'PDT15') $all
CopyProject (Join-Path $multi 'PDT15') $all
# Book files are named like 41MATPDT15.SFM (Settings.xml FileNameBookNameForm 41MAT): 41-67 = MAT-REV.
CopyProject (Join-Path $multi 'PDT15-NT') { param($n) $n -match '^(\d\d)' -and [int]$Matches[1] -ge 41 -and [int]$Matches[1] -le 67 }
Remove-Item -LiteralPath (Join-Path $multi 'PDT15-NT\ParallelPassageStatus.xml') -ErrorAction SilentlyContinue
CopyProject (Join-Path $multi 'PDT15-Draft') { param($n) $n -match '^(01GEN|42MRK|44JHN)' }
foreach ($f in 'CheckingStatus.xml', 'ErrorDenials.xml', 'SpellingStatus.xml', 'TermRenderings.xml', 'ParallelPassageStatus.xml', 'hyphenatedWords.txt', 'hyphenatedWords-Prioritized.txt', 'custom.sty') {
    Remove-Item -LiteralPath (Join-Path $multi "PDT15-Draft\$f") -ErrorAction SilentlyContinue
}

# ------------------------------------------------------------ driving the windows
Add-Type @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class MsWin {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, StringBuilder l);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    public static void PressButton(IntPtr h) { PostMessage(h, 0xF5, IntPtr.Zero, IntPtr.Zero); }
    public static void Close(IntPtr h) { PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); }
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out Rect r);
    public static void ClickFraction(IntPtr h, double fx, double fy) {
        Rect c; GetClientRect(h, out c);
        int x = (int)(fx * (c.R - c.L)), y = (int)(fy * (c.B - c.T));
        IntPtr lp = (IntPtr)((y << 16) | (x & 0xFFFF));
        PostMessage(h, 0x201, (IntPtr)1, lp);
        PostMessage(h, 0x202, IntPtr.Zero, lp);
    }
    public static string GetText(IntPtr h) {
        int n = (int)SendMessage(h, 0x0E, IntPtr.Zero, IntPtr.Zero);
        var sb = new StringBuilder(n + 1);
        SendMessage(h, 0x0D, (IntPtr)(n + 1), sb);
        return sb.ToString();
    }
    /// <summary>TVM_GETNEXTITEM: 0 root, 1 next sibling, 4 first child.</summary>
    public static IntPtr TreeNext(IntPtr tree, int code, IntPtr item) { return SendMessage(tree, 0x110A, (IntPtr)code, item); }
    /// <summary>TVM_SELECTITEM with TVGN_CARET (WinForms raises AfterSelect).</summary>
    public static void TreeSelect(IntPtr tree, IntPtr item) { SendMessage(tree, 0x110B, (IntPtr)9, item); }
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Pt p);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr a, IntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr p, IntPtr a, IntPtr size, uint type);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr p, IntPtr a, byte[] b, IntPtr n, out IntPtr done);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr p, IntPtr a, byte[] b, IntPtr n, out IntPtr done);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    struct Pt { public int X, Y; }
    /// <summary>A tree row on the screen (TVM_GETITEMRECT, whole row): x, y, width, height. The RECT
    /// must be in the tree's own process and starts with the item's handle.</summary>
    public static int[] TreeItemRect(IntPtr tree, IntPtr item, bool textOnly) {
        uint pid; GetWindowThreadProcessId(tree, out pid);
        IntPtr p = OpenProcess(0x0008 | 0x0010 | 0x0020, false, pid);
        if (p == IntPtr.Zero) throw new Exception("OpenProcess failed");
        IntPtr mem = VirtualAllocEx(p, IntPtr.Zero, (IntPtr)16, 0x3000, 0x04);
        try {
            byte[] b = new byte[16]; IntPtr done;
            BitConverter.GetBytes(item.ToInt64()).CopyTo(b, 0);
            WriteProcessMemory(p, mem, b, (IntPtr)16, out done);
            if (SendMessage(tree, 0x1104, (IntPtr)(textOnly ? 1 : 0), mem) == IntPtr.Zero) throw new Exception("TVM_GETITEMRECT failed");
            ReadProcessMemory(p, mem, b, (IntPtr)16, out done);
            Pt a = new Pt(); a.X = BitConverter.ToInt32(b, 0); a.Y = BitConverter.ToInt32(b, 4);
            Pt z = new Pt(); z.X = BitConverter.ToInt32(b, 8); z.Y = BitConverter.ToInt32(b, 12);
            ClientToScreen(tree, ref a); ClientToScreen(tree, ref z);
            return new[] { a.X, a.Y, z.X - a.X, z.Y - a.Y };
        } finally { VirtualFreeEx(p, mem, IntPtr.Zero, 0x8000); CloseHandle(p); }
    }
}
'@
$script:proc = $null
$script:win = $null
$script:excel = $null
trap {
    if ($script:proc -and -not $script:proc.HasExited) { $script:proc.Kill(); $script:proc.WaitForExit(5000) | Out-Null }
    if ($script:excel) { try { $script:excel.DisplayAlerts = $false; $script:excel.Quit() } catch { } }
    throw $_
}
function Hwnd($el) { [IntPtr]$el.Current.NativeWindowHandle }
function All { @($script:win.FindAll($Scope::Descendants, [Windows.Automation.Condition]::TrueCondition)) }
function ByClass($pattern) { $el = All | Where-Object { $_.Current.ClassName -match $pattern } | Select-Object -First 1; if (-not $el) { throw "no control of class $pattern" }; $el }
# Text of a WinForms label/box (UI Automation gives labels' text as Name; WM_GETTEXT for the rest).
function TextOf($el) { [MsWin]::GetText((Hwnd $el)) }
# A button: WinForms buttons reach UI Automation as panes with a window handle.
function Btn($pattern) {
    $el = All | Where-Object { $_.Current.ClassName -match 'BUTTON' -and $_.Current.NativeWindowHandle -ne 0 -and (TextOf $_) -match $pattern } | Select-Object -First 1
    if (-not $el) { throw "no button matching $pattern" }; $el
}
function Label($pattern) {
    $el = All | Where-Object { $_.Current.ClassName -match 'STATIC' -and $_.Current.NativeWindowHandle -ne 0 -and (TextOf $_) -match $pattern } | Select-Object -First 1
    $el
}
function Press($el) { [MsWin]::PressButton((Hwnd $el)); Start-Sleep -Milliseconds 900 }
# A UI Automation-like element for a screen rectangle (for Box).
function RectEl($r) { [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = (New-Object Windows.Rect $r[0], $r[1], $r[2], $r[3]) } } }
function Launch($arguments, $titlePattern, $env) {
    $psi = New-Object Diagnostics.ProcessStartInfo $Exe
    $psi.Arguments = $arguments
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    foreach ($k in $env.Keys) { $psi.EnvironmentVariables[$k] = $env[$k] }
    $script:win = $null
    $script:proc = [Diagnostics.Process]::Start($psi)
    for ($i = 0; $i -lt 120 -and -not $script:win; $i++) {
        Start-Sleep -Milliseconds 500; $script:proc.Refresh()
        if ($script:proc.MainWindowHandle -ne 0 -and $script:proc.MainWindowTitle -match $titlePattern) { $script:win = $AE::FromHandle($script:proc.MainWindowHandle) }
    }
    if (-not $script:win) { throw 'window did not appear' }
    $h = Hwnd $script:win
    # On a screen without the mouse cursor (hover effects would show in the pictures), fully on it.
    $cursor = [Windows.Forms.Cursor]::Position
    $screen = [Windows.Forms.Screen]::AllScreens | Where-Object { -not $_.Bounds.Contains($cursor) } | Select-Object -First 1
    if ($screen) { [DmWin]::MoveTo($h, $screen.WorkingArea.X + 20, $screen.WorkingArea.Y + 20) }
    else { 'only one screen: park the mouse cursor away from the window' | Out-Host }
    [DmWin]::TopMost($h)
}
function CloseWindow {
    [MsWin]::Close((Hwnd $script:win))
    if (-not $script:proc.WaitForExit(15000)) { $script:proc.Kill() }
    $script:proc = $null; $script:win = $null
}
# The one-project window: its status line ("Done in ..."), tree, advice box and places grid.
function StatusEl { Label '^(Done in |Working out|Reading )' }
function WaitDone {
    for ($i = 0; $i -lt 240; $i++) { Start-Sleep -Milliseconds 500; $s = StatusEl; if ($s -and (TextOf $s) -match '^Done in ') { Start-Sleep -Milliseconds 900; return } }
    throw 'the scan did not finish'
}
function TreeEl { ByClass 'SysTreeView32' }
function AdviceEl { @(All | Where-Object { $_.Current.ClassName -match 'EDIT' -and $_.Current.NativeWindowHandle -ne 0 } | Sort-Object { $_.Current.BoundingRectangle.Y })[0] }
function GridEl { All | Where-Object { $_.Current.ControlType -eq $CT::Table } | Select-Object -First 1 }
# A finding: section $s (0 = settings ... 10 = notes), its $r-th line. Selected, and its row's box.
function Finding($s, $r) {
    $tree = Hwnd (TreeEl)
    $sec = [MsWin]::TreeNext($tree, 0, [IntPtr]::Zero)
    for ($i = 0; $i -lt $s; $i++) { $sec = [MsWin]::TreeNext($tree, 1, $sec) }
    $item = [MsWin]::TreeNext($tree, 4, $sec)
    for ($i = 0; $i -lt $r; $i++) { $item = [MsWin]::TreeNext($tree, 1, $item) }
    if ($item -eq [IntPtr]::Zero) { throw "no line $r in section $s" }
    [MsWin]::TreeSelect($tree, $item)
    # Scrolled into view (re-selecting the selected line after Scan again does not scroll).
    [MsWin]::SendMessage($tree, 0x1114, [IntPtr]::Zero, $item) | Out-Null   # TVM_ENSUREVISIBLE
    Start-Sleep -Milliseconds 900
    $item
}
function RowEl($item) { RectEl ([MsWin]::TreeItemRect((Hwnd (TreeEl)), $item, $true)) }
function GridCells($row) {
    @(All | Where-Object { $_.Current.Name -match ('^(Reference|What) Row ' + $row + '$') })
}

# ------------------------------------------------------------ capturing a step
$script:steps = @()
function Capture([IntPtr]$h) {
    $f = [DmWin]::Frame($h)
    $bmp = New-Object Drawing.Bitmap ($f.R - $f.L), ($f.B - $f.T)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($f.L, $f.T, 0, 0, $bmp.Size)
    $g.Dispose()
    @{ Bmp = $bmp; Rect = $f }
}
function Box($els, $f) {
    $x1 = 1e9; $y1 = 1e9; $x2 = -1e9; $y2 = -1e9
    foreach ($e in $els) {
        if (-not $e) { continue }
        $b = $e.Current.BoundingRectangle
        if ($b.IsEmpty) { continue }
        $x1 = [Math]::Min($x1, $b.X); $y1 = [Math]::Min($y1, $b.Y)
        $x2 = [Math]::Max($x2, $b.X + $b.Width); $y2 = [Math]::Max($y2, $b.Y + $b.Height)
    }
    if ($x2 -lt $x1) { return $null }
    , @([int]($x1 - $f.L), [int]($y1 - $f.T), [int]($x2 - $x1), [int]($y2 - $y1))
}
# $groups: a list of element lists, one orange box each. $pointer: index of the box to point at, or -1.
function Step($id, $groups, $pointer = -1) {
    Start-Sleep -Milliseconds 400
    $main = Capture (Hwnd $script:win)
    $boxes = @()
    foreach ($grp in $groups) {
        $b = Box @($grp) $main.Rect
        if (-not $b) { throw "step $id : a box has no element on screen" }
        $boxes += , $b
    }
    $file = Join-Path $shots "$id.png"
    $main.Bmp.Save($file, [Drawing.Imaging.ImageFormat]::Png)
    $main.Bmp.Dispose()
    $script:steps += [pscustomobject]@{ Id = $id; Shot = $file; Boxes = $boxes; Pointer = [int]$pointer; Dialog = $null; Rows = -1; PointAt = $null }
    "captured $id"
}

# ------------------------------------------------------------ part 1: one project
$gotoLog = Join-Path $Work 'goto.log'
$pdt = Join-Path $one 'PDT15'
Launch "form `"$pdt`" $Lang" '^Publication Readiness - PDT15$' @{ PR_GOTOLOG = $gotoLog }
WaitDone
"window: $(TextOf (StatusEl))"

# 1. The steps (the tree) and the status line.
Step 's01_open' @(@(TreeEl), @(StatusEl)) -1

# 2. Basic checks > Chapter/Verse: the what-to-do line, the books.
$cv = Finding 1 0
$advice = TextOf (AdviceEl)
"advice: $(($advice -split "`r?`n")[0])"
if ($advice -notmatch '^5 book\(s\) have changed since the check was last run\..*2 book\(s\) still have errors') { throw "the Chapter/Verse advice is not as the narration says: $(($advice -split "`r?`n")[0])" }
Step 's02_checks' @(@(RowEl $cv), @(AdviceEl), @(GridEl)) -1

# 3. A place selected (row 0, GEN), and Go to.
$c0 = @(GridCells 0)
if (-not $c0.Count) { throw 'no grid row 0' }
$cell = $c0[0].Current.BoundingRectangle
$gr = (GridEl).Current.BoundingRectangle
[MsWin]::ClickFraction((Hwnd (GridEl)), (($cell.X + $cell.Width / 2) - $gr.X) / $gr.Width, (($cell.Y + $cell.Height / 2) - $gr.Y) / $gr.Height)
Start-Sleep -Milliseconds 700
$goto = Btn '^Go to$'
Step 's03_goto' @(@(GridCells 0), @($goto)) 1
Press $goto
if (-not (Test-Path -LiteralPath $gotoLog) -or (Get-Content -LiteralPath $gotoLog | Select-Object -First 1) -notmatch '^GEN ') { throw 'Go to did not go to GEN' }

# 4. Parallel passages: finished passages that changed since.
$pp = Finding 6 1
$advice = TextOf (AdviceEl)
if ($advice -notmatch 'Parallel passages and mark them finished') { throw "the parallel passages advice: $(($advice -split "`r?`n")[0])" }
$before = if ($advice -match '(\d+) passage\(s\) marked finished have changed') { [int]$Matches[1] } else { throw 'no count of changed passages' }
Step 's04_parallel' @(@(RowEl $pp), @(AdviceEl), @(GridEl)) -1

# 5. A fix (DEU 8:3 written as it was when the passage was marked finished: "solo" back to "s<o-acute>lo"),
#    then Scan again: the line shows the last run.
$deu = (Get-ChildItem -LiteralPath $pdt -Filter '05DEU*PDT15.SFM')[0].FullName
$t = [IO.File]::ReadAllText($deu, $utf8)
$was = 'el ser humano no solo vive de pan'
if (-not $t.Contains($was)) { throw 'DEU 8:3 is not as expected' }
[IO.File]::WriteAllText($deu, $t.Replace($was, "el ser humano no s$([char]0xF3)lo vive de pan"), $utf8)
Start-Sleep -Seconds 1   # the history file names have a resolution of one second
$again = Btn '^Scan again$'
Press $again
WaitDone
$pp = Finding 6 1
$advice = TextOf (AdviceEl)
if ($advice -notmatch "(?s)\b$($before - 1) passage\(s\) marked finished have changed.*last run: $before, -1") { throw "after Scan again: $(($advice -split "`r?`n")[0..2] -join ' | ')" }
Step 's05_again' @(@(RowEl $pp), @(AdviceEl), @(Btn '^Scan again$')) 2

# 6. Export HTML (not pressed: Windows' Save As dialog would show the user's folders).
Step 's06_export' @(, @(Btn '^Export HTML')) 0
CloseWindow

# 7. The report the scan wrote, rendered by headless Edge (the user's browser shows their tabs).
$report = Join-Path $pdt 'local\PublicationReadiness\ReadinessReport.html'
if (-not (Test-Path -LiteralPath $report)) { throw "no $report" }
$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if ($edge) {
    $reportShot = Join-Path $shots 's07_report.png'
    $profile = Join-Path $Work 'edge_profile'
    # Started on its own (Edge writes harmless messages to stderr, which this script would stop on).
    $edgeArgs = @('--headless=new', '--disable-gpu', '--hide-scrollbars', '--no-first-run', "`"--user-data-dir=$profile`"", '--window-size=1500,1000', "`"--screenshot=$reportShot`"", ([Uri]$report).AbsoluteUri)
    Start-Process -FilePath $edge -ArgumentList $edgeArgs -Wait -WindowStyle Hidden -RedirectStandardError (Join-Path $Work 'edge_err.txt') -RedirectStandardOutput (Join-Path $Work 'edge_out.txt')
    for ($i = 0; $i -lt 30 -and -not (Test-Path -LiteralPath $reportShot); $i++) { Start-Sleep -Milliseconds 500 }
    if (Test-Path -LiteralPath $reportShot) {
        $script:steps += [pscustomobject]@{ Id = 's07_report'; Shot = $reportShot; Boxes = @(); Pointer = -1; Dialog = $null; Rows = -1; PointAt = $null }
        'captured s07_report'
    }
    else { 'Edge wrote no picture: step s07_report left out' }
}
else { 'no Edge: step s07_report left out' }

# ------------------------------------------------------------ part 2: several projects
$sheetFile = Join-Path $Work 'PublicationReadiness_demo.xlsx'
Launch "projects `"$multi`" $Lang" '^Publication Readiness - several projects$' @{ PR_SAVEAS = $sheetFile; PR_PROJECTS_SETTINGS = (Join-Path $Work 'projects.txt') }
Start-Sleep -Milliseconds 800
$list = ByClass 'LISTBOX'
Press (Btn '^All$')
$make = Btn '^Make spreadsheet'
Step 'm01_projects' @(@($list), @((Btn '^All$'), (Btn '^None$')), @($make)) 2

Press $make
$shot = $false
for ($i = 0; $i -lt 600; $i++) {
    Start-Sleep -Milliseconds 500
    $p = Label '^Project \d+ of \d+: '
    if (-not $shot -and $p -and (TextOf $p) -match ' - Reading [0-9A-Z]{3} \(') { Step 'm02_running' @(@($p), @(Btn '^Cancel$')) -1; $shot = $true }
    if (Label '^Done: ') { break }
}
if (-not $shot) { throw 'the progress line was not caught' }
if (-not (Label '^Done: 3 project')) { throw 'the spreadsheet run did not finish with 3 projects' }
CloseWindow
if (-not (Test-Path -LiteralPath $sheetFile)) { throw "no $sheetFile" }

# 3. The spreadsheet in Excel: only the grid area of Excel's window is captured (with the column
#    letters and the outline's 1/2 and +/- buttons; not the ribbon or the title bar, which shows the
#    user's account). Excel is moved to a screen without the mouse cursor, maximized and kept on top.
function ExcelStep($id, $expand) {
    $x = $script:excel
    $ws = $x.ActiveWorkbook.Worksheets.Item(1)
    $last = $ws.UsedRange.Rows.Count; $cols = $ws.UsedRange.Columns.Count
    $sec = 0
    for ($r = 4; $r -le $last; $r++) { if ($ws.Cells.Item($r, 1).Text -match '^2\. ') { $sec = $r; break } }
    if (-not $sec) { throw 'no row of step 2 in the spreadsheet' }
    if ($expand) { $ws.Rows.Item($sec).ShowDetail = $true }
    Start-Sleep -Milliseconds 1500
    # Excel's UI Automation: with frozen panes the sheet is four panes (DataGrid "... Pane"); their
    # cells are named like '"B" 4' and carry real screen rectangles. The panes include the row
    # numbers and, left of them, the outline bar with the +/- buttons.
    $xwin = $AE::FromHandle([IntPtr]$x.Hwnd)
    $c = New-Object Windows.Automation.PropertyCondition ($AE::ControlTypeProperty, $CT::DataGrid)
    $panes = @($xwin.FindAll($Scope::Descendants, $c) | Where-Object { $_.Current.Name -match 'Pane$' })
    if ($panes.Count -lt 1) { throw 'no sheet panes in Excel' }
    $cells = @{}; $selectAll = $null
    foreach ($p in $panes) {
        foreach ($e in $p.FindAll($Scope::Children, [Windows.Automation.Condition]::TrueCondition)) {
            $n = $e.Current.Name
            if ($n -match '^"([A-Z]+)" (\d+)$') { $cells["$($Matches[1])$($Matches[2])"] = $e.Current.BoundingRectangle }
            elseif ($n -eq 'Select All') { $selectAll = $e.Current.BoundingRectangle }
        }
    }
    $paneL = ($panes | ForEach-Object { $_.Current.BoundingRectangle.X } | Measure-Object -Minimum).Minimum
    $paneT = ($panes | ForEach-Object { $_.Current.BoundingRectangle.Y } | Measure-Object -Minimum).Minimum
    $paneB = ($panes | ForEach-Object { $_.Current.BoundingRectangle.Bottom } | Measure-Object -Maximum).Maximum
    $lastCol = [string][char](64 + $cols)
    if (-not $cells.ContainsKey("${lastCol}2")) { throw "no cell ${lastCol}2 on screen (is Excel's window wide enough?)" }
    # The rows on screen: down to the last one shown whole.
    $endRow = 1
    for ($r = 1; $r -le $last; $r++) {
        if (-not $cells.ContainsKey("A$r")) { continue }
        if ($cells["A$r"].Bottom -gt $paneB) { break }
        $endRow = $r
    }
    $left = [int]$paneL; $topPx = [int]$paneT
    $rightPx = [int]($cells["${lastCol}2"].Right + 4)
    $bottomPx = [int]($cells["A$endRow"].Bottom + 2)
    $bmp = New-Object Drawing.Bitmap ($rightPx - $left), ($bottomPx - $topPx)
    $g = [Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($left, $topPx, 0, 0, $bmp.Size); $g.Dispose()
    $file = Join-Path $shots "$id.png"
    $bmp.Save($file, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    # A cell range's box in the picture's pixels.
    $cellBox = {
        param($a, $z)
        $ra = $cells[$a]; $rz = $cells[$z]
        if (-not $ra -or -not $rz) { throw "cell $a or $z is not on screen" }
        , @([int]($ra.X - $left), [int]($ra.Y - $topPx), [int]($rz.Right - $ra.X), [int]($rz.Bottom - $ra.Y))
    }
    # The +/- button of step 2: the outline bar, left of the row numbers, on that row.
    $rowNumLeft = if ($selectAll) { $selectAll.X } else { $cells["A$sec"].X - 30 }
    $ra = $cells["A$sec"]
    $plus = @(0, [int]($ra.Y - $topPx), [int]($rowNumLeft - $left), [int]$ra.Height)
    if ($expand) {
        $detailEnd = $sec
        while ($detailEnd + 1 -le $endRow -and $ws.Rows.Item($detailEnd + 1).OutlineLevel -eq 2) { $detailEnd++ }
        $boxes = @($plus, (& $cellBox "A$($sec + 1)" "$lastCol$detailEnd"))
        $pointer = 0
    }
    else {
        $boxes = @((& $cellBox 'B2' "${lastCol}2"), (& $cellBox 'A4' "$lastCol$endRow"), $plus)
        $pointer = 2
    }
    $script:steps += [pscustomobject]@{ Id = $id; Shot = $file; Boxes = $boxes; Pointer = $pointer; Dialog = $null; Rows = -1; PointAt = $null }
    "captured $id (rows 1-$endRow)"
}
$script:excel = New-Object -ComObject Excel.Application
$script:excel.DisplayAlerts = $false
$wb = $script:excel.Workbooks.Open($sheetFile, 0, $true)
$script:excel.Visible = $true
$xh = [IntPtr]$script:excel.Hwnd
$cursor = [Windows.Forms.Cursor]::Position
$screen = [Windows.Forms.Screen]::AllScreens | Where-Object { -not $_.Bounds.Contains($cursor) } | Select-Object -First 1
$script:excel.WindowState = -4143   # normal, so it can be moved
if ($screen) { [DmWin]::MoveTo($xh, $screen.WorkingArea.X + 10, $screen.WorkingArea.Y + 10) }
$script:excel.WindowState = -4137   # maximized (on that screen)
$script:excel.ActiveWindow.Zoom = 100
$script:excel.ActiveWindow.ScrollRow = 4
$script:excel.ActiveWindow.ScrollColumn = 2
$wb.Worksheets.Item(1).Range('B4').Select() | Out-Null
[DmWin]::TopMost($xh)
Start-Sleep -Seconds 2
ExcelStep 'm03_sheet' $false
ExcelStep 'm04_detail' $true
$wb.Close($false)
$script:excel.Quit()
[void][Runtime.InteropServices.Marshal]::ReleaseComObject($script:excel)
$script:excel = $null
$script:steps | Export-Clixml -LiteralPath $stepsFile
}
if ($CaptureOnly) { "captured in ${Work}; build the video with -Reuse"; return }

# The Paratext Tools menu: the user's screenshot demo\tools_menu_<lang>.png (no item highlighted),
# with the item highlighted here the way Paratext does it (tools\demo_video\MenuShot.ps1: Paratext's
# RGB 197, 210, 229 multiplied over the menu). demo\tools_menu_<lang>.json gives, in the picture's
# pixels, "Tools": [x, y, w, h] (the heading) and "Items": { "<item text>": [x, y, w, h] } (the row
# of each item to highlight). Without them the menu steps are left out.
$menuShot = Join-Path $here "tools_menu_$Lang.png"
if (-not (Test-Path -LiteralPath $menuShot)) { $menuShot = Join-Path $here 'tools_menu_en.png' }
$menuJson = [IO.Path]::ChangeExtension($menuShot, '.json')
function MenuStep($id, $item) {
    if (-not (Test-Path -LiteralPath $menuShot) -or -not (Test-Path -LiteralPath $menuJson)) { "no $menuShot (or its .json): step $id left out" | Out-Host; return $null }
    $mj = Get-Content -LiteralPath $menuJson -Raw -Encoding UTF8 | ConvertFrom-Json
    $r = $mj.Items.$item
    if (-not $r) { "no row for '$item' in $menuJson : step $id left out" | Out-Host; return $null }
    $out = Join-Path $Work "$id.png"
    $bmp = New-Object Drawing.Bitmap $menuShot
    $copy = New-Object Drawing.Bitmap $bmp.Width, $bmp.Height, ([Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [Drawing.Graphics]::FromImage($copy); $g.DrawImage($bmp, 0, 0, $bmp.Width, $bmp.Height); $g.Dispose(); $bmp.Dispose()
    for ($y = [int]$r[1]; $y -lt [int]$r[1] + [int]$r[3]; $y++) {
        for ($x = [int]$r[0]; $x -lt [int]$r[0] + [int]$r[2]; $x++) {
            $c = $copy.GetPixel($x, $y)
            $copy.SetPixel($x, $y, [Drawing.Color]::FromArgb([int]($c.R * 197 / 255), [int]($c.G * 210 / 255), [int]($c.B * 229 / 255)))
        }
    }
    $copy.Save($out, [Drawing.Imaging.ImageFormat]::Png); $copy.Dispose()
    $t = $mj.Tools
    $bx = @(@([int]$t[0], [int]$t[1], [int]$t[2], [int]$t[3]), @([int]$r[0], [int]$r[1], [int]$r[2], [int]$r[3]))
    [pscustomobject]@{ Id = $id; Shot = $out; Boxes = $bx; Pointer = 1; Dialog = $null; Rows = -1; PointAt = $null }
}
$menu1 = MenuStep 's00_menu' 'Publication Readiness...'
$menu2 = MenuStep 'm00_menu' 'Publication Readiness (several projects)...'
$ordered = @()
if ($menu1) { $ordered += $menu1 }
foreach ($st in $script:steps) {
    if ($st.Id -eq 'm01_projects' -and $menu2) { $ordered += $menu2 }
    $ordered += $st
}
$script:steps = $ordered

# Getting and installing the tool: the shared install section (Install_Phils_tools.exe, both tools
# ticked: Installer\demo\make_demo.ps1 -Plugin PublicationReadiness -AlsoPlugin
# PublicationReadinessProjects), then the Tools menu again.
$demoTools = Join-Path (Split-Path (Split-Path $here)) 'tools\demo_video'
. (Join-Path $demoTools 'install\InstallSection.ps1')
$script:steps += Get-InstallSteps -Plugin 'PublicationReadiness' -Lang $Lang -Name (Text 'title').title
if ($menu1) { $script:steps += [pscustomobject]@{ Id = 'i5_ready'; Shot = $menu1.Shot; Boxes = $menu1.Boxes; Pointer = 1; Dialog = $null; Rows = -1; PointAt = $null } }

# ------------------------------------------------------------ frames
$W = 1920; $H = 1080; $top = 96; $bottomBand = 190
# The "Sky" design (the user's choice): deep blue cover, light-to-mid blue steps, gold accents.
function Hex($h) { [Drawing.ColorTranslator]::FromHtml($h) }
$navy = Hex '#1F3A5F'          # headline bar
$orange = [Drawing.Color]::FromArgb(255, 140, 0)   # boxes round the controls
$gold = Hex '#F2B544'          # accents
$band = Hex '#18222E'          # subtitle band
$bgTop = Hex '#EEF7FF'; $bgBottom = Hex '#94BEE4'          # steps: the gradient
$coverTop = Hex '#2C5A9A'; $coverBottom = Hex '#0B1830'    # cover and closing slide
function Gradient($g, $x, $y, $w, $h, $c1, $c2) {
    $br = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.RectangleF $x, ($y - 1), $w, ($h + 2)), $c1, $c2, 90.0
    $g.FillRectangle($br, [float]$x, [float]$y, [float]$w, [float]$h)
    $br.Dispose()
}
function RoundRect($x, $y, $w, $h, $r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc([float]$x, [float]$y, $d, $d, 180, 90); $p.AddArc([float]($x + $w - $d), [float]$y, $d, $d, 270, 90)
    $p.AddArc([float]($x + $w - $d), [float]($y + $h - $d), $d, $d, 0, 90); $p.AddArc([float]$x, [float]($y + $h - $d), $d, $d, 90, 90)
    $p.CloseFigure(); $p
}
function NewFrame { $f = New-Object Drawing.Bitmap $W, $H; $g = [Drawing.Graphics]::FromImage($f); $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.InterpolationMode = 'HighQualityBicubic'; @{ F = $f; G = $g } }
function Centered($g, $text, $font, $brush, $rect) {
    $sf = New-Object Drawing.StringFormat
    $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
    $g.DrawString($text, $font, $brush, $rect, $sf)
}
# A font of the given size, or smaller until the text fits on one line in $maxWidth pixels
# (long names, e.g. "Edicion de notas en lote", were cut off on the cover).
function FitFont($g, $text, $family, $size, $maxWidth) {
    $f = New-Object Drawing.Font $family, $size
    while ($size -gt 36 -and $g.MeasureString($text, $f).Width -gt $maxWidth) {
        $f.Dispose(); $size -= 2; $f = New-Object Drawing.Font $family, $size
    }
    $f
}
function Card($id, $file) {
    $t = Text $id
    $fr = NewFrame; $g = $fr.G
    Gradient $g 0 0 $W $H $coverTop $coverBottom
    $light = New-Object Drawing.SolidBrush $gold
    $grey = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(190, 205, 225))
    if ($id -eq 'title') {
        # The cover: a framed panel (gold border) with a tag on its top edge; the plugin's name
        # large and white, a gold rule, then the series smaller (the user's order).
        $px = 360; $py = 290; $pw = $W - 720; $ph = 470
        $panel = RoundRect $px $py $pw $ph 28
        $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(40, 255, 255, 255))), $panel)
        $g.DrawPath((New-Object Drawing.Pen $gold, 4), $panel)
        $tagFont = New-Object Drawing.Font 'Segoe UI Semibold', 20
        $tagText = T 'PARATEXT PLUGIN' 'COMPLEMENTO DE PARATEXT' 'MODULE PARATEXT'
        $tw = $g.MeasureString($tagText, $tagFont).Width + 44; $th = 48; $tx = ($W - $tw) / 2; $ty = $py - $th / 2
        $g.FillPath((New-Object Drawing.SolidBrush $gold), (RoundRect $tx $ty $tw $th 24))
        Centered $g $tagText $tagFont (New-Object Drawing.SolidBrush $coverBottom) (New-Object Drawing.RectangleF $tx, $ty, $tw, $th)
        Centered $g $t.title (FitFont $g $t.title 'Segoe UI Semibold' 80 ($pw - 60)) ([Drawing.Brushes]::White) (New-Object Drawing.RectangleF $px, ($py + 60), $pw, 170)
        $g.FillRectangle($light, [float]($W / 2 - 160), [float]($py + 250), 320, 5)
        Centered $g $Series (New-Object Drawing.Font 'Segoe UI', 50) $light (New-Object Drawing.RectangleF $px, ($py + 280), $pw, 120)
    }
    elseif ($id -like 'sec_*') {
        # A section slide (the user's "subtitle" slide): the cover's panel, its title large and
        # white, a gold rule, then the plugin's name smaller.
        $px = 360; $py = 290; $pw = $W - 720; $ph = 470
        $panel = RoundRect $px $py $pw $ph 28
        $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(40, 255, 255, 255))), $panel)
        $g.DrawPath((New-Object Drawing.Pen $gold, 4), $panel)
        Centered $g $t.title (FitFont $g $t.title 'Segoe UI Semibold' 80 ($pw - 60)) ([Drawing.Brushes]::White) (New-Object Drawing.RectangleF $px, ($py + 60), $pw, 170)
        $g.FillRectangle($light, [float]($W / 2 - 160), [float]($py + 250), 320, 5)
        # The plugin's name, smaller when it would not fit on one line (the French name was cut).
        $name = (Text 'title').title
        Centered $g $name (FitFont $g $name 'Segoe UI' 50 ($pw - 60)) $light (New-Object Drawing.RectangleF $px, ($py + 280), $pw, 120)
    }
    else {
        $f1 = New-Object Drawing.Font 'Segoe UI Semibold', 72
        $f2 = New-Object Drawing.Font 'Segoe UI', 34
        # Smaller when a long name would not fit on one line (the French name of this tool).
        $f1 = FitFont $g $t.title 'Segoe UI Semibold' 72 ($W - 200)
        Centered $g $t.title $f1 ([Drawing.Brushes]::White) (New-Object Drawing.RectangleF 80, 300, ($W - 160), 160)
        $g.FillRectangle($light, [float]($W / 2 - 160), 462, 320, 5)
        # The key points on one line, or each on its own line when they don't fit (a wrap fell in
        # the middle of a point in Spanish and French).
        $sub = $t.sub
        $subH = 120
        if ($g.MeasureString($sub, $f2).Width -gt ($W - 160)) { $sub = ($sub -split ('\s+' + [char]0xB7 + '\s+')) -join "`n"; $subH = 200 }
        Centered $g $sub $f2 $light (New-Object Drawing.RectangleF 80, 480, ($W - 160), $subH)
        # Credits, in small print.
        $credits = @(T 'Created with Claude AI' 'Creado con Claude AI' "Cr$([char]0xE9)$([char]0xE9) avec Claude AI")
        if (-not $NoVoice -and $azure) { $credits += T 'Narration: AI-generated voice (Microsoft Azure AI Speech)' "Narraci$([char]0xF3)n: voz generada por IA (Microsoft Azure AI Speech)" "Narration : voix g$([char]0xE9)n$([char]0xE9)r$([char]0xE9)e par IA (Microsoft Azure AI Speech)" }
        if ($musicOn) { $credits += T 'Music: Coconut Kind of Love by Aetheric (freetouse.com)' "M$([char]0xFA)sica: Coconut Kind of Love de Aetheric (freetouse.com)" 'Musique : Coconut Kind of Love par Aetheric (freetouse.com)' }
        $f3 = New-Object Drawing.Font 'Segoe UI', 22
        $y = $H - 70 - 42 * $credits.Count
        foreach ($c in $credits) { Centered $g $c $f3 $grey (New-Object Drawing.RectangleF 80, $y, ($W - 160), 42); $y += 42 }
    }
    $g.Dispose(); $fr.F.Save($file, [Drawing.Imaging.ImageFormat]::Png); $fr.F.Dispose()
}
function Pointer($g, $x, $y) {
    # A mouse arrow with its tip at (x, y).
    $s = 1.6
    $pts = @(@(0, 0), @(0, 25), @(6, 19), @(11, 30), @(15, 28), @(10, 18), @(18, 18)) | ForEach-Object { New-Object Drawing.PointF ($x + $_[0] * $s), ($y + $_[1] * $s) }
    $g.FillPolygon([Drawing.Brushes]::White, [Drawing.PointF[]]$pts)
    $pen = New-Object Drawing.Pen ([Drawing.Color]::Black), 2
    $g.DrawPolygon($pen, [Drawing.PointF[]]$pts)
}
# The window area of a frame: the band between the headline and the subtitles, less margins.
$areaX = 40; $areaY = $top + 22; $areaW = $W - 80; $areaH = $H - $top - $bottomBand - 44
# The view of the whole window: the shot widened (or heightened) to the area's shape.
function FullView($iw, $ih) {
    $ar = $areaW / $areaH
    if ($iw / $ih -lt $ar) { $w0 = $ih * $ar; , @((($iw - $w0) / 2), 0, $w0, $ih) }
    else { $h0 = $iw / $ar; , @(0, (($ih - $h0) / 2), $iw, $h0) }
}
# The close-up of a step: the boxes (and the dialog) with a margin, in the area's shape, at most
# twice the size of the full view; $null when that would hardly be closer than the full view.
function ZoomView($st, $iw, $ih) {
    $rects = @($st.Boxes)
    if ($st.Dialog) { $rects += , $st.Dialog }
    if ($rects.Count -eq 0) { return $null }
    $x1 = 1e9; $y1 = 1e9; $x2 = -1e9; $y2 = -1e9
    foreach ($r in $rects) {
        $x1 = [Math]::Min($x1, $r[0]); $y1 = [Math]::Min($y1, $r[1])
        $x2 = [Math]::Max($x2, $r[0] + $r[2]); $y2 = [Math]::Max($y2, $r[1] + $r[3])
    }
    $pad = 0.05 * $iw
    $x1 -= $pad; $y1 -= $pad; $x2 += $pad; $y2 += $pad
    $ar = $areaW / $areaH
    $w = $x2 - $x1; $h = $y2 - $y1
    if ($w / $h -lt $ar) { $w = $h * $ar } else { $h = $w / $ar }
    $full = FullView $iw $ih
    $maxZoom = 2.0
    if ($full[2] / $w -gt $maxZoom) { $w = $full[2] / $maxZoom; $h = $w / $ar }
    if ($full[2] / $w -lt 1.15) { return $null }
    $cx = ($x1 + $x2) / 2; $cy = ($y1 + $y2) / 2
    $x = $cx - $w / 2; $y = $cy - $h / 2
    if ($w -le $iw) { $x = [Math]::Max(0, [Math]::Min($x, $iw - $w)) } else { $x = ($iw - $w) / 2 }
    if ($h -le $ih) { $y = [Math]::Max(0, [Math]::Min($y, $ih - $h)) } else { $y = ($ih - $h) / 2 }
    , @($x, $y, $w, $h)
}
# Between two views, at s (0..1): the centre moves in a straight line, the size changes
# geometrically, so the zoom feels even.
function MixView($a, $b, $s) {
    $w = $a[2] * [Math]::Pow($b[2] / $a[2], $s); $h = $a[3] * [Math]::Pow($b[3] / $a[3], $s)
    $cx = ($a[0] + $a[2] / 2) * (1 - $s) + ($b[0] + $b[2] / 2) * $s
    $cy = ($a[1] + $a[3] / 2) * (1 - $s) + ($b[1] + $b[3] / 2) * $s
    , @(($cx - $w / 2), ($cy - $h / 2), $w, $h)
}
# $part: one part of a step with cues (its Show = the boxes shown); $null = all boxes.
function StepFrame($st, $num, $total, $file, $view = $null, $part = $null) {
    $t = Text $st.Id
    $fr = NewFrame; $g = $fr.G
    Gradient $g 0 $top $W ($H - $top - $bottomBand) $bgTop $bgBottom
    # headline, with a gold line under it
    $g.FillRectangle((New-Object Drawing.SolidBrush $navy), 0, 0, $W, $top)
    $g.FillRectangle((New-Object Drawing.SolidBrush $gold), 0, ($top - 5), $W, 5)
    $fh = New-Object Drawing.Font 'Segoe UI Semibold', 30
    $g.DrawString($t.title, $fh, [Drawing.Brushes]::White, 40, 22)
    $fn = New-Object Drawing.Font 'Segoe UI', 20
    $sf = New-Object Drawing.StringFormat; $sf.Alignment = 'Far'
    $g.DrawString("$num / $total", $fn, (New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(190, 205, 225))), (New-Object Drawing.RectangleF 0, 34, ($W - 40), 40), $sf)
    # the window: the view (a rectangle of the shot) fills the area; float coordinates, so a
    # zoom moves smoothly. Whatever falls outside the band between headline and subtitles is cut.
    $img = [Drawing.Image]::FromFile($st.Shot)
    if (-not $view) { $view = FullView $img.Width $img.Height }
    $sc = [Math]::Min($areaW / $view[2], $areaH / $view[3])
    $ox = $areaX + ($areaW - $view[2] * $sc) / 2 - $view[0] * $sc
    $oy = $areaY + ($areaH - $view[3] * $sc) / 2 - $view[1] * $sc
    $iw = $img.Width * $sc; $ih = $img.Height * $sc
    $g.SetClip((New-Object Drawing.RectangleF 0, $top, $W, ($H - $top - $bottomBand)))
    # a soft shadow (spread, faint layers) and a white frame, so the grey window floats on the page
    for ($k = 12; $k -ge 2; $k -= 2) {
        $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(12, 10, 30, 60))), (RoundRect ($ox - $k + 6) ($oy - $k + 10) ($iw + 2 * $k) ($ih + 2 * $k) (10 + $k)))
    }
    $g.FillPath([Drawing.Brushes]::White, (RoundRect ($ox - 6) ($oy - 6) ($iw + 12) ($ih + 12) 10))
    $g.DrawImage($img, [float]$ox, [float]$oy, [float]$iw, [float]$ih)
    $pen = New-Object Drawing.Pen $orange, 5
    if ($st.Dialog) {
        $d = $st.Dialog
        $g.DrawRectangle((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(31, 58, 95)), 4), [float]($ox + $d[0] * $sc - 4), [float]($oy + $d[1] * $sc - 4), [float]($d[2] * $sc + 8), [float]($d[3] * $sc + 8))
    }
    $allBoxes = (-not $part) -or ($null -eq $part.Show)
    $i = 0; $pointAtShown = $allBoxes
    foreach ($b in $st.Boxes) {
        $shown = $allBoxes -or ($part.Show -contains $i)
        if ($shown) {
            $bx = $ox + $b[0] * $sc - 6; $by = $oy + $b[1] * $sc - 6; $bwid = $b[2] * $sc + 12; $bhei = $b[3] * $sc + 12
            $g.DrawRectangle($pen, [float]$bx, [float]$by, [float]$bwid, [float]$bhei)
            # With cues, the pointer (if the step has one) is on the first box named.
            $pointHere = if (-not $allBoxes) { $st.Pointer -ge 0 -and $part.Show[0] -eq $i } else { $i -eq $st.Pointer }
            if ($pointHere) { Pointer $g ($bx + $bwid * 0.6) ($by + $bhei * 0.6) }
            if ($st.PointAt) {
                $pa = $st.PointAt; $cx = $pa[0] + $pa[2] / 2; $cy = $pa[1] + $pa[3] / 2
                if ($cx -ge $b[0] -and $cx -le $b[0] + $b[2] -and $cy -ge $b[1] -and $cy -le $b[1] + $b[3]) { $pointAtShown = $true }
            }
        }
        $i++
    }
    if ($st.PointAt -and $pointAtShown) {
        $pa = $st.PointAt
        # at the right end of the item, so its text stays readable
        Pointer $g ($ox + ($pa[0] + $pa[2] * 0.88) * $sc) ($oy + ($pa[1] + $pa[3] * 0.5) * $sc)
    }
    $g.ResetClip()
    $iwShot = $img.Width; $ihShot = $img.Height
    $img.Dispose()
    # subtitles
    $g.FillRectangle((New-Object Drawing.SolidBrush $band), 0, ($H - $bottomBand), $W, $bottomBand)
    $fs = New-Object Drawing.Font 'Segoe UI', 27
    $caption = if ($part -and $part.Caption) { $part.Caption } else { (Pages (Clean $t.text))[0].Text }
    Centered $g $caption $fs ([Drawing.Brushes]::White) (New-Object Drawing.RectangleF 70, ($H - $bottomBand + 8), ($W - 140), ($bottomBand - 16))
    $g.Dispose(); $fr.F.Save($file, [Drawing.Imaging.ImageFormat]::Png); $fr.F.Dispose()
}

$order = @('title')
foreach ($st in $script:steps) {
    if ($st.Id -eq 'd1_folder') { $order += 'sec_install' }
    $order += $st.Id
}
$order += 'end'
# Slides (cover, section slides, closing slide) have no step number.
function IsCard($id) { $id -eq 'title' -or $id -eq 'end' -or $id -like 'sec_*' }
$stepIds = @($order | Where-Object { -not (IsCard $_) })
# Zoom timing: it starts when the dissolve into the step is over, and takes $zoomTime seconds.
$zoomStart = 1.3; $zoomTime = 1.6; $zoomFrames = [int]($zoomTime * 30)
$zooms = @{}; $partFrames = @{}
$n = 0
foreach ($id in $order) {
    $file = Join-Path $frames ('{0:D2}_{1}.png' -f $n, $id)
    if (IsCard $id) { Card $id $file }
    else {
        $st = $script:steps | Where-Object { $_.Id -eq $id }
        $num = [array]::IndexOf($stepIds, $id) + 1
        StepFrame $st $num $stepIds.Count $file
        $cues = Parts (Text $id).text
        if ($cues.Count -gt 1 -or ($cues.Count -eq 1 -and $null -ne $cues[0].Show)) {
            $pf = @()
            for ($k = 0; $k -lt $cues.Count; $k++) {
                $cfile = Join-Path $frames ('{0:D2}_{1}_c{2}.png' -f $n, $id, $k)
                StepFrame $st $num $stepIds.Count $cfile $null $cues[$k]
                $pf += $cfile
            }
            $partFrames[$n] = $pf
            "parts $id : $(($cues | ForEach-Object { if ($null -eq $_.Show) { '{all}' } else { '{' + ($_.Show -join ',') + '}' } }) -join ' ')"
        }
        elseif ($Zoom) {
            $img = [Drawing.Image]::FromFile($st.Shot); $iw0 = $img.Width; $ih0 = $img.Height; $img.Dispose()
            $v1 = ZoomView $st $iw0 $ih0
            if ($v1) {
                $v0 = FullView $iw0 $ih0
                $zf = @()
                for ($k = 1; $k -le $zoomFrames; $k++) {
                    $pp = $k / $zoomFrames
                    $ss = $pp * $pp * (3 - 2 * $pp)     # ease in and out
                    $zfile = Join-Path $frames ('{0:D2}_z{1:D3}.png' -f $n, $k)
                    StepFrame $st $num $stepIds.Count $zfile (MixView $v0 $v1 $ss)
                    $zf += $zfile
                }
                $zooms[$n] = $zf
                "zoom $id"
            }
        }
    }
    $n++
}

# ------------------------------------------------------------ speech and video
# Spoken text is kept between runs ($Work is emptied each time), so a rebuild asks Azure only for
# what changed (the free tier allows few requests a minute).
$ttsCache = Join-Path $env:TEMP 'bulknotes_demo_tts'
New-Item -ItemType Directory -Force $ttsCache | Out-Null
function Say($text, $wav) {
    if (-not $azure) { $tts.SetOutputToWaveFile($wav); $tts.Speak($text); $tts.SetOutputToNull(); return }
    $keyText = "$Voice|$AzureRate|$text|" + ($script:SayAs | ConvertTo-Json -Compress -Depth 4)
    $sha = [Security.Cryptography.SHA1]::Create()
    $hash = ($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($keyText)) | ForEach-Object { $_.ToString('x2') }) -join ''
    $cached = Join-Path $ttsCache "$hash.wav"
    if (-not (Test-Path -LiteralPath $cached)) { Speak-Azure -Text $text -Voice $Voice -OutFile $cached -Rate $AzureRate }
    Copy-Item -LiteralPath $cached $wav -Force
}
# Seconds from the start of a WAV (16-bit PCM, data at byte 44) to the end of the speech in it.
function SpeechEnd($wav) {
    $bytes = [IO.File]::ReadAllBytes($wav)
    $byteRate = [BitConverter]::ToInt32($bytes, 28)
    $i = $bytes.Length - 2
    while ($i -ge 44 -and [Math]::Abs([int][BitConverter]::ToInt16($bytes, $i)) -lt 700) { $i -= 2 }
    [Math]::Max(0.0, ($i - 44) / $byteRate)
}
if (-not $NoVoice) {
    if ($azure) { . (Join-Path $here 'azure_tts.ps1') }
    else {
        $tts = New-Object System.Speech.Synthesis.SpeechSynthesizer
        $tts.SelectVoice($Voice)
        $tts.Rate = $Rate
    }
    "voice: $Voice"
}
else { 'voice: none' }
$ffmpeg = $FFmpeg
if (-not $ffmpeg) {
    $ffmpeg = Get-ChildItem 'C:\ffmpeg-*' -Directory -ErrorAction SilentlyContinue |
        ForEach-Object { Get-ChildItem $_.FullName -Recurse -Filter ffmpeg.exe -ErrorAction SilentlyContinue } |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $ffmpeg) { $ffmpeg = (Get-Command ffmpeg).Source }
"ffmpeg: $ffmpeg"
if (-not ((& $ffmpeg -hide_banner -filters 2>&1 | Out-String) -match '\bxfade\b')) {
    throw "This ffmpeg has no xfade filter (it needs ffmpeg 4.3 or later): $ffmpeg"
}
$inv = [Globalization.CultureInfo]::InvariantCulture
function Num($x) { ([double]$x).ToString('0.###', $inv) }

# The joins: a dip to black after the cover and before the closing slide, dissolves elsewhere.
$count = $order.Count
$joinType = @{}; $joinLen = @{}
for ($k = 1; $k -lt $count; $k++) {
    if ((IsCard $order[$k - 1]) -or (IsCard $order[$k])) { $joinType[$k] = 'fadeblack'; $joinLen[$k] = $Dip }
    else {
        $ra = ($script:steps | Where-Object { $_.Id -eq $order[$k - 1] }).Rows
        $rb = ($script:steps | Where-Object { $_.Id -eq $order[$k] }).Rows
        if ($ra -ge 0 -and $ra -eq $rb) { $joinType[$k] = 'wipeleft'; $joinLen[$k] = $Wipe }
        else { $joinType[$k] = 'fade'; $joinLen[$k] = $Dissolve }
    }
    "join $($order[$k - 1]) -> $($order[$k]): $($joinType[$k]) $($joinLen[$k]) s"
}
$fadeInFirst = 0.8; $endHold = 1.5
# Each step: its join in, a breath, the voice (or the reading time), a pause, its join out.
$vIn = @{}; $aIn = @(); $voiceIdx = @{}
$durs = @(); $leads = @()
$idx = 0
for ($n = 0; $n -lt $count; $n++) {
    $id = $order[$n]
    $frame = Join-Path $frames ('{0:D2}_{1}.png' -f $n, $id)
    $in = if ($n -eq 0) { $fadeInFirst } else { $joinLen[$n] }
    $out = if ($n -eq $count - 1) { $endHold } else { $joinLen[$n + 1] }
    $lead = $in + 0.3; $tail = 0.8
    if ($n -eq 0) { $lead += $CoverIntro }
    $text = Clean (Text $id).text
    if ($NoVoice) {
        # About 2.6 words a second: time to read the subtitle.
        $words = @($text -split '\s+' | Where-Object { $_ }).Count
        $secs = [Math]::Max(2.5, $words / 2.6)
        # The cover and closing slides show no subtitle: a short, fixed time.
        if ($id -eq 'title') { $secs = 1.5 } elseif ($id -eq 'end') { $secs = 4.5 } elseif ($id -like 'sec_*') { $secs = 2.5 }
        $wav = $null
    }
    else {
        $wav = Join-Path $Work ('{0:D2}.wav' -f $n)
        Say $text $wav
        $fs = [IO.File]::OpenRead($wav); $br = New-Object IO.BinaryReader $fs; $fs.Position = 28; $rate = $br.ReadInt32(); $br.Close()
        $secs = ((Get-Item $wav).Length - 44) / $rate
    }
    $dur = [Math]::Round([Math]::Max($lead + $secs + $tail + $out, 4.5), 2)
    $durs += $dur; $leads += $lead
    if ($partFrames.ContainsKey($n)) {
        # When each part starts: where its cue is spoken (the speech of the text before the cue,
        # spoken on its own), or without a voice, its share of the words.
        $cues = Parts (Text $id).text
        $starts = @()
        for ($k = 0; $k -lt $cues.Count; $k++) {
            $pos = $cues[$k].Pos
            if ($pos -eq 0) { $starts += 0.0; continue }
            $before = $text.Substring(0, $pos).Trim()
            if ($wav) {
                $pw = Join-Path $Work ('{0:D2}_cue{1}.wav' -f $n, $k)
                Say $before $pw
                $t = SpeechEnd $pw
            }
            else {
                $all = @($text -split '\s+' | Where-Object { $_ }).Count
                $t = $secs * @($before -split '\s+' | Where-Object { $_ }).Count / [Math]::Max(1, $all)
            }
            $starts += [Math]::Min($dur - 0.5, $lead + $t)
        }
        "  cues at $(($starts | ForEach-Object { Num $_ }) -join ', ') s"
        $q = { param($x) "file '" + ($x -replace '\\', '/') + "'" }
        $lines = @('ffconcat version 1.0')
        $pf = $partFrames[$n]
        for ($k = 0; $k -lt $pf.Count; $k++) {
            $end = if ($k -lt $pf.Count - 1) { $starts[$k + 1] } else { $dur + 1 }
            $lines += (& $q $pf[$k]); $lines += "duration $(Num ([Math]::Max(0.034, $end - $starts[$k])))"
        }
        $lines += (& $q $pf[-1])     # the concat reader ignores the last duration
        $listFile = Join-Path $Work ('{0:D2}_cues.txt' -f $n)
        [IO.File]::WriteAllLines($listFile, $lines)
        # Made into a clip of its own first: many image-list inputs in the one big join ran ffmpeg
        # out of memory.
        $clip = Join-Path $Work ('{0:D2}_cues.mp4' -f $n)
        & $ffmpeg -hide_banner -loglevel error -y -f concat -safe 0 -i $listFile -vf 'fps=30,format=yuv420p' -t (Num $dur) -c:v libx264 -preset veryfast -crf 12 -tune stillimage -threads 4 $clip
        if ($LASTEXITCODE -ne 0) { throw "ffmpeg failed on the cues of $id" }
        # One decoding thread each: with frame threads, every clip's decoder holds many 1080p
        # frames, and the big join ran out of memory.
        $vIn[$n] = @('-threads', '1', '-i', $clip)
    }
    elseif ($zooms.ContainsKey($n)) {
        $zf = $zooms[$n]
        $q = { param($x) "file '" + ($x -replace '\\', '/') + "'" }
        $zs = $in + 0.3
        $lines = @('ffconcat version 1.0', (& $q $frame), "duration $(Num $zs)")
        foreach ($z in $zf) { $lines += (& $q $z); $lines += 'duration 0.0333333' }
        $lines += (& $q $zf[-1]); $lines += "duration $(Num ($dur - $zs - $zoomTime + 1))"
        $lines += (& $q $zf[-1])     # the concat reader ignores the last duration
        $listFile = Join-Path $Work ('{0:D2}_zoom.txt' -f $n)
        [IO.File]::WriteAllLines($listFile, $lines)
        $vIn[$n] = @('-f', 'concat', '-safe', '0', '-i', $listFile)
    }
    else { $vIn[$n] = @('-threads', '1', '-loop', '1', '-framerate', '30', '-t', (Num $dur), '-i', $frame) }
    if ($wav) { $aIn += @('-i', $wav); $voiceIdx[$n] = $idx; $idx++ }
    "step $id $(Num $dur)s"
}
if (-not $NoVoice -and -not $azure) { $tts.Dispose() }
if ($musicOn) { $aIn += @('-stream_loop', '-1', '-i', $Music); $musicIdx = $idx; $idx++ }

# The length of the video: each join starts $joinLen before the end of what is joined so far.
$total = $durs[0]
for ($k = 1; $k -lt $count; $k++) { $total += $durs[$k] - $joinLen[$k] }
# Newer ffmpeg reads an option's value from a file with -/option; older ones had -filter_complex_script.
$fromFile = if ((& $ffmpeg -hide_banner -h long 2>&1 | Out-String) -match 'filter_complex_script') { '-filter_complex_script' } else { '-/filter_complex' }

# Video: xfade joins, in passes of $JoinSteps steps. One join of every step (and every voice) at
# once ran ffmpeg out of memory when little was free; each pass starts from the video so far.
$part = $null; $partLen = 0.0; $n = 0; $pass = 0
$videoFile = Join-Path $Work 'video.mp4'
while ($n -lt $count) {
    $a = @('-hide_banner', '-loglevel', 'error', '-y'); $f = @(); $i = 0; $prev = $null; $len = 0.0
    if ($part) { $a += @('-threads', '1', '-i', $part); $f += '[0:v]settb=AVTB,setpts=PTS-STARTPTS[p]'; $prev = 'p'; $len = $partLen; $i = 1 }
    $end = [Math]::Min($count, $n + $JoinSteps)
    for ($m = $n; $m -lt $end; $m++) {
        $a += $vIn[$m]
        $f += "[${i}:v]fps=30,format=yuv420p,setsar=1,trim=0:$(Num $durs[$m]),settb=AVTB,setpts=PTS-STARTPTS[v$m]"
        if (-not $prev) { $prev = "v$m"; $len = $durs[$m] }
        else {
            $f += "[$prev][v$m]xfade=transition=$($joinType[$m]):duration=$(Num $joinLen[$m]):offset=$(Num ($len - $joinLen[$m]))[x$m]"
            $prev = "x$m"; $len += $durs[$m] - $joinLen[$m]
        }
        $i++
    }
    $last = $end -eq $count
    if ($last) { $f += "[$prev]fade=t=in:st=0:d=$(Num $fadeInFirst),fade=t=out:st=$(Num ($total - 1.2)):d=1.2[vout]"; $out = $videoFile }
    else { $f += "[$prev]null[vout]"; $out = Join-Path $Work ('part{0}.mp4' -f $pass) }
    $script = Join-Path $Work ('filter_v{0}.txt' -f $pass)
    [IO.File]::WriteAllText($script, ($f -join ";`n"))
    # The passes between keep a high quality (crf 12); the last is the standard's crf 18.
    $q = if ($last) { @('-preset', 'medium', '-crf', '18') } else { @('-preset', 'veryfast', '-crf', '12') }
    $a += @($fromFile, $script, '-map', '[vout]', '-an', '-t', (Num $len), '-c:v', 'libx264') + $q + @('-tune', 'stillimage', '-r', '30', '-threads', '4', $out)
    & $ffmpeg @a
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg failed (video, pass $pass)" }
    if ($part) { Remove-Item -LiteralPath $part -Force }
    $part = $out; $partLen = $len; $n = $end; $pass++
}

# Audio: the voices, each delayed to its place, joined with the same overlaps; the music under it.
$f = @()
$mix = $null
if (-not $NoVoice) {
    for ($n = 0; $n -lt $count; $n++) {
        $ms = [int]($leads[$n] * 1000)
        $f += "[$($voiceIdx[$n]):a]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,adelay=$ms|$ms,apad,atrim=0:$(Num $durs[$n]),asetpts=PTS-STARTPTS[a$n]"
    }
    $aPrev = 'a0'
    for ($k = 1; $k -lt $count; $k++) {
        $f += "[$aPrev][a$k]acrossfade=d=$(Num $joinLen[$k]):c1=tri:c2=tri[xa$k]"
        $aPrev = "xa$k"
    }
    $mix = $aPrev
}
if ($musicOn) {
    # The music alone at $MusicVolume, then down to $MusicUnderVoice over the second before the
    # narration starts (where it would start, without a voice), and there for the rest.
    $t1 = $leads[0]; $t0 = [Math]::Max(0.0, $t1 - 1.0)
    $hi = Num $MusicVolume; $lo = Num $MusicUnderVoice
    $level = "if(lt(t,$(Num $t0)),$hi,if(lt(t,$(Num $t1)),$hi-($hi-$lo)*(t-$(Num $t0))/$(Num ($t1 - $t0)),$lo))"
    $f += "[$($musicIdx):a]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,atrim=0:$(Num $total),asetpts=PTS-STARTPTS,volume='$level':eval=frame,afade=t=in:st=0:d=2,afade=t=out:st=$(Num ($total - 3)):d=3[music]"
    if ($mix) {
        $f += "[$mix][music]amix=inputs=2:duration=first:normalize=0[amixed]"
        $mix = 'amixed'
    }
    else { $mix = 'music' }
}
if (-not $mix) { $f += "anullsrc=r=48000:cl=stereo,atrim=0:$(Num $total)[silence]"; $mix = 'silence' }
$f += "[$mix]afade=t=out:st=$(Num ($total - 1.2)):d=1.2[aout]"
$script = Join-Path $Work 'filter_a.txt'
[IO.File]::WriteAllText($script, ($f -join ";`n"))
$audioFile = Join-Path $Work 'audio.m4a'
$a = @('-hide_banner', '-loglevel', 'error', '-y') + $aIn + @($fromFile, $script, '-map', '[aout]', '-t', (Num $total), '-c:a', 'aac', '-b:a', '160k', $audioFile)
& $ffmpeg @a
if ($LASTEXITCODE -ne 0) { throw 'ffmpeg failed (audio)' }

# The two together.
$suffix = $(if ($Zoom) { '_zoom' } else { '' }) + $(if ($NoVoice) { '_novoice' } else { '' })
$outFile = Join-Path $here ("PublicationReadiness_Demo_{0}{1}.mp4" -f $Lang.ToUpper(), $suffix)
& $ffmpeg -hide_banner -loglevel error -y -i $videoFile -i $audioFile -map 0:v -map 1:a -c copy -t (Num $total) -movflags +faststart $outFile
if ($LASTEXITCODE -ne 0) { throw 'ffmpeg failed (joining picture and sound)' }
"written $outFile ($(Num $total)s)"

# The YouTube description (the standard, section 12), with each step's question ('q' in
# narration.json) at the time its step is fully on screen in this video: the end of the join into
# it, rounded up. Only for the voiced video, whose times differ from the test's. English is
# youtubetext.txt (the user's name for it), other languages youtubetext_<lang>.txt.
if (-not $NoVoice) {
    $yt = $narr.youtube.$Lang
    if (-not $yt) { "narration.json has no youtube text for '$Lang': no youtubetext written" }
    else {
        $lines = @($yt.about, '', $yt.download, $yt.link, '')
        $at = $durs[0]
        for ($k = 1; $k -lt $count; $k++) {
            $q = (Text $order[$k]).q
            if ($q) { $sec = [int][Math]::Ceiling($at); $lines += ('{0}:{1:D2} {2}' -f [int][Math]::Floor($sec / 60), ($sec % 60), $q) }
            $at += $durs[$k] - $joinLen[$k]
        }
        $lines += ''
        $lines += @($yt.credits)
        $ytFile = Join-Path $here $(if ($Lang -eq 'en') { 'youtubetext.txt' } else { "youtubetext_$Lang.txt" })
        [IO.File]::WriteAllText($ytFile, (($lines -join "`r`n") + "`r`n"), (New-Object Text.UTF8Encoding $true))
        "written $ytFile"
    }
}
