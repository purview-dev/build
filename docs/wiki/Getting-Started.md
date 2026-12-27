# Getting Started

`Purview.Build` is consumed from a repository that owns its own configuration. The pipeline code lives here; consumers reference a composite action or one of the reusable workflows (or run the tool locally) and configure it with `purview-build.json`. Release uses the composite action, because Trusted Publishing validates the caller's own workflow file.

## Two independent version axes

- The `@ref` suffix on a reusable-workflow or composite-action reference selects the workflow/action **code**: `@main` always runs the latest code, while a release tag (e.g. `@v0.2.0`) pins it for reproducibility. There is no `@latest`; the `@ref` is required for cross-repository references.
- The `build-version` input selects the installed `Purview.Build` **tool**. Omit it to install the latest stable tool from nuget.org or the organisation mirror (registered first), or pin an exact version (e.g. `build-version: 0.2.0`) for reproducibility.

Mixing a pinned old `@ref` with a floating `build-version` runs newer tool code through older workflow inputs.

## Aspire AppHosts

An AppHost built with `Microsoft.NET.Sdk` plus `Aspire.Hosting.AppHost` 17 needs the Aspire CLI before
it builds: ASPIRE013 makes the CLI bundle a hard build requirement and cannot be suppressed. Enable
`aspire-cli` and the shared workflow installs `Aspire.Cli` from the repository's
`.config/aspire-version`, runs `aspire setup`, and puts the tool on `PATH` before the build.

```yaml
  build:
    uses: purview-dev/build/.github/workflows/purview-build.yml@main
    with:
      aspire-cli: true
    secrets: inherit
```

The version comes from `.config/aspire-version`, so the repository pins the CLI beside the
`Aspire.Hosting.AppHost` version it resolves — a mismatch builds against a bundle the AppHost never
selected. `aspire-cli-version` overrides the file for a one-off.

The composite action has no such input: a release caller that builds these AppHosts installs the
pinned CLI itself before `actions/purview-release` runs.

## Minimal repository setup (reusable workflow)

```yaml
# .github/workflows/pr.yml
name: PR
on:
  pull_request:
    branches: [main]
jobs:
  build:
    uses: purview-dev/build/.github/workflows/purview-build.yml@main
    # `build-version` is optional; when omitted, the latest stable Purview.Build
    # from nuget.org (or the organisation mirror, registered before the install)
    # is installed. Pin it (e.g. `build-version: 0.2.0`) for
    # reproducible builds.
    secrets: inherit
```

A called workflow sets its own `runs-on`, so the shared build job takes a `runs-on` input instead.
The value is JSON: a label string (`'"ubuntu-latest"'`, the default) or a runner-group mapping. Pass the
mapping to run the build on self-hosted runners:

```yaml
jobs:
  build:
    uses: purview-dev/build/.github/workflows/purview-build.yml@main
    with:
      runs-on: '{"group":"self-hosted-linux","labels":["linux","x64"]}'
    secrets: inherit
```

```yaml
# .github/workflows/release.yml — release on main
name: Release
on:
  push:
    branches: [main]
permissions:
  contents: write
  packages: write
  # nuget.org Trusted Publishing. GitHub withholds this scope by default, so the job must ask.
  id-token: write
concurrency:
  # Serialize releases; callers own concurrency (see Release Flow).
  group: release-${{ github.ref }}
  cancel-in-progress: false
jobs:
  release:
    runs-on: ubuntu-latest
    timeout-minutes: 30
    steps:
      # A composite action, so the OIDC claim nuget.org validates names this workflow file — which is
      # what the Trusted Publishing policy is registered against. A reusable workflow cannot do this.
      - uses: purview-dev/build/actions/purview-release@main
        with:
          release-mode: NuGet
          nuget-user: your-nuget-profile-name
          packages-read-token: ${{ secrets.PURVIEW_PACKAGES_READ_TOKEN }}
```

For the **main-as-head / release-branch model**, point the release caller at the release branch instead:

```yaml
on:
  push:
    branches: [release]
```

For the **per-line release-branch model** (Model C), where merging to `main` ships nothing and each
`release/<line>` branch services its own line:

```yaml
on:
  push:
    branches: ['release/**']
  workflow_dispatch:

jobs:
  release:
    runs-on: ubuntu-latest
    timeout-minutes: 30
    steps:
      - uses: purview-dev/build/actions/purview-release@main
        with:
          release-mode: NuGet
          eligibility-policy: TrunkReservesMinor
          nuget-user: your-nuget-profile-name
```

The release action asks the tool to evaluate eligibility and reads the verdict: an already-released
version skips (the job finishes green), and a policy violation fails the job naming the rule. Merging
`main` into `release` therefore releases exactly once. See [Release Models](Release-Models.md).

The shared entry points install the pinned CLI version (or the latest stable when `build-version` is omitted) from nuget.org; the organisation mirror is registered first, so a pinned version that NuGet.org has not indexed yet is installed from GitHub Packages. The consuming repository adds `purview-build.json` and a root `package.json` version. It does not need a copied pipeline project or package-source credentials.

## Minimal repository setup (composite action)

```yaml
jobs:
  build:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v7
      - uses: purview-dev/build/actions/purview-build@main
        env:
          Build__TestFilter: "/*/*/*/*[Category=Unit]"
```

The action's `build-version` input is optional. When omitted, `dotnet tool install` resolves the latest stable `Purview.Build` from nuget.org or the organisation mirror (registered first); pass an exact version to pin the build, including one that is only on the mirror.

## GitHub Packages

Restoring from the organisation's GitHub Packages feed is **automatic**: the shared entry points
register it (authenticated with `GITHUB_TOKEN`) before the repository's first restore, so nothing in
the repository needs to change.

Publishing to it is **opt-in**, directly from the repository:

1. Add `permissions: { contents: write, packages: write, id-token: write }` to
   `.github/workflows/release.yml` (neither a reusable workflow nor a composite action can elevate
   its caller, and neither declares permissions of its own).
2. Set the repository variable `PURVIEW_PUBLISH_GITHUB_PACKAGES=true`.

The next eligible release then pushes the same packages to NuGet.org and GitHub Packages. No
`purview-build.json`, project file, or `nuget.config` change. Package access for downstream
repositories, retention, and failure semantics are documented in
[Release Flow](Release-Flow.md#github-packages).

## Local use

```shell
dotnet new tool-manifest   # only if the repository has no .config/dotnet-tools.json
dotnet tool install Purview.Build
dotnet purview-build
```

`Purview.Build` is the NuGet package ID, so it is the `purview.build` key in
`.config/dotnet-tools.json`, but the installed command is **`purview-build`** (hyphenated). Run
`dotnet purview-build` or `dotnet tool run purview-build`; `dotnet purview.build` is not a command.

`Purview.Build` is an ordinary .NET local tool: the manifest pins the version and `dotnet tool restore`
installs it. Pass `--version` to pin explicitly; omit it to take the latest stable release.

## Release a consuming repository

Releasing consists of bumping the `version` field in the repository's root `package.json` and merging the validated pull request into the release head. The pipeline owns tagging (`v{version}`) and the GitHub release; maintainers must not push release tags manually. See [Release Flow](Release-Flow.md).

## See also

- [Architecture](Architecture.md)
- [Configuration Reference](Configuration-Reference.md)
- [Pipeline Modules](Pipeline-Modules.md)
- [Secrets and Environment Variables](Secrets-and-Environment-Variables.md)