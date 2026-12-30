# 0002. One process with few modules

Date: 2026-12-29. State: accepted.

## Context

Many layers and projects make a small application harder to understand and change.

## Decision

A core, a project for each database and the desktop application. Contracts live in the core. A new project is created when
something needs it, not before. Providers are registered in code when the application starts.

## Consequences

- Somebody new can follow a query from the button to the driver in a few files.
- A problem in a driver can close the application, because there is no other process.
- It is reviewed if two screens need to share logic that belongs to none of them.
