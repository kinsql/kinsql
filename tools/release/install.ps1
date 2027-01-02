<#
.SYNOPSIS
Installs the version before, updates it to the one that pack.sh built, breaks the update on purpose, uninstalls and installs again. It
checks that the connections, the preferences and the tabs of the user are always there. Windows only, and only in a clean computer: it
refuses to run where KinSQL is installed or was used.

.EXAMPLE
tools/release/install.ps1 -Before old/KinSQL.Desktop-win-x64-Setup.exe -Built artifacts/release/win-x64
#>
param(
    # The installer of the version that the user would have.
    [Parameter(Mandatory)][string]$Before,
    # What pack.sh left.
    [Parameter(Mandatory)][string]$Built
)
$root = "$env:LOCALAPPDATA\KinSQL.Desktop"
$data = "$env:APPDATA\KinSQL"
$Exe = "$root\current\KinSQL.exe"
$Images = ''
$uninstall = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\KinSQL.Desktop'
foreach ($path in $root, $data, $uninstall) { if (Test-Path $path) { throw "This is not a clean computer: $path" } }
. $PSScriptRoot/../bench/app.ps1
$clock = [Diagnostics.Stopwatch]::new()
$setup = (Resolve-Path "$Built/KinSQL.Desktop-win-*-Setup.exe").Path
$package = (Resolve-Path "$Built/KinSQL.Desktop-*-full.nupkg").Path
$work = Join-Path ([IO.Path]::GetTempPath()) "kinsql-install-$([guid]::NewGuid().ToString('N'))"
[void](New-Item -ItemType Directory $work)

function Get-Version { if (Test-Path $Exe) { (Get-Item $Exe).VersionInfo.ProductVersion.Split('+')[0] } else { 'none' } }
function Invoke-Program($Path, [string[]]$Arguments) {
    $process = Start-Process $Path -ArgumentList $Arguments -PassThru
    if (-not $process.WaitForExit(120000)) { $process.Kill(); throw "It did not end: $Path $Arguments" }
    $process.ExitCode
}
function Install-App($From) {
    $code = Invoke-Program $From '--silent'
    if ($code -ne 0) { throw "The installer ended with $code" }
    # It can open the application by itself.
    Get-Process KinSQL -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$root*" } | ForEach-Object { [void]$_.CloseMainWindow(); if (-not $_.WaitForExit(8000)) { $_.Kill() } }
}
# What the user has, straight from the file and without what each start writes.
function Get-Kept {
    @'
import sqlite3, sys
data = sqlite3.connect(sys.argv[1])
for query in ("SELECT name, host, user FROM connections ORDER BY name", "SELECT title, text FROM tabs ORDER BY title", "SELECT json_extract(value, '$.HistoryDays') FROM settings"):
    print(data.execute(query).fetchall())
'@ | python - "$data\kinsql.db"
}
# The application opens, shows the connection and closes well. The version is the one that is expected, and nothing of the user is lost.
function Test-App($When, $Version) {
    if ((Get-Version) -ne $Version) { throw "${When}: the version is $(Get-Version) and not $Version" }
    Start-App
    Wait-Until { Get-Items 'Rows' | Where-Object { $_.Current.Name -match '^Kept' } } 'the connection is there'
    if ((Close-App) -notmatch 'exit code 0') { throw "${When}: it did not close well" }
    $now = (Get-Kept) -join "`n"
    if (-not $script:kept) { $script:kept = $now; $now }
    elseif ($now -ne $script:kept) { throw "${When}: something of the user changed.`n$script:kept`n$now" }
    "passed  $When, $Version"
}

$new = [regex]::Match((Split-Path $package -Leaf), '^KinSQL\.Desktop-(.+)-win-[^-]+-full\.nupkg$').Groups[1].Value
try {
    Install-App $Before
    $old = Get-Version
    if ($old -eq $new) { throw "Both are $new, so an update would prove nothing" }
    Set-Content "$work/pending.sql" 'SELECT 1 AS never_run'
    Start-App "$work/pending.sql"
    Push-Button 'NewConnectionButton'
    foreach ($pair in ('NameBox', 'Kept'), ('HostBox', '127.0.0.1'), ('UserBox', 'nobody')) { Set-Box $pair[0] $pair[1] }
    Push-Button 'OnlySaveButton'
    Start-Sleep 2
    [void](Close-App)
    # A preference that is not the usual one.
    @'
import sqlite3, sys
data = sqlite3.connect(sys.argv[1])
data.execute("INSERT OR REPLACE INTO settings (id, value) VALUES (1, json_set(coalesce((SELECT value FROM settings), '{}'), '$.HistoryDays', 30))")
data.commit()
'@ | python - "$data\kinsql.db"
    Test-App 'installed' $old
    if ($script:kept -notmatch 'never_run' -or $script:kept -notmatch '\(30,\)') { throw 'The tab or the preference was not saved, so nothing says that it is kept' }

    # A download that is not whole changes nothing.
    $bytes = [IO.File]::ReadAllBytes($package)
    $broken = "$work/$(Split-Path $package -Leaf)"
    [IO.File]::WriteAllBytes($broken, [ArraySegment[byte]]::new($bytes, 0, [int]($bytes.Length / 2)).ToArray())
    "a broken package ends with $(Invoke-Program "$root\Update.exe" 'apply', '--silent', '--norestart', '--package', "`"$broken`"")"
    Test-App 'after a broken package' $old

    # The computer is turned off in the middle: whatever there is, updating again or installing again repairs it.
    foreach ($wait in 50, 200, 500, 900, 1500) {
        $update = Start-Process "$root\Update.exe" -ArgumentList 'apply', '--silent', '--norestart', '--package', "`"$package`"" -PassThru
        $ended = $update.WaitForExit($wait)
        if (-not $ended) { $update.Kill(); $update.WaitForExit() }
        "stopped after $wait ms: $(if ($ended) { 'it had ended' } else { 'in the middle' }), version $(Get-Version), $(@(Get-ChildItem "$root\current" -ErrorAction SilentlyContinue).Count) files"
        if (-not (Test-Path "$data\kinsql.db")) { throw 'The data of the user is not there' }
        if ($ended) { break }
    }
    $code = Invoke-Program "$root\Update.exe" @('apply', '--silent', '--norestart', '--package', "`"$package`"")
    "updated again, ends with $code"
    if ((Get-Version) -ne $new) { 'updating again was not enough, so it is installed again'; Install-App $setup }
    Test-App 'updated' $new

    $code = Invoke-Program "$root\Update.exe" '--uninstall', '--silent'
    Start-Sleep 3
    if ($code -ne 0 -or (Test-Path $Exe) -or (Test-Path $uninstall)) { throw "It is not uninstalled, code $code" }
    if (((Get-Kept) -join "`n") -ne $script:kept) { throw 'Uninstalling changed the data of the user' }
    'passed  uninstalled, and the data stays'

    Install-App $setup
    Test-App 'installed again' $new
}
finally {
    Get-Process KinSQL, Update -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$root*" } | Stop-Process -Force
    Remove-Item -Recurse -Force $work
}
