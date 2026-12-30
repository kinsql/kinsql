# Contributing

Thank you for helping. The goal is that a first change fits in a weekend.

## Before you start

- For a bug or a small improvement, open a pull request directly.
- For a new feature, a new database or a change of architecture, open an issue first, so nobody works in vain.

## Set up

Install the .NET SDK in [`global.json`](global.json). Docker and databases are not needed to begin.

```bash
dotnet test
dotnet run --project src/KinSQL.Desktop
```

### Statistics of the tools

KinSQL sends nothing to anybody. Some of the tools that build it do: .NET, its test platform and Avalonia send
statistics of each build unless these variables are set to `1`. The workflows of this repository set them.

```bash
export DOTNET_CLI_TELEMETRY_OPTOUT=1 TESTINGPLATFORM_TELEMETRY_OPTOUT=1 AVALONIA_TELEMETRY_OPTOUT=1
```

### Tests with a real server

They are skipped if their variable is not set. They only accept a server of your own computer, and each test makes
and deletes its own database.

```bash
export KINSQL_TEST_MYSQL="127.0.0.1;3306;root;password"   # PowerShell: $env:KINSQL_TEST_MYSQL = "…"
export KINSQL_TEST_POSTGRESQL="127.0.0.1;5432;postgres;password"
dotnet test
```

## What a change needs

- [ ] `dotnet format --verify-no-changes` and `dotnet test` pass.
- [ ] A test that fails without the change, when there is a reasonable way to write it.
- [ ] It works in a Native AOT build. Warnings about trimming or AOT are fixed, not hidden.
- [ ] New texts of the interface are in all the languages. If one is missing, it does not compile.
- [ ] A new dependency is needed, is maintained, works with Native AOT and has a license compatible with MPL-2.0.
      It is added to `Directory.Packages.props` and to `THIRD-PARTY-NOTICES.md`.
- [ ] What you could not test is written in the pull request.

### Updates of Dependabot

Dependabot writes only the lock file of the project that uses the package, not the ones of the projects that depend on
it, so `dotnet restore --locked-mode` fails with `NU1004`. That says nothing about the new version. In its branch, run
`dotnet restore --force-evaluate`, look at what changed in the `packages.lock.json` files, and commit them.

Changes that touch writes, transactions, credentials or temporary data follow [data safety](docs/data-safety.md) and
are reviewed with more care.

## Style

`.editorconfig` has the format. Besides that:

- Code, comments, errors and documentation in English. Simple words.
- The simplest thing that works. No layers, interfaces or options for later.
- A comment says why, not what.

## Contributions made with AI

They are welcome with the same requirements. You are responsible for what you send: you understand it, you tested it
and you can license it. Do not send code copied from a product whose license does not allow it. The instructions for
AI tools are in [AGENTS.md](AGENTS.md).

## License of your contribution

You keep your rights, and you agree to license your contribution under the [MPL-2.0](LICENSE).
