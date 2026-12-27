using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Purview.Build.Release;

namespace Purview.Build.Skills;

/// <summary>
/// The result of a <c>purview-build skills</c> subcommand, rendered for a person or as the JSON
/// contract for <c>--format=json</c>.
/// </summary>
public sealed record SkillsCommandReport
{
	[JsonPropertyName("command")]
	public string Command { get; init; } = string.Empty;

	[JsonPropertyName("succeeded")]
	public bool Succeeded { get; init; }

	[JsonPropertyName("exitCode")]
	public int ExitCode { get; init; }

	[JsonPropertyName("catalogue")]
	public SkillCatalogueReport? Catalogue { get; init; }

	[JsonPropertyName("projects")]
	public IReadOnlyList<SkillsProjectOutcome> Projects { get; init; } = [];

	[JsonPropertyName("skills")]
	public IReadOnlyList<SkillCLIStatus> Skills { get; init; } = [];

	[JsonPropertyName("errors")]
	public IReadOnlyList<string> Errors { get; init; } = [];

	static readonly JsonSerializerOptions JsonOptions = new()
	{
		WriteIndented = true,
		DefaultIgnoreCondition = JsonIgnoreCondition.Never,
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
		TypeInfoResolver = BuildJsonContext.Default,
	};

	public string ToJson()
	{
#if NET11_0_OR_GREATER
		var typeInfo = JsonOptions.GetTypeInfo<SkillsCommandReport>();
#else
		var typeInfo = (System.Text.Json.Serialization.Metadata.JsonTypeInfo<SkillsCommandReport>)
			JsonOptions.GetTypeInfo(typeof(SkillsCommandReport));
#endif
		return JsonSerializer.Serialize(this, typeInfo);
	}
}

/// <summary>What a project-scoped operation (install/uninstall) did to one purview.dev project.</summary>
public sealed record SkillsProjectOutcome
{
	[JsonPropertyName("id")]
	public string Id { get; init; } = string.Empty;

	[JsonPropertyName("name")]
	public string Name { get; init; } = string.Empty;

	[JsonPropertyName("repository")]
	public string Repository { get; init; } = string.Empty;

	[JsonPropertyName("action")]
	public string Action { get; init; } = string.Empty;

	[JsonPropertyName("succeeded")]
	public bool Succeeded { get; init; }

	[JsonPropertyName("skills")]
	public IReadOnlyList<string> Skills { get; init; } = [];

	[JsonPropertyName("error")]
	public string? Error { get; init; }

	[JsonPropertyName("message")]
	public string? Message { get; init; }
}

/// <summary>One entry from the skills CLI's <c>--json</c> output.</summary>
public sealed record SkillCLIStatus
{
	[JsonPropertyName("name")]
	public string Name { get; init; } = string.Empty;

	[JsonPropertyName("status")]
	public string Status { get; init; } = string.Empty;

	[JsonPropertyName("source")]
	public string? Source { get; init; }

	[JsonPropertyName("error")]
	public string? Error { get; init; }

	[JsonPropertyName("reason")]
	public string? Reason { get; init; }

	[JsonIgnore]
	public bool Failed =>
		string.Equals(Status, "failed", StringComparison.OrdinalIgnoreCase)
		|| string.Equals(Status, "error", StringComparison.OrdinalIgnoreCase)
		|| string.Equals(Status, "not_found", StringComparison.OrdinalIgnoreCase);
}
