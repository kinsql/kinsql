# Performance

Numbers without the way to repeat them are worth nothing, so here are both.

## Limits that are not passed

| What | Limit |
|---|---|
| Private memory with a result of a million rows | 200 MB |
| Rows of a result in memory | 8 MB |
| Temporary file of a result, and of all of them | 4 GB, 8 GB |

## Last measurement

2026-12-29. Windows 11, Core i5-10210U, 24 GB, **on battery, with the processor limited to 75 % by Windows**. MariaDB
11.8 in the same computer. `SELECT * FROM orders LIMIT 1000000`, 20 columns. Native build.

| What | Value |
|---|---|
| Private memory when started | 74 MB |
| Highest private memory with the result | 120 MB |
| First rows visible | 0.2 s or less |
| Whole result | 18 to 19 s |
| 200 jumps to random rows | 5.0 to 5.5 s |
| Cancel | 0.1 s |
| Queries left in the server and temporary files after closing in the middle | 0 |

As a reference, the `mariadb` client took 23 s to write the same rows to a file, in the same conditions.

The prototype took 7.5 s for the whole result in this computer. The conditions of the processor were not written down
then, so both numbers cannot be compared. **It is pending to measure it plugged in.**

## Repeat it

In Windows, with a test server that has no real data:

```powershell
Get-Content tools/bench/orders.sql -Raw | mariadb -h127.0.0.1 -uroot -p
dotnet publish src/KinSQL.Desktop -c Release -r win-x64 -o artifacts/win-x64
tools/bench/measure.ps1 -Port 3306 -User root -Password test
tools/bench/measure.ps1 -Port 3306 -User root -Password test -CancelAfterMs 1500
tools/bench/measure.ps1 -Port 3306 -User root -Password test -CloseAfterMs 1500
```

Measure it plugged in, three times, and use the median.

## Not measured

Linux, macOS, ARM, a computer with 8 GB, and a server in another network.
