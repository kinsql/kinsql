<#
.SYNOPSIS
Runs another script of this folder in a desktop of Windows that is not seen, and waits for it. What a person writes or clicks
in the meantime cannot end in the application that is measured, and its windows are never in the way.

.EXAMPLE
tools/bench/apart.ps1 soak.txt soak.ps1 -Port 3306 -User root -Password test -Minutes 480 -Log soak.csv
#>
param(
    # Where what the script says is written.
    [Parameter(Mandatory, Position = 0)][string]$Output,
    [Parameter(Mandatory, Position = 1)][string]$Script,
    [Parameter(ValueFromRemainingArguments)][string[]]$Rest
)
$ErrorActionPreference = 'Stop'
Add-Type @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
public static class Apart {
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  struct Startup { public int Size; public string Reserved, Desktop, Title; public int X, Y, Width, Height, Columns, Rows, Fill, Flags; public short Show, Reserved2; public IntPtr Reserved3, Input, Output, Error; }
  [StructLayout(LayoutKind.Sequential)]
  struct Started { public IntPtr Process, Thread; public int Id, ThreadId; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
  [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessW(string program, System.Text.StringBuilder command, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr environment, string folder, ref Startup startup, out Started started);
  [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint time);
  [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out int code);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
  public static int Run(string command, string folder) {
    var name = "KinSQL-" + Guid.NewGuid().ToString("N");
    var desktop = CreateDesktopW(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
    if (desktop == IntPtr.Zero) throw new Win32Exception();
    try {
      var startup = new Startup { Desktop = "WinSta0\\" + name };
      startup.Size = Marshal.SizeOf(startup);
      // Without a console of its own, a terminal could open in the desktop of the person.
      if (!CreateProcessW(null, new System.Text.StringBuilder(command), IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, folder, ref startup, out var started)) throw new Win32Exception();
      WaitForSingleObject(started.Process, 0xFFFFFFFF);
      GetExitCodeProcess(started.Process, out var code);
      CloseHandle(started.Thread); CloseHandle(started.Process);
      return code;
    } finally { CloseDesktop(desktop); }
  }
}
'@
$quoted = foreach ($one in $Rest) { if ($one -match '^-[A-Za-z]+$') { $one } else { "'$($one.Replace("'", "''"))'" } }
$file = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$text = "& '$PSScriptRoot/$Script' $($quoted -join ' ') *>&1 | Tee-Object -FilePath '$file'; if (-not `$?) { exit 1 }"
$encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($text))
$code = [Apart]::Run("`"$([Environment]::ProcessPath)`" -NoProfile -NonInteractive -EncodedCommand $encoded", (Get-Location).Path)
Get-Content $file
exit $code
