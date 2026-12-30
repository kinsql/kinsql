# Performance

Numbers without the way to repeat them are worth nothing, so here are both.

## Limits that are not passed

| What | Limit |
|---|---|
| Private memory with a result of a million rows | 200 MB |
| Private memory with ten tabs, each one with 100,000 rows | 300 MB |
| Rows of a result in memory | 8 MB |
| Temporary file of a result, and of all of them | 4 GB, 8 GB |

## Last measurement

2026-12-29. Windows 11, Core i5-10210U, 24 GB, plugged in. MariaDB 11.8 in the same computer.
`SELECT * FROM orders LIMIT 1000000`, 20 columns. Native build. Median of three.

| What | Value | Worst |
|---|---|---|
| Window visible | 0.5 s | 1.9 s, the first time |
| Private memory when started | 78 MB | 84 MB |
| Highest private memory with the result | 107 MB | 107 MB |
| First rows visible | 0.2 s | 0.2 s |
| Whole result, four times | 8.6 s | 9.2 s |
| 200 jumps to random rows | 0.8 s | 0.9 s |
| Cancel, measured once | 0.1 s | |
| Private memory with ten tabs, measured once | 101 MB | |
| Private memory with a script of 10 MB open, measured once | 194 MB | |

Closing the window in the middle of the query left no query in the server and no temporary file.

On battery, Windows limited the processor of this computer to 75 % and the whole result took 18 to 19 s. The `mariadb`
client took 23 s to write the same number of similar rows to a file in those conditions.

## Repeat it

In Windows, with a test server that has no real data:

```powershell
Get-Content tools/bench/orders.sql -Raw | mariadb -h127.0.0.1 -uroot -p
dotnet publish src/KinSQL.Desktop -c Release -r win-x64 -o artifacts/win-x64
tools/bench/measure.ps1 -Port 3306 -User root -Password test
tools/bench/measure.ps1 -Port 3306 -User root -Password test -CancelAfterMs 1500
tools/bench/measure.ps1 -Port 3306 -User root -Password test -CloseAfterMs 1500
tools/bench/measure.ps1 -Port 3306 -User root -Password test -Tabs 10
```

Measure it plugged in, three times, and use the median.

## Not measured

Linux, macOS, ARM, a computer with 8 GB, and a server in another network.
