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

## Read-only mode in MySQL and MariaDB

- The session and each query are in `READ ONLY` transactions. When connecting, KinSQL tries a harmless change and only
  goes on if the server refuses it.
- That mode only covers tables. `KILL`, `SET GLOBAL`, `INTO OUTFILE` or a second statement after a `COMMIT` get past it.
  So `ReadOnlyRule` accepts only one statement, that starts with a word that reads.
- **The strongest protection is still an account that can only read.** Use one for production.
