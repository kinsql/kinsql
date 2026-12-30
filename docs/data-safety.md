# Data safety

People use this with databases of production. These rules come before any feature.

1. **A connection starts as read-only, and the server enforces it.** Looking at the text of a query is a second
   barrier, never the only one. If the server cannot refuse changes, no connection is made.
2. **Nothing that writes is repeated by itself.** If the connection is lost during a write or a commit, the state is
   Unknown and the user is told.
3. **An edit changes exactly the row that was seen.** It needs a primary key, or a unique one without nulls. It compares
   the original values, and if it does not affect one row, everything is undone.
4. **Values are never changed in silence.** Not rounded, not cut, not converted. What does not fit is said.
5. **No secret in the clear:** not in the disk, not in logs, not in reports. Certificates and SSH hosts are verified.
6. **Temporary data is encrypted, limited and deleted**, also when the process is killed.
7. **Tests that write only accept a server of the same computer**, and only databases that they made.

Rules 2 and 3 are for features that do not exist yet: today KinSQL cannot write.

## What is written in this computer

- Connections, open tabs, saved queries and the last 5,000 queries of the history. Only the user can read that folder.
- The strings that follow words like `PASSWORD` or `IDENTIFIED` are changed for `***` before saving a text. A password
  in another place, like the values of an `INSERT`, cannot be recognized.
- If the local data is damaged or was made by a later version, it is not changed or deleted, and nothing is saved.

## Read-only mode

**In all the databases:** each query runs in a transaction that cannot change anything. When connecting, KinSQL checks that
the server refuses changes, and only goes on if it does. `SqlDialect` accepts only one statement at a time, that starts
with a word that reads.

**MySQL and MariaDB**

- A read-only transaction only covers tables. `KILL`, `SET GLOBAL`, `INTO OUTFILE` or a second statement after a `COMMIT` get past it.
  The text is refused if it has any of them, or a comment that the server runs.

**PostgreSQL**

- A read-only transaction lets some functions run that change the server, like `pg_terminate_backend` or `lo_export`. The
  known ones are refused by their name. Functions of extensions or of the user are not known.

**SQLite**

- The file is opened without permission to write, and `query_only` covers any other. `ATTACH` and the `PRAGMA`s that
  change something are refused.

**The strongest protection is still an account that can only read.** Use one for production.
