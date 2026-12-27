using System.Text.Json.Serialization;

namespace Purview.Build.Skills;

/// <summary>The state of the repository's skills against the purview.dev catalogue.</summary>
public sealed record SkillCatalogueReport
{
	[JsonPropertyName("schema")]
	public int Schema { get; init; } = 1;

	[JsonPropertyName("catalogue")]
	public string Catalogue { get; init; } = string.Empty;

	[JsonPropertyName("projects")]
	public IReadOnlyList<SkillProjectReport> Projects { get; init; } = [];

	[JsonPropertyName("otherSkills")]
	public IReadOnlyList<OtherSkillReport> OtherSkills { get; init; } = [];
}

/// <summary>One catalogue project and how much of it is installed in this repository.</summary>
public sealed record SkillProjectReport
{
	[JsonPropertyName("id")]
	public string Id { get; init; } = string.Empty;

	[JsonPropertyName("name")]
	public string Name { get; init; } = string.Empty;

	[JsonPropertyName("repository")]
	public string Repository { get; init; } = string.Empty;

	[JsonPropertyName("installed")]
	public bool Installed { get; init; }

	[JsonPropertyName("status")]
	public string Status { get; init; } = string.Empty;

	[JsonPropertyName("totalSkills")]
	public int TotalSkills { get; init; }

	[JsonPropertyName("installedSkills")]
	public int InstalledSkills { get; init; }

	[JsonPropertyName("missingSkills")]
	public IReadOnlyList<string> MissingSkills { get; init; } = [];

	[JsonPropertyName("missingFromDisk")]
	public IReadOnlyList<string> MissingFromDisk { get; init; } = [];

	[JsonPropertyName("skills")]
	public IReadOnlyList<SkillProjectSkillReport> Skills { get; init; } = [];
}

/// <summary>One catalogue skill's local installation state.</summary>
public sealed record SkillProjectSkillReport
{
	[JsonPropertyName("name")]
	public string Name { get; init; } = string.Empty;

	[JsonPropertyName("description")]
	public string? Description { get; init; }

	[JsonPropertyName("installed")]
	public bool Installed { get; init; }

	[JsonPropertyName("onDisk")]
	public bool OnDisk { get; init; }

	[JsonPropertyName("locked")]
	public bool Locked { get; init; }

	[JsonPropertyName("ownedByProject")]
	public bool OwnedByProject { get; init; }

	[JsonPropertyName("source")]
	public string? Source { get; init; }
}

/// <summary>An installed skill that does not belong to a purview.dev catalogue project.</summary>
public sealed record OtherSkillReport
{
	[JsonPropertyName("name")]
	public string Name { get; init; } = string.Empty;

	[JsonPropertyName("source")]
	public string? Source { get; init; }

	[JsonPropertyName("sourceType")]
	public string? SourceType { get; init; }
}

/// <summary>Builds the catalogue report from the catalogue and the repository's local skill state.</summary>
public static class SkillCatalogueReportBuilder
{
	public const string NotInstalled = "not-installed";
	public const string Partial = "partial";
	public const string Installed = "installed";

	public static SkillCatalogueReport Build(
		SkillCatalogue catalogue,
		InstalledSkills installed,
		string catalogueSource
	)
	{
		ArgumentNullException.ThrowIfNull(catalogue);
		ArgumentNullException.ThrowIfNull(installed);

		List<SkillProjectReport> projects = [];
		HashSet<string> catalogueSkillNames = new(StringComparer.OrdinalIgnoreCase);

		foreach (var project in catalogue.Projects)
		{
			List<SkillProjectSkillReport> skills = [];
			List<string> missingSkills = [];
			List<string> missingFromDisk = [];

			foreach (var skill in project.Skills)
			{
				catalogueSkillNames.Add(skill.Name);

				installed.Locked.TryGetValue(skill.Name, out var entry);
				var onDisk = installed.IsPresentOnDisk(skill.Name);
				var ownedByProject = entry is not null && SkillSources.Matches(entry, project.Repository);

				if (!onDisk)
				{
					missingSkills.Add(skill.Name);
					if (ownedByProject)
						missingFromDisk.Add(skill.Name);
				}

				skills.Add(
					new()
					{
						Name = skill.Name,
						Description = skill.Description,
						Installed = onDisk,
						OnDisk = onDisk,
						Locked = entry is not null,
						OwnedByProject = ownedByProject,
						Source = entry?.Source ?? entry?.SourceLocation,
					}
				);
			}

			var hasProjectLockEntry = installed.Locked.Values.Any(entry =>
				SkillSources.Matches(entry, project.Repository)
			);
			var active = hasProjectLockEntry || skills.Any(skill => skill.OnDisk || skill.OwnedByProject);
			var complete = active && skills.All(skill => skill.OnDisk);

			var status = !active ? NotInstalled : complete ? Installed : Partial;

			projects.Add(
				new()
				{
					Id = project.Id,
					Name = project.Name,
					Repository = project.Repository,
					Installed = active,
					Status = status,
					TotalSkills = skills.Count,
					InstalledSkills = skills.Count(skill => skill.OnDisk),
					MissingSkills = missingSkills,
					MissingFromDisk = missingFromDisk,
					Skills = skills,
				}
			);
		}

		var otherSkills = installed
			.Locked.Values.Where(entry =>
				!catalogueSkillNames.Contains(entry.Name)
				&& !catalogue.Projects.Any(project =>
					SkillSources.Matches(entry, project.Repository)
				)
			)
			.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
			.Select(entry => new OtherSkillReport
			{
				Name = entry.Name,
				Source = entry.Source ?? entry.SourceLocation,
				SourceType = entry.SourceType,
			})
			.ToList();

		return new()
		{
			Catalogue = catalogueSource,
			Projects = projects,
			OtherSkills = otherSkills,
		};
	}
}
