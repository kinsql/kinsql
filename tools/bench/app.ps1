<#
.SYNOPSIS
What the other scripts of this folder use to handle the native application like a person would. Windows only.
It needs $Exe and $Images from who calls it, and $data and $clock before Start-App.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Native {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr target, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Box box);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, IntPtr what, IntPtr where);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
  [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr process, uint what);
  [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint state);
  public struct Box { public int Left, Top, Right, Bottom; }
}
'@
[void][Native]::SetProcessDPIAware()
$Element = [Windows.Automation.AutomationElement]
$Scope = [Windows.Automation.TreeScope]

function Find($Id) {
    $condition = [Windows.Automation.PropertyCondition]::new($Element::AutomationIdProperty, $Id)
    for ($i = 0; $i -lt 60; $i++) {
        # A dialog can be another window.
        foreach ($root in $Element::RootElement.FindAll($Scope::Children, $mine)) {
            if ($found = $root.FindFirst($Scope::Descendants, $condition)) { return $found }
        }
        Start-Sleep -Milliseconds 50
    }
    throw "There is no $Id"
}
function Set-Box($Id, $Value) { (Find $Id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($Value) }
function Push-Button($Id) { (Find $Id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
# It is found once, because looking for it takes time from what is measured.
function Get-Status {
    if (-not $script:status) { $script:status = Find 'StatusText' }
    $status.Current.Name
}
function Show-Memory($When) {
    $app.Refresh()
    '{0,-20} private {1,4:N0} MB   working set {2,4:N0} MB' -f $When, ($app.PrivateMemorySize64 / 1MB), ($app.WorkingSet64 / 1MB)
}
function Save-Image($Name) {
    if (-not $Images) { return }
    $app.Refresh()
    $box = [Native+Box]::new()
    [void][Native]::GetWindowRect($handle, [ref]$box)
    $bitmap = [Drawing.Bitmap]::new($box.Right - $box.Left, $box.Bottom - $box.Top)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $target = $graphics.GetHdc()
    [void][Native]::PrintWindow($handle, $target, 2)
    $graphics.ReleaseHdc($target)
    $bitmap.Save("$Images-$Name.png")
    $graphics.Dispose()
    $bitmap.Dispose()
}

function Start-App($Files) {
    $language = $env:KINSQL_LANGUAGE
    $env:KINSQL_LANGUAGE = 'en'
    $env:KINSQL_DATA = $data
    $clock.Restart()
    $script:app = if ($Files) { Start-Process (Resolve-Path $Exe) $Files -PassThru } else { Start-Process (Resolve-Path $Exe) -PassThru }
    $env:KINSQL_LANGUAGE = $language
    $env:KINSQL_DATA = $null
    $script:status = $null
    $script:mine = [Windows.Automation.PropertyCondition]::new($Element::ProcessIdProperty, $app.Id)
    while (-not ($script:window = $Element::RootElement.FindFirst($Scope::Children, $mine))) {
        if ($app.HasExited -or $clock.Elapsed.TotalSeconds -gt 30) { throw 'The window did not open' }
        Start-Sleep -Milliseconds 20
    }
    # The one of the process can be another small window that is not seen.
    $script:handle = [IntPtr]$window.Current.NativeWindowHandle
}
function Close-App([switch]$Asks) {
    if ($app.HasExited) { return }
    [void][Native]::PostMessage($handle, 0x10, [IntPtr]0, [IntPtr]0)
    if ($Asks) {
        # It asks first, because a query is running.
        [void](Find 'AcceptButton')
        Save-Image 'close'
        Push-Button 'AcceptButton'
    }
    if ($app.WaitForExit(8000)) { "closed               exit code $($app.ExitCode)" }
    else { $app.Kill(); 'closed               IT HAD TO BE KILLED' }
}
function Wait-Query {
    $clock.Restart()
    while ((Get-Status) -match '^(Running|Canceling|Connecting|$)') {
        if ($clock.Elapsed.TotalSeconds -gt 120) { throw "It did not end: $(Get-Status)" }
        Start-Sleep -Milliseconds 40
    }
}

# These go straight to the window, so they do not move the mouse or take the keyboard of who is using the computer.
function Get-Place($Item, [int]$X = 60) {
    $box = [Native+Box]::new()
    [void][Native]::GetWindowRect($handle, [ref]$box)
    $at = $Item.Current.BoundingRectangle
    [IntPtr]((([int]($at.Y + $at.Height / 2) - $box.Top) -shl 16) -bor ([int]($at.X + $X) - $box.Left - $Border))
}
function Send-ClickAt([IntPtr]$Place, [int]$Times = 1, [switch]$Middle) {
    $down, $up, $held = if ($Middle) { 0x207, 0x208, 16 } else { 0x201, 0x202, 1 }
    [void][Native]::PostMessage($handle, 0x200, [IntPtr]0, $Place)
    for ($i = 0; $i -lt $Times; $i++) {
        [void][Native]::PostMessage($handle, $down, [IntPtr]$held, $Place)
        [void][Native]::PostMessage($handle, $up, [IntPtr]0, $Place)
    }
    Start-Sleep -Milliseconds 60
}
function Send-Click($Item, [int]$X = 60, [int]$Times = 1) { Send-ClickAt (Get-Place $Item $X) $Times }
function Send-Key([int]$Key) {
    [void][Native]::PostMessage($handle, 0x100, [IntPtr]$Key, [IntPtr]0)
    [void][Native]::PostMessage($handle, 0x101, [IntPtr]$Key, [IntPtr]0)
}
# Windows gives the window an edge that cannot be seen.
$Border = 8
$IsItem = [Windows.Automation.PropertyCondition]::new($Element::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)
function Get-Items($Id) { @((Find $Id).FindAll($Scope::Children, $IsItem)) }
function Select-Item($Item) { $Item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }
function Wait-Until([scriptblock]$Condition, $What, $Seconds = 30) {
    $limit = [Diagnostics.Stopwatch]::StartNew()
    while (-not (& $Condition)) {
        if ($app.HasExited) { throw "The application ended by itself, code $($app.ExitCode)" }
        if ($limit.Elapsed.TotalSeconds -gt $Seconds) { throw "It did not happen: $What" }
        Start-Sleep -Milliseconds 15
    }
}
