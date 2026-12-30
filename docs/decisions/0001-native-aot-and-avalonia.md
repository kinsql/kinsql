# 0001. C#, Avalonia and Native AOT

Date: 2026-12-29. State: accepted.

## Context

A desktop SQL client for Windows, Linux and macOS has to start quickly and use little memory with large results. An
earlier prototype with a web view kept whole results in memory and could not be used with a million rows.

## Decision

C# with Avalonia for the interface, distributed as a native executable with .NET Native AOT.

## Consequences

- One small process, with no browser and no runtime to install.
- Each system is built in that system.
- Dependencies must work without reflection. This leaves out some libraries, and the SQL Server driver for now.
- Plugins cannot be .NET libraries loaded while running.
