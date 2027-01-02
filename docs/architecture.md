# Architecture

One desktop process, made of a few modules. Decisions and their reasons are in [decisions](decisions/).

```
KinSQL.Desktop ──► KinSQL.Provider.MySql ───────┐
       │      ───► KinSQL.Provider.PostgreSql ──┼──► KinSQL.Core
       │      ───► KinSQL.Provider.Sqlite ──────┘         ▲
       └──────────────────────────────────────────────────┘
```

| Project | What it has | What it must not have |
|---|---|---|
| `KinSQL.Core` | Results, sessions, how SQL is read, what a provider has to do | Avalonia, database drivers |
| `KinSQL.Provider.*` | One database: connection, types, read-only rules | Avalonia, other providers |
| `KinSQL.Desktop` | Windows and controls, by feature | Driver types |

A provider has four parts: `DatabaseProvider` (its name and how to connect), `SqlDialect` (how it writes SQL and what is
read-only), `SqlSession` (setup, cancel and metadata) and `RowDecoder` (its types). `KinSQL.Desktop/Providers.cs` has the
list. What a session does is written once, in `KinSQL.Core`: transactions, cancel, deadlines and connecting again.

PostgreSQL sends every value as text, so all its types can be shown exactly as the server writes them. MySQL has a reader
for each type. In SQLite the type belongs to each value.

## The way of a row

```
driver ──► RowDecoder ──► RowWriter ──► ResultStore ──► ResultGrid
           value to text   bytes         pages            visible cells
```

- `ResultStore` keeps rows in pages of 64 KB. When a page is full it goes to `PageFile`, and at most 8 MB of the last
  pages used stay in memory.
- `PageFile` is a temporary file, encrypted with a key that is only in memory. Its limits are 4 GB for a result, 8 GB
  for all of them, and 1 GB that is always left free in the disk.
- `ResultGrid` has no control for each cell. It draws the text of the visible ones and asks for rows when it needs
  them.
- `ValuePanel` shows one value whole, or the record of its row. It reads it again from the `ResultStore` in the background, and asks
  the server nothing. `CellValue` says what it is. `ValueParts` divides its bytes (`TextParts`, `JsonParts`, `HexParts`), and only the
  part that is seen becomes a string. `JsonParts` validates with `Utf8JsonReader`, but it copies the bytes of each number and text
  instead of reading them, so nothing is rounded, sorted or lost. What is read is only shown if it is still the one that is selected.
- One thread adds rows and the interface reads them at the same time, so the first ones are visible at once.

## The window

- `MainModel` has the connections and the tabs. The screens only show models, and what is asked to the user goes through
  `IDialogs`, so the tests can use everything without a person.
- Each `QueryTab` has its own session. The explorer and the suggestions share another one, and `Catalog` remembers what
  it answered. There is a single `QueryView` for all the tabs, so an open tab costs little.
- `SqlSession.SearchAsync` finds tables, views, columns, keys, indexes and stored objects by a part of their name. Each provider asks its
  own lists with one query, in pages of 50, and nothing of it is kept in `Catalog`. A `FoundObject` has the object that it belongs to, with its
  schema, its type and its exact name, and that is what is opened. `Palette` shows them after an `@`. A new text cancels the search
  before, and an answer with an old number is thrown away. Another kind of object is a new `FoundKind` and a part of each query.
  MySQL and MariaDB are different: to list the triggers the server opens a file for each table, so `MySqlSession` keeps the names of
  routines, triggers, sequences and events and looks for the text in them. `PrepareSearchAsync` reads them when the palette opens, if
  they are older than 30 seconds, and `Catalog.Forget` throws them away.
- A `StoredObject` is a routine, a trigger, a sequence or an event. Its identity has the arguments, because PostgreSQL can have several
  functions with one name, and the table, because there two tables can have a trigger with the same name. `SqlSession.StoredKinds` says
  which ones a server has, and to ask for another one is an error, never an empty list. In `StoredDetails`, a definition that is null is
  one that the account cannot see. `StoredPage` shows one, and it has nothing that changes or runs it.
- A followed foreign key always opens its own `TableTab` (`IsFollowed`), with the session, the limits and the rules of any other table. So
  the tab where it started is never read again: its filters, its page, its scroll and its changes are still there. Its `Origin` says
  which one it was, and `MainModel.GoBack` goes there, whatever was seen in between, and then to the one before. In the other tabs,
  `GoBack` goes to the last one that was seen. If the tab of the origin is closed, the origin of that one takes its place.
- `SqlScanner` reads the text for the colors, the suggestions, the separation of statements and the read-only rule. Long
  texts are read in the background, and `SqlOutline` follows the changes in the meantime.
- `SqlParameters` finds the parameters with the same reader, only when something is going to run. `SqlQuery` has the text, the values
  and where they go, and each session makes its command with `CreateCommandWithValues`. For the rules, the statement is read with each
  parameter changed for a number (`Mask`), so a name cannot be taken for a word of SQL. `ParameterTexts` writes what is shown of the
  values. The reasons are in [0007](decisions/0007-parameters.md).
- `SnippetText` reads the places of a snippet. `SqlEditor.InsertSnippet` is the only way to write one, from the suggestions, the palette
  or the page.
- A `Connection` has at most one `SshTunnel`, that all its sessions share. Before opening a connection, the session asks
  the tunnel to be ready. It keeps its local port when it connects again.
- `Design` has the colors, the icons and the small controls that all the screens use (`Ui`, `DataList`). A screen does not
  choose colors or sizes by itself.
- `Pages` makes the page of each tab that is not a query. `TablePage` and the ones in `Tools` have a session of their own, that
  is closed with the tab.
- `SecretStore` has one version for each system. They call the system directly, without another program or library.
- `LocalData` is a SQLite database in the folder of the user. Passwords are taken out of any text before it is saved.

## Changing data

- `SqlDialect.Classify` says what a statement does. In case of doubt, it writes.
- `SqlSession.Writing.cs` has everything that changes data: one statement, a transaction, or a list of `RowEdit`.
- `EditableTable` finds the table and the key of a result from the text of the query, and writes the SQL of each edit.
  `RowEdits` keeps what the user changed and has not saved.

## Following a foreign key

- A `RowLink` is a foreign key seen from one of its two tables. It reads the values of a row (`Read`) and writes what the rows of the
  other table have to meet (`Find`), as normal filters of `TableRows`, or says why it cannot.
- `SqlDialect.KeyLiteral` writes each value in SQL with its exact type, like the filters do, and with the same comparison as the key. If
  the text of a result is not enough to know the value, it gives null, and nothing is asked. A new type of a database goes there.
- The keys of a table are a part of `TableDetails`. The ones of other tables (`SqlSession.ListReferringAsync`) are only asked when
  the user wants to see them. They can be stopped, and `Catalog` remembers only a whole list. Nothing counts the rows of each table.
- `RowLinks` is what the window does with them, from the grid, the keyboard and the panel, and `LinkChooser` asks which one.

## Tables and tools

- `SqlSession` reads what a table has (`TableDetails`), and `TableWriter` writes the SQL that changes it. The forms show that
  SQL, and it runs as any other statement: with the mode, the questions and the history.
- What only some databases have is said by the provider, and the window does not show the rest. SQLite has no sessions and no
  roles.
- `DiagramLayout` places the tables in columns, following their foreign keys, and `DiagramCanvas` only draws the visible ones.
- `BackupMaker` runs the program of the database, that has to be in the computer. The password goes in a variable of that process,
  because other users can see the arguments.

## Files

- `SqlSession.Transfer.cs` sends rows from the server to a `RowFile` (CSV, JSON, SQL or Excel) with the same decoders of the window, and
  without a `ResultStore`: there is one row in memory.
- `CsvReader` and `ScriptReader` read a file by parts. `RowInserter` makes the `INSERT` statements of a CSV.
- `TransferPlan` says where each column of a transfer between two tables goes, and `ColumnFit` whether it fits. `TransferCheck` reads the source
  without writing anything: `ValueCheck` looks at each value, and `RepeatedKeys` finds the repeated keys by sorting them by parts in encrypted
  pages. What the writing will have to follow is in [0008](decisions/0008-transfer-plan.md).
- Each export and import uses the session of its own tab, so the others can be used in the meantime.

## The installer

`tools/release/pack.sh` builds it with Velopack, in the system that it is for. In Windows the application goes to
`%LocalAppData%\KinSQL.Desktop`, which is deleted with it, and the data is in `%AppData%\KinSQL`, which is not. See
[releasing](releasing.md).

## The states of a query

| State | Meaning |
|---|---|
| Complete | All the rows arrived |
| Canceled | The server confirmed that it stopped |
| TooLarge | The space for temporary data ran out |
| Failed | The server or the connection reported an error |
| Unknown | The connection was lost before knowing how it ended |

A request to cancel is not a confirmation. If the server does not answer in 10 seconds, the connection is discarded and
the state is Unknown.
