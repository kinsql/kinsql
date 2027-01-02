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

## Branches

| Branch | What it has |
|---|---|
| `release/0.1` | Only corrections. All the versions of 0.1 are made from here, and their tags are in it |
| `main` | The next version. New features go here, and also each correction of `release/0.1` |

A correction goes to both, so the next version does not bring the error back. Nothing of `main` goes to `release/0.1` if it is not a
correction.

### How the repository is protected

- `main` needs a pull request, with `ci` passed and its conversations closed. The owner of the repository can skip this. Nobody can
  delete the branch or rewrite its history.
- Tags `v*` cannot be moved or deleted by anybody.
- `release/0.1` does not have these rules: they only cover `main`. `ci` runs in its pull requests, but not when something is pushed to
  it directly.
- GitHub looks for secrets and refuses a push that has one, CodeQL looks at the code, and vulnerabilities can be reported in private.
- `package` says where each file was built, so it can be checked with `gh attestation verify`.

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

Windows x64 is the supported one. Windows ARM64 and Linux are a preview. macOS is experimental: it is built and it starts, but it is not
signed or notarized, and nobody has worked with it. [Compatibility](compatibility.md) says what each word means. That `package` passes
only says that the application was seen starting: it does not change the category of a system.

## Steps

1. The branch of the version, like `release/0.1`, is clean, and `ci`, `servers` and `platforms` passed with its last commit. `servers`,
   `platforms` and `package` can be started by hand in any branch: `gh workflow run platforms --ref release/0.1`. `ci` runs in the pull
   request. For a private alpha, see above.
2. Change `Version` in `Directory.Build.props`, and give its name and date to `Unreleased` in `CHANGELOG.md`.
3. Run the `package` workflow in that branch, and download what it built. It also checks that each one starts. In Windows x64 it installs
   the last published version in a clean machine, updates it, breaks the update on purpose, uninstalls it and installs it again
   (`tools/release/install.ps1`), and the data of the user has to stay. It does not try the download from GitHub, a full disk, or the
   buttons of the application.
4. Install it in a clean computer of each system. Connect, run a query, update from the version before and uninstall. The data of
   the user has to stay.
5. Check the checksums: `sha256sum -c SHA256SUMS-win-x64`. Also where it was built:
   `gh attestation verify <file> --repo kinsql/kinsql`.
6. Make the tag in the commit that was checked and packed: `git tag -a v<version> -m "KinSQL <version>"`, and push it.
7. **With the approval of a person:** make a release of GitHub with all the files of all the systems, with `--prerelease` if it is not
   the final one. The application reads the updates from there, so the names cannot change.
8. Take the change of `CHANGELOG.md` to `main`, and each correction that is not there yet.

To build one by hand: `tools/release/pack.sh win-x64`, in the same system that it is for.

## What is missing before 0.1

- A certificate to sign in Windows. Without it, Windows warns when it is installed.
- An account of Apple to sign and notarize, and somebody that uses it in a Mac.
- Two weeks of daily work with it, starting with databases of development.
