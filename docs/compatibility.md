# Compatibility

Only what has been tested is here. "Not tested" does not mean that it fails.

## Databases

| Database | Minimum wanted | Tested | State |
|---|---|---|---|
| MariaDB | 10.0 | 10.6, 11.8 | Tested reading and writing |
| MySQL | 5.7 | 5.7, 8.4 | Tested reading and writing |
| PostgreSQL | 12 | 18.1 in Windows. Others, see the last run of the `servers` workflow | Tested reading and writing |
| SQLite | 3 | The one included with KinSQL | Tested reading and writing |
| SQL Server | | | After 0.1. Its driver is not fully compatible with Native AOT |

Copies use the programs of each database. Tested with `pg_dump` 18.1 and `mariadb-dump` 11.8.10 in Windows. For the ones of the
other versions, see the last run of the `servers` workflow. Not tested: copies through an SSH tunnel.

## Systems

| System | State |
|---|---|
| Windows x64 | Tested by hand and with automatic tests. Installed, updated and uninstalled |
| Windows ARM64, Linux x64 and ARM64, macOS x64 and ARM64 | The tests pass, and the packaged application starts (2026-12-30). Not used by hand |

## The way to the server

| What | Tested |
|---|---|
| SSH with a key, a key with passphrase and a jump server | OpenSSH in Windows and Ubuntu |
| SSH with a password and with the agent | OpenSSH in Ubuntu |
| Password store | Windows, and GNOME Keyring in Ubuntu. macOS, see the last run of the `platforms` workflow |
| Certificates of an own authority | The four databases with a server |

## Known limits

- An application opened from the macOS Finder starts in English. The language can be chosen in the preferences.
- Screen readers get the size of the result and the selected cell, not the whole table. Avalonia cannot describe one.
