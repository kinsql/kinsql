# 0003. Results in encrypted temporary pages

Date: 2026-12-29. State: accepted.

## Context

A result can be larger than the memory of the computer, and has data of production.

## Decision

Rows are kept as bytes in pages of 64 KB. At most 8 MB of a result are in memory. The rest is in a temporary file,
encrypted with AES-GCM and a key that never leaves memory. The limits are 4 GB for a result and 8 GB for all of them.

## Consequences

- Memory does not depend on the number of rows.
- What a crash could leave in the disk cannot be read.
- A large result needs free space in the disk, and reading a page again costs a little.
- Sorting or filtering a result in the application is not free: it would need to read all of it.
