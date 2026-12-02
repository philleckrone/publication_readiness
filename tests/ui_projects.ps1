<#
.SYNOPSIS
  Smoke test of the several-projects window (test host `projects` mode), without moving the mouse.
  powershell -ExecutionPolicy Bypass -File tests\ui_projects.ps1 -Root <folder of scratch project copies> -Out <folder> [-Lang es|fr]
  It opens the window over ROOT's project folders, presses "Make spreadsheet..." with nothing ticked
  (a message must say to tick one), then All + Make (saved to PR_SAVEAS without a dialog), waits for
  the file, checks it is a workbook with one column per project, that the ticked projects were
  remembered, and that no file in the projects changed. Since 1.1 the first project is given an
  NT-only book choice first (test host `books`), and its column must say NT in the Books chosen row.
#>
param(
  [Parameter(Mandatory = $true)][string]$Root,
  [Parameter(Mandatory = $true)][string]$Out,
  [string]$Lang = 'en',
  [string]$ExePath
)
if (-not $ExePath) { $ExePath = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'TestHost\bin\Release\PublicationReadinessTestHost.exe' }
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.IO.Compression, System.IO.Compression.FileSystem
Add-Type @'
using System;
using System.Drawing;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class PjWin {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, StringBuilder l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr h, int id);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr h, EnumProc f, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, ref RECT r);
  public static void ClickListItem(IntPtr list, int index) {
    RECT r = new RECT(); SendMessage(list, 0x0198, (IntPtr)index, ref r);   // LB_GETITEMRECT
    int x = r.Left + 8, y = (r.Top + r.Bottom) / 2;
    IntPtr lp = (IntPtr)((y << 16) | (x & 0xFFFF));
    PostMessage(list, 0x0201, (IntPtr)1, lp); PostMessage(list, 0x0202, IntPtr.Zero, lp);
  }
  /// Visible top-level windows of a process with that title.
  public static IntPtr TopWindow(int pid, string title) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p);
      if (p == pid && IsWindowVisible(h) && Text(h) == title) found = h; return true; }, IntPtr.Zero);
    return found;
  }
  public static void Shot(IntPtr h, string path) {
    RECT r; GetWindowRect(h, out r);
    using (var bmp = new Bitmap(r.Right - r.Left, r.Bottom - r.Top))
    using (var g = Graphics.FromImage(bmp)) {
      IntPtr dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc);
      bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
  }
  public static List<IntPtr> Children(IntPtr parent, string cls) {
    var list = new List<IntPtr>();
    EnumChildWindows(parent, (h, l) => { var sb = new StringBuilder(256); GetClassName(h, sb, 256); if (sb.ToString().Contains(cls)) list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
  /// Visible top-level windows of a process whose class is the dialog class (#32770): message boxes.
  public static List<IntPtr> Dialogs(int pid) {
    var list = new List<IntPtr>();
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); var sb = new StringBuilder(64); GetClassName(h, sb, 64);
      if (p == pid && IsWindowVisible(h) && sb.ToString() == "#32770") list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
  public static string Text(IntPtr h) {
    int n = (int)SendMessage(h, 0x000E, IntPtr.Zero, IntPtr.Zero);
    var sb = new StringBuilder(n + 2);
    SendMessage(h, 0x000D, (IntPtr)(n + 1), sb);
    return sb.ToString();
  }
}
'@ -ReferencedAssemblies System.Drawing

$fails = 0
function Check($ok, $what) { if ($ok) { "PASS $what" } else { "FAIL $what"; $script:fails++ } }
New-Item -ItemType Directory -Force $Out | Out-Null
$xlsx = Join-Path $Out "projects_$Lang.xlsx"
$remember = Join-Path $Out "projects_$Lang.txt"
Remove-Item $xlsx, $remember -ErrorAction SilentlyContinue
$projects = @(Get-ChildItem $Root -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'Settings.xml') } | Sort-Object Name)
# The first project publishes only the NT (its own saved choice, as Publication Readiness saves it).
$OT = 'GEN EXO LEV NUM DEU JOS JDG RUT 1SA 2SA 1KI 2KI 1CH 2CH EZR NEH EST JOB PSA PRO ECC SNG ISA JER LAM EZK DAN HOS JOL AMO OBA JON MIC NAM HAB ZEP HAG ZEC MAL'
& $ExePath books $projects[0].FullName "$OT" | Out-Null
function Snapshot { Get-ChildItem $Root -Recurse -File | ForEach-Object { $_.FullName + '|' + $_.Length + '|' + $_.LastWriteTimeUtc.Ticks } }
$before = Snapshot

$env:PR_SAVEAS = $xlsx
$env:PR_PROJECTS_SETTINGS = $remember
$env:PR_LOCATION = '60,60'
$p = Start-Process $ExePath -ArgumentList @('projects', "`"$Root`"", $Lang) -PassThru
trap { "ERROR: $_ at line $($_.InvocationInfo.ScriptLineNumber)"; if ($p -and -not $p.HasExited) { $p.Kill() }; exit 99 }
$desktop = [Windows.Automation.AutomationElement]::RootElement
$win = $null
for ($i = 0; $i -lt 60 -and -not $win; $i++) {
  Start-Sleep -Milliseconds 500
  $win = $desktop.FindFirst([Windows.Automation.TreeScope]::Children, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)))
}
Check ($win -ne $null) 'window opened'
$hwnd = [IntPtr]$win.Current.NativeWindowHandle
Start-Sleep -Milliseconds 500
$texts = @{
  en = @{ All = 'All'; Make = 'Make spreadsheet...'; Done = '^Done: (\d+) project' }
  es = @{ All = 'Todos'; Make = 'Crear hoja de c.lculo...'; Done = '^Terminado: (\d+) proyecto' }
  fr = @{ All = 'Tous'; Make = 'Cr.er le classeur...'; Done = '^Termin. : (\d+) projet' }
}[$Lang]
function Button($pattern) { [PjWin]::Children($hwnd, 'BUTTON') | Where-Object { [PjWin]::Text($_) -match "^$pattern$" } | Select-Object -First 1 }
$list = [PjWin]::Children($hwnd, 'LISTBOX')[0]
Check ([int][PjWin]::SendMessage($list, 0x018B, [IntPtr]::Zero, [IntPtr]::Zero) -eq $projects.Count) "the list has the $($projects.Count) projects"   # LB_GETCOUNT
[PjWin]::Shot($hwnd, (Join-Path $Out "01_projects_$Lang.png"))

# Nothing ticked: a message box asks to tick a project.
$make = Button $texts.Make
Check ($make -ne $null) 'Make button found'
[void][PjWin]::PostMessage($make, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)   # BM_CLICK
$box = $null
for ($i = 0; $i -lt 20 -and -not $box; $i++) { Start-Sleep -Milliseconds 250; $box = [PjWin]::Dialogs($p.Id) | Select-Object -First 1 }
Check ($box -ne $null) 'with nothing ticked, a message asks for a project'
if ($box) { [void][PjWin]::PostMessage($box, 0x0111, [IntPtr]2, [IntPtr]::Zero); Start-Sleep -Milliseconds 400 }   # WM_COMMAND IDCANCEL
Check (-not (Test-Path $xlsx)) 'no spreadsheet written then'

# All + Make.
[void][PjWin]::PostMessage((Button $texts.All), 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)
Start-Sleep -Milliseconds 400
[void][PjWin]::PostMessage($make, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)
$status = $null
$shotBusy = $false
for ($i = 0; $i -lt 600; $i++) {
  Start-Sleep -Milliseconds 500
  $all = @([PjWin]::Children($hwnd, 'STATIC') | ForEach-Object { [PjWin]::Text($_) })
  # One picture while it runs (for the guide: it shows the progress line, not a file path).
  if (-not $shotBusy -and ($all | Where-Object { $_ -match ' - .*\(\d+ ' })) { [PjWin]::Shot($hwnd, (Join-Path $Out "02_running_$Lang.png")); $shotBusy = $true }
  $status = $all | Where-Object { $_ -match $texts.Done } | Select-Object -First 1
  if ($status) { break }
}
Check $shotBusy 'the progress line was shown while running'
Check ($status -ne $null) "the run finished: $status"
[PjWin]::Shot($hwnd, (Join-Path $Out "02_done_$Lang.png"))
Check (Test-Path $xlsx) 'spreadsheet written'
if (Test-Path $xlsx) {
  $zip = [IO.Compression.ZipFile]::OpenRead($xlsx)
  try {
    $reader = New-Object IO.StreamReader($zip.GetEntry('xl/worksheets/sheet1.xml').Open())
    $sheet = $reader.ReadToEnd(); $reader.Close()
  } finally { $zip.Dispose() }
  $headerCells = ([regex]::Match($sheet, '<row r="2"[^>]*>(.*?)</row>')).Groups[1].Value
  $names = [regex]::Matches($headerCells, '<t xml:space="preserve">([^<]*)</t>') | ForEach-Object { $_.Groups[1].Value }
  Check ((@($names).Count - 1) -eq $projects.Count -and (($names | Select-Object -Skip 1) -join ',') -eq (($projects | ForEach-Object Name) -join ',')) "one column per project ($((@($names) | Select-Object -Skip 1) -join ', '))"
  Check ($sheet -match 'outlineLevel="1" hidden="1"') 'detail rows are grouped and hidden'
  $row3 = ([regex]::Match($sheet, '<row r="3"[^>]*>(.*?)</row>')).Groups[1].Value
  $chosen = @([regex]::Matches($row3, '<t xml:space="preserve">([^<]*)</t>') | ForEach-Object { $_.Groups[1].Value })
  Check ($chosen.Count -gt 1 -and $chosen[1] -match '^NT \+ .*\(40 ') "the first project's column says NT in the Books chosen row ($($chosen[1]))"
  if ($chosen.Count -gt 2) { Check ($chosen[2] -notmatch '^NT') "the second project's column does not ($($chosen[2]))" }
}
Check ((Test-Path $remember) -and (@(Get-Content $remember | Where-Object { $_ -notmatch '^#' }).Count -eq $projects.Count)) 'the ticked projects were remembered'

# One choice for all ticked projects (1.3): "Books: ..." -> Paratext priorities -> Gospels (PDT15's copies have it).
$texts2 = @{
  en = @{ books = 'Books: '; title = 'Books to be published'; usepr = 'Paratext priorities'; ok = 'OK'; prio = 'priority Gospels' }
  es = @{ books = 'Libros: '; title = 'Libros que se publicar' + [char]0xE1 + 'n'; usepr = 'Prioridades de Paratext'; ok = 'Aceptar'; prio = 'prioridad Gospels' }
  fr = @{ books = 'Livres : '; title = 'Livres ' + [char]0xE0 + ' publier'; usepr = 'Priorit' + [char]0xE9 + 's de Paratext'; ok = 'OK'; prio = 'priorit' + [char]0xE9 + ' Gospels' }
}[$Lang]
$booksBtn = [PjWin]::Children($hwnd, 'BUTTON') | Where-Object { [PjWin]::Text($_).StartsWith($texts2.books) } | Select-Object -First 1
Check ($booksBtn -ne $null) "the window has a Books button ($(if ($booksBtn) { [PjWin]::Text($booksBtn) }))"
[void][PjWin]::PostMessage($booksBtn, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)
$dlg = [IntPtr]::Zero
for ($i = 0; $i -lt 30 -and $dlg -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 300; $dlg = [PjWin]::TopWindow($p.Id, $texts2.title) }
Check ($dlg -ne [IntPtr]::Zero) 'the chooser opened'
$radio = [PjWin]::Children($dlg, 'BUTTON') | Where-Object { [PjWin]::Text($_).StartsWith($texts2.usepr) } | Select-Object -First 1
$prList = [PjWin]::Children($dlg, 'LISTBOX') | Where-Object { [int][PjWin]::SendMessage($_, 0x018B, [IntPtr]::Zero, [IntPtr]::Zero) -lt 10 } | Select-Object -First 1
$prIndex = -1
if ($prList) { for ($i = 0; $i -lt [int][PjWin]::SendMessage($prList, 0x018B, [IntPtr]::Zero, [IntPtr]::Zero); $i++) { $sb = New-Object Text.StringBuilder 256; [void][PjWin]::SendMessage($prList, 0x0189, [IntPtr]$i, $sb); if ($sb.ToString().StartsWith('Gospels')) { $prIndex = $i } } }   # LB_GETTEXT
Check ($radio -ne $null -and $prIndex -ge 0) 'the chooser lists the projects'' priorities by name (Gospels)'
[void][PjWin]::PostMessage($radio, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)
Start-Sleep -Milliseconds 400
[PjWin]::ClickListItem($prList, $prIndex)
Start-Sleep -Milliseconds 600
[PjWin]::Shot($dlg, (Join-Path $Out "03_chooser_$Lang.png"))
$okBtn = [PjWin]::Children($dlg, 'BUTTON') | Where-Object { [PjWin]::Text($_) -eq $texts2.ok } | Select-Object -First 1
[void][PjWin]::PostMessage($okBtn, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)
Start-Sleep -Milliseconds 800
Check ([PjWin]::Text($booksBtn).Contains($texts2.prio)) "the Books button names the priority ($([PjWin]::Text($booksBtn)))"
Remove-Item $xlsx -ErrorAction SilentlyContinue
[void][PjWin]::PostMessage($make, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)
$status = $null
for ($i = 0; $i -lt 600 -and -not $status; $i++) { Start-Sleep -Milliseconds 500; $status = @([PjWin]::Children($hwnd, 'STATIC') | ForEach-Object { [PjWin]::Text($_) }) | Where-Object { $_ -match $texts.Done } | Select-Object -First 1 }
Check (Test-Path $xlsx) 'second spreadsheet written (Gospels for all)'
if (Test-Path $xlsx) {
  $zip = [IO.Compression.ZipFile]::OpenRead($xlsx)
  try { $reader = New-Object IO.StreamReader($zip.GetEntry('xl/worksheets/sheet1.xml').Open()); $sheet = $reader.ReadToEnd(); $reader.Close() } finally { $zip.Dispose() }
  $row3 = ([regex]::Match($sheet, '<row r="3"[^>]*>(.*?)</row>')).Groups[1].Value
  $chosen = @([regex]::Matches($row3, '<t xml:space="preserve">([^<]*)</t>') | ForEach-Object { $_.Groups[1].Value })
  Check (@($chosen | Select-Object -Skip 1 | Where-Object { $_ -match 'Gospels' }).Count -eq @($chosen | Select-Object -Skip 1).Count) "the Books chosen row names Gospels ($(($chosen | Select-Object -Skip 1) -join ' | '))"
}
Check ((Get-Content $remember | Where-Object { $_ -match '^#books\tPriorities\tGospels=MAT MRK LUK JHN$' }) -ne $null) 'the run''s choice is remembered with the ticks'
$after = Snapshot
Check ((Compare-Object @($before) @($after)) -eq $null) 'nothing in the projects changed'

[void][PjWin]::PostMessage($hwnd, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)   # WM_CLOSE
Start-Sleep -Seconds 1
if (-not $p.HasExited) { $p.Kill() }
Remove-Item Env:PR_SAVEAS, Env:PR_PROJECTS_SETTINGS, Env:PR_LOCATION
"$fails failure(s)"
exit $fails
