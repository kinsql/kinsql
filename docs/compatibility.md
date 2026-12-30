# Compatibility

Only what has been tested is here. "Not tested" does not mean that it fails.

## Databases

| Database | Minimum wanted | Tested | State |
|---|---|---|---|
| MariaDB | 10.0 | 11.8 | Read-only |
| MySQL | 5.7 | see the last run of the `servers` workflow | Read-only |
| PostgreSQL | 12 | | Planned for 0.1 |
| SQLite | 3 | | Planned for 0.1 |
| SQL Server | | | After 0.1. Its driver is not fully compatible with Native AOT |

## Systems

| System | State |
|---|---|
| Windows x64 | Tested by hand and with automatic tests |
| Windows ARM64, Linux x64 and ARM64, macOS | See the last run of the `platforms` workflow. Not used by hand |

## Known limits

- An application opened from the macOS Finder is always in English.
- Screen readers get the size of the result and the selected cell, not the whole table. Avalonia cannot describe one.
