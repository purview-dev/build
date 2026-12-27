using Purview.Build.Configuration;
using Spectre.Console;

namespace Purview.Build.Skills;

/// <summary>
/// Manages Agent Skills from the purview.dev catalog: listing projects, installing and uninstalling
/// by purview project, updating every installed skill from every source, and detecting missing skills.
/// </summary>
static class SkillsCommand
{
	public static async Task<int> RunAsync(
		ToolCommandLine commandLine,
		PipelineStartup startup,
		CancellationToken cancellationToken = default
	)
	{
		ArgumentNullException.ThrowIfNull(commandLine);
		ArgumentNullException.ThrowIfNull(startup);

		var request =
			commandLine.Skills
			?? throw new InvalidOperationException("The skills command-line options were not parsed.");

		var catalogue = await SkillCatalogueLoader.LoadAsync(
			request.CatalogueSource,
			cancellationToken
		);
		var installed = InstalledSkills.Read(startup.RepositoryRoot);
		var initialReport = SkillCatalogueReportBuilder.Build(
			catalogue,
			installed,
			request.CatalogueSource
		);

		var allowPrompt =
			commandLine.Format == OutputFormat.Text
			&& AnsiConsole.Profile.Capabilities.Interactive;
		var renderVerb = request.Verb;

		SkillsCommandReport report;
		switch (request.Verb)
		{
			case SkillsVerb.List:
				report = new()
				{
					Command = "list",
					Succeeded = true,
					ExitCode = 0,
					Catalogue = initialReport,
				};
				break;

			case SkillsVerb.Install:
				report = await InstallAsync(
					request,
					startup.RepositoryRoot,
					catalogue,
					initialReport,
					allowPrompt,
					cancellationToken
				);
				break;

			case SkillsVerb.Uninstall:
				report = await UninstallAsync(
					request,
					startup.RepositoryRoot,
					catalogue,
					installed,
					initialReport,
					allowPrompt,
					cancellationToken
				);
				break;

			case SkillsVerb.Update:
				if (request.DryRun)
				{
					renderVerb = SkillsVerb.Check;
					report = await CheckAsync(
						request,
						startup.RepositoryRoot,
						initialReport,
						installed,
						cancellationToken
					);
				}
				else
				{
					report = await UpdateAsync(
						request,
						startup.RepositoryRoot,
						catalogue,
						initialReport,
						installed,
						cancellationToken
					);
				}
				break;

			case SkillsVerb.Check:
				report = await CheckAsync(
					request,
					startup.RepositoryRoot,
					initialReport,
					installed,
					cancellationToken
				);
				break;

			default:
				throw new InvalidOperationException($"Unknown skills command '{request.Verb}'.");
		}

		CLIConsole.WriteRaw(
			commandLine.Format == OutputFormat.Json
				? report.ToJson()
				: SkillsTextRenderer.Render(report, renderVerb, request.Verbose)
		);

		return report.ExitCode;
	}

	static async Task<SkillsCommandReport> InstallAsync(
		SkillsCommandLine request,
		string repositoryRoot,
		SkillCatalogue catalogue,
		SkillCatalogueReport initialReport,
		bool allowPrompt,
		CancellationToken cancellationToken
	)
	{
		var states = initialReport.Projects.ToDictionary(
			project => project.Id,
			StringComparer.OrdinalIgnoreCase
		);

		List<SkillCatalogueProject> projects;
		if (request.All)
		{
			projects = catalogue
				.Projects.Where(project =>
					!states.TryGetValue(project.Id, out var state)
					|| state.Status != SkillCatalogueReportBuilder.Installed
				)
				.ToList();
		}
		else if (request.Projects.Count > 0)
		{
			projects = ResolveProjects(catalogue, request.Projects);
		}
		else
		{
			EnsureCanPrompt(
				allowPrompt,
				"No skill project was specified. Pass one or more project ids, use --all, or run interactively."
			);
			projects = PromptSelection(
				catalogue.Projects,
				states,
				"Select purview.dev skill projects to install"
			);
		}

		if (projects.Count == 0)
			return Successful("install", initialReport);

		SkillsCLI? skillsCli = null;
		List<SkillsProjectOutcome> outcomes = [];
		List<SkillCLIStatus> statuses = [];

		foreach (var project in projects)
		{
			if (project.Skills.Count == 0)
			{
				outcomes.Add(
					new()
					{
						Id = project.Id,
						Name = project.Name,
						Repository = project.Repository,
						Action = "install",
						Succeeded = true,
						Message = "the project publishes no skills",
					}
				);
				continue;
			}

			var skillNames = project.Skills.Select(skill => skill.Name).ToList();

			try
			{
				skillsCli ??= SkillsCLI.Locate(request.SkillsCommand, request.Runner);
				var output = await skillsCli.AddAsync(
					project.Repository,
					skillNames,
					repositoryRoot,
					cancellationToken
				);
				var parsed = SkillsCLI.ParseStatuses(output, "add");
				statuses.AddRange(parsed);

				var failed = output.ExitCode != 0 || parsed.Any(status => status.Failed);
				var error = failed
					? parsed.FirstOrDefault(status => status.Error is not null)?.Error
						?? SkillsCLI.Describe(output)
					: null;

				outcomes.Add(
					new()
					{
						Id = project.Id,
						Name = project.Name,
						Repository = project.Repository,
						Action = "install",
						Succeeded = !failed,
						Skills = failed
							? parsed
								.Where(status => !status.Failed && !string.IsNullOrEmpty(status.Name))
								.Select(status => status.Name)
								.ToList()
							: skillNames,
						Error = error,
					}
				);
			}
			catch (Exception exception) when (IsOperationFailure(exception))
			{
				outcomes.Add(
					new()
					{
						Id = project.Id,
						Name = project.Name,
						Repository = project.Repository,
						Action = "install",
						Succeeded = false,
						Skills = skillNames,
						Error = exception.Message,
					}
				);
			}
		}

		var succeeded = outcomes.All(outcome => outcome.Succeeded);
		return new()
		{
			Command = "install",
			Succeeded = succeeded,
			ExitCode = succeeded ? 0 : 1,
			Catalogue = RefreshReport(catalogue, repositoryRoot, request.CatalogueSource),
			Projects = outcomes,
			Skills = statuses,
		};
	}

	static async Task<SkillsCommandReport> UninstallAsync(
		SkillsCommandLine request,
		string repositoryRoot,
		SkillCatalogue catalogue,
		InstalledSkills installed,
		SkillCatalogueReport initialReport,
		bool allowPrompt,
		CancellationToken cancellationToken
	)
	{
		var states = initialReport.Projects.ToDictionary(
			project => project.Id,
			StringComparer.OrdinalIgnoreCase
		);
		var installedProjects = catalogue
			.Projects.Where(project =>
				states.TryGetValue(project.Id, out var state) && state.Installed
			)
			.ToList();

		List<SkillCatalogueProject> projects;
		if (request.All)
		{
			projects = installedProjects;
		}
		else if (request.Projects.Count > 0)
		{
			projects = ResolveProjects(catalogue, request.Projects);
		}
		else
		{
			EnsureCanPrompt(
				allowPrompt,
				"No skill project was specified. Pass one or more project ids, use --all, or run interactively."
			);
			projects = PromptSelection(
				installedProjects,
				states,
				"Select purview.dev skill projects to uninstall"
			);
		}

		if (projects.Count == 0)
			return Successful("uninstall", initialReport);

		SkillsCLI? skillsCli = null;
		List<SkillsProjectOutcome> outcomes = [];
		List<SkillCLIStatus> statuses = [];

		foreach (var project in projects)
		{
			var names = installed
				.Locked.Values.Where(entry => SkillSources.Matches(entry, project.Repository))
				.Select(entry => entry.Name)
				.Concat(
					project
						.Skills.Where(skill => installed.IsPresentOnDisk(skill.Name))
						.Select(skill => skill.Name)
				)
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
				.ToList();

			if (names.Count == 0)
			{
				outcomes.Add(
					new()
					{
						Id = project.Id,
						Name = project.Name,
						Repository = project.Repository,
						Action = "uninstall",
						Succeeded = true,
						Message = "no skills are installed",
					}
				);
				continue;
			}

			try
			{
				skillsCli ??= SkillsCLI.Locate(request.SkillsCommand, request.Runner);
				var output = await skillsCli.RemoveAsync(names, repositoryRoot, cancellationToken);
				var parsed = SkillsCLI.ParseStatuses(output, "remove");
				statuses.AddRange(parsed);

				var failed = output.ExitCode != 0 || parsed.Any(status => status.Failed);
				var removed = parsed
					.Where(status =>
						string.Equals(status.Status, "removed", StringComparison.OrdinalIgnoreCase)
					)
					.Select(status => status.Name)
					.Where(name => !string.IsNullOrEmpty(name))
					.ToList();

				outcomes.Add(
					new()
					{
						Id = project.Id,
						Name = project.Name,
						Repository = project.Repository,
						Action = "uninstall",
						Succeeded = !failed,
						Skills = failed ? removed : removed.Count > 0 ? removed : names,
						Error = failed
							? parsed.FirstOrDefault(status => status.Error is not null)?.Error
								?? SkillsCLI.Describe(output)
							: null,
					}
				);
			}
			catch (Exception exception) when (IsOperationFailure(exception))
			{
				outcomes.Add(
					new()
					{
						Id = project.Id,
						Name = project.Name,
						Repository = project.Repository,
						Action = "uninstall",
						Succeeded = false,
						Skills = names,
						Error = exception.Message,
					}
				);
			}
		}

		var succeeded = outcomes.All(outcome => outcome.Succeeded);
		return new()
		{
			Command = "uninstall",
			Succeeded = succeeded,
			ExitCode = succeeded ? 0 : 1,
			Catalogue = RefreshReport(catalogue, repositoryRoot, request.CatalogueSource),
			Projects = outcomes,
			Skills = statuses,
		};
	}

	static async Task<SkillsCommandReport> UpdateAsync(
		SkillsCommandLine request,
		string repositoryRoot,
		SkillCatalogue catalogue,
		SkillCatalogueReport initialReport,
		InstalledSkills installed,
		CancellationToken cancellationToken
	)
	{
		if (installed.Locked.Count == 0)
		{
			return new()
			{
				Command = "update",
				Succeeded = true,
				ExitCode = 0,
				Catalogue = initialReport,
			};
		}

		try
		{
			var skillsCli = SkillsCLI.Locate(request.SkillsCommand, request.Runner);
			var output = await skillsCli.UpdateAsync(repositoryRoot, cancellationToken);
			var statuses = SkillsCLI.ParseStatuses(output, "update");
			var failedStatuses = statuses.Where(status => status.Failed).ToList();
			var failed = output.ExitCode != 0 || failedStatuses.Count > 0;
			List<string> errors = [];

			if (failed)
			{
				errors.AddRange(
					failedStatuses.Select(status =>
						string.IsNullOrEmpty(status.Name)
							? status.Error ?? "skills update failed"
							: $"{status.Name}: {status.Error ?? status.Reason ?? "failed"}"
					)
				);
				if (errors.Count == 0)
					errors.Add(SkillsCLI.Describe(output));
			}

			return new()
			{
				Command = "update",
				Succeeded = !failed,
				ExitCode = failed ? 1 : 0,
				Catalogue = RefreshReport(catalogue, repositoryRoot, request.CatalogueSource),
				Skills = statuses,
				Errors = errors,
			};
		}
		catch (Exception exception) when (IsOperationFailure(exception))
		{
			return new()
			{
				Command = "update",
				Succeeded = false,
				ExitCode = 1,
				Catalogue = initialReport,
				Errors = [exception.Message],
			};
		}
	}

	static async Task<SkillsCommandReport> CheckAsync(
		SkillsCommandLine request,
		string repositoryRoot,
		SkillCatalogueReport initialReport,
		InstalledSkills installed,
		CancellationToken cancellationToken
	)
	{
		List<SkillCLIStatus> statuses = [];
		List<string> errors = [];
		var cliFailed = false;
		var cliIssues = false;

		if (installed.Locked.Count > 0)
		{
			try
			{
				var skillsCli = SkillsCLI.Locate(request.SkillsCommand, request.Runner);
				var output = await skillsCli.CheckAsync(repositoryRoot, cancellationToken);
				statuses = SkillsCLI.ParseStatuses(output, "check").ToList();
				cliFailed = statuses.Any(status => status.Failed);
				cliIssues =
					output.ExitCode != 0
					|| cliFailed
					|| statuses.Any(status =>
						status.Status is "outdated" or "missing" or "modified"
					);
			}
			catch (Exception exception) when (IsOperationFailure(exception))
			{
				cliFailed = true;
				errors.Add(exception.Message);
			}
		}

		var catalogueIssues = initialReport.Projects.Any(project =>
			project.Installed
			&& (project.MissingSkills.Count > 0 || project.MissingFromDisk.Count > 0)
		);
		var succeeded = !cliFailed && !cliIssues && !catalogueIssues;

		return new()
		{
			Command = "check",
			Succeeded = succeeded,
			ExitCode = succeeded ? 0 : 1,
			Catalogue = initialReport,
			Skills = statuses,
			Errors = errors,
		};
	}

	static SkillCatalogueReport RefreshReport(
		SkillCatalogue catalogue,
		string repositoryRoot,
		string catalogueSource
	) =>
		SkillCatalogueReportBuilder.Build(
			catalogue,
			InstalledSkills.Read(repositoryRoot),
			catalogueSource
		);

	static SkillsCommandReport Successful(string command, SkillCatalogueReport catalogue) =>
		new()
		{
			Command = command,
			Succeeded = true,
			ExitCode = 0,
			Catalogue = catalogue,
		};

	static List<SkillCatalogueProject> ResolveProjects(
		SkillCatalogue catalogue,
		IReadOnlyList<string> requested
	)
	{
		List<SkillCatalogueProject> projects = [];

		foreach (var name in requested)
		{
			var match = catalogue.Projects.FirstOrDefault(project =>
				string.Equals(project.Id, name, StringComparison.OrdinalIgnoreCase)
				|| string.Equals(project.Repository, name, StringComparison.OrdinalIgnoreCase)
				|| string.Equals(project.Name, name, StringComparison.OrdinalIgnoreCase)
			);

			if (match is null)
			{
				var known = string.Join(", ", catalogue.Projects.Select(project => project.Id));
				throw new InvalidOperationException(
					$"Unknown purview.dev skill project '{name}'. Known projects: {known}."
				);
			}

			if (projects.All(existing => !string.Equals(existing.Id, match.Id, StringComparison.OrdinalIgnoreCase)))
				projects.Add(match);
		}

		return projects;
	}

	static void EnsureCanPrompt(bool allowPrompt, string message)
	{
		if (!allowPrompt)
			throw new InvalidOperationException(message);
	}

	static List<SkillCatalogueProject> PromptSelection(
		IReadOnlyList<SkillCatalogueProject> projects,
		Dictionary<string, SkillProjectReport> states,
		string title
	)
	{
		if (projects.Count == 0)
			return [];

		Dictionary<string, string> labels = new(StringComparer.OrdinalIgnoreCase);
		foreach (var project in projects)
		{
			states.TryGetValue(project.Id, out var state);
			var stateText = state is null
				? "0/0 installed"
				: $"{state.InstalledSkills}/{state.TotalSkills} installed";
			labels[project.Id] = Markup.Escape(
				$"{project.Id} - {project.Name} ({project.Repository}) [{stateText}]"
			);
		}

		var prompt = new MultiSelectionPrompt<string>()
			.Title(title)
			.NotRequired()
			.PageSize(Math.Clamp(projects.Count, 3, 20))
			.MoreChoicesText("[grey](Move up and down to reveal more projects)[/]")
			.InstructionsText(
				"[grey](Press [blue]<space>[/] to toggle, [green]<enter>[/] to accept)[/]"
			)
			.UseConverter(id => labels[id]);

		foreach (var project in projects)
			prompt.AddChoice(project.Id);

		var selected = AnsiConsole.Prompt(prompt);
		return projects
			.Where(project => selected.Contains(project.Id, StringComparer.OrdinalIgnoreCase))
			.ToList();
	}

	static bool IsOperationFailure(Exception exception) =>
		exception is InvalidOperationException
			or IOException
			or System.ComponentModel.Win32Exception;
}
