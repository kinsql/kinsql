# Compatibility

Only what has been tested is here. "Not tested" does not mean that it fails.

## Databases

| Database | Minimum wanted | Tested | State |
|---|---|---|---|
| MariaDB | 10.0 | 10.6, 11.8 | Tested reading and writing |
| MySQL | 5.7 | 5.7, 8.4 | Tested reading and writing |
| PostgreSQL | 12 | 12, 18 | Tested reading and writing |
| SQLite | 3 | The one included with KinSQL | Tested reading and writing |
| SQL Server | | | After 0.1. Its driver is not fully compatible with Native AOT |

Copies use the programs of each database. Tested with `pg_dump` 12 and 18, `mysqldump` 5.7 and 8.4, and `mariadb-dump` 10.6 and
11.8, each one with the server of its version, and with `mysqldump` through an SSH tunnel.

Some servers accept orders that they do not follow, so KinSQL does not offer them: descending indexes before MySQL 8.0 and MariaDB
10.8, and `CHECK` before MySQL 8.0.16 and MariaDB 10.2. MySQL before 8.0.18 explains a query, but does not measure it, and MySQL 5.7
has no roles.

## Parameters

The names, the types and NULL are tested with SQLite, MySQL 5.7 and 8.4, MariaDB 10.6 and 11.8, and PostgreSQL 12 and 18.

MariaDB does not write well the plan of a query with double quotes inside a text, so that plan is not shown.

## What a search finds

The search of the whole connection (`Ctrl+P`) asks the server with the account of the connection, so it only finds what that account
can see. Something that is not found can exist.

| Database | What is not found |
|---|---|
| MySQL, MariaDB | Tables and columns without any permission, and the indexes of a table when there is only permission for some of its columns. The databases of the system |
| PostgreSQL | It shows the names of everything, also without permission to read it. Not found: partitions, apart from their table, and the schemas of the system |
| SQLite | The primary, unique and foreign keys, because SQLite gives them no name. Attached databases |

In PostgreSQL the index of a key is found as the key. Without the rules of Unicode (ICU) in the server, capitals with accents follow the
rules of the database. Comments are not searched yet.

In MySQL and MariaDB, a routine, a trigger, a sequence or an event that another program made is found the next time that the search
opens, if at least 30 seconds passed. Refreshing the explorer finds it at once.

## Functions, procedures, triggers, sequences and events

They are only read. A kind that the database does not have is not in the explorer.

| Database | What is shown | What is not shown |
|---|---|---|
| MySQL | Functions, procedures, triggers and events | Loadable functions |
| MariaDB | The same, and sequences since 10.3 | Packages and loadable functions |
| PostgreSQL | Functions, procedures, triggers and sequences. The aggregates and window functions are among the functions, with a mark | The routines of extensions and the ones that the server makes for a type, the triggers that it makes for foreign keys and for each partition, and event triggers |
| SQLite | Triggers | Temporary triggers, and the ones of attached databases |

What an account without all the permissions sees:

- MySQL and MariaDB show a routine to who can run it, and not its text. The page says it, and shows the rest. They do not say that a
  trigger or an event exists without its permission, so an empty list says "Nothing that this account can see".
- PostgreSQL shows the definition of everything. The last number of a sequence needs a permission, and the page says it.

PostgreSQL does not give the text of an aggregate or of a sequence, so KinSQL writes it from the catalog. The tests make both again
from that text, and compare them. It has no owner, no permissions and no comment.

Tested with MySQL 5.7 and 8.4, MariaDB 10.6 and 11.8, PostgreSQL 12 and 18, and SQLite (2027-01-02).

## Systems

| System | State | What was seen |
|---|---|---|
| Windows x64 | Supported | Tested by hand and with automatic tests. Installed, updated and uninstalled |
| Windows ARM64, Linux x64 and ARM64 | Preview | The automatic tests pass, and the packaged application starts (2026-12-31) |
| macOS x64 and ARM64 | Experimental | The same (2026-12-31). It is not signed or notarized |

- **Supported**: a person installs it and works with it before each version is published.
- **Preview**: only machines have tested it. Nobody has worked with it, so there can be errors that nobody has seen.
- **Experimental**: the same as a preview, and its package is not finished: it is not signed or notarized.

"The packaged application starts" is only that: a machine without a person opened it, and it was still running some seconds later.
It does not say that connecting, editing or updating works there.

## The way to the server

| What | Tested |
|---|---|
| SSH with a key, a key with passphrase and a jump server | OpenSSH in Windows and Ubuntu |
| SSH with a password and with the agent | OpenSSH in Ubuntu |
| Password store | Windows, and GNOME Keyring in Ubuntu. macOS, see the last run of the `platforms` workflow |
| Certificates of an own authority | The four databases with a server |

## Known limits

- An application opened from the macOS Finder starts in English. The language can be chosen in the preferences.
- While a screen reader, or any program that reads the window, is working, Windows keeps parts of the pages that were closed. Opening 360
  tables one after another took 0.5 GB, and then it stopped growing. Without one, it does not grow. It is an error of Avalonia 12.2.2 (its issue
  23093), corrected there and not published yet.
- Screen readers get the size of the result and the selected cell, not the whole table. Avalonia cannot describe one.
