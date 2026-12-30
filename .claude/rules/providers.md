---
paths:
  - "src/KinSQL.Provider.*/**"
  - "tests/KinSQL.ProviderTests/**"
---

# Providers

- A provider knows one database. It does not know Avalonia or other providers, and driver types do not leave it.
- Values keep every digit. Look at how the driver gives decimals, dates out of range, zero dates, binary and JSON before
  choosing how to read them, and test the extremes.
- The read-only mode is enforced by the server and checked when connecting. Looking at the text is a second barrier.
- A request to cancel is not a confirmation. Say `Canceled` only if the server answered, and `Unknown` if the connection
  was lost.
- Every wait for the network has a limit. A network that goes silent must not leave the interface waiting.
- Each test makes its own database with `TestServer.NewDatabase()` and deletes it.
