# Security

## Report a vulnerability

Do not open a public issue. Use the [private form of GitHub](https://github.com/kinsql/kinsql/security/advisories/new), or write to
**contact@kinsql.com**, with:

- What an attacker could do, and what is needed for it.
- The steps to repeat it, the version and the operating system.

Do not send real credentials or data of real databases.

There is no paid team behind the project, so no fixed response time is promised. The report is acknowledged as
soon as somebody reads it, and it is credited in the notes of the version that fixes it if you want.

## Supported versions

| Version | Corrections |
|---|---|
| The latest one in the [releases](https://github.com/kinsql/kinsql/releases) | Yes, in a new version |
| The `main` branch | Yes |
| Earlier versions | No. Install the latest one |

The published versions are betas. They are for databases of development and tests, not for production.

## What matters most

Losing or changing data without the user having asked for it, credentials in the clear, running what a server or a
file sent, and anything that gets past the read-only mode. See [data safety](docs/data-safety.md).
