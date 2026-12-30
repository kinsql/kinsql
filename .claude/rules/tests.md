---
paths:
  - "tests/**"
---

# Tests

- The name says the behavior: `NumbersAreNeverCut`, not `TestGrid1`.
- Test what a user would notice. Do not test private details or what the compiler already checks.
- Tests that need a server are skipped without it. Never replace the server with a fake one to say that it works.
- Tests that write only accept a server of this computer. Do not weaken `TestServer`.
- No fixed waits to make a test pass. Wait for the condition, with a limit.
- Limits of time are wide: they find a serious change in any machine. Real measurements are made with `tools/bench`.
