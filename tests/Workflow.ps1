<#
Interactive Windows smoke test. Run Snatch with default shortcut and no active jobs.
Serve a local authorized test clip, then run .\tests\Workflow.ps1 -Media Video
-Url http://127.0.0.1:47329/slow.mp4. Use -ExpectedFolder for a dedicated output folder.
Screenshots and separate browser profiles are stored in .tools\workflow.
#>
[CmdletBinding()]
param(
    [ValidateSet('Chrome','Edge')] [string] $Browser = 'Chrome',
    [ValidateSet('Video','Audio','Image','Carousel')] [string] $Media = 'Video',
    [uri] $Url = 'http://127.0.0.1:47329/slow.mp4',
    [string] $ExpectedFolder,
    [switch] $InvokeButton,
    [switch] $ArrowKeys,
    [string] $CaptureFolder = (Join-Path $PSScriptRoot '..\.tools\workflow'),
    [ValidateRange(5,300)] [int] $TimeoutSeconds = 45
)
$ErrorActionPreference = 'Stop'
if (-not $Url.IsAbsoluteUri -or -not $Url.IsLoopback -or $Url.Scheme -notin 'http','https' -or $Url.UserInfo) {
    throw 'Only HTTP(S) loopback test fixtures are allowed.'
}
$apps = @(Get-Process -Name Snatch -ErrorAction SilentlyContinue)
if ($apps.Count -ne 1) { throw 'Start exactly one Snatch.exe before this interactive test.' }
$appId = $apps[0].Id
$expected = @()
if ($ExpectedFolder -and (Test-Path -LiteralPath $ExpectedFolder)) {
    $expected = @(Get-ChildItem -LiteralPath $ExpectedFolder -File -Recurse | Select-Object -ExpandProperty FullName)
}
$browserPath = if ($Browser -eq 'Chrome') {
    Join-Path $env:ProgramFiles 'Google\Chrome\Application\chrome.exe'
} else {
    Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Microsoft\Edge\Application\msedge.exe'
}
if (-not (Test-Path -LiteralPath $browserPath)) { throw "$Browser not installed in its default location." }
$profile = New-Item -ItemType Directory -Force -Path (Join-Path $CaptureFolder "$Browser-profile")
$screens = New-Item -ItemType Directory -Force -Path (Join-Path $CaptureFolder "$Browser-$Media-$(Get-Date -Format yyyyMMdd-HHmmss-fff)")
$translations = foreach ($lang in 'en','uk') {
    Get-Content -LiteralPath (Join-Path $PSScriptRoot "..\src\Snatch\Localization\$lang.json") -Raw -Encoding UTF8 | ConvertFrom-Json
}
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
if (-not ('SnatchWorkflow' -as [type])) {
    Add-Type @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class SnatchWorkflow {
    public delegate bool Callback(IntPtr w, IntPtr arg);
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Explicit, Size=40)] public struct Input {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public ushort key;
        [FieldOffset(12)] public uint flags;
    }
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback callback, IntPtr arg);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out int pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder text, int n);
    [DllImport("user32.dll")] static extern uint SendInput(uint n, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr w, out Rect rect);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr w, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    public static bool OwnedBy(IntPtr w, int process) {
        int owner; return w != IntPtr.Zero && GetWindowThreadProcessId(w, out owner) != 0 &&
            owner == process && IsWindowVisible(w) && !IsIconic(w);
    }
    public static IntPtr Popup(int process, bool progress) {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr w, IntPtr arg) {
            if (!OwnedBy(w, process)) return true;
            var title = new StringBuilder(80);
            GetWindowText(w, title, 80);
            Rect r;
            if (title.ToString() != "Snatch" || !GetWindowRect(w, out r)) return true;
            if (((r.Right-r.Left) > 3 * (r.Bottom-r.Top)) != progress) return true;
            found = w;
            return false;
        }, IntPtr.Zero);
        return found;
    }
    public static void Keys(IntPtr w, int process, ushort key) {
        ushort[] chord = key == 68 ? new ushort[] {17,18,16,68} : new ushort[] {key};
        Input[] batch = new Input[chord.Length*2];
        for (int i = 0; i < chord.Length; i++) {
            batch[i] = new Input {type=1, key=chord[i]};
            batch[batch.Length-i-1] = new Input {type=1, key=chord[i], flags=2};
        }
        for(int k=1; k<=254; k++)
            if(GetAsyncKeyState(k)<0) throw new Exception("Physical input detected. Release keys and retry.");
        if (!OwnedBy(w, process) || GetForegroundWindow() != w)
            throw new Exception("Focus changed. Aborting input.");
        if (SendInput((uint)batch.Length,batch,40) != batch.Length) throw new Exception("SendInput failed.");
    }
}
'@
}

function Save-SnatchPopup([IntPtr]$Handle, [string]$Name) {
    $rect = New-Object SnatchWorkflow+Rect
    if (-not [SnatchWorkflow]::OwnedBy($Handle, $appId) -or -not [SnatchWorkflow]::GetWindowRect($Handle, [ref]$rect)) {
        throw 'Snatch popup disappeared.'
    }
    $image = [Drawing.Bitmap]::new($rect.Right-$rect.Left, $rect.Bottom-$rect.Top, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
    try {
        $graphics = [Drawing.Graphics]::FromImage($image)
        try {
            $dc = $graphics.GetHdc()
            try {
                # Only ask this Snatch HWND for pixels. No full desktop captures.
                if (-not [SnatchWorkflow]::PrintWindow($Handle, $dc, 2)) { throw "Cannot capture $Name." }
            } finally { $graphics.ReleaseHdc($dc) }
        } finally { $graphics.Dispose() }
        $image.Save((Join-Path $screens.FullName "$Name.png"), [Drawing.Imaging.ImageFormat]::Png)
    } finally { $image.Dispose() }
}

$oldDpi = [SnatchWorkflow]::SetThreadDpiAwarenessContext([IntPtr](-4))
$browserProcess = $null
try {
    if ([SnatchWorkflow]::Popup($appId, $true) -ne [IntPtr]::Zero -or [SnatchWorkflow]::Popup($appId, $false) -ne [IntPtr]::Zero) {
        throw 'Dismiss Snatch popups and let any active jobs finish first.'
    }
    $launch = @('--no-first-run','--no-default-browser-check','--disable-sync','--disable-extensions',
        '--disable-background-networking','--disable-features=msEdgeFirstRunExperience',
        ('--user-data-dir="' + $profile.FullName + '"'),'--new-window',$Url.AbsoluteUri)
    $browserProcess = Start-Process -FilePath $browserPath -ArgumentList $launch -PassThru -WindowStyle Normal
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 100
        $browserProcess.Refresh()
        if ($browserProcess.HasExited) {
            # Edge may relaunch under a new PID. Only adopt the exact isolated profile and executable.
            $browserName = [IO.Path]::GetFileName($browserPath)
            $pathPattern = [Regex]::Escape($profile.FullName)
            $owners = @(Get-CimInstance Win32_Process -Filter "Name='$browserName'" | Where-Object {
                $_.ExecutablePath -eq $browserPath -and $_.CommandLine -notmatch '--type=' -and
                $_.CommandLine -match ('--user-data-dir="?' + $pathPattern + '"?(?:\s|$)')
            })
            if ($owners.Count -ne 1) { throw 'The test profile has no unique browser process.' }
            $browserProcess = Get-Process -Id $owners[0].ProcessId
        }
        $browserWindow = $browserProcess.MainWindowHandle
    } until ($browserWindow -ne [IntPtr]::Zero -or $timer.Elapsed.TotalSeconds -gt 15)
    if ($browserWindow -eq [IntPtr]::Zero) { throw 'No isolated browser HWND.' }
    [void][SnatchWorkflow]::SetForegroundWindow($browserWindow)
    $root = [Windows.Automation.AutomationElement]::FromHandle($browserWindow)
    $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ClassNameProperty,'OmniboxViewViews')
    do {
        Start-Sleep -Milliseconds 150
        $bar = $root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
        $value = if ($bar) { $bar.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value }
        $ready = $value -in $Url.AbsoluteUri,($Url.AbsoluteUri -replace '^https?://','') -and -not $bar.Current.HasKeyboardFocus
    } until ($ready -or $timer.Elapsed.TotalSeconds -gt 20)
    if (-not $ready) { throw 'Browser address did not match the requested loopback fixture.' }
    Start-Sleep -Milliseconds 350
    if ([SnatchWorkflow]::GetForegroundWindow() -ne $browserWindow) {
        # Windows can deny SetForegroundWindow to a background script. Focus
        # only the new test tab. Keys() rechecks the exact HWND and process.
        $tab = $root.FindFirst([Windows.Automation.TreeScope]::Descendants,
            [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::TabItem))
        if ($tab) { $tab.SetFocus() }
        Start-Sleep -Milliseconds 150
    }
    $value = $bar.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
    if ($value -notin $Url.AbsoluteUri,($Url.AbsoluteUri -replace '^https?://','')) { throw 'The test tab changed.' }
    $timer.Restart()
    [SnatchWorkflow]::Keys($browserWindow, $browserProcess.Id, 68)
    do {
        Start-Sleep -Milliseconds 35
        $menu = [SnatchWorkflow]::Popup($appId, $false)
    } until (($menu -ne [IntPtr]::Zero -and ($InvokeButton -or [SnatchWorkflow]::GetForegroundWindow() -eq $menu)) -or $timer.Elapsed.TotalSeconds -gt 5)
    if ($menu -eq [IntPtr]::Zero) { throw 'No Snatch menu after Ctrl+Alt+Shift+D.' }
    Write-Output "Popup observed after $($timer.ElapsedMilliseconds) ms"
    Start-Sleep -Milliseconds 200
    Save-SnatchPopup $menu 'menu'
    $element = [Windows.Automation.AutomationElement]::FromHandle($menu)
    $buttons = $element.FindAll([Windows.Automation.TreeScope]::Descendants,
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Button))
    $digit = @{ Video=1; Audio=2; Image=3; Carousel=4 }[$Media]
    if ($buttons.Count -ne 4 -or $digit -eq 0 -or $buttons[$digit-1].Current.AcceleratorKey -ne "$digit") {
        throw 'Expected the four-action media menu. No selection sent.'
    }
    if ($InvokeButton) {
        $buttons[$digit-1].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    } elseif ($ArrowKeys) {
        for ($i = 1; $i -lt $digit; $i++) { [SnatchWorkflow]::Keys($menu, $appId, 40) }
        [SnatchWorkflow]::Keys($menu, $appId, 13)
    } else {
        [SnatchWorkflow]::Keys($menu, $appId, 48 + $digit)
    }
    $timer.Restart()
    $previous = ''
    $completed = $false
    $capturedPercent = $false
    do {
        Start-Sleep -Milliseconds 85
        $hud = [SnatchWorkflow]::Popup($appId, $true)
        if ($hud -eq [IntPtr]::Zero) { continue }
        if ([SnatchWorkflow]::GetForegroundWindow() -eq $hud) { throw 'Progress stole focus.' }
        $status = [Windows.Automation.AutomationElement]::FromHandle($hud).Current.Name
        if (!$status -or $status -eq $previous) { continue }
        Write-Output "$($timer.ElapsedMilliseconds) ms  $status"
        if (!$previous) { Save-SnatchPopup $hud 'progress' }
        $previous = $status
        if (!$capturedPercent -and $status -match '(\d+)%' -and [int]$Matches[1] -ge 25 -and [int]$Matches[1] -lt 100) {
            Save-SnatchPopup $hud 'percentage'
            $capturedPercent = $true
        }
        foreach ($words in $translations) {
            if ($status.StartsWith("Snatch $($words.Failed)")) {
                Save-SnatchPopup $hud 'failure'
                throw 'Download failed.'
            }
            if ($status.StartsWith("Snatch $($words.Completed)")) {
                Start-Sleep -Milliseconds 700
                Save-SnatchPopup $hud 'success'
                $completed = $true
            }
        }
    } until ($completed -or $timer.Elapsed.TotalSeconds -gt $TimeoutSeconds)
    if (!$completed) { throw 'No completed state observed before timeout.' }
    if ($ExpectedFolder) {
        $added = @(Get-ChildItem -LiteralPath $ExpectedFolder -File -Recurse |
            Where-Object { $_.Length -gt 0 -and $_.FullName -notin $expected -and $_.Extension -notin '.part','.tmp' })
        if (!$added.Count) { throw 'No new nonempty files in the expected output folder.' }
        Write-Output "New output files: $($added.Count)"
    }
    Write-Output "Observed successful $Media completion. Verify the sound separately."
}
finally {
    if ($browserProcess -and !$browserProcess.HasExited -and $browserProcess.MainWindowHandle) {
        [void]$browserProcess.CloseMainWindow()
        [void]$browserProcess.WaitForExit(4000)
    }
    [void][SnatchWorkflow]::SetThreadDpiAwarenessContext($oldDpi)
    Write-Output "Snatch screenshots: $($screens.FullName)"
}
