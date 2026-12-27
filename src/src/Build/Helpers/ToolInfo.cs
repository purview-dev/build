using Purview.Build.Configuration;
using System.Reflection;

namespace Purview.Build.Helpers;

/// <summary>
/// Identity of the build tool itself, as opposed to the repository it operates on.
/// </summary>
static class ToolInfo
{
	public const string Name = "Purview.Build";

	/// <summary>
	/// The package version of the running tool, without any build metadata (<c>+sha</c>) suffix.
	/// </summary>
	public static string Version { get; } = ResolveVersion();

	public static string VersionLine => $"{Name} {Version}";

	/// <summary>
	/// The <c>--help</c> text, without configuration resolution. Kept for callers that have not
	/// resolved configuration yet; <see cref="BuildHelpText"/> is what the CLI prints.
	/// </summary>
	public static string HelpText => BuildHelpText(resolution: null);

	/// <summary>
	/// The <c>--help</c> text. Treated like any other CLI build tool: usage and options first, then the
	/// configuration keys the tool accepts, then where configuration was actually found.
	/// </summary>
	public static string BuildHelpText(ConfigResolution? resolution) =>
		$$"""
		{{VersionLine}} - shared build, test, pack, and release pipeline.

		The installed command is 'purview-build' (the NuGet package ID is 'Purview.Build', which is
		the 'purview.build' key in .config/dotnet-tools.json).

		Usage:
		  purview-build [pipeline options] [configuration overrides]
		  purview-build release-explain [--format=json]
		  purview-build package-validate [--format=json]
		  purview-build skills [list|install|uninstall|update|check] [projects] [options]

		Commands:
		  release-explain  Explain the release decision and exit, without running any module.
		                   --format=json emits the stable contract the reusable workflow consumes.
		  package-validate Validate the repository root package.json against the rules for the
		                   repository's kind (.NET with or without NuGet packages, npm package, or
		                   web application), and exit: 0 when it passes, 1 when it does not.
		                   --format=json emits a report for a workflow or jq. Needs no
		                   configuration; PackageJson:Enabled only adds it to the pipeline.
		  skills           Manage Agent Skills from the purview.dev catalogue (/skills.json).
		                   list (default) lists every skill project and its local install state.
		                   install [project...] installs selected purview.dev projects (interactive
		                   multi-select when no project is named; --all selects every incomplete one).
		                   uninstall [project...] removes selected installed projects (interactive
		                   when no project is named; --all removes every installed project).
		                   update updates every installed skill from every source and discovers new
		                   or missing skills from tracked sources (--dry-run only checks).
		                   check reports missing skills, available updates and local changes without
		                   mutating anything. --format=json (or --json) emits the report on every
		                   subcommand.
		                   Options: --catalogue <url|path> (default https://purview.dev/skills.json),
		                   --skills-command <command>, --runner <npx|bunx|bun|pnpm|yarn|deno>,
		                   --dry-run, --all, --verbose.

		Options:
		  -v, --version        Print the {{Name}} version and exit.
		  -h, --help           Print this help and exit.
		  -c, --config <path>  Use this configuration file. Absolute, or relative to the current
		                       directory; a directory resolves to purview-build.json inside it.
		                       Skips probing entirely. A path that does not exist is an error.
		      --user-config    Also read machine-local user configuration (local runs only).

		Pipeline options (Modular Pipelines v4):
		  --list-modules       List registered modules, categories, and dependencies.
		  --validate           Validate the pipeline and exit without running modules.
		  --dry-run            Print the dependency-ordered plan without running modules.
		  --module <name>      Run a module and its transitive dependencies (repeatable).
		  --skip-module <name> Exclude a module (repeatable).
		  --categories <name>  Run only modules in the named categories.
		  --ignore-categories <name>
		                       Exclude modules in the named categories.
		  --tags <name>        Run only modules matching a tag.
		  --ignore-tags <name> Exclude modules matching a tag.
		  --graph <format> [path]
		                       Export the dependency graph (mermaid, dot, or json) and exit.
		  --graph-path <path>  Set the graph output path (requires --graph).
		  --no-cache           Disable module cache reads and writes for this run.
		  --rerun-failed       Rerun failed modules and their dependents.
		  --                   Pass the remaining arguments to host configuration unchanged.

		Configuration precedence: command line > environment variables > purview-build.json
		  > user config (opt-in, local only) > defaults.
		  --Build:RunPack=false                        command-line override
		  Build__RunPack=false                         environment variable (nested keys use "__")
		  { "Build": { "RunPack": false } }            purview-build.json

		  PURVIEW_BUILD_CONFIG=<path>       selects WHICH configuration file (--config wins over it)
		  PURVIEW_BUILD_USER_CONFIG=1       same as --user-config
		  MODULAR_PIPELINES_DIRECTORY       unrelated: the directory holding the shipped
		                                    appsettings.json, not repository configuration

		{{DescribeProbeOrder()}}
		{{DescribeResolvedConfig(resolution)}}
		Relative paths in the configuration file (Build:Solution, Build:TestRoot, Build:ArtifactsFolder,
		Build:WebBuildOutput, PackValidation globs) always resolve against the repository root, wherever
		the configuration file itself was found.

		Modules run in dependency order: CleanArtifacts, Version, ReportEligibility, ValidatePackageJson,
		Restore, Build, Lint, RunTests, Pack, ValidatePack, PublishNuGet, PublishGitHubPackages,
		PublishLocalNuGet, CreateGitHubRelease. Each logs a line when it starts and when it finishes; a
		failing run reports the failed module's error and exits 1.

		Required dependencies of the configured capabilities (Build:Solution, Build:CSharpierPath,
		PublishLocalNuGet:LocalFeedPath, NuGet credentials, GitHub token and repository id) are checked
		before any module runs, and every missing requirement is reported at once.

		Set PURVIEW_BUILD_STACKTRACE=1 to include stack traces when an unexpected failure is reported.
		Documentation: https://purview.dev/docs/build/
		""";

	static string DescribeProbeOrder()
	{
		var lines = ConfigProbePaths.All.Select(
			(probe, index) => $"  {index + 1}. {probe.RelativePath,-32} {probe.Rationale}"
		);

		return $"""
			Default probe order, relative to the repository root (first match wins, and any lower-priority
			file that also exists is reported as shadowed, never merged):
			{string.Join(Environment.NewLine, lines)}
			""";
	}

	static string DescribeResolvedConfig(ConfigResolution? resolution)
	{
		if (resolution is null)
			return string.Empty;

		// The resolution is known, so report it. The tool's own help text is not a substitute for the
		return $"""

			Resolved configuration for this directory:
			{string.Join(Environment.NewLine, ConfigurationChain.DescribeResolution(resolution).Select(line => "  " + line))}

			""";
	}

	static string ResolveVersion()
	{
		var assembly = typeof(ToolInfo).Assembly;

		var informationalVersion = assembly
			.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
			?.InformationalVersion;

		if (!string.IsNullOrWhiteSpace(informationalVersion))
		{
			var buildMetadata = informationalVersion.IndexOf('+', StringComparison.Ordinal);
			return buildMetadata < 0 ? informationalVersion : informationalVersion[..buildMetadata];
		}

		return assembly.GetName().Version?.ToString() ?? "unknown";
	}
}
