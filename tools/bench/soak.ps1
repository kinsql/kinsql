<#
.SYNOPSIS
Works with the native application for hours, to see if it keeps asking for memory. Windows only.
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
    # Only a part of the work, to find which one asks for memory.
    [ValidateSet('Rows', 'Cancel', 'Table', 'Tools')][string[]]$Only = @('Rows', 'Cancel', 'Table', 'Tools'),
    # Puts the window where it is not in the way.
    [switch]$Aside
)
. $PSScriptRoot/app.ps1

$data = Join-Path ([IO.Path]::GetTempPath()) "kinsql-bench-$([guid]::NewGuid().ToString('N'))"
[void](New-Item -ItemType Directory $data)
$clock = [Diagnostics.Stopwatch]::new()
$round = 0
# The computer does not sleep while this runs. It is forgotten when it ends.
[void][Native]::SetThreadExecutionState([uint32]2147483649)

function Row-Named($Pattern) { Get-Items 'Rows' | Where-Object { $_.Current.Name -match $Pattern } | Select-Object -First 1 }
function Close-ThisTab {
    $isButton = [Windows.Automation.PropertyCondition]::new($Element::ControlTypeProperty, [Windows.Automation.ControlType]::Button)
    # A page opens next to the tab that was being seen, so it is not always the last one.
    $shown = Get-Items 'TabList' | Where-Object { $_.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected } | Select-Object -First 1
    $shown.FindAll($Scope::Descendants, $isButton)[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 150
}
function Write-State($What) {
    $app.Refresh()
    $files = @(Get-ChildItem ([IO.Path]::GetTempPath()) -Filter 'kinsql-*.rows')
    $line = [ordered]@{
        minutes = [Math]::Round($total.Elapsed.TotalMinutes, 1); round = $round; what = $What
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
    if ($Aside) { [void][Native]::SetWindowPos($app.MainWindowHandle, [IntPtr]1, 5000, 100, 0, 0, 0x11) }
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

    $total = [Diagnostics.Stopwatch]::StartNew()
    Write-State 'start'
    while ($total.Elapsed.TotalMinutes -lt $Minutes) {
        $round++
        $cancel = 0
        # A big result.
        if ($Only -contains 'Rows') {
            Select-Item (Get-Items 'TabList')[0]
            Push-Button 'RunButton'
            Wait-Query
            if ((Get-Status) -match 'lost|error|fail') { throw "Round $round`: $(Get-Status)" }
        }
        # One that does not end, canceled.
        if ($Only -contains 'Cancel') {
            Select-Item (Get-Items 'TabList')[1]
            Push-Button 'RunButton'
            Start-Sleep -Milliseconds 1500
            $clock.Restart()
            Push-Button 'CancelButton'
            Wait-Query
            $cancel = $clock.ElapsedMilliseconds
        }
        # A table is looked for, its rows are seen, and it is closed. A different one each time.
        if ($Only -contains 'Table') {
            $name = '_{0:000}$' -f ($round * 37 % 720)
            Set-Box 'FilterBox' $name.TrimEnd('$')
            Wait-Until { Row-Named $name } "the table $name"
            Start-Sleep -Milliseconds 200
            Send-Click (Row-Named $name) 110 2
            Wait-Until { (Get-Items 'TabList').Count -eq 3 } 'the page of the table'
            Start-Sleep -Milliseconds 1200
            Close-ThisTab
        }
        # Each tool, one in each round. The analysis is not a page of its own.
        if ($Only -contains 'Tools') {
            $tools = @(Get-Items 'Tools' | Where-Object { $_.Current.Name -ne 'Query analysis' })
            $tool = $tools[$round % $tools.Count]
            Select-Item $tool
            Wait-Until { (Get-Items 'TabList').Count -eq 3 } "the page of $($tool.Current.Name)"
            Start-Sleep -Milliseconds 2500
            Close-ThisTab
        }
        Wait-Until { (Get-Items 'TabList').Count -eq 2 } 'the tab closed'
        # What this script looked at stays in the memory of the application until it is let go here.
        [GC]::Collect(); [GC]::WaitForPendingFinalizers(); [GC]::Collect()
        Write-State "cancel $cancel ms"
        Start-Sleep -Seconds $RestSeconds
    }
    Save-Image 'end'
    "rounds               $round in $([Math]::Round($total.Elapsed.TotalMinutes)) minutes"
}
finally {
    if (-not $app.HasExited) { Save-Image 'last' }
    Close-App
    Copy-Item "$data/*.log" "$Log.log" -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force $data
    "temporary files      $(@(Get-ChildItem ([IO.Path]::GetTempPath()) -Filter 'kinsql-*.rows').Count) left"
}
