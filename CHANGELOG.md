# Changelog

This file follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## Unreleased

### Added

- Read-only connections to MySQL, MariaDB, PostgreSQL and SQLite, enforced by the server.
- Results of any size with a fixed amount of memory, kept in an encrypted temporary file.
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
- Export a query or a table to CSV, JSON or SQL, of any size.
- Import CSV into a table and run files of SQL, with progress, cancel and a choice of what to do with errors.
- Installers for Windows and Linux. The application looks for updates only when it is asked to.
- Interface in English and Spanish.
