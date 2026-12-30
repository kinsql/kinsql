---
name: add-provider
description: Steps to add support for a new database to KinSQL. Use when starting a new KinSQL.Provider project.
---

# Add a database

1. Check that an issue agreed on it, and that its driver has a compatible license, is maintained and works with Native AOT.
   Make a small native program that connects and reads before anything else. If it fails, stop and report it.
2. Create `src/KinSQL.Provider.<Name>` like `KinSQL.Provider.MySql`, and add it to `KinSQL.slnx`.
3. Write how the server enforces the read-only mode, what gets past it, and how it is checked when connecting. Add it to
   `docs/data-safety.md`.
4. Read every type of the database without losing anything. Test the extremes.
5. Cancel in the server, and confirm that nothing is left running.
6. Add tests with real servers, of the oldest version supported and a recent one, also in `.github/workflows/servers.yml`.
7. Run `/verify-aot` and `/measure`.
8. Update `docs/compatibility.md` with what was really tested, and `THIRD-PARTY-NOTICES.md`.
