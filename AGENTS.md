# AGENTS.md

This file is the primary instruction set for human and AI agents working in this repository. It is authoritative; other files referenced below document specifics.

## What this repository is

`Purview.Build` is the shared build/test/release system for the `purview-dev` organisation: a Generalized Modular Pipelines pipeline, packaged as a pinned .NET tool (`src/Purview.Build`) and exposed through a GitHub composite action (`actions/purview-build`) and thin reusable workflows (`.github/workflows/purview-build.yml`, `purview-release.yml`). Consuming repositories own configuration (`purview-build.json`); they do not own pipeline code.

## Repository layout

- `src/src/Build/` — the dotnet tool (the pipeline, package `Purview.Build`): `Program.cs`, `Modules/`, `Settings/`, `Helpers/`, `Configuration/`, `Release/`, `Version/`, `appsettings.json` (tool defaults).
- `src/tests/Build.UnitTests/` and `src/tests/Build.IntegrationTests/` — the test suites. TUnit categories come from the project-name suffix (the Purview SDK emits an assembly-level `[Category]`), so **never write a `[Category]` attribute by hand**: put a test in the project whose name carries the category you want.
- `src/tests/fixtures/` — the declarative scenario matrices (`eligibility-scenarios.json`, `config-resolution-scenarios.json`) and the `release-explain` golden file. These drive both the TUnit suites and the `just` CLI matrices; a new rule or probe location means appending cases here, not writing test code.
- `src/tests/scenarios/` — the shell runners behind `just release-matrix` / `just config-matrix`.
- `actions/purview-build/` and `.github/workflows/` — the shared build action and the reusable workflows.
- `actions/purview-release/` — the one release implementation, a composite action. It must be a
  composite action rather than a reusable workflow: nuget.org validates the OIDC
  `job_workflow_ref` claim against the Trusted Publishing policy, and inside a called workflow that
  claim names the called repository, so a policy registered for the caller can never match
  (NuGet/NuGetGallery#11000). `purview-release.yml` forwards to it and offers no Trusted Publishing
  inputs for exactly this reason.
- `actions/nuget-sources/` and `actions/prune-github-packages/` — the one implementation of the GitHub Packages source registration (used by all shared entry points) and the mirror-retention step. They live outside `.github/` because a composite action referenced from a reusable workflow cannot be resolved from there; `actions/purview-release/` follows the same rule.
- `actions/dotnet-sdk/` — the one implementation of "install the SDK `global.json` pins", used by the reusable build workflow and by consuming jobs that run `dotnet` on their own.
- `.github/workflows/ci.yml` and `release.yml` — this repository's own CI/CD, which dogfoods the tool.
- `docs/wiki/` — authoritative documentation:
  - `docs/wiki/Architecture.md` — architecture and design decisions.
  - `docs/wiki/Configuration-Reference.md` — the full configuration reference (settings keys, defaults, modules, release behavior).
  - `docs/wiki/Release-Flow.md` — versioning, branch models, and release strategy.
  - `docs/wiki/Release-Models.md` — the three release trigger models, as raw Mermaid source.
  - `docs/wiki/Local-Development.md` — `just` recipes, `release-explain`, simulation, and the local rehearsal.
  - `docs/wiki/Pack-Validation.md` — the `.nupkg`/`.snupkg` content rules.
  - `docs/wiki/Package-Json-Validation.md` — the root `package.json` profiles, the `PKG0nn` rules, and `package-validate`.
  - `docs/wiki/Net-11.md` — supported runtimes (and the .NET 8/9 removal) and the .NET 11 feature evaluation.
  - `docs/wiki/Migration-*.md` — per-consumer migration guides.
- `README.md` — user-facing overview and minimal consumer setup.
- `.config/purview-build.json` — this repository's own pipeline configuration.
- `Justfile` — developer recipes (`just --list`).

## Build, test, lint

The developer entry points are the `just` recipes; the .NET SDK and `just` are required.

- `just build` — compile `src/Purview.Build` (Debug).
- `just test` / `just test-unit` — run tests under `src/tests`. CI and `just test` both run **everything**: `Build:TestFilter` in `purview-build.json` is `/*/*/*/*/`. `just test-unit` narrows to the unit suites for a faster local loop.
- `just test-eligibility` — the eligibility and config-resolution suites only.
- `just release-matrix` / `just config-matrix` — run every scenario through the real CLI. **Run both before any change to release or configuration behaviour**; they need no secrets and no network.
- `just package-matrix` — run every `package.json` validation scenario through the real CLI. Run it before any change to the `PKG0nn` rules; it needs no secrets and no network.
- `just release-explain` / `just release-simulate <ref> <version>` — explain the release decision, mutating nothing.
- `just lint-yaml` — `actionlint` over the workflow files (skipped with a note when not installed).
- `just lint-check` / `just lint-fix` — CSharpier (via local tool manifest `.config/dotnet-tools.json`).
- `just build-local-tool` — publish the tool from source (Release) to `.tools/local`.
- `just pipeline-pr` / `just pipeline-build` / `just pipeline-release` / `just pipeline-tests` — run the shared tool itself. Each builds `.tools/local` first; **this repository never resolves `Purview.Build` from a feed** (see Rules and invariants).
- `just pipeline-dogfood` — pack the tool from source, install it from that folder alone, and run it against this repository. This is the check that the *packaged* tool is installable; the `pipeline-*` recipes above cover the ordinary loop.
- `just clean-all` / `just scrub` — clean build outputs.

CI builds with `--warnaserror`.

## Code conventions

- C# is formatted with **CSharpier** (pinned in `.config/dotnet-tools.json`); `just lint-check` must pass. `.pre-commit` (Lefthook, `.config/lefthook.yml`) runs it.
- Target `net10.0` and `net11.0` (the `PurviewTargetFrameworkSet` the SDK defaults to); the codebase uses C# modern idioms (primary constructors, collection expressions, file-scoped namespaces). Shared code must compile against the **oldest** target's API surface — see `docs/wiki/Net-11.md` for why a .NET 11-only API needs a `#if NET11_0_OR_GREATER` guard.
- Commits must follow [Conventional Commits](https://www.conventionalcommits.org) (enforced by commitlint via Lefthook). Examples: `fix:`, `feat:`, `build:`, `docs:`, `chore:`.
- Do not add code comments unless they explain non-obvious rationale (see existing comments in `Settings/` and `Modules/` for the style).
- Do not commit secrets or modify secret-handling settings without review.

## Rules and invariants

- **Versioning**: the single source of truth is the `version` field in `package.json`. `VersionModule` resolves it once into an ordered set of release units; every downstream module reads that result and **never recomputes a version**. `Version:Strictness` defaults to `NuGet`, which accepts four-part versions — two consuming repositories ship them, so do not tighten this default.
- **Eligibility ownership**: the tool *evaluates* release eligibility and reports it; the workflow *decides* and sets `Release__Mode`. The tool must never silently decline to release when asked to. `ReportEligibilityModule` is category `Build` and every failure path in it is a warning.
- **Rule IDs are permanent**: never renumber or repurpose a `REL0nn` or a `PKG0nn`.
- **This repository builds itself and never references its own released package.** The `Justfile` runs `.tools/local/Purview.Build`, published from the working tree; `ci.yml` and `release.yml` pack from source and install with `--source artifacts` (not `--add-source`, which leaves nuget.org able to satisfy an already-shipped version); `Purview.Build` is absent from `.config/dotnet-tools.json`. `SelfHostingTests` enforces all three. The reusable workflows and the composite action are the opposite case — they install the published tool for consuming repositories and must keep doing so.
- **GitHub Packages is additive and opt-in.** Consuming from `https://nuget.pkg.github.com/<owner>/index.json` is automatic for every repository using the shared action/workflows; publishing to it is controlled only by the caller repository's `PURVIEW_PUBLISH_GITHUB_PACKAGES` variable, which the release entry points map onto `NuGet:GitHubPackages:Enabled`. Never make publication automatic, never make it a replacement for NuGet.org, and never put a PAT in the shared path for publishing: publication uses `GITHUB_TOKEN` with `packages: write`. Consumption falls back to `GITHUB_TOKEN` and may use the optional, read-only organisation secret `PURVIEW_PACKAGES_READ_TOKEN` (`read:packages` only) for repositories that should read every package without per-package Actions-access grants. NuGet.org publication and `Release:Mode` semantics must not change.
- **One source-setup implementation.** `actions/nuget-sources/` is the only place that registers the organisation feed. `purview-build.yml`, `purview-release.yml`, and both composite actions call it; `ci.yml` and `release.yml` call it from `./` to dogfood it. It writes the runner's user-level NuGet configuration (never a committed `nuget.config`) and stores only a macro — `%GITHUB_TOKEN%`, or `%PURVIEW_NUGET_TOKEN%` when the optional organisation read token is used.
- **One SDK-setup implementation.** `actions/dotnet-sdk/` is the only place that turns `global.json` into an installed SDK. `purview-build.yml` calls it, and `ci.yml`/`release.yml` call it from `./` to dogfood it. Never install an SDK with `actions/setup-dotnet` directly, and never use its `global-json-file` input: when it cannot install the pinned version it falls back to the LTS channel, reports success, and leaves the job to fail at its first `dotnet` command with *"A compatible .NET SDK was not found"*. A consuming repository with a job of its own calls `purview-dev/build/actions/dotnet-sdk@main` for the same reason.
- **Trusted Publishing only from a composite action.** `NuGet/login` must stay in `actions/purview-release` (and in this repository's own `release.yml`). nuget.org validates the OIDC `job_workflow_ref` claim against the policy, and inside a reusable workflow that claim names the called repository, never the caller, so the exchange fails with *"No matching trust policy"* (NuGet/NuGetGallery#11000). `purview-release.yml` therefore declares no `trusted-publishing` or `nuget-user` input: offering one would only invite a migration that cannot work. `WorkflowParityTests` enforces the placement.
- **Do not add a `concurrency` block to `purview-release.yml`**: a shared group between caller and reusable workflow makes GitHub cancel the run as a deadlock. Callers own release serialization.
- **Do not remove the `release-branch` input** from `purview-release.yml`: every consuming repository still passes it.
- **Do not add a `permissions:` block to `purview-release.yml` or any composite action.** GitHub validates a reusable workflow's block against the caller statically, before any input is read, and a reusable workflow can never elevate its caller — so the block grants nothing and can only fail runs. Declaring `id-token: write` there broke every caller at parse time with `is only allowed 'id-token: none'`, because GitHub withholds `id-token` by default whatever the repository's default-token setting. Callers own their token: `contents: write` to tag and release, `packages: write` for GitHub Packages, `id-token: write` for Trusted Publishing. `WorkflowParityTests` enforces this, and that every documented caller block grants the full set.
- **Optional workflow inputs are forwarded only when non-empty.** Environment variables outrank `purview-build.json`, so forwarding an unset input as the empty string erases a consumer's configured value. `WorkflowParityTests` enforces this.
- **CLI output must not be reflowed.** `CLIConsole` lifts the Spectre profile width on every write: at the default 80 columns, redirected output gets newlines inserted inside JSON strings and diagnostics, which breaks `jq` and `grep`.
- **The command name is `purview-build`; the package ID is `Purview.Build`.** The package ID becomes the `purview.build` key in `.config/dotnet-tools.json`, but the installed tool command is the hyphenated `purview-build` (`ToolCommandName`). Never document or invoke `dotnet purview.build`, and do not rename the package ID without a migration plan for every consumer manifest.
- **Fail fast on required configuration.** `ConfigurationPreflight` runs before the pipeline is built and reports every missing requirement at once: an existing `Build:Solution`/`Build:CSharpierPath`, the local feed path, a NuGet credential or Trusted Publishing, and `GITHUB_TOKEN`/`GITHUB_REPOSITORY_ID`. Do not move these checks back into module execution — a missing credential must never surface after the build has run, and the tool must never silently skip a requested release.
- **The ModularPipelines logo stays disabled.** `BuildPipeline` sets `PipelineOptions.PrintLogo = false`; a run starts with the tool's own version line.
- **package.json validation runs by default when the file exists.** `ValidatePackageJsonModule` is enabled unless `PackageJson:Enabled=false`, skips when there is no root `package.json`, warns for findings on a private file (`PackageJson:PrivateSeverity`, default `Warning`), and errors for findings on a public file (`PackageJson:PublicSeverity`, default `Error`). Rule IDs stay permanent.
- **V4 run diagnostics stay enabled.** CI writes `artifacts/run-report.json` (uploaded by this repository's workflows as `purview-build-run-report`) and the GitHub integration writes `GITHUB_STEP_SUMMARY`; local runs keep bounded history in `.modularpipelines/run-history/` (gitignored here, and consumers should ignore it too) for duration deltas. The report includes masked module output excerpts under the stable `purview-build` pipeline identity.
- **Do not push release tags manually.** The tool owns tagging (`v{version}`) and the GitHub release (`CreateGitHubReleaseModule`); releasing = bump `package.json` and merge. See `docs/wiki/Release-Flow.md`.
- **Secrets**: supplied at runtime via env vars / CI secrets (`NUGET_APIKEY`/`NUGET_API_KEY`, `GITHUB_TOKEN`, `LOCAL_NUGET_FEED_PATH`). Never hardcode or commit them.
- **Configuration precedence**: command line > environment variables (nested keys use `__`) > `purview-build.json` > baked-in defaults (`appsettings.json`). The tool accepts Modular Pipelines v4 planning/selection switches alongside these overrides; `ConfigurationChain.ApplyToPipeline` inserts the JSON files below the builder's parsed environment and host arguments rather than re-adding the raw command line.
- **LocalNuGet is local-only**: `Release:Mode=LocalNuGet` is ignored in CI; it only works when running the tool locally. `LocalNuGetPublishing.DisabledReason` is the single answer to "will this run publish locally?" — `ConfigurationPreflight` and `PublishLocalNuGetModule` must both go through it, and locality must come from `ExecutionEnvironment`, never from ModularPipelines' `ctx.IsRunningLocally()` (a different detector, which does not treat `CI` as a build agent). When the two disagreed, preflight waived the feed-path requirement for a run the module then performed without one.

## Change process

1. Understand the affected surface by reading `docs/wiki/Architecture.md` and `docs/wiki/Configuration-Reference.md` before changing settings/modules.
2. Make the change, format with `just lint-fix`, and verify with `dotnet build -c Release --warnaserror` (and `just test` when tests exist).
3. Follow the Conventional Commit style for the commit message.

## Documentation

Keep `README.md`, `docs/wiki/Architecture.md`, `docs/wiki/Configuration-Reference.md`, and the workflow/action inputs in sync when changing behavior. If a new setting or default is added, it must be reflected in the `docs/wiki/Configuration-Reference.md` tables and in `src/src/Build/appsettings.json` defaults.

### Consuming repositories' own docs

`purview.dev` is generated from each repository's `docs/wiki/`, so a behaviour change here can leave a consumer's page stating something the pipeline no longer does. Those pages live in the consuming repositories, not in this one, and are fixed there — the portal picks the correction up on release.

When changing release behaviour, grep the consuming repositories' `docs/wiki/Release-Flow.md` for claims about the shared pipeline. Three claims that were wrong and have been corrected, as examples of the kind to look for:

- "The workflow does not publish to NuGet" — `release-mode: NuGet` runs `PublishNuGetModule` and pushes to `NuGet:FeedUrl`.
- "The shared pipeline does not mark the GitHub release with the prerelease flag" — `Release:MarkPrerelease` defaults to `true`.
- "…and attaches the package artifacts" — assets are attached only when the caller passes `upload-artifacts: true`, which no consumer currently does.

## Agent skills

Authored skills live in the repository-root `skills/` folder. **Nothing packs them into a NuGet
package** - `Purview.BuildSdk` 1.0.6 removed skill packaging and the build-time `.agents/` mirror
outright. The skills CLI clones the *git* repository and only discovers a root `skills/` folder, so
that is the one delivery route.

`.agents/skills/` is the CLI's install location for skills from **other** repositories, and is
gitignored. This repository's own skills are never installed into it - that would leave two copies to
drift apart. Read them at their authored path, `skills/<name>/SKILL.md`.

```bash
npx skills add purview-dev/build
```

| Skill | Answers |
| -- | -- |
| `skills/purview-build-adoption/` | wiring the pipeline into a repository: the workflows, the action, local use, the two version axes |
| `skills/purview-build-configuration/` | where `purview-build.json` is found, precedence, every setting, the secrets |
| `skills/purview-build-pipeline/` | what each module does, its dependencies, and why it was skipped |
| `skills/purview-build-pack-validation/` | the package rules, the target-framework token, and `RequireExplicitContent` |
| `skills/purview-build-package-json/` | the root `package.json` profiles, the `PKG0nn` rules, and `package-validate` |
| `skills/purview-build-release-eligibility/` | the `REL0nn` rules, the built-in policies, and the three release models |

Every skill carries the `purview-build` prefix. Skills install into one flat directory per agent,
shared with every skill a developer has installed from anywhere, so an unprefixed name collides and
the loser is whichever installed second.

`src/tests/Repository.UnitTests/SkillTests.cs` validates them on every test run through
`Purview.Skills.Testing`. The `[InheritsTests]` attribute there is load-bearing - TUnit does not walk
base types during discovery, so without it the run is green and nothing is checked.

A relative link from one `SKILL.md` into another skill's folder is a rule violation: only a skill's
own folder is installed with it. Name the other skill in prose instead.
