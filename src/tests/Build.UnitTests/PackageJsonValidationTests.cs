using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Purview.Build.Modules;
using Purview.Build.PackageJson;
using Purview.Build.Settings;

namespace Purview.Build;

/// <summary>
/// The parts of <c>package.json</c> validation that the scenario fixture does not drive: the npm
/// name rules, profile resolution, the unreadable-file path, and the JSON contract.
/// </summary>
public class PackageJsonValidationTests
{
	// A file that satisfies every rule for the profile it is read as.
	const string CompleteDotNetDocument = /*lang=json,strict*/
		"""
		{
			"name": "contoso.widgets",
			"version": "1.2.3",
			"description": "Widget primitives for Contoso applications.",
			"license": "MIT",
			"author": { "name": "Contoso" },
			"homepage": "https://contoso.example/widgets",
			"bugs": { "url": "https://contoso.example/widgets/issues" },
			"repository": { "type": "git", "url": "git+https://contoso.example/widgets.git" },
			"keywords": ["widgets"],
			"private": true
		}
		""";

	[Test]
	public async Task RepositoryPackageJson_ValidatesWithShippedDefaults()
	{
		var root = FindRepositoryRoot();
		ConfigurationBuilder configurationBuilder = new();
		configurationBuilder.AddJsonFile(Path.Combine(root, "src", "src", "Build", "appsettings.json"));
		configurationBuilder.AddJsonFile(Path.Combine(root, ".config", "purview-build.json"), optional: true);
		var configuration = configurationBuilder.Build();

		var settings = configuration
			.GetSection(PackageJsonValidationSettings.SectionName)
			.Get<PackageJsonValidationSettings>()
			?? new();
		var build = configuration.GetSection(BuildSettings.SectionName).Get<BuildSettings>() ?? new();
		var version = configuration.GetSection(VersionSettings.SectionName).Get<VersionSettings>() ?? new();

		var report = PackageJsonValidationRunner.Run(settings, build, version, root);

		await Assert.That(settings.Enabled).IsTrue();
		await Assert.That(report.Succeeded).IsTrue().Because(PackageJsonValidationReportText.Render(report));
		await Assert.That(report.ErrorCount).IsEqualTo(0);
		await Assert.That(report.WarningCount).IsEqualTo(0);
	}

	[Test]
	public async Task Settings_DefaultToEnabledWithPrivateWarningsAndPublicErrors()
	{
		PackageJsonValidationSettings settings = new();

		await Assert.That(settings.Enabled).IsTrue();
		await Assert.That(settings.PrivateSeverity).IsEqualTo(PackageJsonSeverity.Warning);
		await Assert.That(settings.PublicSeverity).IsEqualTo(PackageJsonSeverity.Error);
	}

	[Test]
	public async Task Validate_GivenPrivateDocumentWithMissingDescription_WarnsInsteadOfFailing()
	{
		var report = Validate(
			CompleteDotNetDocument.Replace(
				"\"description\": \"Widget primitives for Contoso applications.\",",
				string.Empty,
				StringComparison.Ordinal
			),
			PackageJsonProfile.DotNetNuGet
		);

		await Assert.That(report.Succeeded).IsTrue().Because(PackageJsonValidationReportText.Render(report));
		await Assert.That(report.ExitCode).IsEqualTo(0);
		await Assert.That(report.ErrorCount).IsEqualTo(0);
		await Assert.That(report.Results.Single(result => result.RuleId == "PKG003").Outcome).IsEqualTo("warning");
	}

	[Test]
	public async Task Validate_GivenPublicDocumentWithMissingPrivateFlag_ErrorsByDefault()
	{
		var report = Validate(
			CompleteDotNetDocument.Replace("\"private\": true", "\"private\": false", StringComparison.Ordinal),
			PackageJsonProfile.DotNetNuGet
		);

		await Assert.That(report.Succeeded).IsFalse();
		await Assert.That(report.ExitCode).IsEqualTo(1);
		await Assert.That(report.Results.Single(result => result.RuleId == "PKG009").Outcome).IsEqualTo("fail");
	}

	[Test]
	public async Task Validate_GivenPrivateSeverityError_FailsOnPrivateFindings()
	{
		var report = Validate(
			CompleteDotNetDocument.Replace(
				"\"description\": \"Widget primitives for Contoso applications.\",",
				string.Empty,
				StringComparison.Ordinal
			),
			PackageJsonProfile.DotNetNuGet,
			privateSeverity: PackageJsonSeverity.Error
		);

		await Assert.That(report.Succeeded).IsFalse();
		await Assert.That(report.ExitCode).IsEqualTo(1);
		await Assert.That(report.Results.Single(result => result.RuleId == "PKG003").Outcome).IsEqualTo("fail");
	}

	[Test]
	public async Task Validate_GivenPublicSeverityWarning_WarnsOnPublicFindings()
	{
		var report = Validate(
			CompleteDotNetDocument.Replace("\"private\": true", "\"private\": false", StringComparison.Ordinal),
			PackageJsonProfile.DotNetNuGet,
			publicSeverity: PackageJsonSeverity.Warning
		);

		await Assert.That(report.Succeeded).IsTrue().Because(PackageJsonValidationReportText.Render(report));
		await Assert.That(report.ExitCode).IsEqualTo(0);
		await Assert.That(report.Results.Single(result => result.RuleId == "PKG009").Outcome).IsEqualTo("warning");
	}

	[Test]
	public async Task Validate_GivenPrivateWarningAndTreatWarningsAsErrors_Fails()
	{
		var report = Validate(
			CompleteDotNetDocument.Replace(
				"\"description\": \"Widget primitives for Contoso applications.\",",
				string.Empty,
				StringComparison.Ordinal
			),
			PackageJsonProfile.DotNetNuGet,
			treatWarningsAsErrors: true
		);

		await Assert.That(report.Succeeded).IsFalse();
		await Assert.That(report.ExitCode).IsEqualTo(1);
		await Assert.That(report.Results.Single(result => result.RuleId == "PKG003").Outcome).IsEqualTo("warning");
	}

	[Test]
	public async Task ModuleSkipDecision_GivenExistingFileAndDefaults_Runs()
	{
		var directory = NewTemporaryDirectory();

		try
		{
			await File.WriteAllTextAsync(Path.Combine(directory, "package.json"), "{}");

			var decision = ValidatePackageJsonModule.GetSkipDecision(new PackageJsonValidationSettings(), directory);

			await Assert.That(decision.ShouldSkip).IsFalse();
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	[Test]
	public async Task ModuleSkipDecision_GivenMissingFile_Skips()
	{
		var directory = NewTemporaryDirectory();

		try
		{
			var decision = ValidatePackageJsonModule.GetSkipDecision(new PackageJsonValidationSettings(), directory);

			await Assert.That(decision.ShouldSkip).IsTrue();
			await Assert.That(decision.Reason).Contains("No package.json");
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	[Test]
	public async Task ModuleSkipDecision_GivenDisabledConfiguration_SkipsEvenWhenFileExists()
	{
		var directory = NewTemporaryDirectory();

		try
		{
			await File.WriteAllTextAsync(Path.Combine(directory, "package.json"), "{}");

			var decision = ValidatePackageJsonModule.GetSkipDecision(
				new PackageJsonValidationSettings { Enabled = false },
				directory
			);

			await Assert.That(decision.ShouldSkip).IsTrue();
			await Assert.That(decision.Reason).Contains("disabled");
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	[Test]
	public async Task Validate_GivenACompleteDocument_PassesEveryRule()
	{
		var report = Validate(CompleteDotNetDocument, PackageJsonProfile.DotNetNuGet);

		await Assert.That(report.Succeeded).IsTrue().Because(PackageJsonValidationReportText.Render(report));
		await Assert.That(report.ErrorCount).IsEqualTo(0);
		await Assert.That(report.WarningCount).IsEqualTo(0);
		await Assert.That(report.ExitCode).IsEqualTo(0);
	}

	[Test]
	public async Task Validate_GivenAnEmptyDocument_StillReportsEveryRule()
	{
		// One missing field must not hide the rest of the findings; the report is the whole picture.
		var report = Validate("{}", PackageJsonProfile.DotNetNuGet);

		await Assert
			.That(report.Results.Select(result => result.RuleId))
			.IsEquivalentTo(PackageJsonRules.All.Select(rule => rule.Id));
	}

	[Test]
	public async Task Validate_GivenARuleDisabledInConfiguration_SkipsItRatherThanFailingIt()
	{
		const string document = /*lang=json,strict*/
			"""
			{
				"name": "contoso.widgets",
				"version": "1.2.3",
				"description": "Widget primitives for Contoso applications.",
				"license": "MIT",
				"author": { "name": "Contoso" },
				"homepage": "https://contoso.example/widgets",
				"repository": { "type": "git", "url": "git+https://contoso.example/widgets.git" },
				"private": true
			}
			""";

		var report = Validate(document, PackageJsonProfile.DotNetNuGet, disabledRules: ["PKG008"]);

		await Assert.That(report.Succeeded).IsTrue().Because(PackageJsonValidationReportText.Render(report));
		await Assert.That(report.Results.Single(result => result.RuleId == "PKG008").Outcome).IsEqualTo("skipped");
	}

	[Test]
	public async Task Validate_GivenAnUnparseableFile_ReportsPkg000WithoutThrowing()
	{
		var report = Validate("this is not JSON", PackageJsonProfile.DotNetNuGet);

		await Assert.That(report.Succeeded).IsFalse();
		await Assert.That(report.ExitCode).IsEqualTo(1);
		await Assert.That(report.Results).Count().IsEqualTo(1);
		await Assert.That(report.Results[0].RuleId).IsEqualTo(PackageJsonRules.ReadFailureRuleId);
	}

	[Test]
	public async Task Validate_GivenAMissingFile_ReportsPkg000WithoutThrowing()
	{
		var directory = NewTemporaryDirectory();

		try
		{
			var report = PackageJsonValidationRunner.Run(
				new PackageJsonValidationSettings(),
				new BuildSettings(),
				new VersionSettings(),
				directory
			);

			await Assert.That(report.Succeeded).IsFalse();
			await Assert.That(report.Results[0].RuleId).IsEqualTo(PackageJsonRules.ReadFailureRuleId);
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	[Test]
	public async Task ToJson_ExposesTheContractACallerReads()
	{
		var report = Validate(CompleteDotNetDocument, PackageJsonProfile.DotNetNuGet);

		using var document = JsonDocument.Parse(report.ToJson());
		var root = document.RootElement;

		await Assert.That(root.TryGetProperty("file", out _)).IsTrue();
		await Assert.That(root.TryGetProperty("profile", out _)).IsTrue();
		await Assert.That(root.TryGetProperty("succeeded", out _)).IsTrue();
		await Assert.That(root.TryGetProperty("exitCode", out _)).IsTrue();
		await Assert.That(root.TryGetProperty("errorCount", out _)).IsTrue();
		await Assert.That(root.TryGetProperty("warningCount", out _)).IsTrue();
		await Assert.That(root.TryGetProperty("results", out _)).IsTrue();
		await Assert.That(root.TryGetProperty("errors", out _)).IsTrue();
		await Assert.That(root.TryGetProperty("warnings", out _)).IsTrue();

		await Assert.That(root.GetProperty("profile").GetString()).IsEqualTo("DotNetNuGet");
		await Assert.That(root.GetProperty("results").GetArrayLength()).IsEqualTo(PackageJsonRules.All.Count);
	}

	[Test]
	public async Task Rules_HaveUniquePermanentIds()
	{
		var ids = PackageJsonRules.All.Select(rule => rule.Id).ToArray();

		await Assert.That(ids.Distinct(StringComparer.Ordinal)).Count().IsEqualTo(ids.Length);
		await Assert.That(PackageJsonRules.IsKnown(PackageJsonRules.ReadFailureRuleId)).IsTrue();
	}

	[Test]
	public async Task Profile_AutoResolvesFromTheProjectShape()
	{
		await Assert
			.That(
				PackageJsonProfiles.Resolve(
					PackageJsonProfile.Auto,
					ProjectType.DotNet,
					packsNuGetPackages: true,
					isPrivate: true
				)
			)
			.IsEqualTo(PackageJsonProfile.DotNetNuGet);

		await Assert
			.That(
				PackageJsonProfiles.Resolve(
					PackageJsonProfile.Auto,
					ProjectType.DotNet,
					packsNuGetPackages: false,
					isPrivate: true
				)
			)
			.IsEqualTo(PackageJsonProfile.DotNetSolution);

		await Assert
			.That(
				PackageJsonProfiles.Resolve(
					PackageJsonProfile.Auto,
					ProjectType.Web,
					packsNuGetPackages: false,
					isPrivate: true
				)
			)
			.IsEqualTo(PackageJsonProfile.WebApp);

		await Assert
			.That(
				PackageJsonProfiles.Resolve(
					PackageJsonProfile.Auto,
					ProjectType.Web,
					packsNuGetPackages: false,
					isPrivate: false
				)
			)
			.IsEqualTo(PackageJsonProfile.WebPackage);
	}

	[Test]
	public async Task Profile_GivenAnExplicitProfile_IsNotDerived()
	{
		var resolved = PackageJsonProfiles.Resolve(
			PackageJsonProfile.WebApp,
			ProjectType.DotNet,
			packsNuGetPackages: true,
			isPrivate: true
		);

		await Assert.That(resolved).IsEqualTo(PackageJsonProfile.WebApp);
		await Assert.That(PackageJsonProfiles.IsWeb(resolved)).IsTrue();
		await Assert.That(PackageJsonProfiles.Publishes(resolved)).IsFalse();
	}

	[Test]
	public async Task NpmNames_AcceptEveryValidShape()
	{
		foreach (var name in new[] { "build", "purview-build", "@purview/build", "a", "b2.c_d" })
		{
			await Assert
				.That(NpmNames.DescribeProblem(name))
				.IsNull()
				.Because($"'{name}' is a valid npm package name.");
		}
	}

	[Test]
	public async Task NpmNames_RejectEveryInvalidShape()
	{
		string[] invalid =
		[
			string.Empty,
			"Build",
			".hidden",
			"_private",
			"has space",
			"node_modules",
			"favicon.ico",
			"a/b",
			"@scope",
			"@scope/",
			"@/name",
			"ünicode",
		];

		foreach (var name in invalid)
		{
			await Assert
				.That(NpmNames.DescribeProblem(name))
				.IsNotNull()
				.Because($"'{name}' is not a valid npm package name.");
		}
	}

	static PackageJsonValidationReport Validate(
		string packageJson,
		PackageJsonProfile profile,
		ProjectType projectType = ProjectType.DotNet,
		IReadOnlyList<string>? disabledRules = null,
		bool treatWarningsAsErrors = false,
		PackageJsonSeverity? privateSeverity = null,
		PackageJsonSeverity? publicSeverity = null
	)
	{
		var directory = NewTemporaryDirectory();

		try
		{
			File.WriteAllText(Path.Combine(directory, "package.json"), packageJson);

			PackageJsonValidationSettings settings = new()
			{
				Enabled = true,
				Profile = profile,
				DisabledRules = disabledRules is null ? [] : [.. disabledRules],
				TreatWarningsAsErrors = treatWarningsAsErrors,
				PrivateSeverity = privateSeverity ?? PackageJsonSeverity.Warning,
				PublicSeverity = publicSeverity ?? PackageJsonSeverity.Error,
			};

			BuildSettings build = new() { ProjectType = projectType, RunPack = true };

			return PackageJsonValidationRunner.Run(settings, build, new VersionSettings(), directory);
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	static string NewTemporaryDirectory()
	{
		var directory = Path.Combine(Path.GetTempPath(), "purview-build-packagejson-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(directory);

		return directory;
	}

	static string FindRepositoryRoot()
	{
		for (
			var directory = new DirectoryInfo(AppContext.BaseDirectory);
			directory is not null;
			directory = directory.Parent
		)
		{
			if (
				File.Exists(Path.Combine(directory.FullName, "package.json"))
				&& File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))
			)
				return directory.FullName;
		}

		throw new InvalidOperationException($"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
	}
}
