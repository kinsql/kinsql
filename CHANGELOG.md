# Changelog

This file follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## Unreleased

### Added

- A panel with the whole value of the selected cell, next to the rows of a query or of a table. It opens with its button, with
  "See the whole value" in the menu of a cell, or with Ctrl+I, which can be changed. It says if the value is NULL, an empty text, only
  spaces, a text, a JSON or binary. A JSON is seen with indentation, or as it was received, and its numbers, its keys and
  their order never change. Binary is seen in hexadecimal. A large value is seen by parts, and it is always said which part it is.
- The same panel shows the whole record: all the columns of the selected row, one below another.
- The value of the panel can be copied as it is, copied as it is seen, or saved in a file. Nothing is asked to the server.
- Search the whole connection without opening the explorer, with `Ctrl+P`, with an `@` in the palette, or with Enter in the box of the
  explorer. It finds tables, views, columns, keys and indexes by a part of their name, says which table each one belongs to, and opens
  it there. The server does the search, so it finds only what the account can see.
- From the rows of a table, go to the row that a foreign key refers to, and to the rows of other tables that refer to one. The cells of
  a key have a small sign to press, and it is also in the menu of the cell, in the record of the panel, and in `F4` and `Shift+F4`. With
  several keys, each choice says its table, its schema and its columns. Keys of several columns, to another schema or to the same table
  work too. The rows open in a tab of their own, so the other tabs keep their filters and their changes.
- If a key has a NULL, or its value cannot be compared exactly, it is said, and no row is shown.
- `Alt+Left` goes back to the tab that was seen before (`Ctrl+Option+Left` in macOS). From the rows that a key gave, it goes back to the
  row where it started, with the same filter, page and scroll. `Alt+Right` undoes it. All of them can be changed in the preferences.
- Functions, procedures, triggers, sequences and events, in the explorer, in the search and in a page with their definition and what the
  server says of them. A kind that the database does not have is not shown. If the account cannot see a definition, the page says so,
  and if an empty list can be because of the permissions, it says that too. They are only read: the definition can be opened in a new
  query, and nothing runs by itself.
- Parameters in the queries: `:name`, written the same in all the databases. Before running, explaining or exporting, KinSQL asks for the
  value and the type of each one: text, whole number, exact decimal, date, date and time, true or false, or NULL. They are sent apart from
  the SQL, and remembered only while the tab is open. A value can be marked as confidential, and then it is not shown in the questions,
  the errors or the plan. A name after `:` is a parameter only where a value can be written, and the preferences can turn it off.
- Snippets: pieces of SQL with a name, for one engine or for all. They are inserted from the suggestions of the editor or from the palette,
  and the key Tab goes through the places to fill, written `${name}`. They are made in **History**, **Snippets**, and nothing runs when one
  is inserted.
- Check a transfer: how the rows of a table or of a query would go to a table that exists, in a connection of the same engine. It opens from
  the menu of a table, from the result of a query and from the palette. It shows both ends, which columns fit, which can fail and which lose
  something, and what the destination has: keys, defaults, triggers. Then it reads the source and says which rows would fail and why, and what
  cannot be known. **This version only checks: it writes nothing**, and it has no button to write.

### Changed

- Enter in the box of the explorer searches in the server, and not only in what was already read.
- A new shortcut does not work if its keys were already given to something else.
- In PostgreSQL, a foreign key to a table with partitions is shown once, and not once more for each partition.
- **Delete everything** also deletes the snippets.
- Before running a script of several megabytes, the window does not stop while the script is read.

### Fixed

- In MySQL 5.7, a query that was canceled while the server ordered its rows was shown as failed, and not as canceled.
- In MariaDB, explaining a query with a text that has a quote, like `'it''s'`, gave an error.
- A screen reader says the name of each suggestion of the editor.

### Known limits

- The check of a transfer never says that it will go well. Foreign keys, other constraints, triggers and what others change are not known without
  writing. In the destination it looks for the first 100,000 keys of each unique key. MySQL and MariaDB count as two engines.
- A file of SQL with parameters does not run: it says which one it found, and in which line. It can be opened in the editor.
- In MariaDB, a query with double quotes inside a text still cannot be explained, because the server writes its plan wrongly.
- In MySQL and MariaDB the driver writes the values inside the text that it sends, so the server can show them in its own logs.

### Fixed

- A sequence of MariaDB was shown as if it were a table, also in the model and in the statistics.

## 0.1.0-beta.2 - 2027-01-01

Only corrections, most of them about production and privacy. **Only for databases of development and tests.** Windows x64 is the one that is supported.

### Known limits

- The ones of `0.1.0-beta.1` are the same, except those that are corrected here. It has not been tested for eight hours without stopping, and the
  installer is not signed.
- In production, with a transaction open in MySQL or MariaDB, each query asks before it runs, also `SELECT 1`. A script asks once.
- An update that is stopped in the middle was tried, but not in the exact moment in which the files are changed.

### Changed

- In MySQL and MariaDB, with a transaction open, every query that looks like a read is confirmed before it runs, if the connection is of
  production or confirms its changes. The server cannot refuse there what a function writes, and before it ran without asking. It is
  also asked in scripts, when exporting, and when the rows are read again after saving edits.
- A connection that only reads cannot stop the query or the session of another person any more. It still sees them, and says that the
  changes have to be allowed first. The question now names the server, and nothing is sent if the connection changed in the meantime.
- In PostgreSQL, a connection that only reads also refuses the functions that run the SQL of a text, like `query_to_xml`, and the names
  written with `U&"…"`: they could hide a function that stops a session.
- The documents explain the two ways to export, how to work with sensitive SQL, which versions get corrections, and what "supported",
  "preview" and "experimental" mean. Vulnerabilities can also be reported in private in GitHub.

### Fixed

- Turning off the history or the recovery of the tabs, and clearing the history, hid what was saved but did not take it at once out of
  the file of the local data. Now it does, also when a saved query is deleted and with **Delete everything**.
- If KinSQL was closed by force, or there was another one open, the tabs could stay in that file after turning off their recovery.
- The texts about exporting, the history and the local data say what really happens.

## 0.1.0-beta.1 - 2026-12-31

The first version that anybody can download. It does the same as `0.1.0-alpha.1`, with two corrections. **Only for databases of development and tests.** Windows x64 is the one that is supported.

### Known limits

- It has not been tested for eight hours without stopping. The longest time was 2 hours and 43 minutes, without errors.
- Nobody has used it for weeks yet, and not in a computer with 8 GB.
- The installer is not signed, so Windows warns before it runs. Compare its checksum with `SHA256SUMS-win-x64`.
- Windows ARM64 and Linux are a preview: their tests pass and the application starts, but nobody has worked with it. macOS is
  experimental, and it is not signed.
- When another program reads the window, like a screen reader, the pages that are closed stay in memory, about 2 MB each one. After
  360 tables it was 0.5 GB. It is an error of Avalonia (its issue 23093) that is corrected there, but not in a published version yet.
- The limits of `0.1.0-alpha.1` with results, MySQL, MariaDB and sessions are the same. There is no SQL Server.

### Fixed

- The file of the history, the tabs and the preferences could stay open for some seconds after it was closed. Nothing was lost.
- With big letters, the long name of the version of some servers was under a button in the tools.

## 0.1.0-alpha.1 - 2026-12-30

The first version. **Only for databases of development and tests.** Windows x64 is the one that is supported.

### Known limits

- Nobody has used it for long, and not in a computer with 8 GB.
- The installer is not signed, so Windows warns before it runs.
- Windows ARM64 and Linux are a preview: their tests pass and the application starts, but nobody has worked with it. macOS is
  experimental.
- It cannot find its own updates while the repository is private. A new version is installed over the one before, and the data stays.
- A result stops at 4 GB in the disk, all of them at 8 GB, or when less than 1 GB is free. It says that it is not complete.
- In MySQL and MariaDB:
  - With a transaction open, a `SELECT` that calls a function that writes is run without asking. The window says it while the
    transaction is open. It can still be undone.
  - A file of SQL that stops leaves saved what was already done. It is said before and after.
- A connection that only reads can still stop the session of another person. It asks first, and says so.
- A program that reads the screen makes Windows keep parts of the pages that were closed: in the measurement, up to 0.6 GB.
- There is no SQL Server.

### Added

- Read-only connections to MySQL, MariaDB, PostgreSQL and SQLite, enforced by the server.
- Results of up to 4 GB with a fixed amount of memory, kept in an encrypted temporary file.
- Cancel, which says whether the server confirmed that it stopped.
- Several tabs and connections, each tab with its own connection to the server.
- Explorer of schemas, tables and columns, that asks only for what is opened.
- Editor with colors, suggestions with the real names of the server, and scripts with several results.
- Tabs, saved queries and history, that stay in this computer. Nothing runs again when the tabs come back.
- Passwords in the store of the system: Windows, macOS and Linux. Without one, they are asked for each time.
- SSH tunnels with a key, a password or the agent, also through a jump server. Unknown servers have to be accepted and a
  changed key stops the connection.
- Certificates of an own authority and of the user.
- Notices when the network forgot a connection, like after the computer slept.
- Changes, only when the connection allows them: statements, transactions, and rows edited in the results. The SQL is shown
  before saving, and a row that somebody else changed is not overwritten.
- Export a query or a table to CSV, JSON, SQL or Excel, without passing through the memory or the limit of the results.
- Import CSV into a table and run files of SQL, with progress, cancel and a choice of what to do with errors.
- Installers for Windows and Linux. The application looks for updates only when it is asked to.
- Interface in English and Spanish, light and dark, with its own size, density and keyboard shortcuts.
- A page for each table: its rows with filters and order, its structure, its indexes and the SQL that makes it.
- Create and change tables, columns, indexes, constraints and views. The SQL is always shown before it runs.
- Tools for the server: its sessions, how much it holds, how it runs a query, its roles and permissions, and a drawing of
  how the tables are joined.
- Copies of a database with `pg_dump`, `mysqldump` or `mariadb-dump`, and of SQLite without any program. They are restored from
  the same page.
- Import connections from other programs. Their passwords are not read.
