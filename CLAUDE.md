@AGENTS.md

## Claude Code

- Rules for each part of the code are in `.claude/rules/` and load by themselves.
- Skills: `/verify-aot`, `/measure`, `/add-provider`, `/new-adr`. Only a person starts `/release`.
- Use the `data-safety-reviewer` agent before finishing a change in writes, transactions, credentials or temporary data.
- Personal settings go in `.claude/settings.local.json` and `CLAUDE.local.md`, which Git ignores.
