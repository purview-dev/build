# Agent Skills

`purview-build skills` manages Agent Skills using the product catalogue published at
[`https://purview.dev/skills.json`](https://purview.dev/skills.json). It does not write agent
directories or `skills-lock.json` itself: every install, uninstall and update is delegated to the
skills CLI (`npx skills@1`, or a directly installed `skills`), which stays the single writer.

## Commands

| Command | Behaviour |
| --- | --- |
| `skills` / `skills list` | List every skill project in the purview.dev catalogue, with its repository and installed/total count. Installed projects also show their missing skills. `--verbose` lists every skill with its state. |
| `skills install [project...]` | Install every skill of the named purview.dev projects. With no project named and an interactive terminal, a multi-select picker lists every catalogue project. `--all` installs every catalogue project that is not fully installed. Project ids (`build`) and repositories (`purview-dev/build`) are accepted. |
| `skills uninstall [project...]` | Remove every installed skill belonging to the named purview.dev projects. With no project and an interactive terminal, a multi-select picker lists installed projects. `--all` removes every installed purview.dev project. |
| `skills update` | Update every installed skill from every source in `skills-lock.json` — Purview and non-Purview alike — and install newly discovered skills from tracked sources. Missing skills that were added to an existing project or were never installed from a subset are picked up by the skills CLI's `--discover`. |
| `skills check` / `skills update --dry-run` | Report missing skills, available updates, local modifications and skills locked but missing from disk, without changing anything. Exits `1` when anything needs attention. |

Every subcommand accepts `--format=json` for the machine-readable report.

## Options

| Option | Purpose |
| --- | --- |
| `--format=json`, `--json` | Emit the command report as JSON instead of text. |
| `--catalogue <url\|path>` | Override the catalogue source. Accepts an HTTP(S) URL or a local `skills.json` file. Defaults to `https://purview.dev/skills.json`. |
| `--dry-run` | For `skills update` (and accepted by `skills check`): report only, never mutate. |
| `--all` | For `install`/`uninstall`: operate on every applicable catalogue project without prompting. |
| `--verbose` | Include skill names in operation output, or every skill's state in `list`/`check`. |
| `--skills-command <command>` | Override the launcher entirely, for example `--skills-command "npx -y skills@1"`. |
| `--runner <runner>` | Prefer a package runner (`npx`, `bunx`, `bun`, `pnpm`, `yarn`, `deno`) when no `skills` executable is on `PATH`. Defaults to `npx`; the other standard runners are probed next. |

## How state is detected

- A catalogue project is **installed** when at least one of its skills is locked to the project's
  repository in `skills-lock.json` or present in a project agent skills directory. The skills CLI's
  canonical directory is `.agents/skills/`; common per-agent directories such as `.claude/skills/`
  are also recognised.
- A project is **partial** when some catalogue skills are installed and some are missing, and
  **installed** when every catalogue skill is present and locked to the project.
- **Missing skills** are catalogue skills that are neither present on disk nor locked. This catches
  a subset installed by hand and a new skill added to a project after it was installed.
- **Missing from disk** are skills locked to the project in `skills-lock.json` whose directory or
  `SKILL.md` is no longer present.
- Skills in `skills-lock.json` that do not belong to any purview.dev catalogue project are listed as
  **other installed skills**; `skills update` and `skills check` still cover them.

`sources` are matched by normalised `owner/repository`, accepting shorthand, GitHub URLs and
`git@github.com:` forms with or without `.git`.

## Exit codes

- `list` exits `0`.
- `install` / `uninstall` exit `0` when every operation succeeded, `1` otherwise.
- `update` exits `0` when the skills CLI update succeeded, `1` on any failed skill or CLI failure.
- `check` (and `update --dry-run`) exits `0` when every installed skill is up to date and no
  installed purview.dev project has missing skills, `1` otherwise.

## Skills CLI availability

If a `skills` executable is on `PATH`, it is used directly. Otherwise the tool looks for the
configured runner (default `npx`) and then the standard runners (`npx`, `bunx`, `bun`, `pnpm`, `yarn`,
`deno`). When none are available, the command fails with an actionable message before changing
anything; use `--skills-command` to point at a launcher or wrapper.
