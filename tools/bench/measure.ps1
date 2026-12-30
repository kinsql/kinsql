<#
.SYNOPSIS
Uses the native application like a person would, and measures its memory and times. Windows only.

.EXAMPLE
tools/bench/measure.ps1 -Port 3306 -User root -Password test

.EXAMPLE
tools/bench/measure.ps1 -Port 3306 -User root -Password test -CancelAfterMs 1000
#>
param(
    [string]$Exe = "$PSScriptRoot/../../artifacts/win-x64/KinSQL.exe",
    [uint32]$Port = 3306,
    [Parameter(Mandatory)][string]$User,
    [Parameter(Mandatory)][string]$Password,
    [string]$Database = 'kinsql_test_bench',
    [string]$Sql = 'SELECT * FROM orders LIMIT 1000000',
    # Asks for it to stop after this time.
    [int]$CancelAfterMs = 0,
    # Closes the window after this time, in the middle of the query.
    [int]$CloseAfterMs = 0,
    # Opens this number of tabs, and runs a query of 100,000 rows in each one.
    [int]$Tabs = 0,
    # Also opens this file.
    [string]$File = '',
    # Saves images of the window with this path and start of name.
    [string]$Images = ''
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Native {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr target, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Box box);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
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
    [void][Native]::GetWindowRect($app.MainWindowHandle, [ref]$box)
    $bitmap = [Drawing.Bitmap]::new($box.Right - $box.Left, $box.Bottom - $box.Top)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $target = $graphics.GetHdc()
    [void][Native]::PrintWindow($app.MainWindowHandle, $target, 2)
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
}
function Close-App([switch]$Asks) {
    if ($app.HasExited) { return }
    [void]$app.CloseMainWindow()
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

$data = Join-Path ([IO.Path]::GetTempPath()) "kinsql-bench-$([guid]::NewGuid().ToString('N'))"
[void](New-Item -ItemType Directory $data)
$clock = [Diagnostics.Stopwatch]::new()
try {
    # The first time, the connection is created. The second one it has to be there.
    Start-App
    Push-Button 'NewConnectionButton'
    Set-Box 'NameBox' 'Bench'
    Set-Box 'HostBox' '127.0.0.1'
    Set-Box 'PortBox' "$Port"
    Set-Box 'UserBox' $User
    Set-Box 'DatabaseBox' $Database
    Push-Button 'OnlySaveButton'
    Start-Sleep -Milliseconds 500
    Close-App

    Set-Content "$data/first.sql" $Sql
    $files = @("$data/first.sql")
    for ($i = 1; $i -lt $Tabs; $i++) { Set-Content "$data/tab$i.sql" "SELECT * FROM orders LIMIT 100000 OFFSET $i"; $files += "$data/tab$i.sql" }
    if ($File) { $files += (Resolve-Path $File).Path }
    Start-App $files
    "window               $($clock.ElapsedMilliseconds) ms"
    Start-Sleep -Milliseconds 800
    Show-Memory 'started'
    $isItem = [Windows.Automation.PropertyCondition]::new($Element::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)
    function Select-Tab($Index) {
        $items = (Find 'TabList').FindAll($Scope::Children, $isItem)
        $items[$Index].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Milliseconds 100
    }
    if ($File) { Save-Image 'file' }
    Select-Tab 0
    Push-Button 'RunButton'
    Set-Box 'PasswordBox' $Password
    # Nothing of the test stays in the store of the system.
    (Find 'SavePasswordBox').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    Push-Button 'AcceptButton'
    Wait-Query
    "connected and run    $(Get-Status)"

    $clock.Restart()
    Push-Button 'RunButton'
    $first = $false
    $asked = $null
    $highest = 0
    while ($true) {
        $text = Get-Status
        if (-not $first -and $text -match '[1-9][\d,]* rows') {
            $first = $true
            "first rows           $($clock.ElapsedMilliseconds) ms or less"
            Save-Image 'first'
        }
        if ($CancelAfterMs -and -not $asked -and $clock.ElapsedMilliseconds -gt $CancelAfterMs) {
            $asked = [Diagnostics.Stopwatch]::StartNew()
            Push-Button 'CancelButton'
        }
        if ($CloseAfterMs -and $clock.ElapsedMilliseconds -gt $CloseAfterMs) { "closing while        $text"; Close-App -Asks; return }
        if ($text -notmatch '^(Running|Canceling|Connecting)') { break }
        if ($clock.Elapsed.TotalSeconds -gt 120) { throw "It did not end: $text" }
        $app.Refresh()
        $highest = [Math]::Max($highest, $app.PrivateMemorySize64)
        Start-Sleep -Milliseconds 40
    }
    "ended                $($clock.ElapsedMilliseconds) ms: $text"
    if ($asked) { "cancel               $($asked.ElapsedMilliseconds) ms" }
    'highest private      {0:N0} MB' -f ($highest / 1MB)
    Show-Memory 'with the result'

    $isBar = [Windows.Automation.PropertyCondition]::new($Element::ControlTypeProperty, [Windows.Automation.ControlType]::ScrollBar)
    foreach ($bar in $window.FindAll($Scope::Descendants, $isBar)) {
        $pattern = $null
        if (-not $bar.TryGetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern, [ref]$pattern)) { continue }
        if ($pattern.Current.Maximum -lt 5000) { continue }
        $random = [Random]::new(1)
        $clock.Restart()
        for ($i = 0; $i -lt 200; $i++) { $pattern.SetValue($random.NextDouble() * $pattern.Current.Maximum) }
        "200 random jumps     $($clock.ElapsedMilliseconds) ms"
        $pattern.SetValue($pattern.Current.Maximum)
        Start-Sleep -Milliseconds 500
        Save-Image 'end'
    }
    Show-Memory 'after the jumps'
    for ($i = 1; $i -lt $Tabs; $i++) {
        Select-Tab $i
        Push-Button 'RunButton'
        Wait-Query
    }
    if ($Tabs) { Start-Sleep -Seconds 1; Show-Memory "$Tabs tabs"; Save-Image 'tabs' }
}
finally {
    Close-App
    Remove-Item -Recurse -Force $data
    "temporary files      $(@(Get-ChildItem ([IO.Path]::GetTempPath()) -Filter 'kinsql-*.rows').Count) left"
}
