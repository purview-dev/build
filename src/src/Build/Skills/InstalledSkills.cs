using System.Text.Json;

namespace Purview.Build.Skills;

/// <summary>One entry in the repository's <c>skills-lock.json</c>.</summary>
public sealed record InstalledSkillEntry(
	string Name,
	string? Source,
	string? SourceLocation,
	string? SourceType,
	string? SkillPath,
	string? ComputedHash,
	string? Commit
);

/// <summary>
/// The repository's installed skills: the committed <c>skills-lock.json</c> plus the skills actually
/// present in an agent directory.
/// </summary>
public sealed class InstalledSkills
{
	/// <summary>
	/// Common project-scoped agent skill directories. The skills CLI's canonical location is
	/// <c>.agents/skills</c>; the others cover agents that own their own directory.
	/// </summary>
	static readonly string[] SkillDirectories =
	[
		Path.Combine(".agents", "skills"),
		Path.Combine(".claude", "skills"),
		Path.Combine(".github", "skills"),
		Path.Combine(".cursor", "skills"),
		Path.Combine(".opencode", "skills"),
		Path.Combine(".codex", "skills"),
		Path.Combine(".gemini", "skills"),
		Path.Combine(".windsurf", "skills"),
		Path.Combine(".cline", "skills"),
		Path.Combine(".roo", "skills"),
	];

	InstalledSkills(
		IReadOnlyDictionary<string, InstalledSkillEntry> locked,
		IReadOnlySet<string> presentOnDisk
	)
	{
		Locked = locked;
		PresentOnDisk = presentOnDisk;
	}

	public IReadOnlyDictionary<string, InstalledSkillEntry> Locked { get; }

	public IReadOnlySet<string> PresentOnDisk { get; }

	public bool IsPresentOnDisk(string skillName) => PresentOnDisk.Contains(skillName);

	public static InstalledSkills Read(string repositoryRoot)
	{
		ArgumentNullException.ThrowIfNull(repositoryRoot);

		var locked = ReadLockFile(repositoryRoot);
		var present = ReadPresentSkills(repositoryRoot);

		return new(locked, present);
	}

	static Dictionary<string, InstalledSkillEntry> ReadLockFile(string repositoryRoot)
	{
		var path = Path.Combine(repositoryRoot, "skills-lock.json");
		if (!File.Exists(path))
			return new Dictionary<string, InstalledSkillEntry>(StringComparer.OrdinalIgnoreCase);

		try
		{
			using var document = JsonDocument.Parse(File.ReadAllText(path));
			var root = document.RootElement;
			if (
				root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("skills", out var skills)
				|| skills.ValueKind != JsonValueKind.Object
			)
			{
				return new Dictionary<string, InstalledSkillEntry>(StringComparer.OrdinalIgnoreCase);
			}

			Dictionary<string, InstalledSkillEntry> entries = new(StringComparer.OrdinalIgnoreCase);
			foreach (var property in skills.EnumerateObject())
			{
				var entry = property.Value;
				var name = property.Name;
				if (entry.ValueKind != JsonValueKind.Object)
					continue;

				entries[name] = new(
					name,
					ReadString(entry, "source"),
					ReadString(entry, "sourceUrl"),
					ReadString(entry, "sourceType"),
					ReadString(entry, "skillPath"),
					ReadString(entry, "computedHash"),
					ReadString(entry, "commit")
				);
			}

			return entries;
		}
		catch (JsonException exception)
		{
			throw new InvalidOperationException(
				$"'{path}' is not valid JSON: {exception.Message}",
				exception
			);
		}
	}

	static HashSet<string> ReadPresentSkills(string repositoryRoot)
	{
		HashSet<string> present = new(StringComparer.OrdinalIgnoreCase);

		foreach (var relative in SkillDirectories)
		{
			var directory = Path.Combine(repositoryRoot, relative);
			if (!Directory.Exists(directory))
				continue;

			foreach (var skillDirectory in Directory.EnumerateDirectories(directory))
			{
				if (HasSkillFile(skillDirectory))
					present.Add(Path.GetFileName(skillDirectory));
			}
		}

		return present;
	}

	static bool HasSkillFile(string directory)
	{
		if (File.Exists(Path.Combine(directory, "SKILL.md")))
			return true;

		try
		{
			return Directory
				.EnumerateFiles(directory)
				.Any(file =>
					string.Equals(Path.GetFileName(file), "SKILL.md", StringComparison.OrdinalIgnoreCase)
				);
		}
		catch (IOException)
		{
			return false;
		}
		catch (UnauthorizedAccessException)
		{
			return false;
		}
	}

	static string? ReadString(JsonElement element, string property) =>
		element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
			? value.GetString()
			: null;
}

/// <summary>
/// Normalizes and compares skill lock sources with purview.dev catalogue repositories.
/// </summary>
public static class SkillSources
{
	public static bool Matches(InstalledSkillEntry entry, string projectRepository)
	{
		ArgumentNullException.ThrowIfNull(entry);

		var target = NormalizeRepository(projectRepository);
		if (target.Length == 0)
			return false;

		return NormalizeRepository(entry.Source) == target
			|| NormalizeRepository(entry.SourceLocation) == target;
	}

	public static string NormalizeRepository(string? value)
	{
		if (string.IsNullOrWhiteSpace(value))
			return string.Empty;

		var text = value.Trim().TrimEnd('/');

		if (text.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
		{
			var colon = text.IndexOf(':', StringComparison.Ordinal);
			if (colon >= 0)
				text = text[(colon + 1)..];
		}
		else if (Uri.TryCreate(text, UriKind.Absolute, out var uri))
		{
			if (uri.Scheme == Uri.UriSchemeFile)
				return string.Empty;

			text = uri.AbsolutePath.Trim('/');
		}

		if (text.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
			text = text[..^4];

		var segments = text.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
		if (segments.Length < 2)
			return text.ToUpperInvariant();

		return $"{segments[^2]}/{segments[^1]}".ToUpperInvariant();
	}
}
