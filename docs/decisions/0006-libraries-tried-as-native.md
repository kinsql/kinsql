# 0006. Libraries tried as native code

**Date:** 2026-12-29 · **State:** accepted

## Context

Four parts that KinSQL needs come from other projects. Each one was published with Native AOT and used for real in
Windows x64 before depending on it.

## Verdicts

| Library | Verdict | What was seen |
|---|---|---|
| AvaloniaEdit 12.0.0 | **Used** | No warnings. A script of 10 MB opens in 0.2 s and a key takes 7 ms (median) and 28 ms (95 %). It works with `InvariantGlobalization`. Its styles have to be included from XAML, not from code |
| SSH.NET 2026.0.1 | **Used** | No warnings. Connects with an Ed25519 key, a tunnel works, and a host key that is not the expected one is refused |
| Velopack 1.2.161 | **Used** | No warnings. Installed, updated (2 KB of difference) and uninstalled a test application without leaving anything |
| SqlClient 8.0.0 | **Not yet** | See below |

SqlClient connects and reads a million rows in 1.1 s, but:

- It does not work with `InvariantGlobalization`, so the whole application would have to carry the data of all cultures.
- It gives warnings of trimming and AOT that would have to be hidden.
- `hierarchyid`, `geometry` and `geography` fail, because they load a library while running.
- It brings a version of `Microsoft.Bcl.Cryptography` with a known vulnerability, which would have to be replaced by hand.

SQL Server is not in 0.1. When its turn comes, this is tried again with the version of that moment.

## Consequences

- The editor, the SSH tunnel and the updates do not have to be written.
- What was not tried: the same in Linux and macOS, and an SSH agent. Each one is tested when it is added.
