<#
.SYNOPSIS
Works with the native application for hours, to see if it keeps asking for memory. Windows only.
The window takes the keyboard: to use the computer in the meantime, run it with apart.ps1.
It uses the databases of orders.sql and tables.ps1, and first measures how long the 720 tables take to be seen.

.EXAMPLE
tools/bench/soak.ps1 -Port 3306 -User root -Password test -Minutes 480 -Log soak.csv
#>
param(
    [string]$Exe = "$PSScriptRoot/../../artifacts/win-x64/KinSQL.exe",
    [uint32]$Port = 3306,
    [Parameter(Mandatory)][string]$User,
    [Parameter(Mandatory)][string]$Password,
    [double]$Minutes = 480,
    # Between one round and the next one, so that the computer can be used at the same time.
    [int]$RestSeconds = 20,
    [string]$Log = 'soak.csv',
    [string]$Images = '',
    [switch]$Asks,
    # Only a part of the work, to find which one asks for memory.
    [ValidateSet('Rows', 'Cancel', 'Table', 'Tools')][string[]]$Only = @('Rows', 'Cancel', 'Table', 'Tools')
)
. $PSScriptRoot/app.ps1

$data = Join-Path ([IO.Path]::GetTempPath()) "kinsql-bench-$([guid]::NewGuid().ToString('N'))"
[void](New-Item -ItemType Directory $data)
$clock = [Diagnostics.Stopwatch]::new()
$round = 0
$idle = 0
# Somebody can still make the computer sleep, and those hours are not hours of work.
$awake = [TimeSpan]::Zero
# The computer does not sleep while this runs. It is forgotten when it ends.
[void][Native]::SetThreadExecutionState([uint32]2147483649)

function Row-Named($Pattern) { Get-Items 'Rows' | Where-Object { $_.Current.Name -match $Pattern } | Select-Object -First 1 }
# When the computer is busy, a page can still be reading when it is closed, and the application asks about it.
function Close-Question {
    $condition = [Windows.Automation.PropertyCondition]::new($Element::AutomationIdProperty, 'AcceptButton')
    if (-not ($accept = $window.FindFirst($Scope::Descendants, $condition))) { return $false }
    $accept.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 500
    "question             answered in the round $round" | Out-Host
    $true
}
function Get-Rows { @(Get-ChildItem ([IO.Path]::GetTempPath()) -Filter 'kinsql-*.rows').Count }
function Write-State($What) {
    $app.Refresh()
    $files = @(Get-ChildItem ([IO.Path]::GetTempPath()) -Filter 'kinsql-*.rows')
    $line = [ordered]@{
        minutes = [Math]::Round($awake.TotalMinutes, 1); round = $round; what = $What
        private_mb = [Math]::Round($app.PrivateMemorySize64 / 1MB, 1); working_mb = [Math]::Round($app.WorkingSet64 / 1MB, 1)
        handles = $app.HandleCount; threads = $app.Threads.Count; gdi = [Native]::GetGuiResources($app.Handle, 0)
        cpu_s = [Math]::Round($app.TotalProcessorTime.TotalSeconds, 1); files = $files.Count; files_mb = [Math]::Round(($files | Measure-Object Length -Sum).Sum / 1MB)
    }
    [pscustomobject]$line | Export-Csv $Log -Append
    if ($round % 10 -eq 0) { ($line.Values -join '  ') }
}

try {
    if (Test-Path $Log) { Remove-Item $Log }
    Start-App
    Push-Button 'NewConnectionButton'
    foreach ($pair in ('NameBox', 'Soak'), ('HostBox', '127.0.0.1'), ('PortBox', "$Port"), ('UserBox', $User), ('DatabaseBox', 'kinsql_test_tables')) { Set-Box $pair[0] $pair[1] }
    Push-Button 'OnlySaveButton'
    Start-Sleep -Milliseconds 500
    Close-App

    Set-Content "$data/rows.sql" 'SELECT * FROM kinsql_test_bench.orders LIMIT 200000'
    Set-Content "$data/slow.sql" 'SELECT a.id FROM kinsql_test_bench.orders a JOIN kinsql_test_bench.orders b ON a.name < b.email WHERE a.score = b.weight + 0.5'
    Start-App @("$data/rows.sql", "$data/slow.sql")
    "window               $($clock.ElapsedMilliseconds) ms"
    Select-Item (Get-Items 'TabList')[0]
    Push-Button 'RunButton'
    Set-Box 'PasswordBox' $Password
    (Find 'SavePasswordBox').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    Push-Button 'AcceptButton'
    Wait-Query

    # How long until the tables of a big database are seen.
    Send-Click (Row-Named '^Soak') 90
    Send-Key 0x27
    Wait-Until { Row-Named 'kinsql_test_tables' } 'the schemas'
    Send-Click (Row-Named 'kinsql_test_tables') 90
    $clock.Restart()
    Send-Key 0x27
    Wait-Until { (Row-Named '^Tables') -or (Row-Named '^crm_') } 'the groups of the schema'
    if (-not (Row-Named '^crm_')) {
        Send-Click (Row-Named '^Tables') 90
        Send-Key 0x27
    }
    Wait-Until { Row-Named '^crm_' } 'the tables'
    "720 tables seen      $($clock.ElapsedMilliseconds) ms or less"
    Save-Image 'tables'

    # Avalonia 12.2.2 keeps a page that was closed if another program asked for its controls, as this does (its issue 23093).
    # So it only asks where each thing is, once, and from then on it only clicks and types. To be sure that all goes on, it
    # reads the status, which is always the same control, and looks at the files of the rows. With -Asks it asks for everything
    # in each round, like a screen reader could do, to measure that.
    $tabs = Get-Items 'TabList'
    $first = Get-Place $tabs[0]
    $second = Get-Place $tabs[1]
    # A page opens after the tab that is being seen.
    $third = Get-Place $tabs[1] ($tabs[1].Current.BoundingRectangle.Width + 30)
    # This one is always there, so to write in it does not add anything.
    $filter = (Find 'FilterBox').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
    $tools = @(Get-Items 'Tools' | Where-Object { $_.Current.Name -ne 'Query analysis' } | ForEach-Object { Get-Place $_ })
    Send-ClickAt $first
    $run = Get-Place (Find 'RunButton')
    Send-ClickAt $second
    Push-Button 'RunButton'
    $stop = Get-Place (Find 'CancelButton')
    Push-Button 'CancelButton'
    Wait-Query
    $filter.SetValue('_037')
    Wait-Until { Row-Named '_037$' } 'the table that is looked for'
    $table = Get-Place (Row-Named '_037$') 110
    $tabs = $null
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()

    $total = [Diagnostics.Stopwatch]::StartNew()
    Write-State 'start'
    $seen = [TimeSpan]::Zero
    while ($awake.TotalMinutes -lt $Minutes) {
        $round++
        $app.Refresh()
        $before = $app.TotalProcessorTime
        if ($app.HasExited) { throw "The application ended by itself, code $($app.ExitCode)" }
        # A big result.
        if ($Only -contains 'Rows') {
            Send-ClickAt $first
            Send-ClickAt $run
            Start-Sleep -Milliseconds 6000
        }
        # One that does not end, canceled.
        if ($Only -contains 'Cancel') {
            Send-ClickAt $second
            Send-ClickAt $run
            Start-Sleep -Milliseconds 1500
            Send-ClickAt $stop
            Start-Sleep -Milliseconds 700
        }
        # A table is looked for, its rows are seen, and it is closed. A different one each time.
        Send-ClickAt $second
        if ($Only -contains 'Table') {
            $filter.SetValue(('_{0:000}' -f ($round * 37 % 720)))
            Start-Sleep -Milliseconds 900
            Send-ClickAt $table 2
            Start-Sleep -Milliseconds 1500
            if ($Asks) { [void]$window.FindAll($Scope::Descendants, [Windows.Automation.Condition]::TrueCondition) }
            if ($round % 20 -eq 1) {
                Save-Image 'table'
                $open = Get-Rows
            }
            Send-ClickAt $third -Middle
            Start-Sleep -Milliseconds 200
            # The rows of a table are in a file of its own while its page is open.
            if ($round % 20 -eq 1) { Wait-Until { (Get-Rows) -lt $open } 'the page of a table that opens and closes' }
        }
        # Each tool, one in each round. The analysis is not a page of its own.
        if ($Only -contains 'Tools') {
            Send-ClickAt $tools[$round % $tools.Count]
            Start-Sleep -Milliseconds 2500
            if ($round % 20 -eq 1) { Save-Image 'tool' }
            Send-ClickAt $third -Middle
            Start-Sleep -Milliseconds 200
        }
        if ($round % 20 -eq 1) {
            $said = Get-Status
            # In a computer that is very busy a click can arrive before the button. It is said, and it is tried once more.
            if ($Only -contains 'Cancel' -and $said -match '^Running') {
                "late click           in the round $round"
                Send-ClickAt $stop
                Start-Sleep -Seconds 3
                $said = Get-Status
            }
            if ($Only -contains 'Cancel' -and $said -notmatch '^Canceled') { throw "It was not canceled: $said" }
            Send-ClickAt $first
            $said = Get-Status
            if ($Only -contains 'Rows' -and $said -notmatch '^Query completed') { throw "The rows are not there: $said" }
            [GC]::Collect(); [GC]::WaitForPendingFinalizers()
        }
        $now = $total.Elapsed
        if (($now - $seen).TotalMinutes -lt 5) { $awake += $now - $seen } else { "not counted          $([Math]::Round(($now - $seen).TotalMinutes)) minutes before the round $round, the computer slept" }
        $seen = $now
        Write-State ''
        # The clicks can fall in another place, and then it would measure a window where nothing happens.
        if ($Only.Count -eq 4 -and ($app.TotalProcessorTime - $before).TotalSeconds -lt 1) { $idle++ } else { $idle = 0 }
        if ($idle -eq 2 -and (Close-Question)) { $idle = 0 }
        if ($idle -ge 3) { throw "Nothing happens since the round $($round - 2)" }
        # It keeps the computer awake, so it does not have to finish its battery.
        $battery = Get-CimInstance Win32_Battery | Select-Object -First 1
        if ($battery.BatteryStatus -eq 1 -and $battery.EstimatedChargeRemaining -lt 40) { "stopped              the battery is at $($battery.EstimatedChargeRemaining) %"; break }
        Start-Sleep -Seconds $RestSeconds
    }
    Wait-Until { (Get-Items 'TabList').Count -eq 2 } 'the pages closed'
    Save-Image 'end'
    "rounds               $round in $([Math]::Round($awake.TotalMinutes)) minutes"
}
finally {
    if (-not $app.HasExited) { Save-Image 'last' }
    Close-App
    Copy-Item "$data/*.log" "$Log.log" -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force $data
    "temporary files      $(@(Get-ChildItem ([IO.Path]::GetTempPath()) -Filter 'kinsql-*.rows').Count) left"
}
