<div align="center">

<img src="assets/icons/kinsql-128.png" width="96" height="96" alt="">

# KinSQL

**A fast, reliable, free and open-source SQL client for the desktop.**

MySQL · MariaDB · PostgreSQL · SQLite

[![ci](https://github.com/kinsql/kinsql/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/kinsql/kinsql/actions/workflows/ci.yml)
[![servers](https://github.com/kinsql/kinsql/actions/workflows/servers.yml/badge.svg?branch=main)](https://github.com/kinsql/kinsql/actions/workflows/servers.yml)
[![Release](https://img.shields.io/github/v/release/kinsql/kinsql?include_prereleases&label=release)](https://github.com/kinsql/kinsql/releases)
[![Downloads](https://img.shields.io/github/downloads/kinsql/kinsql/total?label=downloads)](https://github.com/kinsql/kinsql/releases)
[![License](https://img.shields.io/github/license/kinsql/kinsql)](LICENSE)

[Download](#download) · [Numbers](#numbers) · [Data safety](docs/data-safety.md) · [Changelog](CHANGELOG.md) · [Contributing](CONTRIBUTING.md)

[![ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/V2L02DIE9D)

</div>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/query-dark.png">
  <img src="docs/images/query-light.png" alt="A query with 714,286 rows of a PostgreSQL database, with the explorer at the left">
</picture>

> [!WARNING]
> **This is a beta.** Nobody has used it for weeks yet. Use it only with databases of development and tests, and read the
> [known limits](CHANGELOG.md) of the version.

## What makes it different

- **Big results, with little memory.** Rows are read in pages and only the visible ones are drawn. A result can take up to 4 GB in
  the disk, and all of them 8 GB.
- **Careful with production.** Connections are read-only unless you say otherwise, and the server enforces it. Each change of
  production is confirmed, and nothing that writes is repeated by itself. See [data safety](docs/data-safety.md).
- **Private.** No account and no telemetry. Passwords are in the store of the system, and temporary results are encrypted and deleted.
- **Native.** C#, Avalonia and .NET Native AOT. There is no embedded browser and nothing else to install.
- **Free, all of it.** Every feature, for any use. There is no paid edition.

## What it does

| | |
|---|---|
| **Query** | Several tabs and connections, suggestions with the real names of the server, scripts with several results, a cancel that says if the server stopped, parameters like `:name` whose values are asked before running, snippets with places to fill, history and saved queries |
| **Edit** | Rows in the results, with the SQL shown before it is saved. A row that somebody else changed is not overwritten |
| **Find** | Any table, column, key, index, routine, trigger, sequence or event of a connection by a part of its name, with the keyboard and without opening the tree |
| **Follow** | From a row to the one that its foreign key refers to, and to the ones of other tables that refer to it. And back to the same place |
| **Look at the code** | The definition of functions, procedures, triggers, sequences and events, where the database has them. They are only read |
| **Design** | Tables, columns, indexes, constraints and views |
| **Move data** | Export to CSV, JSON, SQL and Excel without passing through the memory. Import CSV and files of SQL. Check how rows would go to another table, without writing |
| **Look after the server** | Sessions, sizes, how a query runs, roles and permissions, copies, and a drawing of how the tables are joined |
| **Connect** | SSH tunnels, also through a jump server, and certificates of an own authority. Unknown servers have to be accepted |

<table>
  <tr>
    <td width="50%"><picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/model-dark.png">
  <img src="docs/images/model-light.png" alt="The tables of a schema and how they are joined">
</picture></td>
    <td width="50%"><picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/table-dark.png">
  <img src="docs/images/table-light.png" alt="The rows of a table, with its keys">
</picture></td>
  </tr>
</table>

## Numbers

Measured with `0.1.0-alpha.1`, the version before this beta, in a laptop with a Core i5-10210U, 24 GB and Windows 11, and
MariaDB in the same computer.

| What | Value |
|---|---|
| Window visible | 0.6 s |
| Memory when started | 86 MB |
| Highest memory with a result of **1,000,000 rows** and 20 columns | 114 MB |
| The whole result in the disk, ready to move through it | 9.8 s |
| Cancel a query | 0.2 s |
| Memory with ten tabs of 100,000 rows each one | 118 MB |
| See the tables of a schema with 720 of them | 0.5 s or less |
| Export 10 GB to CSV, measured without the window | 44 s with 15 MB of memory |

[Performance](docs/performance.md) says how each one was measured, how to repeat it, and what has not been measured.

## Download

Take it from the [releases](https://github.com/kinsql/kinsql/releases).

| System | State |
|---|---|
| Windows x64 | Supported. `KinSQL.Desktop-win-x64-Setup.exe` installs it only for you, without an administrator |
| Windows ARM64, Linux x64 and ARM64 | A preview: the tests pass, but nobody has worked with it |
| macOS x64 and ARM64 | Experimental: it is built and it starts, but it is not signed and nobody has worked with it |

The installer is not signed yet, so Windows warns before it runs. Compare its checksum with the one in `SHA256SUMS-win-x64`:

```powershell
(Get-FileHash KinSQL.Desktop-win-x64-Setup.exe).Hash
```

[Compatibility](docs/compatibility.md) lists the versions of each database that have been tested.

## Build

It needs the .NET SDK in [`global.json`](global.json).

```bash
dotnet test
dotnet run --project src/KinSQL.Desktop
```

A native build also needs the [Native AOT prerequisites](https://learn.microsoft.com/dotnet/core/deploying/native-aot/#prerequisites):

```bash
dotnet publish src/KinSQL.Desktop -c Release -r win-x64 -o artifacts/win-x64
```

## Help

- Report an error or ask for something in the [issues](https://github.com/kinsql/kinsql/issues). Vulnerabilities go as
  [SECURITY.md](SECURITY.md) says, not in an issue.
- To change the code, start with [CONTRIBUTING.md](CONTRIBUTING.md).
- KinSQL is free. If it is useful to you, a coffee in [Ko-fi](https://ko-fi.com/V2L02DIE9D) helps to keep it going. It does not unlock
  anything, because nothing is locked.

## License

The code is under the [Mozilla Public License 2.0](LICENSE). The name and the logo are not: see [TRADEMARKS.md](TRADEMARKS.md).
Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
