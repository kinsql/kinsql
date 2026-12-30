---
name: verify-aot
description: Build KinSQL and its provider tests as native executables and check that they work. Use after changing a dependency, a driver, serialization, bindings or anything that uses reflection.
---

# Check the native build

1. Publish the application for this system. There must be no `IL2xxx` or `IL3xxx` warning.
   ```bash
   dotnet publish src/KinSQL.Desktop -c Release -r <rid> -o artifacts/<rid>
   ```
2. Publish the provider tests and run them. Without a server they are skipped: say it.
   ```bash
   dotnet publish tests/KinSQL.ProviderTests -p:Aot=true -c Release -r <rid> -o artifacts/provider-tests
   KINSQL_TEST_MYSQL="127.0.0.1;3306;user;password" artifacts/provider-tests/KinSQL.ProviderTests
   ```
3. Open the native application, connect to a test server, run a query and cancel another one.
4. Report the warnings, the size of the executable, the tests that passed and were skipped, and what was not checked.

If there is a warning, look for its cause. Do not add `NoWarn` or `SuppressTrimAnalysisWarnings`.
