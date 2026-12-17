<#
.SYNOPSIS
  Smoke test of the Publication Readiness window (test host), without moving the mouse.
  powershell -ExecutionPolicy Bypass -File tests\ui_smoke.ps1 -Project <scratch copy of a project> -Out <folder> [-Lang es]
  It opens the window, waits for the scan, counts the 11 sections, selects the Chapter/Verse line
  of Basic checks, goes to its first place (posted Enter on the grid), runs "Scan again" (the
  second run must compare with the first), checks the history files and the HTML report, and
  saves screenshots. Since 1.3 it also chooses the books to be published: None + OK is refused,
  NT + OK saves settings.xml and scans again (the Books button and the settings line say NT), and
  the window opened again keeps the choice. Use a scratch copy: a run writes local\PublicationReadiness\.
  The WinForms tree is a plain pane to UI Automation, so it is driven with TVM_ messages; the
  advice box is read with WM_GETTEXT.
#>
param(
  [Parameter(Mandatory = $true)][string]$Project,
  [Parameter(Mandatory = $true)][string]$Out,
  [string]$Lang = 'en',
  [string]$ExePath
)
if (-not $ExePath) { $ExePath = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'TestHost\bin\Release\PublicationReadinessTestHost.exe' }
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System;
using System.Drawing;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class PrWin {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  public static void DoubleClickAt(IntPtr h, double fx, double fy) {
    RECT r; GetClientRect(h, out r);
    int x = (int)((r.Right - r.Left) * fx), y = (int)((r.Bottom - r.Top) * fy);
    IntPtr lp = (IntPtr)((y << 16) | (x & 0xFFFF));
    PostMessage(h, 0x0201, (IntPtr)1, lp); PostMessage(h, 0x0202, IntPtr.Zero, lp);
    PostMessage(h, 0x0203, (IntPtr)1, lp); PostMessage(h, 0x0202, IntPtr.Zero, lp);
  }
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, StringBuilder l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr h, EnumProc f, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, ref RECT r);
  /// A list box row clicked near its left edge (the tick box of a CheckedListBox), by posted mouse messages.
  public static void ClickListItem(IntPtr list, int index) {
    RECT r = new RECT(); SendMessage(list, 0x0198, (IntPtr)index, ref r);   // LB_GETITEMRECT
    int x = r.Left + 8, y = (r.Top + r.Bottom) / 2;
    IntPtr lp = (IntPtr)((y << 16) | (x & 0xFFFF));
    PostMessage(list, 0x0201, (IntPtr)1, lp); PostMessage(list, 0x0202, IntPtr.Zero, lp);   // WM_LBUTTONDOWN / UP
  }
  public static void Shot(IntPtr h, string path) {
    RECT r; GetWindowRect(h, out r);
    using (var bmp = new Bitmap(r.Right - r.Left, r.Bottom - r.Top))
    using (var g = Graphics.FromImage(bmp)) {
      IntPtr dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc);
      bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
  }
  /// Child windows whose class name contains the text, in Z order (top to bottom of the layout).
  public static List<IntPtr> Children(IntPtr parent, string cls) {
    var list = new List<IntPtr>();
    EnumChildWindows(parent, (h, l) => { var sb = new StringBuilder(256); GetClassName(h, sb, 256); if (sb.ToString().Contains(cls)) list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
  public static string Text(IntPtr h) {
    int n = (int)SendMessage(h, 0x000E, IntPtr.Zero, IntPtr.Zero);   // WM_GETTEXTLENGTH
    var sb = new StringBuilder(n + 2);
    SendMessage(h, 0x000D, (IntPtr)(n + 1), sb);                      // WM_GETTEXT
    return sb.ToString();
  }
  const uint TVM_GETNEXTITEM = 0x110A, TVM_SELECTITEM = 0x110B;
  public static IntPtr Next(IntPtr tree, int flag, IntPtr item) { return SendMessage(tree, TVM_GETNEXTITEM, (IntPtr)flag, item); }
  public static List<IntPtr> Roots(IntPtr tree) {
    var list = new List<IntPtr>();
    for (IntPtr i = Next(tree, 0, IntPtr.Zero); i != IntPtr.Zero; i = Next(tree, 1, i)) list.Add(i);   // TVGN_ROOT, TVGN_NEXT
    return list;
  }
  public static IntPtr Child(IntPtr tree, IntPtr item, int index) {
    IntPtr c = Next(tree, 4, item);   // TVGN_CHILD
    for (int k = 0; k < index && c != IntPtr.Zero; k++) c = Next(tree, 1, c);
    return c;
  }
  public static void Select(IntPtr tree, IntPtr item) { SendMessage(tree, TVM_SELECTITEM, (IntPtr)9, item); }   // TVGN_CARET
  public delegate bool TopProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(TopProc f, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  /// Visible top-level windows of the process whose title is the text.
  public static IntPtr TopWindow(int pid, string title) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => { uint id; GetWindowThreadProcessId(h, out id); if (id == pid && IsWindowVisible(h) && Text(h) == title) { found = h; return false; } return true; }, IntPtr.Zero);
    return found;
  }
}
'@ -ReferencedAssemblies System.Drawing

$fails = 0
function Check($ok, $what) { if ($ok) { "PASS $what" } else { "FAIL $what"; $script:fails++ } }
New-Item -ItemType Directory -Force $Out | Out-Null
$goto = Join-Path $Out 'goto.log'
Remove-Item $goto -ErrorAction SilentlyContinue
$history = Join-Path $Project 'local\PublicationReadiness\History'
$oldHtml = Join-Path $Project 'local\PublicationReadiness\ReadinessReport.html'
New-Item -ItemType Directory -Force (Split-Path $oldHtml) | Out-Null
Set-Content $oldHtml 'old report'   # 1.18: the first scan must delete this copy
if (Test-Path $history) { Remove-Item $history -Recurse -Force }
$settingsXml = Join-Path $Project 'local\PublicationReadiness\settings.xml'
if (Test-Path $settingsXml) { Remove-Item $settingsXml -Force }

$env:PR_GOTOLOG = $goto
# "Open in Paratext" (1.5): the test host's stand-in logs what it would open.
$openLog = Join-Path $Out 'open.log'
Remove-Item $openLog -ErrorAction SilentlyContinue
$env:PR_OPENLOG = $openLog
# A fake Paratext folder where Phils Custom (cms) Checks is installed (the "Phil's tools" step, 1.4).
$fakePt = Join-Path $Out 'fake_paratext'
New-Item -ItemType Directory -Force (Join-Path $fakePt 'plugins\PhilsChecks') | Out-Null
Set-Content (Join-Path $fakePt 'plugins\PhilsChecks\PhilsChecksPlugin.ptxplg') 'x'
$env:PR_PARATEXT = $fakePt
# The terms step reads the factory lists from PR_PARATEXT\Terms\Lists, so the fake folder gets the real ones.
$realLists = 'C:\Program Files\Paratext 9\Terms\Lists'
if (Test-Path $realLists) {
    New-Item -ItemType Directory -Force (Join-Path $fakePt 'Terms\Lists') | Out-Null
    Copy-Item (Join-Path $realLists '*.xml') (Join-Path $fakePt 'Terms\Lists')
}
$env:PR_LOCATION = '40,40'
# Fake Paratext issue counts of the plan's checks (1.10): stage 1's Chapter/Verse check has 3 issues in MAT.
$stageIssues = Join-Path $Out 'stage_issues.txt'
Set-Content $stageIssues "MAT`tff588448-6faf-4da9-bdbe-e5a79c2d9e2e`t3`tChapter/Verse" -Encoding UTF8
$env:PR_STAGEISSUES = $stageIssues
# 1.12: the missing renderings come from Paratext's own matcher (ParatextData set up on the scratch copy's parent
# folder, which needs a usfm.sty, as a projects folder has).
$env:PR_PTDATA = '1'
$parent = Split-Path (Resolve-Path $Project) -Parent
if (-not (Test-Path (Join-Path $parent 'usfm.sty'))) {
    Copy-Item (Join-Path $PSScriptRoot '..\..\Project_Settings\ProjectSettingsPlugin\Resources\usfm.sty') (Join-Path $parent 'usfm.sty')
}
$p = Start-Process $ExePath -ArgumentList @('form', "`"$Project`"", $Lang) -PassThru
trap { "ERROR: $_ at line $($_.InvocationInfo.ScriptLineNumber)"; if ($p -and -not $p.HasExited) { $p.Kill() }; exit 99 }
$root = [Windows.Automation.AutomationElement]::RootElement
$win = $null
for ($i = 0; $i -lt 60 -and -not $win; $i++) {
  Start-Sleep -Milliseconds 500
  $win = $root.FindFirst([Windows.Automation.TreeScope]::Children, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)))
}
Check ($win -ne $null) 'window opened'
$hwnd = [IntPtr]$win.Current.NativeWindowHandle
$tree = [PrWin]::Children($hwnd, 'SysTreeView32')[0]
# The advice box is a RichTextBox since 1.11 (key words highlighted); WM_GETTEXT still reads its text.
$edits = @([PrWin]::Children($hwnd, 'RichEdit')) + @([PrWin]::Children($hwnd, 'RICHEDIT'))
$advice = $edits[0]

# Since 1.18 only the newest history file is kept, so a finished scan shows as a new file name.
# $n only names the scan; after each one the folder must hold exactly one file.
$script:lastHistory = ''
function NewestHistory { Get-ChildItem $history -Filter *.xml -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1 }
function WaitRuns($n) {
  for ($i = 0; $i -lt 240; $i++) {
    Start-Sleep -Milliseconds 500
    $newest = NewestHistory
    if ($newest -ne $null -and $newest.Name -ne $script:lastHistory -and [PrWin]::Roots($tree).Count -gt 0) {
      Start-Sleep -Milliseconds 800
      $script:lastHistory = (NewestHistory).Name
      Write-Host (Check (@(Get-ChildItem $history -Filter *.xml).Count -eq 1) "only the last history file kept (scan $n)")
      return $true
    }
  }
  return $false
}
Check (WaitRuns 1) 'first scan finished'
$roots = [PrWin]::Roots($tree)
Check ($roots.Count -eq 13) "13 sections in the tree ($($roots.Count))"
[PrWin]::Shot($hwnd, (Join-Path $Out "01_window_$Lang.png"))

# Stopping a scan (1.13): Stop scan, and Books during a scan (stops it, then opens the chooser). A stopped scan saves nothing.
$S = @{
  en = @{ rescan = 'Scan again'; stop = 'Stop scan'; stopped = 'Scan stopped'; books = 'Books: '; title = 'Books to be published' }
  es = @{ rescan = 'Volver a examinar'; stop = 'Detener el examen'; stopped = 'Examen detenido'; books = 'Libros: '; title = 'Libros que se publicar' + [char]0xE1 + 'n' }
  fr = @{ rescan = 'Examiner de nouveau'; stop = 'Arr' + [char]0xEA + "ter l'examen"; stopped = 'Examen arr' + [char]0xEA + 't' + [char]0xE9; books = 'Livres : '; title = 'Livres ' + [char]0xE0 + ' publier' }
}[$Lang]
function ButtonText($text) { [PrWin]::Children($hwnd, 'BUTTON') | Where-Object { [PrWin]::Text($_) -eq $text } | Select-Object -First 1 }
function StatusText { ([PrWin]::Children($hwnd, 'STATIC') | ForEach-Object { [PrWin]::Text($_) }) -join ' | ' }
function WaitStopped {
  for ($i = 0; $i -lt 120; $i++) { Start-Sleep -Milliseconds 250; if ((StatusText).Contains($S.stopped)) { return $true } }
  return $false
}
Start-Sleep -Seconds 1
[void][PrWin]::PostMessage((ButtonText $S.rescan), 0x00F5, [IntPtr]0, [IntPtr]0)
Start-Sleep -Milliseconds 1500
$stop = ButtonText $S.stop
Check ($stop -ne $null -and [PrWin]::IsWindowVisible($stop)) "'$($S.stop)' button shown during the scan"
[void][PrWin]::PostMessage($stop, 0x00F5, [IntPtr]0, [IntPtr]0)
Check (WaitStopped) "Stop scan stops it ($(StatusText))"
Check (@(Get-ChildItem $history -Filter *.xml).Count -eq 1) 'a stopped scan saves no history file'
Check ([PrWin]::Roots($tree).Count -eq 13) 'the last report stays in the tree after a stop'
Check (-not [PrWin]::IsWindowVisible((ButtonText $S.stop))) 'Stop scan hidden again'
[PrWin]::Shot($hwnd, (Join-Path $Out "01b_stopped_$Lang.png"))
[void][PrWin]::PostMessage((ButtonText $S.rescan), 0x00F5, [IntPtr]0, [IntPtr]0)
Start-Sleep -Milliseconds 1500
$booksB = [PrWin]::Children($hwnd, 'BUTTON') | Where-Object { [PrWin]::Text($_).StartsWith($S.books) } | Select-Object -First 1
Check ($booksB -ne $null -and [PrWin]::IsWindowEnabled($booksB)) 'Books button usable during a scan'
[void][PrWin]::PostMessage($booksB, 0x00F5, [IntPtr]0, [IntPtr]0)
$dlg = [IntPtr]::Zero
for ($i = 0; $i -lt 120 -and $dlg -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 250; $dlg = [PrWin]::TopWindow($p.Id, $S.title) }
Check ($dlg -ne [IntPtr]::Zero) 'Books during a scan stops it and opens the chooser'
Check ((StatusText).Contains($S.stopped)) 'the status says the scan stopped'
if ($dlg -ne [IntPtr]::Zero) { [void][PrWin]::PostMessage($dlg, 0x0010, [IntPtr]0, [IntPtr]0); Start-Sleep -Milliseconds 600 }   # WM_CLOSE = Cancel
Check (@(Get-ChildItem $history -Filter *.xml).Count -eq 1) 'still one history file'

# 1.12: section 2 starts with the verses that have text (PDT15 leaves out MAT 17:21 and others: some have none).
[PrWin]::Select($tree, [PrWin]::Child($tree, $roots[1], 0))
Start-Sleep -Milliseconds 600
$text = [PrWin]::Text($advice)
Check ($text -match '\d+ (of|de) \d+ (verses|vers.culos)|\d+ versets sur \d+') "drafted: the first line counts the verses with text ($($text.Substring(0, [Math]::Min(80, $text.Length))))"
# Project plan (section 2, 1.9): the copy of PDT15 has the SIL Compact Base Plan; its second line names it.
[PrWin]::Select($tree, [PrWin]::Child($tree, $roots[1], 1))
Start-Sleep -Milliseconds 600
$text = [PrWin]::Text($advice)
Check ($text -match 'SIL Compact Base Plan') "project plan: the plan line names the plan"
$k = 0; while ([PrWin]::Child($tree, $roots[1], $k + 1) -ne [IntPtr]::Zero) { $k++ }
$last = [PrWin]::Child($tree, $roots[1], $k)   # the plan's last stage is the step's last line
[PrWin]::Select($tree, $last)
Start-Sleep -Milliseconds 600
$text = [PrWin]::Text($advice)
Check ($text -match '(Stage|Etapa|.tape) 6') "project plan: the last stage's line ($($text.Substring(0, [Math]::Min(80, $text.Length))))"
# 1.10: stage 1's own check (Chapter/Verse, fake PR_STAGEISSUES: 3 issues in MAT) is on stage 1's line.
$found = $false
for ($j = 0; $j -le $k; $j++) {
    [PrWin]::Select($tree, [PrWin]::Child($tree, $roots[1], $j))
    Start-Sleep -Milliseconds 400
    $text = [PrWin]::Text($advice)
    if ($text -match '(Stage|Etapa|.tape) 1,' -and $text -match '3 (issue|problema|probl)') { $found = $true; break }
}
Check $found "project plan: stage 1's line gives its checks' 3 issues"

# Basic checks (section 3), first line = Chapter/Verse.
$cv = [PrWin]::Child($tree, $roots[2], 0)
[PrWin]::Select($tree, $cv)
Start-Sleep -Milliseconds 600
$text = [PrWin]::Text($advice)
Check ($text -match 'Chapter/Verse|Cap.tulos y vers|Chapitres/versets') 'advice shows the Chapter/Verse line'
Check ($text -match '^\d+ (book|libro|livre)\(s\) .*(run the check again|vuelva a ejecutar|effectuer de nouveau)') 'advice starts with what to do (run the check again)'
$grid = $win.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Table)))
$rows = $grid.FindAll([Windows.Automation.TreeScope]::Children, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Custom)))
Check ($rows.Count -gt 0) "places listed ($($rows.Count) rows)"
[PrWin]::Shot($hwnd, (Join-Path $Out "02_places_$Lang.png"))
$gh = [IntPtr]$grid.Current.NativeWindowHandle
# 1.24: under a basic check, Enter or a double-click on a book runs that check on it; Go to still goes there.
Check ($text -match '(run this check on it|ejecutar esta verificaci.n en .l|lancer cette v.rification sur ce livre)') 'advice says a double-click on a book runs the check'
[void][PrWin]::PostMessage($gh, 0x0100, [IntPtr]0x0D, [IntPtr]0)   # WM_KEYDOWN Enter
Start-Sleep -Milliseconds 800
$last = if (Test-Path $openLog) { Get-Content $openLog | Select-Object -Last 1 } else { '' }
Check ($last -match '^check:ChapterVerse [0-9A-Z]{3} 0$') "Enter on a book runs the Chapter/Verse check on it ($last)"
Check (-not (Test-Path $goto)) 'Enter on a basic check book does not go to it'
$wr = New-Object PrWin+RECT; $gr0 = New-Object PrWin+RECT
[void][PrWin]::GetWindowRect($hwnd, [ref]$wr); [void][PrWin]::GetWindowRect($gh, [ref]$gr0)
Check ($gr0.Right -le $wr.Right -and $gr0.Right - $gr0.Left -gt 100) "1.25: the long status wraps; the places list stays inside the window ($($gr0.Right) <= $($wr.Right))"
Check ((StatusText) -match '(is running on|se est. ejecutando en|est en cours sur) [0-9A-Z]{3} ') "1.25: the status line says the check is running in Paratext ($(StatusText))"
$dataRows = @($rows | Where-Object { $_.Current.Name -match '\d' -and $_.Current.Name -notmatch 'Top Row' })
if ($dataRows.Count -gt 1) {
    $gr = $grid.Current.BoundingRectangle; $rr = $dataRows[1].Current.BoundingRectangle
    $fy = (($rr.Top + $rr.Bottom) / 2 - $gr.Top) / $gr.Height
    $before = @(Get-Content $openLog).Count
    # A posted double-click is sometimes taken as one click (timing); Enter, the same code path, is tested above.
    for ($try = 0; $try -lt 3 -and @(Get-Content $openLog).Count -eq $before; $try++) {
        [PrWin]::DoubleClickAt($gh, 0.08, $fy)   # Reference column: short text, no cut-off tooltip
        Start-Sleep -Milliseconds 900
    }
    $all = @(Get-Content $openLog)
    $got = if ($all.Count -gt $before) { $all[-1] } else { '(nothing)' }
    $b1 = ''
    $openBtn = [PrWin]::Children($hwnd, 'BUTTON') | Where-Object { [PrWin]::Text($_) -match '^(Open in Paratext|Abrir en Paratext|Ouvrir dans Paratext)' } | Select-Object -First 1
    if ($openBtn) { $b1 = [regex]::Match([PrWin]::Text($openBtn), '\(([0-9A-Z]{3})\)').Groups[1].Value }
    Check ($got -eq "check:ChapterVerse $b1 0") "double-click on the second book runs the check on it ($got, selected $b1)"
    Check (-not (Test-Path $goto)) 'the double-click did not go to the book'
}
$goText = @{ en = 'Go to'; es = 'Ir a'; fr = 'Aller ' + [char]0xE0 }[$Lang]
[void][PrWin]::PostMessage((ButtonText $goText), 0x00F5, [IntPtr]0, [IntPtr]0)   # BM_CLICK
Start-Sleep -Milliseconds 800
Check ((Test-Path $goto) -and ((Get-Content $goto | Select-Object -First 1) -match '^[0-9A-Z]{3} \d+:\d+$')) 'Go to logged a reference'

# Open in Paratext (1.5): Chapter/Verse runs that check on the selected place's book.
$openRe = '^(Open in Paratext|Abrir en Paratext|Ouvrir dans Paratext)'
$open = [PrWin]::Children($hwnd, 'BUTTON') | Where-Object { [PrWin]::Text($_) -match $openRe } | Select-Object -First 1
Check ($open -ne $null) "'Open in Paratext' button found ($(if ($open) { [PrWin]::Text($open) }))"
$book = if ($open) { [regex]::Match([PrWin]::Text($open), '\(([0-9A-Z]{3})\)').Groups[1].Value } else { '' }
Check ($book -match '^[0-9A-Z]{3}$') "the button names the selected place's book ($book)"
[void][PrWin]::PostMessage($open, 0x00F5, [IntPtr]0, [IntPtr]0)   # BM_CLICK
Start-Sleep -Milliseconds 800
Check ((Test-Path $openLog) -and ((Get-Content $openLog | Select-Object -Last 1) -eq "check:ChapterVerse $book 0")) "Open in Paratext asked for the Chapter/Verse check on $book ($(if (Test-Path $openLog) { Get-Content $openLog | Select-Object -Last 1 }))"
# Inventories (section 4): its first line opens the Characters inventory, no book needed.
[PrWin]::Select($tree, [PrWin]::Child($tree, $roots[3], 0))
Start-Sleep -Milliseconds 600
[void][PrWin]::PostMessage($open, 0x00F5, [IntPtr]0, [IntPtr]0)
Start-Sleep -Milliseconds 800
Check ((Get-Content $openLog | Select-Object -Last 1) -match '^inventory:(chars|punct):[23] - 0$') "the inventories line opens an inventory ($(Get-Content $openLog | Select-Object -Last 1))"
# 1.12: Biblical Terms (section 7) counts the renderings not found in the verse with Paratext's own matcher,
# and that line opens Biblical Terms on its Missing renderings filter.
$found = $false
for ($j = 0; [PrWin]::Child($tree, $roots[6], $j) -ne [IntPtr]::Zero; $j++) {
    [PrWin]::Select($tree, [PrWin]::Child($tree, $roots[6], $j))
    Start-Sleep -Milliseconds 400
    $text = [PrWin]::Text($advice)
    if ($text -match '\d+ (place|lugar|endroit)') { $found = $true; break }
}
Check $found "terms: a line counts the places where a rendering is not found ($($text.Substring(0, [Math]::Min(90, $text.Length))))"
if ($found) {
    Check ([PrWin]::IsWindowEnabled($open)) 'terms: Open in Paratext is on for the missing renderings'
    [void][PrWin]::PostMessage($open, 0x00F5, [IntPtr]0, [IntPtr]0)
    Start-Sleep -Milliseconds 800
    Check ((Get-Content $openLog | Select-Object -Last 1) -match '^terms:1 [0-9A-Z]{3} 0$') "terms: it opens the Missing renderings filter ($(Get-Content $openLog | Select-Object -Last 1))"
}
# Settings (section 1): its first line (the books chosen) has no tool: the button is off.
[PrWin]::Select($tree, [PrWin]::Child($tree, $roots[0], 0))
Start-Sleep -Milliseconds 600
Check (-not [PrWin]::IsWindowEnabled($open)) 'the button is off for a line with no Paratext tool'
Check (-not ([PrWin]::Text($advice) -match '(Double-click|doble clic|Double-cliquez)')) 'no double-click line for a line with no tool'

# 1.14: Enter (or a double-click) on a line in the tree opens its tool; the advice ends by saying what opens.
function TreeEnter($item) {
    [PrWin]::Select($tree, $item)
    Start-Sleep -Milliseconds 500
    $before = @(Get-Content $openLog).Count
    [void][PrWin]::PostMessage($tree, 0x0100, [IntPtr]0x0D, [IntPtr]0)   # WM_KEYDOWN Enter
    Start-Sleep -Milliseconds 700
    $all = @(Get-Content $openLog)
    if ($all.Count -gt $before) { $all[-1] } else { '(nothing opened)' }
}
$dbl = '(Double-click this line|Haga doble clic en esta l.nea|Double-cliquez sur cette ligne)'
$got = TreeEnter ([PrWin]::Child($tree, $roots[2], 0))
Check ($got -match '^check:ChapterVerse [0-9A-Z]{3} 0$') "Enter on Chapter/Verse (no inventory) runs the check ($got)"
$got = TreeEnter ([PrWin]::Child($tree, $roots[2], 3))
$text = [PrWin]::Text($advice)
Check ($got -eq 'inventory:punct+parfinal - 0') "Enter on Punctuation opens both of its inventories ($got)"
Check ((($text -split "`n") | Where-Object { $_.Trim() } | Select-Object -Last 1) -match "$dbl.*(Punctuation inventory|Inventario de puntuaci|Inventaire de signes de ponctuation).*(final|fin de phrase)") "Punctuation: the advice ends naming both inventories"
$got = TreeEnter ([PrWin]::Child($tree, $roots[2], 4))
Check ($got -eq 'inventory:caps - 0') "Enter on Capitalization opens its three inventories ($got)"
$got = TreeEnter ([PrWin]::Child($tree, $roots[2], 7))
Check ($got -eq 'quoterules - 0') "Enter on Quotations opens Quotation rules ($got)"
$got = TreeEnter ([PrWin]::Child($tree, $roots[0], 1))
Check ($got -eq 'properties:4 - 0') "Enter on the encoding line opens Project properties, Advanced tab ($got)"
$got = TreeEnter ([PrWin]::Child($tree, $roots[0], 5))
Check ($got -eq 'plugin:CustomSty - 0') "Enter on custom.sty opens the Custom Stylesheet Editor ($got)"
$got = TreeEnter ([PrWin]::Child($tree, $roots[0], 8))
Check ($got -match '^refsettings:booknames ([0-9A-Z]{3}|-) 0$') "Enter on book names opens Scripture reference settings, Book names ($got)"
$got = TreeEnter ([PrWin]::Child($tree, $roots[12], 2))
Check ($got -eq 'plugin:PhilsChecks:toc_examiner - 0') "Enter on Phil's Report of TOC opens Phils Custom (cms) Checks with it selected ($got)"
Check ([PrWin]::Text($advice) -match "$dbl.*(TOC|table des mati)") "Phil's Report of TOC: the advice says the double-click opens it"
[PrWin]::Select($tree, [PrWin]::Child($tree, $roots[2], 0))
Start-Sleep -Milliseconds 400

# Phil's tools (section 13): its first cms check (Report of TOC) has places, what to do, and go-to.
[PrWin]::Select($tree, [PrWin]::Child($tree, $roots[12], 2))   # 0 installed, 1 Project Settings Report (not installed here), 2 Report of TOC
Start-Sleep -Milliseconds 600
$text = [PrWin]::Text($advice)
Check ($text -match '^(Run|Ejecute|Ex.cutez) .*(Phils Custom \(cms\) Checks|personalizadas \(cms\) de Phil|personnalis.es \(cms\) de Phil)') "Phil's tools: advice starts with running the check in Phils Custom (cms) Checks"
$rows = $grid.FindAll([Windows.Automation.TreeScope]::Children, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Custom)))
Check ($rows.Count -gt 0) "Phil's tools: places listed ($($rows.Count) rows)"
[PrWin]::Shot($hwnd, (Join-Path $Out "02b_phils_$Lang.png"))
[void][PrWin]::PostMessage($gh, 0x0100, [IntPtr]0x0D, [IntPtr]0)   # WM_KEYDOWN Enter
Start-Sleep -Milliseconds 800
Check (@(Get-Content $goto).Count -ge 2 -and ((Get-Content $goto | Select-Object -Last 1) -match '^[0-9A-Z]{3} \d+:\d+$')) "Phil's tools: go-to logged a reference"

# Scan again: the second run compares with the first.
$rescanText = @{ en = 'Scan again'; es = 'Volver a examinar'; fr = 'Examiner de nouveau' }[$Lang]
$rescan = [PrWin]::Children($hwnd, 'BUTTON') | Where-Object { [PrWin]::Text($_) -eq $rescanText } | Select-Object -First 1
Check ($rescan -ne $null) "'$rescanText' button found"
Start-Sleep -Seconds 1   # history file names have one-second resolution
[void][PrWin]::PostMessage($rescan, 0x00F5, [IntPtr]0, [IntPtr]0)   # BM_CLICK
Check (WaitRuns 2) 'second scan finished'
$roots = [PrWin]::Roots($tree)
[PrWin]::Select($tree, [PrWin]::Child($tree, $roots[2], 0))
Start-Sleep -Milliseconds 600
Check ([PrWin]::Text($advice) -match 'same as the last run|igual que la vez anterior|comme la fois|identique') 'advice compares with the last run'
[PrWin]::Shot($hwnd, (Join-Path $Out "03_again_$Lang.png"))

$html = Join-Path $Project 'shared\Reports\ReadinessReport.html'
Check ((Test-Path $html) -and ((Get-Content $html -Raw -Encoding UTF8) -match '<h2 id="notes">')) 'HTML report written to shared\Reports'
Check (-not (Test-Path $oldHtml)) 'the old local copy of the report is deleted'

# Books to be published (1.3).
$T = @{
  en = @{ books = 'Books: '; title = 'Books to be published'; none = 'None'; ok = 'OK'; all = 'All books'; nt = 'NT'; line = 'Books chosen for publication: NT'; usepr = 'Paratext priorities'; prio = 'Priority: Gospels' }
  es = @{ books = 'Libros: '; title = 'Libros que se publicar' + [char]0xE1 + 'n'; none = 'Ninguno'; ok = 'Aceptar'; all = 'Todos los libros'; nt = 'NT'; line = 'Libros elegidos para la publicaci' + [char]0xF3 + 'n: NT'; usepr = 'Prioridades de Paratext'; prio = 'Prioridad: Gospels' }
  fr = @{ books = 'Livres : '; title = 'Livres ' + [char]0xE0 + ' publier'; none = 'Aucun'; ok = 'OK'; all = 'Tous les livres'; nt = 'NT'; line = 'Livres choisis pour la publication : NT'; usepr = 'Priorit' + [char]0xE9 + 's de Paratext'; prio = 'Priorit' + [char]0xE9 + ' : Gospels' }
}[$Lang]
function Btn($parent, $text) { [PrWin]::Children($parent, 'BUTTON') | Where-Object { [PrWin]::Text($_) -eq $text } | Select-Object -First 1 }
function BooksBtn { [PrWin]::Children($hwnd, 'BUTTON') | Where-Object { [PrWin]::Text($_).StartsWith($T.books) } | Select-Object -First 1 }
$books = BooksBtn
Check ($books -ne $null -and [PrWin]::Text($books).StartsWith($T.books + $T.all)) "Books button says all books ($(if ($books) { [PrWin]::Text($books) }))"
[void][PrWin]::PostMessage($books, 0x00F5, [IntPtr]0, [IntPtr]0)
$dlg = [IntPtr]::Zero
for ($i = 0; $i -lt 20 -and $dlg -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 300; $dlg = [PrWin]::TopWindow($p.Id, $T.title) }
Check ($dlg -ne [IntPtr]::Zero) 'Books chooser opened'
[PrWin]::Shot($dlg, (Join-Path $Out "04_books_$Lang.png"))
[void][PrWin]::PostMessage((Btn $dlg $T.none), 0x00F5, [IntPtr]0, [IntPtr]0)
Start-Sleep -Milliseconds 400
[void][PrWin]::PostMessage((Btn $dlg $T.ok), 0x00F5, [IntPtr]0, [IntPtr]0)
$msg = [IntPtr]::Zero
for ($i = 0; $i -lt 20 -and $msg -eq [IntPtr]::Zero; $i++) {
  Start-Sleep -Milliseconds 300
  $cand = [PrWin]::TopWindow($p.Id, $T.title)
  if ($cand -ne [IntPtr]::Zero -and $cand -ne $dlg) { $msg = $cand }
}
Check ($msg -ne [IntPtr]::Zero) 'None + OK is refused with a message'
if ($msg -ne [IntPtr]::Zero) { [void][PrWin]::PostMessage($msg, 0x0111, [IntPtr]2, [IntPtr]0); Start-Sleep -Milliseconds 500 }   # WM_COMMAND IDCANCEL (an OK-only box ignores IDOK)
[void][PrWin]::PostMessage((Btn $dlg $T.nt), 0x00F5, [IntPtr]0, [IntPtr]0)
Start-Sleep -Milliseconds 400
Start-Sleep -Seconds 1
[void][PrWin]::PostMessage((Btn $dlg $T.ok), 0x00F5, [IntPtr]0, [IntPtr]0)
Check (WaitRuns 3) 'scan again after choosing NT'
$saved = if (Test-Path $settingsXml) { [xml](Get-Content $settingsXml -Raw -Encoding UTF8) } else { $null }
$ex = if ($saved) { ' ' + $saved.PublicationReadinessSettings.ExcludedBooks + ' ' } else { '' }
Check ($ex -match ' GEN ' -and $ex -match ' MAL ' -and $ex -notmatch ' MAT ' -and $ex -notmatch ' REV ') 'settings.xml leaves out the OT, keeps the NT'
Check ([PrWin]::Text((BooksBtn)).StartsWith($T.books + $T.nt)) "Books button says NT ($([PrWin]::Text((BooksBtn))))"
$roots = [PrWin]::Roots($tree)
[PrWin]::Select($tree, [PrWin]::Child($tree, $roots[0], 0))
Start-Sleep -Milliseconds 600
Check ([PrWin]::Text($advice).Contains($T.line)) 'settings step names the chosen books'
[PrWin]::Shot($hwnd, (Join-Path $Out "05_nt_$Lang.png"))

# Paratext priorities (1.7): PDT15 has Pentateuch and Gospels. Choose "Paratext priorities", tick Gospels, OK.
[void][PrWin]::PostMessage((BooksBtn), 0x00F5, [IntPtr]0, [IntPtr]0)
$dlg = [IntPtr]::Zero
for ($i = 0; $i -lt 20 -and $dlg -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 300; $dlg = [PrWin]::TopWindow($p.Id, $T.title) }
Check ($dlg -ne [IntPtr]::Zero) 'Books chooser opened again'
$radio = [PrWin]::Children($dlg, 'BUTTON') | Where-Object { [PrWin]::Text($_).StartsWith($T.usepr) } | Select-Object -First 1
Check ($radio -ne $null) "the chooser offers the project's Paratext priorities"
$prList = [PrWin]::Children($dlg, 'LISTBOX') | Where-Object { [int][PrWin]::SendMessage($_, 0x018B, [IntPtr]0, [IntPtr]0) -eq 2 } | Select-Object -First 1   # LB_GETCOUNT = 2 priorities
Check ($prList -ne $null) 'the priorities list has PDT15''s 2 priorities'
[void][PrWin]::PostMessage($radio, 0x00F5, [IntPtr]0, [IntPtr]0)   # BM_CLICK on "Paratext priorities"
Start-Sleep -Milliseconds 400
[PrWin]::ClickListItem($prList, 1)   # row 1 = Gospels (CheckOnClick ticks it)
Start-Sleep -Milliseconds 600
[PrWin]::Shot($dlg, (Join-Path $Out "06_priorities_$Lang.png"))
Start-Sleep -Seconds 1
[void][PrWin]::PostMessage((Btn $dlg $T.ok), 0x00F5, [IntPtr]0, [IntPtr]0)
Check (WaitRuns 4) 'scan again after choosing the Gospels priority'
$saved = if (Test-Path $settingsXml) { Get-Content $settingsXml -Raw -Encoding UTF8 } else { '' }
Check ($saved -match '<Priority>78e96f61-6daa-4e9b-8177-80406cef05c2</Priority>') 'settings.xml remembers the Gospels priority by its id'
Check ([PrWin]::Text((BooksBtn)).StartsWith($T.books + $T.prio)) "Books button names the priority ($([PrWin]::Text((BooksBtn))))"
[PrWin]::Shot($hwnd, (Join-Path $Out "07_priority_$Lang.png"))

[void][PrWin]::PostMessage($hwnd, 0x0010, [IntPtr]0, [IntPtr]0)   # WM_CLOSE
Start-Sleep -Seconds 1
if (-not $p.HasExited) { $p.Kill() }

# Opened again: the choice is kept.
Start-Sleep -Seconds 1
$p = Start-Process $ExePath -ArgumentList @('form', "`"$Project`"", $Lang) -PassThru
$win = $null
for ($i = 0; $i -lt 60 -and -not $win; $i++) {
  Start-Sleep -Milliseconds 500
  $win = $root.FindFirst([Windows.Automation.TreeScope]::Children, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)))
}
$hwnd = [IntPtr]$win.Current.NativeWindowHandle
$tree = [PrWin]::Children($hwnd, 'SysTreeView32')[0]
Check (WaitRuns 5) 'reopened window scanned'
Check ([PrWin]::Text((BooksBtn)).StartsWith($T.books + $T.prio)) 'reopened window keeps the priority'
# Closing during a scan (1.13) stops it and closes the window.
[void][PrWin]::PostMessage((ButtonText $S.rescan), 0x00F5, [IntPtr]0, [IntPtr]0)
Start-Sleep -Milliseconds 1000
[void][PrWin]::PostMessage($hwnd, 0x0010, [IntPtr]0, [IntPtr]0)
Check ($p.WaitForExit(30000)) 'closing during a scan stops it and closes the window'
if (-not $p.HasExited) { $p.Kill() }
Remove-Item Env:PR_GOTOLOG, Env:PR_LOCATION, Env:PR_PARATEXT, Env:PR_OPENLOG, Env:PR_STAGEISSUES, Env:PR_PTDATA
"$fails failure(s)"
exit $fails
