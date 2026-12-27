using Purview.Build.PackageJson;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Purview.Build.Modules;

/// <summary>
/// Validates the repository root <c>package.json</c> against the content a best-in-class package of
/// the repository's kind is expected to declare.
/// </summary>
/// <remarks>
/// Enabled by default whenever the repository has a root <c>package.json</c>; set
/// <c>PackageJson:Enabled=false</c> to opt out. The same checks are always available on their own
/// through <c>purview-build package-validate</c>, which needs no configuration at all.
/// </remarks>
[ModuleCategory("Build")]
[DependsOn<VersionModule>]
public sealed class ValidatePackageJsonModule(
	IOptions<BuildSettings> buildSettings,
	IOptions<VersionSettings> versionSettings,
	IOptions<PackageJsonValidationSettings> packageJsonSettings
) : Module<PackageJsonValidationReport>
{
	internal static SkipDecision GetSkipDecision(
		PackageJsonValidationSettings settings,
		string repositoryRoot
	)
	{
		if (!settings.Enabled)
		{
			return SkipDecision.Skip(
				"package.json validation is disabled. Set PackageJson__Enabled=true to enable it, "
					+ "or run 'purview-build package-validate' on its own."
			);
		}

		return File.Exists(Path.Combine(repositoryRoot, PackageJsonValidationRunner.FileName))
			? SkipDecision.DoNotSkip
			: SkipDecision.Skip("No package.json exists at the repository root.");
	}

	protected override void Configure([NotNull] ModuleConfigurationBuilder module)
	{
		var skipDecision = GetSkipDecision(
			packageJsonSettings.Value,
			PathHelpers.FindRepositoryRoot()
		);

		module.WithSkipWhen(_ => skipDecision);
	}

	protected override async Task<PackageJsonValidationReport> ExecuteAsync(
		[NotNull] IModuleContext context,
		CancellationToken cancellationToken
	)
	{
		ModuleProgress.Starting(context, nameof(ValidatePackageJsonModule));

		var versionResult = await context.GetModule<VersionModule>();
		var resolvedVersion = versionResult.ValueOrDefault?.RawVersion;

		var report = PackageJsonValidationRunner.Run(
			packageJsonSettings.Value,
			buildSettings.Value,
			versionSettings.Value,
			PathHelpers.FindRepositoryRoot(),
			resolvedVersion
		);

		foreach (var result in report.Results)
		{
			context.Logger.LogInformation(
				"  {Outcome,-7} {RuleId} {Message}",
				result.Outcome,
				result.RuleId,
				result.Message
			);
		}

		context.Summary.KeyValue("package.json", "Profile", report.Profile);
		context.Summary.KeyValue(
			"package.json",
			"Errors",
			report.ErrorCount.ToString(CultureInfo.InvariantCulture)
		);
		context.Summary.KeyValue(
			"package.json",
			"Warnings",
			report.WarningCount.ToString(CultureInfo.InvariantCulture)
		);

		if (!report.Succeeded)
			throw new InvalidOperationException(PackageJsonValidationReportText.Render(report));

		return report;
	}
}
