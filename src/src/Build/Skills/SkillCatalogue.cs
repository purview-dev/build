using System.Text.Json;

namespace Purview.Build.Skills;

/// <summary>
/// The purview.dev skill catalogue (<c>/skills.json</c>): every Purview project that publishes Agent
/// Skills, with the skills it publishes.
/// </summary>
public sealed record SkillCatalogue(int Schema, IReadOnlyList<SkillCatalogueProject> Projects);

/// <summary>One Purview project that publishes Agent Skills.</summary>
public sealed record SkillCatalogueProject(
	string Id,
	string Name,
	string Repository,
	IReadOnlyList<SkillCatalogueSkill> Skills
);

/// <summary>One Agent Skill declared by a catalogue project.</summary>
public sealed record SkillCatalogueSkill(string Name, string? Description);

/// <summary>
/// Reads the product catalogue's machine-readable skill index from purview.dev, or from a local
/// catalogue file for offline use and tests.
/// </summary>
public static class SkillCatalogueLoader
{
	public const string DefaultSource = "https://purview.dev/skills.json";

	const int SupportedSchema = 2;

	static readonly HttpClient SharedClient = CreateClient();

	static HttpClient CreateClient()
	{
		HttpClient client = new() { Timeout = TimeSpan.FromSeconds(30) };
		client.DefaultRequestHeaders.UserAgent.ParseAdd($"{ToolInfo.Name}/{ToolInfo.Version}");

		return client;
	}

	public static Task<SkillCatalogue> LoadAsync(
		string source,
		CancellationToken cancellationToken = default
	) => LoadAsync(source, SharedClient, cancellationToken);

	public static async Task<SkillCatalogue> LoadAsync(
		string source,
		HttpClient httpClient,
		CancellationToken cancellationToken = default
	)
	{
		ArgumentNullException.ThrowIfNull(httpClient);

		if (string.IsNullOrWhiteSpace(source))
			throw new InvalidOperationException("The skill catalogue source cannot be empty.");

		string json;

		if (
			Uri.TryCreate(source, UriKind.Absolute, out var uri)
			&& (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
		)
		{
			try
			{
				json = await httpClient.GetStringAsync(uri, cancellationToken);
			}
			catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
			{
				throw new InvalidOperationException(
					$"Could not read the skill catalogue from '{source}': {exception.Message}",
					exception
				);
			}
		}
		else
		{
			var path = Path.GetFullPath(source);
			if (!File.Exists(path))
				throw new InvalidOperationException($"The skill catalogue file '{path}' does not exist.");

			json = await File.ReadAllTextAsync(path, cancellationToken);
		}

		return Parse(json, source);
	}

	public static SkillCatalogue Parse(string json, string source = "skill catalogue")
	{
		ArgumentNullException.ThrowIfNull(json);

		try
		{
			using var document = JsonDocument.Parse(json);
			var root = document.RootElement;

			if (root.ValueKind != JsonValueKind.Object)
				throw new InvalidOperationException($"'{source}' is not a JSON object.");

			var schema = SupportedSchema;
			if (root.TryGetProperty("schema", out var schemaElement))
			{
				if (schemaElement.ValueKind != JsonValueKind.Number || !schemaElement.TryGetInt32(out schema))
					throw new InvalidOperationException(
						$"'{source}' has a non-numeric catalogue schema version."
					);

				if (schema != SupportedSchema)
					throw new InvalidOperationException(
						$"'{source}' uses catalogue schema {schema}; this tool supports schema {SupportedSchema}."
					);
			}

			if (
				!root.TryGetProperty("projects", out var projectsElement)
				|| projectsElement.ValueKind != JsonValueKind.Array
			)
			{
				throw new InvalidOperationException(
					$"'{source}' does not contain a 'projects' array."
				);
			}

			List<SkillCatalogueProject> projects = [];
			foreach (var projectElement in projectsElement.EnumerateArray())
			{
				if (projectElement.ValueKind != JsonValueKind.Object)
					throw new InvalidOperationException(
						$"'{source}' contains a project entry that is not a JSON object."
					);

				var id = ReadRequiredString(projectElement, "id", source);
				var name = ReadOptionalString(projectElement, "name") ?? id;
				var repository = ReadRequiredString(projectElement, "repository", source);

				List<SkillCatalogueSkill> skills = [];
				if (
					projectElement.TryGetProperty("skills", out var skillsElement)
					&& skillsElement.ValueKind == JsonValueKind.Array
				)
				{
					foreach (var skillElement in skillsElement.EnumerateArray())
					{
						if (skillElement.ValueKind != JsonValueKind.Object)
							throw new InvalidOperationException(
								$"'{source}' project '{id}' contains a skill entry that is not a JSON object."
							);

						skills.Add(
							new(
								ReadRequiredString(skillElement, "name", $"{source} project '{id}'"),
								ReadOptionalString(skillElement, "description")
							)
						);
					}
				}

				projects.Add(new(id, name, repository, skills));
			}

			return new(schema, projects);
		}
		catch (JsonException exception)
		{
			throw new InvalidOperationException(
				$"'{source}' is not valid skill catalogue JSON: {exception.Message}",
				exception
			);
		}
	}

	static string ReadRequiredString(JsonElement element, string property, string source)
	{
		var value = ReadOptionalString(element, property);
		if (string.IsNullOrWhiteSpace(value))
			throw new InvalidOperationException(
				$"'{source}' contains an entry without a non-empty '{property}'."
			);

		return value;
	}

	static string? ReadOptionalString(JsonElement element, string property) =>
		element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
			? value.GetString()
			: null;
}
