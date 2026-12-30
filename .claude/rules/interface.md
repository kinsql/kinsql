---
paths:
  - "src/KinSQL.Desktop/**"
---

# Interface

- The thread of the interface never waits for a database or a disk that can be slow.
- Every text goes in `Localization/Texts.cs` and in all its languages. Never write one in a control.
- Everything works with the keyboard, and screen readers get a name and a value.
- The state of the connection is always visible: read-only or not, encrypted or not, production or not.
- An incomplete result always says so.
- Look at light and dark themes. Colors come from the brand palette in `App.axaml` and `ResultGrid`.
- `ResultGrid` draws only visible cells. Do not add a control for each cell.
