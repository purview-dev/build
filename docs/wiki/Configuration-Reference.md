# Configuration Reference

Configuration is optional in a consuming repository; defaults are baked into the tool. Add `purview-build.json` and override what you need.

## Where the configuration file lives

### Explicit location

The file cannot select itself, so an explicit location is command line or environment only.

| Form | Notes |
| --- | --- |
| `--config <path>` / `-c <path>` | Absolute, or relative to the current working directory |
| `PURVIEW_BUILD_CONFIG=<path>` | Same resolution; consistent with `PURVIEW_BUILD_STACKTRACE` naming |

`--config` beats `PURVIEW_BUILD_CONFIG`. When either is set, **probing is skipped entirely**. A path naming a directory resolves to `purview-build.json` inside it. An explicit path that does not exist **fails with exit code 1** — never a silent fallback to probing or to defaults, because an explicit location that quietly does nothing is worse than a failure.

### Default probe order

Relative to the resolved repository root. First match wins; probing stops there.

| Order | Path | Rationale |
| --- | --- | --- |
| 1 | `purview-build.json` | The original location, so no existing repository moves |
| 2 | `.config/purview-build.json` | Beside `.config/dotnet-tools.json` and `.config/lefthook.yml` |
| 3 | `.build/purview-build.json` | Build-tooling folder |
| 4 | `build/purview-build.json` | Historic home of the vendored `build/PipelineCLI` |
| 5 | `.purview/purview-build.json` | Tool-namespaced, beside `.agents/` |
| 6 | `.github/purview-build.json` | Keeps CI configuration with the workflows that drive it |

The list is data, not a hard-coded chain: adding a location is a single entry, and `--help` prints the order with no further change. No configuration file at all remains entirely valid — every key is optional, and absence does not warn.

### Shadowing

When more than one probe path exists, the first is used and a **warning** names every shadowed file with its full path. The run does not fail, and files are **never merged**: silent first-match-wins is how someone spends an afternoon editing a file the tool never reads, and merging would create invisible layering that the precedence chain below already handles more predictably.

When nothing is found but a probe directory contains a filename within a small edit distance of `purview-build.json`, a single warning names it. It is not loaded.

### Path anchoring

`Build:Solution`, `Build:TestRoot`, `Build:ArtifactsFolder`, `Build:WebBuildOutput` and the `PackValidation` globs are relative to the **repository root**, wherever the configuration file was found. Anchoring to the configuration file's own directory would silently change the meaning of every existing path the moment a repository moved its config into `.config/`.

### `MODULAR_PIPELINES_DIRECTORY` is unrelated

`MODULAR_PIPELINES_DIRECTORY` controls **only** the directory containing the tool's shipped `appsettings.json`. It has nothing to do with locating `purview-build.json`. The two are orthogonal, and confusing them is easy: one points at the tool's own defaults, the other at a repository's overrides.

### User-level configuration — opt-in, local-only

A `$HOME`-level file is a convenience for machine-specific values, chiefly `PublishLocalNuGet:LocalFeedPath`. Locations, in order:

1. `$XDG_CONFIG_HOME/purview-build/purview-build.json`
2. `~/.config/purview-build/purview-build.json`
3. `%APPDATA%\purview-build\purview-build.json` (Windows)

It is also a reproducibility hazard — a machine-local file silently altering a build is the same class of problem as an empty forwarded environment variable — so:

- **Off by default.** Enable with `--user-config` or `PURVIEW_BUILD_USER_CONFIG=1`.
- **Ignored when not running locally**, exactly as `Release:Mode=LocalNuGet` is. It cannot influence a CI build.
- **Lower precedence than the repository configuration**, higher than `appsettings.json`.
- When active, the resolved path is logged at `Information`.

## Validation

`purview-build.json` is validated against a JSON Schema when it is loaded, before any module runs. The schema is generated from the tool's settings types, so it describes exactly the keys the tool can bind, and it ships with the tool (embedded for validation, and alongside `appsettings.json` in the package).

- A key the tool cannot bind — a typo, or a setting that has been renamed — is an **error**, not a silently ignored line. So is a value of the wrong type and an enum value outside its allowed set.
- `$`-prefixed keys are reserved for metadata and ignored, so `$schema` and `$comment` are accepted.
- Property names use the canonical casing shown in this reference (`"Build"`, not `"build"`).
- `//` comments and trailing commas are tolerated, as they are by the configuration binder.

A failure names the file and every offending key, then exits 1 — exactly as malformed JSON does.

### Fail-fast requirements

Once the configuration chain is composed and bound — and before the pipeline is built or any module runs — the tool checks that the capabilities the run intends to use have everything they require. Every missing requirement is reported at once and the run exits 1; nothing is cleaned, restored, built, or published first.

| When | Required | Why |
| --- | --- | --- |
| `Build:ProjectType=DotNet` | `Build:Solution` resolves to an existing file | Restore and build run unconditionally |
| `Build:RunLint=true`, `Build:ProjectType=DotNet`, and `Build:CSharpierPath` is set | the path resolves to an existing file | Lint runs the vendored assembly instead of the manifest tool |
| `Release:Mode=LocalNuGet`, running locally, `Build:ProjectType` not `Web` | `PublishLocalNuGet:LocalFeedPath` or `LOCAL_NUGET_FEED_PATH`, absolute | The local publish happens after pack, so a late failure wastes the whole build |
| `Release:Publish` resolves true, `Build:ProjectType` not `Web`, `Release:DryRun=false` | a non-empty feed (`Release:Channels:<channel>:FeedUrl` or `NuGet:FeedUrl`), and either a NuGet API key or `NuGet:TrustedPublishing=true` | The push cannot succeed without them |
| `NuGet:GitHubPackages:Enabled=true`, `Release:Publish` resolves true, `Build:ProjectType` not `Web`, `Release:DryRun=false`, and the channel is not already the GitHub Packages feed | `GITHUB_TOKEN`, and an absolute `https` feed (derived from the owner unless `FeedUrl` is set) | The additional push cannot authenticate without them |
| `Release:GitHubRelease` resolves true, `Release:DryRun=false` | `GITHUB_TOKEN` and `GITHUB_REPOSITORY_ID` | The release cannot be created without them |

`Release:DryRun=true` waives the remote credential requirements; the local feed path is still required because `LocalNuGet` is a local operation. `release-explain`, `--help`, and `--version` never run these checks — they do not build a pipeline.

The tool never silently declines a release it was asked to perform: a missing credential fails the run instead of skipping the publish or release module.

### Editor support

Add the schema to the file and editors (VS Code, Rider, Visual Studio) complete keys and flag unknown ones as you type:

```json
{
  "$schema": "https://raw.githubusercontent.com/purview-dev/build/main/purview-build.schema.json",
  "Build": { "Solution": "src/MyProduct.slnx" }
}
```

The schema is generated from the settings types: `just schema` regenerates it after a deliberate settings change, and the test suite fails when the committed file drifts from the types.

## Precedence

```text
--config / PURVIEW_BUILD_CONFIG   selects WHICH file

command line
  > environment variables (__ nesting)
    > <the resolved config file>
      > user config, when opted in and running locally
        > appsettings.json (shipped)
          > C# property initialisers
```

- Environment variables use `__` for nesting, for example `Release__Mode=NuGet`.
- Command-line overrides use configuration syntax, for example `--Build:RunPack=false`.
- Secrets must not be committed; they are supplied at runtime through env vars / CI secrets. See [Secrets and Environment Variables](Secrets-and-Environment-Variables.md).

### Informational options

| Option | Behaviour |
| --- | --- |
| `-v`, `--version` | Print the tool version and exit without running the pipeline. |
| `-h`, `--help`, `-?` | Print usage, options, the probe order, and the resolved configuration path (or "none found"), then exit. |
| `release-explain` | Print the release decision and exit without running any module. `--format=json` emits the stable contract the release action consumes. See [Local Development](Local-Development.md). |
| `package-validate` | Validate the root `package.json` against the rules for the repository's kind and exit without running any module: `0` when it passes, `1` when it does not. `--format=json` emits the report. See [package.json Validation](Package-Json-Validation.md). |
| `skills [list\|install\|uninstall\|update\|check]` | Manage Agent Skills from the purview.dev catalogue. `list` shows every skill project and local state; `install`/`uninstall` select projects to add or remove; `update` updates every installed skill from every source and discovers new/missing skills; `check` reports missing skills and available updates without mutating. `--format=json` emits the report. See [Agent Skills](Skills.md). |

### Pipeline planning and selection options

The pipeline run accepts the Modular Pipelines v4 built-in switches in addition to configuration overrides:

| Option | Behaviour |
| --- | --- |
| `--list-modules` | List registered modules, categories, and direct dependencies without executing any module. |
| `--validate` | Validate pipeline configuration without executing any module. |
| `--dry-run` | Print the dependency-ordered execution plan, skip reasons, and duration estimates without executing any module. |
| `--module <name>` / `--skip-module <name>` | Include a module and its transitive dependencies, or exclude a module. Repeatable and accepts comma-separated names. |
| `--categories <name>` / `--ignore-categories <name>` | Run only matching categories or exclude them (`Build`, `Release`). |
| `--tags <name>` / `--ignore-tags <name>` | Run only modules matching a tag or exclude them. No Purview.Build module currently declares a tag. |
| `--graph <mermaid\|dot\|json> [path]` / `--graph-path <path>` | Export the dependency graph without executing modules. |
| `--no-cache` | Disable module cache reads and writes for this run. |
| `--rerun-failed` | Rerun failed modules and their transitive dependents. |
| `--` | Forward the remaining arguments to host configuration unchanged, for a configuration-shaped token that resembles a pipeline option. |

These options are resolved before settings binding, so configuration overrides such as `--Build:RunPack=false` still work alongside them (for example `purview-build --dry-run --Build:RunPack=false`). The tool's own `--help` and `--version` remain its informational options; `--help` documents the pipeline switches as well.

Failures are reported the way a CLI build tool reports them: the tool prints the failing module and that module's
output, then exits with code 1. Set `PURVIEW_BUILD_STACKTRACE=1` to add stack traces when diagnosing the tool itself.

Malformed JSON in a configuration file fails with the file path and, where the parser supplies them, the line and position — never a bare deserialisation exception.

## `Build`

| Key | Default | Purpose |
| --- | --- | --- |
| `LogLevel` | `Information` | `Trace`/`Debug`/`Information`/`Warning`/`Error`/`Critical`/`None`; applied to the pipeline logger. `Information` reports every module's command output, progress, and completion; `Warning` keeps CI logs quiet |
| `ProjectType` | `DotNet` | `DotNet` (dotnet restore/build/test/pack) or `Web` (Bun commands from the root `package.json` scripts) |
| `Solution` | `src/Product.slnx` | Solution, project, or directory passed to restore/build/pack (dotnet only) |
| `Configuration` | `Release` | .NET configuration |
| `ArtifactsFolder` | `artifacts` | Package output directory |
| `CleanArtifacts` | `true` | Delete and recreate `ArtifactsFolder` before the run produces anything, so validation, publishing, and release uploads only see the current run's packages. Ignored when `RunPack` is `false` |
| `RunTests` | `true` | Enable discovered tests |
| `TestRoot` | `src/tests` | Test discovery root (relative to the repository root) |
| `TestPatterns` | `*Tests.csproj` | Comma-separated project search patterns applied under `TestRoot` |
| `TestProjects` | `*` | Comma-separated project names/globs to run; `*` runs all discovered |
| `TestFramework` | `TUnit` | `TUnit` (tree-node filter) or `xUnit` (VSTest filter) |
| `MaxTestParallelism` | `0` | Maximum test projects run concurrently. `0` uses `Environment.ProcessorCount`; `1` runs them one at a time. Each project is its own `dotnet test` process that parallelises internally, so an unbounded fan-out oversubscribes the machine on a large solution. Also bounds `ValidatePackModule`'s per-package validation |
| `MaxParallelTestsPerProject` | `0` | How many tests run concurrently *inside* each project (TUnit `--maximum-parallel-tests`). `0` derives three quarters of `ProcessorCount`; `-1` hands the decision to the runner. The two bounds multiply, so both default below "as much as possible". The runner's own auto-detection assumes cheap CPU-bound tests and was the slowest setting measured on a harness suite whose tests spawn MSBuild — 183s against 135s for three quarters of the cores |
| `TestFilter` | `/*/*/*/*/` | TUnit tree-node filter or xUnit `--filter`; empty disables it |
| `RunLint` | `true` | Restore local tools and run CSharpier check (dotnet) or `format:check` + `lint` scripts (Web) |
| `CSharpierPath` | unset | Path (relative to the repository root, or absolute) to a CSharpier CLI `.dll` to run with `dotnet` instead of the `dotnet-tools.json` manifest tool. For a repository that needs an unreleased CSharpier build, for example C# 15 union support (dotnet only) |
| `RunPack` | `true` | Enable packing |
| `ValidatePack` | `true` | Enable pack validation (dotnet only; always skipped for Web) |
| `WebInstallCommand` | `bun install` | Install command for `ProjectType=Web` |
| `WebBuildCommand` | `bun run build` | Build command for `ProjectType=Web`; when left at the default the module first runs a `data:sync` script if one is declared |
| `WebLintCommand` | `bun run lint` | Lint command for `ProjectType=Web` |
| `WebFormatCheckCommand` | `bun run format:check` | Format-check command for `ProjectType=Web` |
| `WebTestCommand` | `bun run test` | Test command for `ProjectType=Web` |
| `WebBuildOutput` | `src/dist` | Directory zipped into `ArtifactsFolder` by the Web pack step |

## `PackValidation`

| Key | Default | Purpose |
| --- | --- | --- |
| `RequireSymbolPackage` | `true` | Every `.nupkg` must have a matching `.snupkg` and vice versa, except analyzer-only packages that embed their PDBs under `analyzers/dotnet/` |
| `RequireSymbolFiles` | `true` | Every `.snupkg` must contain at least one `.pdb` |
| `RequireSourceLink` | `false` | Every `.dll`/`.exe` must have a matching portable PDB containing a Source Link record |
| `RequireDeterministic` | `false` | Every `.dll`/`.exe` must be built deterministically (the PE carries the Reproducible debug directory entry) |
| `RequiredCompilerFlags` | `[]` | Compiler-flag `key=value` entries that must appear in each assembly's PDB compiler-flags record (e.g. `optimization=release`) |
| `RequiredContent` | `{}` | Package-id glob → entry-path globs that must be present in the `.nupkg` (`"*"` matches every package). Entries may use the `$(TFM)` target-framework partial token, e.g. `lib/$(TFM)/Foo.dll` |
| `ForbiddenContent` | `{}` | Package-id glob → entry-path globs that must not be present in the `.nupkg` (`"*"` matches every package). Also supports the `$(TFM)` partial token |
| `RequireExplicitContent` | `true` | Makes `RequiredContent` exhaustive: every generated package must match a rule, and every non-metadata entry must match a declared glob; undeclared packages/entries are errors |

Content entry paths and package-id keys are matched as globs (case-insensitive), e.g. `tools/**/Foo.dll` or `**/*.pdb`. Entries may also contain the `$(TFM)` partial token (e.g. `lib/$(TFM)/Foo.dll`), which expands to one entry per target framework the package actually ships (short folder name, discovered from the package's own content groups); each expanded entry is checked independently. NuGet's framework discovery also reports the pseudo-frameworks `any`, `agnostic`, and `unsupported` — notably the `any` target framework a package's `contentFiles` group contributes — and these are ignored, since they are not real target frameworks. Required content is satisfied when any package entry matches; forbidden content fails when any entry matches. When `RequireExplicitContent` is `true`, `RequiredContent` becomes exhaustive: every generated package must match a rule, and every non-metadata entry in a matched package must match a declared (and `$(TFM)`-expanded) glob — undeclared packages or entries are errors. PDBs are normally delivered through `.snupkg`, but analyzer-only packages may embed them under `analyzers/dotnet/` in the `.nupkg`; those packages do not require a sibling `.snupkg`. The assembly checks (`RequireSourceLink`, `RequireDeterministic`, `RequiredCompilerFlags`) inspect each `.dll`/`.exe` in the `.nupkg` (PE header) and its sibling portable PDB in the `.snupkg` or analyzer-slot PDB in the `.nupkg`; they only apply to assemblies the package ships symbols for. Determinism is detected via the PE's Reproducible debug directory entry, source link via the PDB's Source Link record, and compiler flags via the PDB's key/value compiler-flags record (matched case-insensitively, e.g. `optimization=release`).

> **Tool defaults vs code defaults.** The shipped `appsettings.json` sets `RequireSourceLink: false`, `RequireDeterministic: false`, and `RequiredCompilerFlags: []`. The C# property initializers in `PackValidationSettings` default the two booleans to `true`, but `appsettings.json` always loads and wins over a code default, so the effective shipped defaults are the `false`/`false`/`[]` values shown above.
>
> `RequiredCompilerFlags` is the exception that proves the rule, and the reason its initializer is now `[]` rather than `["optimization=release"]`: **an empty JSON array contributes no configuration keys**, so the binder has nothing to overwrite the initializer with. A non-empty code default therefore survived both `appsettings.json` and a consumer's `purview-build.json`, which meant assembly inspection was effectively always on and could not be switched off from configuration at all. Setting a value in configuration still works normally; only clearing one back to empty relies on the initializer already being empty. The same caveat applies to any future array setting.
>
> `RequireExplicitContent` is the opposite case and was previously documented incorrectly as `false`. It was **absent** from `appsettings.json`, so the C# initialiser's `true` survived and the effective default has always been `true`. It is now stated explicitly in `appsettings.json` so the shipped value is visible rather than inferred. Behaviour is unchanged. Note what `true` means with an empty `RequiredContent`: every produced package must declare its content, so a repository that packs anything without a matching `RequiredContent` rule gets an error. Set `"RequireExplicitContent": false` to opt out, as this repository's own `purview-build.json` does.

## `PackageJson`

Validation of the repository root `package.json`. See
[package.json Validation](Package-Json-Validation.md) for the rules and the profiles.

| Key | Default | Purpose |
| --- | --- | --- |
| `Enabled` | `true` | Runs `ValidatePackageJsonModule` when a root `package.json` exists; set `false` to opt out. The standalone `package-validate` command always works, whether or not this is set |
| `Profile` | `Auto` | Derives the profile from `Build:ProjectType`, `Build:RunPack` and the file's own `private` flag. `DotNetNuGet`, `DotNetSolution`, `WebPackage` and `WebApp` declare it instead, which is the only way to catch a `private` flag that contradicts the repository |
| `DisabledRules` | `[]` | `PKG0nn` rule IDs to skip, e.g. `["PKG008"]`. Unknown IDs are ignored |
| `AdditionalRequiredFields` | `[]` | Extra top-level fields the repository requires, e.g. `["funding"]`; a missing or empty field fails `PKG014` |
| `PrivateSeverity` | `Warning` | Severity for findings when the file declares `"private": true` |
| `PublicSeverity` | `Error` | Severity for findings when the file is public (`"private"` absent or `false`) |
| `TreatWarningsAsErrors` | `false` | Makes a warning-level finding fail the run, once the file is clean |

## `NuGet`

| Key | Default | Purpose |
| --- | --- | --- |
| `FeedUrl` | nuget.org v3 | Remote package source |
| `TrustedPublishing` | `false` | Push without an API key (NuGet Trusted Publishing / OIDC) |
| `APIKey` | unset | Secret; use `NUGET_APIKEY` or `NuGet__APIKey` (configuration keys are case-insensitive, so `NUGET__APIKEY` also binds here) |
| `EnvAPIKey` | unset | Binds `NuGet__NUGET_APIKEY`; also falls back to process env `NUGET_APIKEY`/`NUGET_API_KEY` |

### `NuGet:GitHubPackages`

An optional **additional** destination: the same package files are also pushed to the organisation's
GitHub Packages feed. It never replaces NuGet.org, and it does nothing unless a repository opts in.
The shared release workflow maps the repository variable `PURVIEW_PUBLISH_GITHUB_PACKAGES` onto
`NuGet__GitHubPackages__Enabled`, so a consuming repository changes no file to use it. See
[GitHub Packages](Release-Flow.md#github-packages) for the opt-in steps and access setup.

| Key | Default | Purpose |
| --- | --- | --- |
| `Enabled` | `false` | Push to GitHub Packages as well as NuGet.org. The workflow sets it from `PURVIEW_PUBLISH_GITHUB_PACKAGES` |
| `Owner` | unset | Feed owner; falls back to `GITHUB_REPOSITORY_OWNER`, then `purview-dev` |
| `FeedUrl` | unset | Explicit feed URL; falls back to `https://nuget.pkg.github.com/{Owner}/index.json` |
| `Username` | unset | Basic-auth username sent with the token; falls back to `GITHUB_ACTOR`, then the owner |

The token is `GITHUB_TOKEN` (shared with GitHub release creation); no separate GitHub Packages secret
exists. `Enabled` is a plain setting, so a local run can opt in explicitly with
`--NuGet:GitHubPackages:Enabled=true` and a token. It is still gated by `Release:Publish`: a PR or a
`Release:Mode=None` run never publishes anywhere. A channel whose own `FeedUrl` is the GitHub Packages
feed is left to `PublishNuGetModule`; the additional module skips so the artifact is not pushed twice.

Only `.nupkg` files go to GitHub Packages. The registry has no symbol server, so the `.snupkg` remains
a NuGet.org-only artifact.

## `PublishLocalNuGet`

| Key | Default | Purpose |
| --- | --- | --- |
| `LocalFeedPath` | unset | Absolute local package source |
| `EnvLocalFeedPath` | unset | Binds `PublishLocalNuGet__LOCAL_NUGET_FEED_PATH`; also falls back to process env `LOCAL_NUGET_FEED_PATH` |
| `OverwriteExistingPackages` | `true` | Overwrite packages already in the local feed |
| `ShutdownDotnetBuilderServer` | `true` | Shut down the dotnet build server after publishing |
| `ClearPackageCache` | `true` | Clear the local NuGet package caches for the published packages |

## `GitHub`

| Key | Default | Purpose |
| --- | --- | --- |
| `AccessToken` | unset | Secret; use `GITHUB_TOKEN` |
| `EnvAccessToken` | unset | Binds `GitHub__GITHUB_TOKEN`; also falls back to process env `GITHUB_TOKEN` |
| `ProductHeader` | `Purview.Build.Pipeline` | GitHub API product header |

## `Version`

| Key | Default | Purpose |
| --- | --- | --- |
| `Source` | `PackageJson` | Where the version comes from. `PackageJson` reads the `version` field of the repository root `package.json` — the only implemented source |
| `Strictness` | `NuGet` | `NuGet` accepts everything `NuGetVersion` does, including four-part ("legacy") versions such as `13.5.3.10` and one/two-part versions such as `1.0`. `SemVer2` is the stricter opt-in: three numeric components with optional prerelease and build metadata |

> **Why `NuGet` is the default.** It is exactly what the pipeline has always accepted. Two consuming repositories ship four-part versions (`aspirec4` at `13.5.3.10`, `build-sdk` at `1.0.2.2`), so defaulting to `SemVer2` would stop them releasing. Set `Version:Strictness=SemVer2` per repository to tighten it.

`MinVer`, `release-please` and changesets cannot produce a four-part version, so that path is manual-only — an escape hatch, not a routine flow. `REL006` gates where such a version may be released from.

## `Release`

| Key | Default | Purpose |
| --- | --- | --- |
| `Mode` | `None` | Preset: `None`, `LocalNuGet`, `NuGet`, or `GitHubRelease`. Derives `Publish` and `GitHubRelease` |
| `Publish` | derived from `Mode` | Push packages. Explicitly setting it wins over the `Mode` preset |
| `GitHubRelease` | derived from `Mode`, then the channel | Create the tag and GitHub release. Explicitly setting it wins over both |
| `Channel` | `stable` | Named channel, selecting the feed and the label policy |
| `Channels` | `{}` | Channel name → `{ FeedUrl, GitHubRelease, MarkPrerelease, LabelPattern }` |
| `DryRun` | `false` | Run the full pipeline but skip publishing and the GitHub release, logging what each would have done |
| `UploadArtifacts` | `false` | Upload every file in `Build:ArtifactsFolder` as GitHub release assets |
| `MarkPrerelease` | `true` | Create the GitHub release as a prerelease when the package version is a prerelease (for example `2.0.0-prerelease.25`). Affects GitHub release metadata only — NuGet publication is unaffected |

`Mode` remains the primary switch, and the derived values reproduce the pipeline's long-standing behaviour exactly:

| `Mode` | `Publish` | `GitHubRelease` |
| --- | --- | --- |
| `None` | `false` | `false` |
| `NuGet` | `true` | `true` |
| `GitHubRelease` | `false` | `true` |
| `LocalNuGet` | `false` | `false` |

### `Release:Channels`

A channel lets a preview line publish elsewhere without cutting a GitHub release:

```json
{
  "Release": {
    "Mode": "NuGet",
    "Channel": "preview",
    "Channels": {
      "preview": {
        "FeedUrl": "https://nuget.pkg.github.com/purview-dev/index.json",
        "GitHubRelease": false,
        "MarkPrerelease": true,
        "LabelPattern": "preview"
      }
    }
  }
}
```

An unset channel member falls back to the top-level `Release`/`NuGet` setting. An explicitly set `Release:Publish`/`Release:GitHubRelease` wins over the channel.

### `Release:Eligibility`

Rules carry permanent `REL0nn` identifiers: never renumbered, never repurposed. Evaluation short-circuits in ID order, and **skip** (already released; exit 0) is distinct from **fail** (policy violation; exit 1).

| ID | Rule | Enabled by default |
| --- | --- | --- |
| `REL001` | Version parses as valid for the configured strictness | yes |
| `REL002` | `v{version}` is not already tagged, and the version is not already on the target feed | yes |
| `REL003` | A stable (non-prerelease) version originates only from a ref in `StableRefs` | yes |
| `REL004` | A non-zero PATCH component originates only from a ref matching `ServicingRefs` | no |
| `REL005` | Version is strictly greater than the highest existing version on the same line | no |
| `REL006` | A four-part version is permitted only when `AllowFourPart` and the ref matches `FourPartRefs` | no |
| `REL007` | The prerelease label matches the channel's allowed pattern | no |

`REL002` checks the tag always. The feed half is only judged when `Release:Context:PublishedVersions` supplies the feed state; otherwise the rule reports that the feed was not consulted. That matches the gate this replaces, which only ever checked the tag, and keeps publication idempotent through `--skip-duplicate`.

Three policies ship built in, so adopting a different release model is one setting plus the caller's `on:` block — no policy block to copy:

| Policy | Rules | Refs |
| --- | --- | --- |
| `ReleaseOnMain` (default) | `REL001`, `REL002`, `REL003` | `StableRefs`: `refs/heads/main`, `refs/heads/release` |
| `TrunkReservesMinor` | `REL001`–`REL005` | `StableRefs`/`ServicingRefs`: `refs/heads/release/*`; `TrunkRefs`: `refs/heads/main` |
| `FourPartServicing` | `TrunkReservesMinor` + `REL006` | as above, plus `AllowFourPart` and `FourPartRefs`: `refs/heads/release/*` |

| Key | Default | Purpose |
| --- | --- | --- |
| `Policy` | `ReleaseOnMain` | The selected policy name |
| `Policies` | `{}` | Additional policies, merged over the built-ins. Declaring a built-in's name overrides it |

Each policy accepts:

| Key | Purpose |
| --- | --- |
| `Inherits` | Name of the policy this one is a diff from. A missing parent is an error naming the unresolved policy |
| `Rules` | Either an absolute list (`["REL001","REL002"]`) or deltas against the parent (`["+REL006","-REL005"]`). Mixing the two forms is an error |
| `StableRefs`, `ServicingRefs`, `TrunkRefs`, `FourPartRefs` | Ref patterns. A single trailing `*` is a prefix match (`refs/heads/release/*`). A non-empty child list replaces the parent's, so a policy can narrow a ref set |
| `AllowFourPart` | Whether four-part versions are permitted at all (`REL006`) |

```json
{
  "Release": {
    "Eligibility": {
      "Policy": "TrunkReservesMinor"
    }
  }
}
```

> **The ownership boundary.** The tool *evaluates* eligibility and reports it; the workflow *decides* and sets `Release__Mode`. The tool never silently declines to release when it has been asked to.

### `Release:Context` — simulated evaluation

All optional, all honoured by `release-explain`. Used to answer "what would happen" on a developer machine.

| Key | Purpose |
| --- | --- |
| `Ref` | Override the evaluated ref (defaults to `GITHUB_REF`, else the current git branch) |
| `ExistingTags` | Path to a newline- or JSON-delimited tag list, used instead of querying git |
| `PublishedVersions` | Path to a version list treated as already on the feed, instead of querying it |

When any of these is set, evaluation performs **no process or network lookups** and every report states that simulated context was used — a simulated verdict must never be mistakable for a real one. The real repository's branch and tags do not leak in.

**Interlock:** if any `Release:Context:*` key is set and the run would really publish, the pipeline fails before any module runs. Use `release-explain` or `Release:DryRun=true` to evaluate without publishing.

## Example

```json
{
  "Build": {
    "Solution": "src/MyProduct.slnx",
    "TestRoot": "src/tests",
    "TestPatterns": "*Tests.csproj",
    "TestFilter": "/*/*/*/*[Category=Unit]"
  },
  "PackValidation": {
    "RequireSymbolPackage": true,
    "RequireSourceLink": true,
    "RequireDeterministic": true,
    "RequiredCompilerFlags": ["optimization=release"],
    "RequiredContent": {
      "my.product": ["lib/netstandard2.0/My.Product.dll"]
    }
  },
  "Release": { "Mode": "None" }
}
```

## See also

- [Pipeline Modules](Pipeline-Modules.md)
- [Secrets and Environment Variables](Secrets-and-Environment-Variables.md)