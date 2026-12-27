using ModularPipelines.Context;
using Purview.Build.Release;
using System.Diagnostics.CodeAnalysis;

namespace Purview.Build.Modules;

[ModuleCategory("Release")]
[DependsOn<PublishNuGetModule>(Optional = true)]
[DependsOn<PublishGitHubPackagesModule>(Optional = true)]
[DependsOn<ValidatePackModule>(Optional = true)]
[DependsOn<VersionModule>]
public sealed class CreateGitHubReleaseModule(
	IOptions<ReleaseSettings> releaseSettings,
	IOptions<BuildSettings> buildSettings,
	IOptions<GitHubSettings> githubSettings
// Octokit.Release is qualified throughout: Purview.Build.Release is a namespace in this
// assembly, so the unqualified name is ambiguous here.
) : Module<Octokit.Release[]>
{
	protected override void Configure([NotNull] ModuleConfigurationBuilder module)
	{
		var skipDecision = !releaseSettings.Value.ShouldCreateGitHubRelease()
			? SkipDecision.Skip(
				"GitHub release creation is disabled. Set Release__Mode=NuGet (or GitHubRelease), or Release__GitHubRelease=true, to create a GitHub release."
			)
			: SkipDecision.DoNotSkip;

		module.WithSkipWhen(_ => skipDecision);
	}

	protected override async Task<Octokit.Release[]> ExecuteAsync(
		[NotNull] IModuleContext context,
		CancellationToken cancellationToken
	)
	{
		ModuleProgress.Starting(context, nameof(CreateGitHubReleaseModule));

		var token = githubSettings.Value.GetGitHubToken();
		if (!string.IsNullOrWhiteSpace(token))
			context.Security.Secrets.AddSecret(token);

		var versionResult = await context.GetModule<VersionModule>();
		var units =
			versionResult.ValueOrDefault
			?? throw new InvalidOperationException(
				"The version was not produced by the version module."
			);

		if (releaseSettings.Value.DryRun)
		{
			foreach (var unit in units.Units)
			{
				context.Logger.LogInformation(
					"Release:DryRun is set. Would have created GitHub release {Tag}{Prerelease}.",
					unit.Tag,
					releaseSettings.Value.ShouldMarkPrerelease(unit.Version) ? " as a prerelease" : string.Empty
				);
			}

			return [];
		}

		var repositoryIdString = context.Tools.GitHub.EnvironmentVariables.RepositoryId;
		if (!long.TryParse(repositoryIdString, out var repositoryId))
		{
			throw new InvalidOperationException(
				$"Failed to parse RepositoryId '{repositoryIdString}' as a valid long integer."
			);
		}

		List<Octokit.Release> releases = [];

		foreach (var unit in units.Units)
			releases.Add(await CreateReleaseAsync(context, repositoryId, unit, cancellationToken));

		return [.. releases];
	}

	async Task<Octokit.Release> CreateReleaseAsync(
		IModuleContext context,
		long repositoryId,
		ReleaseUnit unit,
		CancellationToken cancellationToken
	)
	{
		// Create a new release on GitHub with the specified tag and generate release notes.
		// Prerelease versions are published as prereleases so they are not presented as the
		// latest stable release.
		var isPrerelease = releaseSettings.Value.ShouldMarkPrerelease(unit.Version);

		// GitHub accepts release assets only while the release is still a draft. A
		// published release is immutable in a repository that enables release
		// immutability, and the asset endpoint then rejects the upload outright
		// ("Cannot upload assets to an immutable release"). A release that carries
		// artifacts is therefore created as a draft, filled, and published once the
		// artifacts are attached; a release with nothing to attach is published in
		// one call, exactly as before.
		var uploadArtifacts = releaseSettings.Value.UploadArtifacts;

		var release = await context
			.Tools.GitHub
			.Client.Repository.Release.Create(
				repositoryId,
				new NewRelease(unit.Tag)
				{
					Name = unit.Tag,
					GenerateReleaseNotes = true,
					Prerelease = isPrerelease,
					Draft = uploadArtifacts,
				}
			);

		context.Logger.LogInformation(
			"Created GitHub release {Tag}{Prerelease}{Draft}.",
			unit.Tag,
			isPrerelease ? " as a prerelease" : string.Empty,
			uploadArtifacts ? " as a draft" : string.Empty
		);

		if (uploadArtifacts)
		{
			await UploadArtifactsAsync(context, release, cancellationToken);

			// Publishing is the last step, so a release is never observable without
			// its artifacts.
			release = await context
				.Tools.GitHub
				.Client.Repository.Release.Edit(
					repositoryId,
					release.Id,
					new ReleaseUpdate { Draft = false }
				);

			context.Logger.LogInformation("Published GitHub release {Tag}.", unit.Tag);
		}

		return release;
	}

	async Task UploadArtifactsAsync(
		IModuleContext context,
		Octokit.Release release,
		CancellationToken cancellationToken
	)
	{
		var artifactsFolder = buildSettings.Value.ArtifactsFolder;
		if (!Directory.Exists(artifactsFolder))
			return;

		foreach (
			var file in Directory.EnumerateFiles(artifactsFolder, "*.*", SearchOption.TopDirectoryOnly)
		)
		{
			await using var stream = File.OpenRead(file);
			await context
				.Tools.GitHub
				.Client.Repository.Release.UploadAsset(
					release,
					new ReleaseAssetUpload
					{
						FileName = Path.GetFileName(file),
						ContentType = "application/octet-stream",
						RawData = stream,
					},
					cancellationToken
				);

			context.Logger.LogInformation("Uploaded release asset {File}.", Path.GetFileName(file));
		}
	}
}
