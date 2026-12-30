---
name: release
description: Prepare a version of KinSQL. Only a person starts it.
disable-model-invocation: true
---

# Prepare a version

There is no way to publish yet: installers and signing come before 0.1. Until then this only prepares.

1. `main` is clean, and its last runs of `ci`, `servers` and `platforms` passed.
2. Run `/verify-aot` and `/measure`.
3. Move what is in `Unreleased` in `CHANGELOG.md` to the new version, with its date, and change `Version` in
   `Directory.Build.props`.
4. Show the person the changes and what was not tested. **Stop there.** The tag, the push and the publication need their
   explicit approval, each time.
