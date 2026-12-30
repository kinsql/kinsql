---
name: new-adr
description: Write a decision record in docs/decisions. Use when a decision about architecture, dependencies or data safety has been made and would be hard to change later.
---

# Write a decision

Only for something that was already decided by a person. A proposal goes in an issue.

1. Take the next number in `docs/decisions/` and create `NNNN-short-name.md`.
2. Use these parts, in less than a page:
   ```markdown
   # NNNN. Title that says the decision

   Date: YYYY-MM-DD. State: accepted.

   ## Context
   ## Decision
   ## Consequences
   ```
3. Consequences include the bad ones, and when it would be reviewed.
4. If it replaces another, change the state of the old one to `replaced by NNNN`. Do not rewrite it.
