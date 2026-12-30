---
name: measure
description: Measure memory and times of KinSQL with a large result and compare them with docs/performance.md. Use when a change touches results, the grid, a driver or startup, or when somebody asks about performance.
---

# Measure

1. Use a local test server, never one with real data. `tools/bench/orders.sql` makes the table.
2. Publish the native application. A Debug build says nothing about performance.
3. Run `tools/bench/measure.ps1` three times and use the median. Close other heavy programs.
4. Compare with the table in `docs/performance.md`. If something is more than 10 % worse, find out why before going on.
5. If the numbers change for a good reason, update the table with the date and the machine.

Report private memory, not only the working set. Say what was not measured.
