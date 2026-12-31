# Releasing

A person decides each step that others can see. Nothing here publishes by itself.

## Names and tags

A version goes through these steps, and each one has its tag. The number never goes back and a tag never moves: what is wrong in one
is corrected in the next one.

| Step | Tag | Who it is for | What it needs |
|---|---|---|---|
| Alpha | `v0.1.0-alpha.1`, `-alpha.2`… | Who wants to try it, with databases of tests | All the tests of its systems. Things can be missing and change |
| Beta | `v0.1.0-beta.1`… | More people, still with databases of tests | Nothing else is added. All the tests in GitHub, and no known loss of data |
| Release candidate | `v0.1.0-rc.1`… | Everybody that can test it | Weeks of real use, and eight hours of `soak.ps1` without stopping. It is the final one if nobody finds anything serious. Only corrections |
| Release | `v0.1.0` | Everybody | The last candidate, with only its number changed |

`Version` in `Directory.Build.props` is the tag without the `v`. In GitHub, all except the last one are marked as *pre-release*: the
application offers those only to who asked for previews, or already uses one.

### An alpha for only one system

`ci`, `servers` and `platforms` have to pass for all the systems that a version is given for. A private alpha can be given for
Windows x64 alone. Then the others are not published, and the changelog says so. `0.1.0-alpha.1` is one of these.

When GitHub has no machines for it, `tools/release/check.sh win-x64` does the same in a computer, with a clean copy of the last commit
and the servers that it is given. It is enough for a private alpha of that system. Nothing public is made without the runs of GitHub.

## What a version has

| File | For |
|---|---|
| `KinSQL.Desktop-win-x64-Setup.exe` | Installs in Windows for the user, without asking for permissions of administrator |
| `KinSQL.Desktop-win-x64-Portable.zip` | The same, without installing |
| `KinSQL.Desktop-linux-x64.AppImage` | Linux |
| `KinSQL.Desktop-<version>-<system>-full.nupkg`, `releases.<system>.json`, `assets.<system>.json` | Updates |
| `KinSQL-<version>-<system>-symbols.tar.gz` | To read a report of an error. It is kept for each version |
| `KinSQL-<version>-<system>.cdx.json` | The list of components (SBOM), in CycloneDX |
| `SHA256SUMS-<system>` | Checksums of all of them |

macOS is experimental: it is built and it starts, but nobody has used it, and it is not signed or notarized.

## Steps

1. `main` is clean, and its last runs of `ci`, `servers` and `platforms` passed. For a private alpha, see above.
2. Change `Version` in `Directory.Build.props`, and give its name and date to `Unreleased` in `CHANGELOG.md`.
3. Run the `package` workflow, which also checks that each one starts, and download what it built.
4. Install it in a clean computer of each system. Connect, run a query, update from the version before and uninstall. The data of
   the user has to stay.
5. Check the checksums: `sha256sum -c SHA256SUMS-win-x64`. In a public repository, also where it was built:
   `gh attestation verify <file> --repo kinsql/kinsql`.
6. Make the tag in the commit that was checked and packed: `git tag -a v<version> -m "KinSQL <version>"`, and push it.
7. **With the approval of a person:** make a release of GitHub with all the files of all the systems, with `--prerelease` if it is not
   the final one. The application reads the updates from there, so the names cannot change.

To build one by hand: `tools/release/pack.sh win-x64`, in the same system that it is for.

## What is missing before 0.1

- A certificate to sign in Windows. Without it, Windows warns when it is installed.
- An account of Apple to sign and notarize, and somebody that uses it in a Mac.
- Two weeks of daily work with it, starting with databases of development.

## The day that the repository is public

It is one step that cannot be taken back, so a person does it. GitHub does not offer the rest for a private repository in this plan:

1. Rules for `main`: no force push, no deletion, and `ci` has to pass.
2. Secret scanning with push protection, CodeQL with its default setup, and private reports of vulnerabilities.
3. Run `package` again. From then on it also says where each file was built, and the application can find updates.
