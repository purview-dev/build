namespace Purview.Build.Settings;

/// <summary>
/// Which registry the repository root <c>package.json</c> serves, and therefore which set of content
/// rules applies to it.
/// </summary>
public enum PackageJsonProfile
{
	/// <summary>
	/// Derived from <see cref="BuildSettings.ProjectType"/>, whether the repository packs, and the
	/// file's own <c>private</c> field.
	/// </summary>
	Auto,

	/// <summary>
	/// A .NET repository that packs NuGet package(s). The file carries the release version and
	/// metadata; it is never published to npm.
	/// </summary>
	DotNetNuGet,

	/// <summary>A .NET repository that packs nothing. The file carries the release version only.</summary>
	DotNetSolution,

	/// <summary>A Web repository whose file is published to npm as a package.</summary>
	WebPackage,

	/// <summary>A Web application. The file is private and is never published.</summary>
	WebApp,
}

/// <summary>
/// Severity assigned to package.json validation findings for a document with the matching
/// <c>private</c> flag.
/// </summary>
public enum PackageJsonSeverity
{
	/// <summary>The finding is reported but does not fail the run.</summary>
	Warning,

	/// <summary>The finding fails the run.</summary>
	Error,
}

/// <summary>
/// Validation of the repository root <c>package.json</c> against the content a best-in-class package
/// of the repository's kind is expected to declare.
/// </summary>
/// <remarks>
/// Enabled by default whenever the repository has a root <c>package.json</c>. Findings on a private
/// file warn by default, while findings on a public file error; both defaults are configurable. The
/// <c>package-validate</c> command runs the same checks on their own, whether or not this section
/// enables the pipeline step.
/// </remarks>
public sealed record PackageJsonValidationSettings
{
	public const string SectionName = "PackageJson";

	/// <summary>
	/// When true, <see cref="Modules.ValidatePackageJsonModule"/> runs as part of the pipeline.
	/// </summary>
	/// <remarks>
	/// Defaults to <see langword="true"/>. The module skips automatically when the repository has no
	/// root <c>package.json</c>.
	/// </remarks>
	public bool Enabled { get; init; } = true;

	/// <summary>
	/// The registry profile whose rules apply, or <see cref="PackageJsonProfile.Auto"/> to derive it
	/// from the project type and the file itself.
	/// </summary>
	public PackageJsonProfile Profile { get; init; } = PackageJsonProfile.Auto;

	/// <summary>
	/// Rule IDs to skip, e.g. <c>["PKG008"]</c> for a repository that deliberately declares no
	/// keywords. Unknown IDs are ignored.
	/// </summary>
	public string[] DisabledRules { get; init; } = [];

	/// <summary>
	/// Extra top-level fields the repository requires on top of the built-in rules, e.g.
	/// <c>["funding"]</c>. Any that is missing or empty is reported by <c>PKG014</c>.
	/// </summary>
	public string[] AdditionalRequiredFields { get; init; } = [];

	/// <summary>
	/// Severity applied to findings when the file declares <c>"private": true</c>.
	/// </summary>
	/// <remarks>Defaults to <see cref="PackageJsonSeverity.Warning"/>.</remarks>
	public PackageJsonSeverity PrivateSeverity { get; init; } = PackageJsonSeverity.Warning;

	/// <summary>
	/// Severity applied to findings when the file is public (does not declare <c>"private": true</c>).
	/// </summary>
	/// <remarks>Defaults to <see cref="PackageJsonSeverity.Error"/>.</remarks>
	public PackageJsonSeverity PublicSeverity { get; init; } = PackageJsonSeverity.Error;

	/// <summary>
	/// When true, a warning-level finding fails the run exactly as an error-level one does. Useful
	/// once the file is clean, to stop it drifting back.
	/// </summary>
	public bool TreatWarningsAsErrors { get; init; }
}
