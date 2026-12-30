# Architecture

One desktop process, made of a few modules. Decisions and their reasons are in [decisions](decisions/).

```
KinSQL.Desktop ──► KinSQL.Provider.MySql ──► KinSQL.Core
       └────────────────────────────────────────┘
```

| Project | What it has | What it must not have |
|---|---|---|
| `KinSQL.Core` | Results, the states of a query | Avalonia, database drivers |
| `KinSQL.Provider.*` | One database: connection, types, read-only rules | Avalonia, other providers |
| `KinSQL.Desktop` | Windows and controls, by feature | Driver types |

There is no project for contracts yet: they will be in `KinSQL.Core`, and will come with the second database.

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
- One thread adds rows and the interface reads them at the same time, so the first ones are visible at once.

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
