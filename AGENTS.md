# KinSQL: instructions for AI tools

KinSQL is a free and open-source (MPL-2.0) SQL client for the desktop, in C#, Avalonia and .NET Native AOT. People use
it with databases of production: **a wrong change of data is the worst thing that can happen here.**

## Commands

```bash
dotnet build                                  # warnings are errors
dotnet test                                   # tests that need a server are skipped if it is not set
dotnet format --verify-no-changes
dotnet run --project src/KinSQL.Desktop
dotnet publish src/KinSQL.Desktop -c Release -r win-x64 -o artifacts/win-x64    # native
```

`KINSQL_TEST_MYSQL="127.0.0.1;3306;user;password"` turns on the tests with MySQL or MariaDB, and
`KINSQL_TEST_POSTGRESQL` the ones with PostgreSQL. `KINSQL_TEST_CLIENTS` says where `pg_dump` and `mariadb-dump` are, if they are not in
`PATH`. In Windows, a native build
needs the C++ tools of Visual Studio, with its `Installer` folder in `PATH`.

## Structure

| Path | Content |
|---|---|
| `src/KinSQL.Core` | Results, sessions, reading of SQL and the contract of providers. No Avalonia, no drivers |
| `src/KinSQL.Provider.*` | MySQL and MariaDB, PostgreSQL, SQLite |
| `src/KinSQL.Desktop` | Interface, by feature: `Queries`, `Tables`, `Tools`, `Connections`… `Design` has the controls that all share |
| `tests/KinSQL.Tests` | Unit and interface tests, without servers |
| `tests/KinSQL.ProviderTests` | Tests with real servers. They also run as a native executable |
| `tools/` | Measurements, installers and the texts of the licenses |
| `docs/` | Architecture, data safety, performance, compatibility and decisions |

Read `docs/architecture.md` before changing how modules or results work, and `docs/data-safety.md` before touching
writes, transactions, credentials or temporary data.

## Rules that are never broken

1. Never run anything against a database that you did not create. Tests use a local server and `kinsql_test_*` databases.
2. A connection is read-only unless the user says otherwise, and the server enforces it.
3. Nothing that writes is repeated by itself. If the end is not known, the state is `Unknown`.
4. Never change a value in silence: not rounded, not cut, not converted.
5. No secrets in code, logs, errors, tests or documents.
6. No telemetry, and no network connection that the user did not ask for.
7. Do not copy code, texts or images from other products. Beekeeper Studio is GPL: nothing of it can be here.

## Native AOT

- No reflection over types that the compiler cannot see, no `dynamic`, no code generated while running.
- JSON with source generators. Avalonia with compiled bindings.
- Fix trimming and AOT warnings. Never hide them for a whole project.
- What works with `dotnet run` may fail in the native build. Check it there when a dependency or a driver changes.

## Memory

A result is never whole in memory. Rows go through `ResultStore`, and the interface only asks for the visible ones. Do
not make a list, a string or an object for each row or cell.

## Style

- Code, comments, errors and documents in English, with simple words. The interface is in English and Spanish: new texts
  go in `Localization/Texts.cs`, and all the languages must have them.
- Texts of the interface say what happens, without "we".
- Colors, sizes and controls come from `Design`. Look at each screen in light and dark, and use it only with the keyboard.
- The simplest thing that works. No interfaces, layers, options or projects for later.
- A comment says why. Do not describe what the code already says.
- Versions of packages only in `Directory.Packages.props`. A new dependency also goes in `THIRD-PARTY-NOTICES.md` and
  in `tools/licenses/build.sh`, which has to run again.

## When a change is finished

- [ ] Format, build and tests pass, and there is a test that fails without the change.
- [ ] It was seen working in the real application if it changes the interface.
- [ ] The documents that it makes false are corrected.
- [ ] You say what you did not test. "Not tested" is a good answer. "It should work" is not.

## Ask a person first

Publishing a version, making something public, pushing to a shared branch, changing the license, adding a paid service,
deleting data that you did not make, or weakening a rule of this file.
