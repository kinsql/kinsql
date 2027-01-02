# 0008. A transfer is a plan that is checked before it writes

Date: 2027-01-02. State: accepted.

## Context

Moving rows from a table or a query to a table that already exists can lose data without an error: a number that is rounded, a time that is
cut, a row that goes in twice. With a million rows, something can also fail in the middle, and the user has to know exactly what is in the
destination. This is done in steps. First there is a plan and a check, that write nothing. The writing comes later and follows the same plan.

## Decision

**The plan** has the two ends, where each column goes, what is accepted to be lost, and what to do with the rows that fail. It is not valid if:

- the destination only reads, because of its connection, its server or its account, or it is not a plain table;
- both ends are the same table. The server says which one it is: two connections can have different names and be the same;
- a column would lose something and nobody accepted it for that column.

**The engines are the same** in both ends, and MySQL and MariaDB are two. They share names of types that are not the same: JSON is a type in
one and a text in the other, the last TIMESTAMP is not the same year, and each one has types and collations that the other lacks.

**The check** reads the source in a session that only reads, looks at each value, and looks for the keys in the destination also only with
reads. It is not a transaction that is undone at the end: triggers and counters have effects that are not undone. So it never says that the
transfer will go well, and it says what it cannot know.

**A plan** goes through these states: `planned`, `checked`, `running`, and then `complete`, `stopped` or `unknown`. A check is of a moment: it does
not allow anything, and the writing checks each value again. **Each row that was read** is in only one of these:

| Row | What it means | Can it be sent again |
|---|---|---|
| Inserted | The server confirmed that it saved the batch with this row | No |
| Rejected | KinSQL or the server refused this row, and nothing of it stays. It is kept with its reason | After correcting it |
| Pending | It was not sent, or its transaction was undone before asking to save it | Yes |
| Uncertain | The server was asked to save its batch, and the answer did not arrive | Never by itself. First it has to be looked for by its key |

Read rows = inserted + rejected + pending + uncertain. At most one batch is uncertain, because nothing else is sent until it is known.

**If a row fails**, there are two choices:

- *All or nothing*: one transaction. The first error, or a cancel, undoes everything, and all the rows are pending again. It is not offered for
  tables that cannot undo.
- *Leave it out*: each batch is saved by itself. After more rejected rows than the limit, or a cancel, it stops. The batches that were saved stay.

A row with a key that already exists fails, like any other. Updating or skipping it is another decision.

## Consequences

- The writing has to keep what the plan says is exact: the strict mode and `NO_AUTO_VALUE_ON_ZERO` in MySQL and MariaDB, the same time zone in the two
  sessions for a TIMESTAMP, and in SQLite the type of each value and not the one of its column.
- KinSQL refuses a value before the server does, also where the server would round or cut it. The user hears about it before, but a text that a
  server would understand, like `tomorrow` for a date, is refused.
- The columns of a query do not say their lengths, so more of them are marked as something that could fail.
- The source is read twice: once for the check and once for the transfer. In between, it can change.
- It is reviewed when the two engines can be different.
