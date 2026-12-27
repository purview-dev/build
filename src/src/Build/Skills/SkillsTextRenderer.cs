using System.Globalization;
using System.Text;

namespace Purview.Build.Skills;

/// <summary>Renders skill catalogue and operation reports for a human.</summary>
static class SkillsTextRenderer
{
	public static string Render(SkillsCommandReport report, SkillsVerb verb, bool verbose)
	{
		ArgumentNullException.ThrowIfNull(report);

		StringBuilder builder = new();

		switch (verb)
		{
			case SkillsVerb.List:
				RenderCatalogue(builder, report.Catalogue, verbose);
				break;

			case SkillsVerb.Install:
			case SkillsVerb.Uninstall:
				RenderProjectOutcomes(builder, report, verb, verbose);
				break;

			case SkillsVerb.Update:
			case SkillsVerb.Check:
				RenderUpdateOrCheck(builder, report, verb, verbose);
				break;

			default:
				throw new ArgumentOutOfRangeException(nameof(verb), verb, null);
		}

		if (report.Errors.Count > 0)
		{
			if (builder.Length > 0)
				builder.AppendLine();

			builder.AppendLine("Errors:");
			foreach (var error in report.Errors)
				builder.AppendLine(CultureInfo.InvariantCulture, $"  {error}");
		}

		return builder.ToString().TrimEnd();
	}

	static void RenderCatalogue(
		StringBuilder builder,
		SkillCatalogueReport? report,
		bool verbose
	)
	{
		if (report is null)
			return;

		builder.AppendLine(
			CultureInfo.InvariantCulture,
			$"Skill projects in the purview.dev catalogue ({report.Catalogue}):"
		);

		foreach (var project in report.Projects)
		{
			var line =
				$"  {FormatStatus(project.Status),-15} {project.Id,-28} "
				+ $"{project.InstalledSkills}/{project.TotalSkills} installed  ({project.Repository})";

			if (project.MissingSkills.Count > 0 && project.Installed)
				line += $"  missing: {string.Join(", ", project.MissingSkills)}";

			builder.AppendLine(line);

			if (verbose)
			{
				foreach (var skill in project.Skills)
				{
					var marker = skill.OnDisk ? "+" : "-";
					var details = skill.OnDisk
						? (skill.OwnedByProject ? "installed" : "installed (not locked to project)")
						: (skill.OwnedByProject ? "missing from disk" : "not installed");
					builder.AppendLine(
						CultureInfo.InvariantCulture,
						$"      {marker} {skill.Name}  [{details}]"
					);
				}
			}
		}

		if (report.OtherSkills.Count > 0)
		{
			builder.AppendLine();
			builder.AppendLine(
				CultureInfo.InvariantCulture,
				$"Other installed skills (not in the purview.dev catalogue): {report.OtherSkills.Count}"
			);
			foreach (var skill in report.OtherSkills)
				builder.AppendLine(
					CultureInfo.InvariantCulture,
					$"  - {skill.Name} ({skill.Source ?? "unknown source"})"
				);
		}
	}

	static void RenderProjectOutcomes(
		StringBuilder builder,
		SkillsCommandReport report,
		SkillsVerb verb,
		bool verbose
	)
	{
		if (report.Projects.Count == 0)
		{
			builder.AppendLine(
				verb == SkillsVerb.Install
					? "No skill projects selected to install."
					: "No installed purview.dev skill projects selected to uninstall."
			);
			return;
		}

		var verbWord = verb == SkillsVerb.Install ? "install" : "uninstall";
		var pastTense = verb == SkillsVerb.Install ? "Installed" : "Uninstalled";
		foreach (var outcome in report.Projects)
		{
			if (!outcome.Succeeded)
			{
				builder.AppendLine(
					CultureInfo.InvariantCulture,
					$"FAILED to {verbWord} {outcome.Id} ({outcome.Repository}): {outcome.Error ?? "unknown error"}"
				);
				continue;
			}

			if (outcome.Skills.Count == 0)
			{
				builder.AppendLine(
					CultureInfo.InvariantCulture,
					$"Nothing to {verbWord} for {outcome.Id}: {outcome.Message ?? "nothing to do"}"
				);
				continue;
			}

			builder.AppendLine(
				CultureInfo.InvariantCulture,
				$"{pastTense} {outcome.Id} ({outcome.Repository}): {outcome.Skills.Count} skill(s)"
			);

			if (verbose)
			{
				foreach (var skill in outcome.Skills)
					builder.AppendLine(CultureInfo.InvariantCulture, $"  - {skill}");
			}
		}
	}

	static void RenderUpdateOrCheck(
		StringBuilder builder,
		SkillsCommandReport report,
		SkillsVerb verb,
		bool verbose
	)
	{
		builder.AppendLine(
			verb == SkillsVerb.Update
				? "Updating all installed skills (all sources)..."
				: "Checking all installed skills (all sources)..."
		);

		if (report.Skills.Count == 0)
		{
			builder.AppendLine("  No installed skills were reported by the skills CLI.");
		}
		else
		{
			foreach (var skill in report.Skills)
			{
				var source = string.IsNullOrWhiteSpace(skill.Source)
					? string.Empty
					: $" ({skill.Source})";
				var detail = skill.Error ?? skill.Reason;
				var suffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : $": {detail}";
				builder.AppendLine(
					CultureInfo.InvariantCulture,
					$"  {skill.Status,-12} {skill.Name}{source}{suffix}"
				);
			}
		}

		if (report.Catalogue is not null)
		{
			RenderCatalogueIssues(builder, report.Catalogue);

			if (verbose && verb == SkillsVerb.Check)
			{
				builder.AppendLine();
				RenderCatalogue(builder, report.Catalogue, verbose: true);
			}
		}

		if (verb == SkillsVerb.Check)
		{
			builder.AppendLine();
			builder.AppendLine(
				report.Succeeded
					? "All installed skills are up to date and complete."
					: "Skills are missing or out of date."
			);
		}
	}

	static void RenderCatalogueIssues(StringBuilder builder, SkillCatalogueReport report)
	{
		var issues = report
			.Projects.Where(project =>
				project.Installed
				&& (project.MissingSkills.Count > 0 || project.MissingFromDisk.Count > 0)
			)
			.ToList();

		if (issues.Count == 0)
			return;

		builder.AppendLine();
		builder.AppendLine("Catalogue mismatches:");

		foreach (var project in issues)
		{
			if (project.MissingSkills.Count == 0)
				continue;

			var newSkills = project.MissingSkills.Except(
				project.MissingFromDisk,
				StringComparer.OrdinalIgnoreCase
			);
			List<string> details = [];
			if (newSkills.Any())
				details.Add($"missing from the install: {string.Join(", ", newSkills)}");
			if (project.MissingFromDisk.Count > 0)
				details.Add(
					$"locked but not on disk: {string.Join(", ", project.MissingFromDisk)}"
				);

			builder.AppendLine(
				CultureInfo.InvariantCulture,
				$"  {project.Id} ({project.Repository}): {string.Join("; ", details)}"
			);
		}
	}

	static string FormatStatus(string status) =>
		status switch
		{
			SkillCatalogueReportBuilder.Installed => "[installed]",
			SkillCatalogueReportBuilder.Partial => "[partial]",
			_ => "[not-installed]",
		};
}
