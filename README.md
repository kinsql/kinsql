# KinSQL

A fast, reliable, free and open-source SQL client for the desktop.

**Better tools belong to everyone.** Every feature is free, for any use. There is no paid edition.

> **Status: early development.** There is no release yet. Today KinSQL connects to MySQL, MariaDB,
> PostgreSQL and SQLite, edits rows and tables, exports and imports files, and makes copies. It has not been used for long by anybody yet, so do not
> trust it with data you cannot lose.

## What makes it different

- **Any result size, with little memory.** Rows are read in pages and only the visible ones are drawn. See
  [performance](docs/performance.md) for measured numbers and how to repeat them.
- **Careful with production.** Connections are read-only unless you say otherwise, and the server enforces it.
  See [data safety](docs/data-safety.md).
- **Private.** No account, no telemetry. Temporary results are encrypted and deleted.
- **Native.** C#, Avalonia and .NET Native AOT. There is no embedded browser and nothing else to install.

## Supported databases

See [compatibility](docs/compatibility.md). It lists only what has been tested.

## Build

You need the .NET SDK in [`global.json`](global.json).

```bash
dotnet test
dotnet run --project src/KinSQL.Desktop
```

A native build also needs the [Native AOT prerequisites](https://learn.microsoft.com/dotnet/core/deploying/native-aot/#prerequisites):

```bash
dotnet publish src/KinSQL.Desktop -c Release -r win-x64 -o artifacts/win-x64
```

## Contributing

Start with [CONTRIBUTING.md](CONTRIBUTING.md). Report vulnerabilities as [SECURITY.md](SECURITY.md) says, not in an issue.

## License

The code is under the [Mozilla Public License 2.0](LICENSE). The name and the logo are not: see [TRADEMARKS.md](TRADEMARKS.md).
Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
