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

2026-12-30, with the parts to change data and to move files: 78 MB when started, 104 MB the highest with the result, and 7.8 s
for the whole result.

2026-12-30, with the new window, on battery (see below) and measured once or twice. The version before it was measured in the same
conditions, to compare.

| What | Before | Now |
|---|---|---|
| Private memory when started | 78 MB | 85 MB |
| Highest private memory with the result | 101 MB | 110 MB |
| Whole result | 20.9 s | 17.0 to 21.4 s |
| 200 jumps to random rows | 4.0 s | 2.7 to 3.0 s |
| Cancel | | 0.3 s |
| Private memory with ten tabs | | 120 MB |
| Private memory with a script of 10 MB open | | 200 MB |

Closing the window in the middle of the query, after answering its question, left no query in the server and no temporary file.

On battery, Windows limited the processor of this computer to 75 % and the whole result took 18 to 19 s. The `mariadb`
client took 23 s to write the same number of similar rows to a file in those conditions.

2026-12-30, the same window plugged in, with Npgsql 11.0.0 and Microsoft.Data.Sqlite 11.0.1, measured twice: 111 MB the highest
with the result, 7.5 s for the whole result and 0.4 s for the 200 jumps. With the versions before them, also twice: 112 MB, and
7.8 and 9.4 s. Exporting 3 GB from SQLite and importing 0.3 GB, three times each, took the same.

### 0.1.0-alpha.1

2026-12-30, the application of the portable file, three times, with a computer that was also doing other things.

| What | Median | Worst |
|---|---|---|
| Window visible | 0.6 s | 1.2 s |
| Private memory when started | 86 MB | 87 MB |
| Highest private memory with the result, seen in two of them | | 114 MB |
| Private memory after 200 jumps | 124 MB | 125 MB |
| Whole result | 9.8 s | 10.9 s |
| Cancel, measured once | 0.2 s | |
| Private memory with ten tabs, measured once | 118 MB | |

### A database with 720 tables

2026-12-30. 720 tables with made-up names and 1.38 million rows, 769 MB, in MariaDB. From the key that opens the schema until its
tables are seen, measured six times: 0.13 to 0.54 s. After opening and closing 360 of them, the memory was the same.

To find a name in the whole connection, 2027-01-01. The first page of 50 of 120 different texts, three times each one, with a warm
cache and through `SearchAsync`. Other programs were using the computer, so the numbers change from one time to another.

| | Median | 95 % | Slowest |
|---|---|---|---|
| MariaDB 11.8, with two databases of 720 tables | 195 ms | 231 ms | 383 ms |
| PostgreSQL 18, with one of 720 tables | 124 ms | 271 ms | 553 ms |
| The same, some minutes later | 102 ms | 146 ms | 243 ms |

The goal is 300 ms in 95 % of the searches. In the first of the three rounds of PostgreSQL it was 307 ms. The window also waits 60 ms
after the last letter before asking, and that time is not in the table. The tables are the ones of `tables.ps1` without rows, also
translated to PostgreSQL. The program that measured it is not in the repository.

Searching also routines, triggers, sequences and events, 2027-01-02. The same 720 tables, now with 300 functions, 60 procedures and 144
triggers, and in MariaDB also 20 events and 20 sequences. The version before and the new one ran in turns, 360 searches each one. MariaDB had another
database of 720 tables. Other programs were using the computer much more than the day before, so only the two versions can be compared, and not the days.

| | Median | 95 % | Slowest |
|---|---|---|---|
| MariaDB 11.8, before | 342 ms | 671 ms | 1514 ms |
| MariaDB 11.8, now | 378 ms | 683 ms | 1217 ms |
| PostgreSQL 18, before | 102 ms | 212 ms | 1008 ms |
| PostgreSQL 18, now | 74 ms | 208 ms | 353 ms |

With the computer this busy, MariaDB did not reach the goal of 300 ms, with one version or the other. When the search opens, MariaDB reads the names
of the routines and the triggers once, and it took 287 ms (the median of 15 times), that the first search can have to wait. In the
explorer, the 144 triggers took 171 ms and the 300 functions 21 ms. In PostgreSQL each list took 6 ms or less.

### Hours of work

2026-12-31, `0.1.0-alpha.1`, with `soak.ps1`: 0.2 million rows, a query that is canceled, a table and a tool in each round.

The longest time was 2 hours and 43 minutes, 373 rounds, without errors. The memory did not stop growing, 22 MB each hour, from 125
to 207 MB. The cause was the script. It asked the window for its controls each 20 rounds, and Avalonia 12.2.2 keeps what was asked
for when its page is closed (its issue 23093, corrected but not published). Opening and closing 60 tables shows it:

| | Start | After 60 tables |
|---|---|---|
| Nobody asks for the controls | 122 MB | 152 MB, the same as after 10 |
| Asking for them in each table | 120 MB | 280 MB, and growing |

The whole work without asking for them, 150 rounds without a rest in 41 minutes: the middle value of each ten minutes was 140, 143,
148 and 148 MB. Only the last of the 150 pages was still in memory at the end.
Now the script does not ask for them, unless it is told to with `-Asks`.

## Repeat it

In Windows, with a test server that has no real data:

```powershell
Get-Content tools/bench/orders.sql -Raw | mariadb -h127.0.0.1 -uroot -p
dotnet publish src/KinSQL.Desktop -c Release -r win-x64 -o artifacts/win-x64
tools/bench/measure.ps1 -Port 3306 -User root -Password test
tools/bench/measure.ps1 -Port 3306 -User root -Password test -CancelAfterMs 1500
tools/bench/measure.ps1 -Port 3306 -User root -Password test -CloseAfterMs 1500
tools/bench/measure.ps1 -Port 3306 -User root -Password test -Tabs 10
tools/bench/tables.ps1 | mariadb -h127.0.0.1 -uroot -p
tools/bench/apart.ps1 soak.txt soak.ps1 -Port 3306 -User root -Password test -Minutes 480
```

The last one works for hours with a big result, a query that is canceled, a different table each time and all the tools, and
writes the memory after each round. The hours when the computer sleeps are not counted. `apart.ps1` runs it in a desktop of Windows
that is not seen, so the computer can be used in the meantime.

Measure it plugged in, three times, and use the median.

## Files

2026-12-30, the same computer and the native build of the tests. Rows of 1 KB. Each server was in the same computer.

| What | SQLite | MariaDB 11.8 | PostgreSQL 18 |
|---|---|---|---|
| Export 10 GB to CSV | 43 s, 14 MB | 44 s, 15 MB | 135 s, 16 MB |
| Import 1 GB from CSV | 32 s, 40 MB | 42 s, 42 MB | 48 s, 46 MB |
| Import 1 GB from SQL | 21 s, 35 MB | 51 s, 63 MB | 58 s, 38 MB |

The memory is the highest private one of the process, without a window. The test fails if it is more than 300 MB. To repeat it, with
the variables of the servers and 13 GB free:

```bash
KINSQL_TEST_TRANSFER_GB=10 dotnet run --project tests/KinSQL.ProviderTests -c Release -- -method "*MovesMoreThan*"
```

## A value of 50 MB in its panel

2027-01-01, the same computer while it did other work, with the tests and not with the native build. Measured once. The value was put
in a result by the test, without a server.

| What | Text with lines | Text in one line | JSON with 530,000 objects | JSON with one text |
|---|---|---|---|---|
| Until it is seen | 0.14 s | 0.16 s | 1.4 s | 0.14 s |
| The window stops while it is read, at most | 5 ms | 4 ms | 26 ms | 3 ms |
| Show another part, with its drawing | 23 ms | 45 ms | 27 ms | 176 ms |
| Memory of .NET while it is seen | 50 MB | 51 MB | 48 MB | 50 MB |

With the computer busier, the JSON with many objects took up to 5 s. The memory is the one of the value, once. To repeat it:

```bash
dotnet run --project tests/KinSQL.Tests -c Release -- -method "*AValueOf50Megabytes*" -showLiveOutput
```

## Not measured

Linux, macOS, ARM, a computer with 8 GB, a server in another network, eight hours of work without stopping, and
a screen reader used by a person.
