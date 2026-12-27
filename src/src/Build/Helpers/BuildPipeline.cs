using ModularPipelines.Options;
using Purview.Build.Configuration;

namespace Purview.Build.Helpers;

/// <summary>
/// Builds and runs the tool's pipeline: configuration binding, shared services, module registration, and
/// failure collection.
/// </summary>
/// <remarks>
/// Module failures are reported by the caller (CLI style) rather than thrown, which is why the pipeline is
/// configured with <c>PipelineOptions.ThrowOnPipelineFailure</c> disabled.
/// </remarks>
static class BuildPipeline
{
	/// <summary>
	/// Runs the pipeline and returns the failed module results (empty when every module succeeded or skipped).
	/// </summary>
	public static async Task<IReadOnlyList<IModuleResult>> RunAsync(
		ToolCommandLine commandLine,
		PipelineStartup startup
	)
	{
		ArgumentNullException.ThrowIfNull(commandLine);
		ArgumentNullException.ThrowIfNull(startup);

		var args = commandLine.PipelineArguments;
		var builder = Pipeline.CreateBuilder(
			new PipelineBuilderSettings
			{
				Args = args,
				// The v4 pipeline parses its own planning/selection switches from these arguments and
				// keeps only host arguments for configuration binding.
				WorkingDirectory = startup.RepositoryRoot,
			}
		);

		ConfigurationChain.ApplyToPipeline(builder, startup);
		ApplyLogLevel(builder);
		BindSettings(builder);
		ValidateConfiguration(builder, startup);
		AddGitHubClient(builder);
		AddModules(builder);

		builder.ConfigureOptions(options =>
			options with
			{
				FailureMode = FailureMode.ContinueOnFailure,
				ThrowOnPipelineFailure = false,

				// The ModularPipelines ASCII logo is third-party branding, not build output: a run starts
				// with the tool's own version line.
				Console = options.Console with { PrintLogo = false },

				// Keep V4's run report and bounded local history. CI writes artifacts/run-report.json
				// (uploaded by this repository's workflows); local runs keep duration deltas under
				// .modularpipelines/run-history. Output excerpts make a failed CI report diagnosable
				// without the raw log; V4 masks registered secrets before retaining them.
				RunReport = options.RunReport with
				{
					PipelineIdentity = "purview-build",
					IncludeModuleOutput = true,
				},
			}
		);

		// Modules resolve every configured path relative to the repository root.
		Environment.CurrentDirectory = startup.RepositoryRoot;

		await using var pipeline = await builder.BuildAsync();

		var summary = await pipeline.RunAsync();

		return [.. summary.Failures, .. summary.IgnoredFailures];
	}

	/// <summary>
	/// Fails before the pipeline is built when the resolved configuration cannot support the run, and
	/// rejects configurations that could cause real damage.
	/// </summary>
	/// <remarks>
	/// Both checks run before any module is registered, so nothing is cleaned, restored, built or
	/// published first. A missing local feed path, credential, or solution file is reported here
	/// rather than by the module that happens to need it.
	/// </remarks>
	static void ValidateConfiguration(PipelineBuilder builder, PipelineStartup startup)
	{
		ConfigurationPreflight.Validate(builder.Configuration, startup.RepositoryRoot);

		builder
			.Configuration.GetSection(ReleaseSettings.SectionName)
			.Get<ReleaseSettings>()
			?.ValidateSimulationInterlock();
	}

	/// <summary>
	/// Applies <c>Build:LogLevel</c> to the pipeline logger, defaulting to <see cref="LogLevel.Information"/> so
	/// a run reports each module's command output and progress (set it to <c>Warning</c> for quiet output).
	/// </summary>
	static void ApplyLogLevel(PipelineBuilder builder)
	{
		var configured = builder.Configuration[$"{BuildSettings.SectionName}:{nameof(BuildSettings.LogLevel)}"];

		builder.Logging.SetMinimumLevel(
			Enum.TryParse<LogLevel>(configured, ignoreCase: true, out var logLevel)
				? logLevel
				: LogLevel.Information
		);
	}

	static void BindSettings(PipelineBuilder builder)
	{
		builder.Services.Configure<BuildSettings>(builder.Configuration.GetSection(BuildSettings.SectionName));
		builder.Services.Configure<NuGetSettings>(builder.Configuration.GetSection(NuGetSettings.SectionName));
		builder.Services.Configure<PackValidationSettings>(
			builder.Configuration.GetSection(PackValidationSettings.SectionName)
		);
		builder.Services.Configure<PackageJsonValidationSettings>(
			builder.Configuration.GetSection(PackageJsonValidationSettings.SectionName)
		);
		builder.Services.Configure<PublishLocalNuGetSettings>(
			builder.Configuration.GetSection(PublishLocalNuGetSettings.SectionName)
		);
		builder.Services.Configure<GitHubSettings>(builder.Configuration.GetSection(GitHubSettings.SectionName));
		builder.Services.Configure<ReleaseSettings>(
			builder.Configuration.GetSection(ReleaseSettings.SectionName)
		);
		builder.Services.Configure<VersionSettings>(
			builder.Configuration.GetSection(VersionSettings.SectionName)
		);
	}

	static void AddGitHubClient(PipelineBuilder builder) =>
		builder.Services.AddSingleton<IGitHubClient>(serviceProvider =>
		{
			var settings = serviceProvider.GetRequiredService<IOptions<GitHubSettings>>();

			return new GitHubClient(
				new(settings.Value.ProductHeader),
				new InMemoryCredentialStore(new(settings.Value.GetGitHubToken()))
			);
		});

	static void AddModules(PipelineBuilder builder) =>
		builder
			.AddModule<CleanArtifactsModule>()
			.AddModule<VersionModule>()
			.AddModule<ReportEligibilityModule>()
			.AddModule<ValidatePackageJsonModule>()
			.AddModule<RestoreModule>()
			.AddModule<BuildModule>()
			.AddModule<LintModule>()
			.AddModule<RunTestsModule>()
			.AddModule<PackModule>()
			.AddModule<ValidatePackModule>()
			.AddModule<PublishNuGetModule>()
			.AddModule<PublishGitHubPackagesModule>()
			.AddModule<PublishLocalNuGetModule>()
			.AddModule<CreateGitHubReleaseModule>();
}