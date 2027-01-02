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

## Changing data

- **The mode.** A connection is read-only until the user allows changes, and the window always shows it. Only a connection of
  development remembers it. The connection of the explorer never writes.
- **What runs.** Also with changes allowed, what looks like a read runs in a read-only transaction. If the server refuses it, the
  user is asked before running it as a change. The permission to write is given to one statement and taken away when it ends.
- **Reads inside a transaction of MySQL and MariaDB.** There the server cannot refuse what a function writes, and no text is enough to
  know that it only reads: a table can be a view that calls a function. So in production, or if the connection confirms its
  changes, **every** read is shown and confirmed while a transaction is open: when it runs alone or in a script, when it is exported, and
  when the rows are read again after saving edits. A very long text is shown only in part, and it says so with "…". A file of SQL is
  confirmed once, as a whole, with how many statements it has. Refusing it changes nothing, and the transaction stays open. In the other connections it is not asked:
  the notice of the open transaction says it. PostgreSQL and SQLite refuse the change also there, so they only ask about what they refused.
- **Questions.** In production, each change is shown and confirmed. In the other ones, only what deletes an object or changes
  all the rows of a table.
- **Parameters.** A name like `:customer` is sent apart from its value, so what is written in a value can never be SQL. Nothing runs until
  all the values are given. The rules above look at the statement with its parameters, and the question of a change shows the SQL and the
  values. See [Parameters](#parameters).
- **Snippets** are only text. Inserting one never runs anything.
- **Transactions.** `BEGIN`, `COMMIT` and `ROLLBACK` are followed, written or with the buttons. Other ways to control them are
  refused, and so is a statement that would save the open transaction in MySQL. An error undoes only its statement.
- **When the connection is lost:**

  | When | What is said |
  |---|---|
  | Before the statement is sent | It did not run |
  | While a statement that is saved by itself runs | Unknown |
  | With an open transaction | Lost: the server undoes it. Nothing else runs until the user knows it |
  | After asking to commit | Unknown |

  A new connection is never used as if it were the old one: if there were settings or temporary tables, it is said.
- **Procedures.** What they do is not known before. If one leaves a transaction open, the user sees it and decides. If it fails,
  its transaction is undone, and it is said that a part may be saved.
- **Which table.** The same session that read the rows says in which schema it finds the table, so a temporary table, or another
  search path, never sends an edit to another one.
- **Values.** The server can round a number or cut a date without an error. After writing, the row is read again, and what is
  different is said. This is not possible for a new row whose key is given by the server.
- **Editing rows.** All the edits are saved, or none. Before each one, the row is locked and all the cells that the user saw are
  compared, byte by byte. The SQL that is shown is exactly the one that runs. If the end is not known, the edits are not
  kept to be sent again: the rows are read, and they show what happened.
- **What cannot be undone.** Tables of engines without transactions, like MyISAM, cannot be edited in the grid. If a statement
  changes one and it is rolled back, it is said.

- **Structure.** The SQL of a form is shown while it is written, and it is the one that runs. To delete a table or a column that has
  data, its name has to be written. MySQL and MariaDB save each of these changes at once, so they cannot be undone together.

## Parameters

| How it runs | With parameters |
|---|---|
| A statement, a selection or the whole script | The values are asked once for all of it, before the first statement |
| How a query runs | The values are asked, and the plan is the one of those values |
| Export, **Run again** | It uses the values of that result, without asking again |
| Rows read again after saving edits | The same values of that result |
| Editing the rows of a result | It works as without parameters |
| A file of SQL | It does not run. The message says the first parameter and its line |

- **Types.** A whole number and an exact decimal keep all their digits. SQLite has no exact decimals: one that would change is refused before
  running. NULL is not the same as an empty text.
- **What cannot be a value**, like the name of a table, is refused by the server, and its error is shown.
- **A statement with parameters and also with the marks of the database**, `?` or `$1`, does not run.
- **Where the values are.** Only in memory, while the tab and its results are open. The history, the open tabs, the saved queries and the
  reports of errors have the SQL with the names.
- **Confidential values** are not shown in the questions. What the server repeats in an error or in a plan is also hidden, if it is written
  in a way that KinSQL knows. They can be seen in the rows, if the query returns them.
- **What the server sees.** PostgreSQL gets the values apart. In MySQL and MariaDB the driver writes them, escaped, in the text that it sends, so
  the list of processes and the logs of the server can have them. Any database can write in its logs the values that it gets.

## Sessions and roles

- A connection that only reads sees the sessions of the server, and cannot stop the query or the session of another one. The page says
  that the changes have to be allowed first, with the same step as for any other change. The button is not there, and the session refuses it too.
  A query that is written on purpose can still find a way in PostgreSQL, if the account has that permission: see [Read-only mode](#read-only-mode).
- With the changes allowed, a question names the server and the session, and closing a session needs a click, not only the Enter key. Before the
  order is sent, it is checked that the connection still allows changes and that nobody closed it in the meantime. If not, nothing is sent. What
  that session had not saved is undone by the server.
- Stopping the own query in its tab is always possible.
- Permissions only change when the connection allows changes. What a role has because of another role, or because it owns the table,
  is shown and not changed there.
- **Passwords of roles.** PostgreSQL gets only the SCRAM verifier, never the password. MySQL and MariaDB need the password itself:
  if the connection is not encrypted, it is said before. It is never shown or saved in the history.

## Copies

- A copy is written with another name and gets its own at the end, after checking it. If it fails, what was there stays.
- **A copy is not encrypted**, and it has everything. It stays where the user chose, and KinSQL only remembers where.
- Restoring needs a connection that allows changes, and the name of the database has to be written.
- A `.dump` file of PostgreSQL is restored whole or not at all. A file of SQL cannot promise that in MySQL and MariaDB: if it stops,
  a part stays. It is said before starting, and at the end with how many statements were saved. In SQLite the whole file is replaced.
- The files of SQL are run by KinSQL and not by `psql` or `mysql`, because those can also run programs of the computer.

## Exporting and importing

- **Exporting a result** asks which rows:
  - **Loaded rows**, the first choice, writes the rows that were already read. The server is not asked for anything. If the result is
    not complete, because it was canceled, failed or had no more space, or because a table is seen by pages, the question says it.
    The file has only those rows, and nothing in it says that there are more.
  - **Run again** sends the query to the server another time and writes all its rows straight to the file. They are the data of that
    moment and not the ones of the screen. It is not offered for a statement that could change something.
- A table that is exported from the explorer is always read at that moment, whole.
- **Edits that are not saved are not in the file**, with any of the two. The question says it.
- The file is written with another name that ends in `.part`, and gets its own at the end. If it fails or is canceled, no file is
  left, and the one that was there is not touched. If KinSQL is closed by force, the `.part` file can stay.
- **Exported files are not encrypted.** They have what the query has, in the clear, where the user chose.
- **A value saved from its panel** is the one of the screen, byte by byte, also if it is an edit that is not saved yet. It is written with
  another name too, and it is not encrypted.
- **Before importing**, a file of SQL is read whole without running anything. The question says how many statements it has, and
  how many delete an object or change a whole table. The file is locked, so what runs is what was read.
- **All or nothing** is the first choice. It is not offered if the server would save something in the middle, like `CREATE TABLE` in
  MySQL or a table without transactions.
- **Keeping the good rows** is only for CSV. What the server refuses goes to a new file, next to the first one, with its line and the
  reason. For a file of SQL the other choice is to stop at the first error, and what was done stays.
- **When the connection is lost**, nothing is sent again. It is said how much is saved for sure, and what is not known.
- A file of SQL can do anything that the user can. Only run the ones that you trust.
- Orders of the `mysql` and `psql` programs, like `source` or `\connect`, stop the file: they are not SQL.

## Checking a transfer

It says how the rows of a table or of a query would go to another table. **It writes nothing, and this version cannot do the transfer.**

- The source and the destination are read in sessions that the server keeps read-only, also if their connections allow changes. It is not
  a transaction that is undone: that would run triggers and move counters. The tests compare the rows, the counters and the next automatic number.
- **What cannot be the destination:** a connection that only reads, a server or an account that only reads, a table without permission to
  insert, a view, and the table of the source. The server says if two connections are the same place, whatever their names are.
  A replica says that it is another server.
- If a query names the destination among other tables, it is warned. If a view hides it, KinSQL does not know it.
- **A column that would lose something** is not accepted until its box is marked: rounded decimals, a time or a time zone that is lost, zeros at
  the start. Types that cannot be converted are refused.
- **All or nothing** would undo everything with the first error. **Leaving out the rows that fail** would save the others by parts, and with more
  than the limit it would stop, and what was saved would stay. A row whose key already exists fails.
- **What is checked:** NULL, limits, lengths, precision, encoding and lists of values, in each row; keys that are repeated in the source; and whether
  the first 100,000 keys of each unique key are in the destination. What was not looked at is listed in the result.
- **What is never known:** whether foreign keys, other constraints, triggers and permissions of each row would let it in, and what others
  change in the meantime. So the result does not say that it will go well.
- Among the rows of the source, only identical keys count as repeated. The destination could also take as equal `Ana` and `ana`, and it is said.
- It follows the limit of time of the queries, and it can be stopped. Then the result says that it is partial, and how many rows were read.
- The rows do not stay in memory. The keys that are compared go to temporary files that are encrypted, and are deleted at the end.

## Updates

- Nobody looks for a version without the user asking for it, with the button or with a preference that starts turned off. Then the application connects to GitHub, and nothing else.
- What is downloaded comes from GitHub with TLS, and its checksum is compared with the one that GitHub gives. The files are not
  signed yet, so this does not protect if somebody takes the account of the project.
- It is downloaded alone only if the user chose it, and installed only when the user asks for the restart, after closing what is open with its usual questions.

## What is written in this computer

- Connections, preferences, where the copies are, open tabs, saved queries, snippets and the history: the last 5,000 queries, for 90 days if
  the user does not choose another time. The other users of the computer cannot read that folder, but it is not encrypted.
- Passwords and passphrases only go to the store of the system: Credential Manager in Windows, the keychain in macOS and
  the Secret Service in Linux. They are saved after they worked, if the user leaves the box checked. If there is no store,
  they are asked for each time.
- The keys of the SSH servers that were accepted. The `known_hosts` file of OpenSSH is read, and never written.
- The strings that follow words like `PASSWORD` or `IDENTIFIED` are changed for `***` before saving a text. A password
  in another place, like the values of an `INSERT`, cannot be recognized.
- A snippet that seems to have a password is not saved, and it is said.
- If the local data is damaged or was made by a later version, it is not changed or deleted, and nothing is saved.
- There is no file with a log of the queries or of the errors.

### Working with sensitive SQL

The text of a query can have data of people. In **Preferences**, **Privacy**:

- **Query history** in **Not kept**. Nothing that runs is written down, if it ends well, fails or is canceled.
- **Recover the open tabs** turned off. What is written in a tab is not saved, so it is lost when KinSQL is closed.

Turning them off also deletes what was already saved, at once and from the bytes of the file, not only from what is seen. The same
happens with **Clear history**, with a saved query or a snippet that is deleted and with **Delete everything**, that does not close the queries
that are open. What is deleted by itself, like an old query or a tab that is closed, can leave pieces in the file until one of these is
used. With more than one KinSQL open, close the others: each one goes on with the preferences that it had when it started.

This stays anyway, and it is **not encrypted**:

- The queries and the snippets that the user saved with a name, until they are deleted.
- Copies and exported files, where the user chose, and the files with the rows that were refused when importing.

KinSQL cannot delete what other programs kept: copies of the folder made by the system, or what the disk still has of a file that was
deleted. For that, encrypt the disk.

## The way to the server

- **TLS.** A new connection checks the certificate: who signed it, its dates and its name. An authority of the user is taken
  instead of the ones of the system, not added to them. Through a tunnel, the name that is checked is the one of the
  database and not the one of the tunnel.
- **SSH.** The first time, the key of the server is shown and has to be accepted. If it changes, there is no connection until
  the user forgets the old one: it is not a question that can be answered in a hurry.
- The tunnel listens only in this computer, but any program of this computer can reach it while it is open. The
  database still asks for its password.

## Read-only mode

**In all the databases:** each query runs in a transaction that cannot change anything. When connecting, KinSQL checks that
the server refuses changes, and only goes on if it does. `SqlDialect` accepts only one statement at a time, that starts
with a word that reads.

**MySQL and MariaDB**

- A read-only transaction only covers tables. `KILL`, `SET GLOBAL`, `INTO OUTFILE` or a second statement after a `COMMIT` get past it.
  The text is refused if it has any of them, or a comment that the server runs.
- It cannot be started inside a transaction that can write. What happens there is in [Changing data](#changing-data).

**PostgreSQL**

- A read-only transaction lets some functions run that change the server, like `pg_terminate_backend` or `lo_export`. The
  known ones are refused by their name, and also the ones that run the SQL of a text. Functions of extensions or of the user are not known.

**SQLite**

- The file is opened without permission to write, and `query_only` covers any other. `ATTACH` and the `PRAGMA`s that
  change something are refused.

Following a foreign key only reads: it opens the rows of a table with a filter, in the same kind of session and with the same limits.

**The strongest protection is still an account that can only read.** Use one for production.
