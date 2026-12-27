using System.Text.Json;
using Purview.Build.Helpers;
using Purview.Build.Skills;

namespace Purview.Build;

public class SkillsTests
{
	[Test]
	public async Task ToolCommandLine_GivenSkillsInstall_SelectsTheCommandAndOptions()
	{
		var commandLine = ToolCommandLine.Parse([
			"skills",
			"install",
			"build",
			"purview-dev/aspirec4",
			"--format=json",
			"--catalogue",
			"fixtures/skills.json",
			"--runner",
			"bunx",
			"--skills-command",
			"npx -y skills@1",
			"--verbose",
		]);

		await Assert.That(commandLine.Command).IsEqualTo(ToolCommand.Skills);
		await Assert.That(commandLine.Format).IsEqualTo(OutputFormat.Json);
		await Assert.That(commandLine.PipelineArguments).IsEmpty();
		await Assert.That(commandLine.Skills).IsNotNull();

		var skills = commandLine.Skills!;
		await Assert.That(skills.Verb).IsEqualTo(SkillsVerb.Install);
		await Assert.That(skills.Projects).IsEquivalentTo(["build", "purview-dev/aspirec4"]);
		await Assert.That(skills.CatalogueSource).IsEqualTo("fixtures/skills.json");
		await Assert.That(skills.Runner).IsEqualTo("bunx");
		await Assert.That(skills.SkillsCommand).IsEqualTo("npx -y skills@1");
		await Assert.That(skills.Verbose).IsTrue();
	}

	[Test]
	public async Task ToolCommandLine_GivenBareSkills_DefaultsToListFromPurviewDev()
	{
		var commandLine = ToolCommandLine.Parse(["skills"]);

		await Assert.That(commandLine.Command).IsEqualTo(ToolCommand.Skills);
		await Assert.That(commandLine.Skills).IsNotNull();
		await Assert.That(commandLine.Skills!.Verb).IsEqualTo(SkillsVerb.List);
		await Assert.That(commandLine.Skills.CatalogueSource).IsEqualTo(SkillCatalogueLoader.DefaultSource);
	}

	[Test]
	public async Task ToolCommandLine_GivenSkillsAliasesAndFlags_ParsesThem()
	{
		var update = ToolCommandLine.Parse(["skills", "sync", "--dry-run"]);
		var uninstall = ToolCommandLine.Parse(["skills", "rm", "--all"]);

		await Assert.That(update.Skills!.Verb).IsEqualTo(SkillsVerb.Update);
		await Assert.That(update.Skills.DryRun).IsTrue();
		await Assert.That(uninstall.Skills!.Verb).IsEqualTo(SkillsVerb.Uninstall);
		await Assert.That(uninstall.Skills.All).IsTrue();
	}

	[Test]
	public async Task ToolCommandLine_GivenAnUnknownSkillsOption_Throws()
	{
		void Act() => ToolCommandLine.Parse(["skills", "list", "--wat"]);

		var exception = await Assert.That(Act).Throws<InvalidOperationException>();

		await Assert.That(exception!.Message).Contains("--wat");
	}

	[Test]
	public async Task SkillCatalogueLoader_ParsesProjectsAndSkills()
	{
		const string json = /*lang=json,strict*/
			"""
			{
			  "schema": 2,
			  "projects": [
			    {
			      "id": "demo",
			      "name": "Demo",
			      "repository": "purview-dev/demo",
			      "install": { "command": "npx skills add purview-dev/demo" },
			      "skills": [
			        { "name": "demo-one", "description": "First", "url": "https://purview.dev/skills/demo/demo-one/SKILL.md" },
			        { "name": "demo-two" }
			      ]
			    }
			  ]
			}
			""";

		var catalogue = SkillCatalogueLoader.Parse(json);

		await Assert.That(catalogue.Schema).IsEqualTo(2);
		await Assert.That(catalogue.Projects).Count().IsEqualTo(1);
		await Assert.That(catalogue.Projects[0].Id).IsEqualTo("demo");
		await Assert.That(catalogue.Projects[0].Repository).IsEqualTo("purview-dev/demo");
		await Assert
			.That(catalogue.Projects[0].Skills.Select(skill => skill.Name))
			.IsEquivalentTo(["demo-one", "demo-two"]);
	}

	[Test]
	public async Task SkillCatalogueLoader_GivenAnUnsupportedSchema_Throws()
	{
		void Act() => SkillCatalogueLoader.Parse("""{ "schema": 99, "projects": [] }""");

		var exception = await Assert.That(Act).Throws<InvalidOperationException>();

		await Assert.That(exception!.Message).Contains("schema 99");
	}

	[Test]
	public async Task SkillCatalogueLoader_ReadsALocalCatalogueFile()
	{
		using TemporaryDirectory directory = new();
		var path = Path.Combine(directory.Path, "skills.json");
		await File.WriteAllTextAsync(
			path,
			/*lang=json,strict*/
			"""
			{
			  "schema": 2,
			  "projects": [
			    { "id": "demo", "name": "Demo", "repository": "purview-dev/demo", "skills": [{ "name": "demo-one" }] }
			  ]
			}
			"""
		);

		var catalogue = await SkillCatalogueLoader.LoadAsync(path);

		await Assert.That(catalogue.Projects).Count().IsEqualTo(1);
		await Assert.That(catalogue.Projects[0].Skills[0].Name).IsEqualTo("demo-one");
	}

	[Test]
	public async Task SkillCatalogueReport_GivenAPartialInstall_ReportsMissingSkills()
	{
		using TemporaryDirectory directory = new();
		await directory.WriteLockAsync(
			"""
			{
			  "version": 2,
			  "skills": {
			    "demo-one": {
			      "source": "purview-dev/demo",
			      "sourceType": "github",
			      "skillPath": "skills/demo-one/SKILL.md",
			      "computedHash": "abc"
			    }
			  }
			}
			"""
		);
		directory.WriteSkillOnDisk("demo-one");

		var catalogue = DemoCatalogue("demo-one", "demo-two", "demo-three");
		var report = SkillCatalogueReportBuilder.Build(
			catalogue,
			InstalledSkills.Read(directory.Path),
			"catalogue.json"
		);

		var project = report.Projects[0];
		await Assert.That(project.Installed).IsTrue();
		await Assert.That(project.Status).IsEqualTo(SkillCatalogueReportBuilder.Partial);
		await Assert.That(project.TotalSkills).IsEqualTo(3);
		await Assert.That(project.InstalledSkills).IsEqualTo(1);
		await Assert.That(project.MissingSkills).IsEquivalentTo(["demo-two", "demo-three"]);
		await Assert.That(project.MissingFromDisk).IsEmpty();
		await Assert.That(project.Skills[0].OwnedByProject).IsTrue();
		await Assert.That(project.Skills[1].OwnedByProject).IsFalse();
	}

	[Test]
	public async Task SkillCatalogueReport_GivenALockedSkillMissingFromDisk_ReportsMissingFromDisk()
	{
		using TemporaryDirectory directory = new();
		await directory.WriteLockAsync(
			"""
			{
			  "version": 2,
			  "skills": {
			    "demo-one": {
			      "source": "purview-dev/demo",
			      "sourceType": "github",
			      "skillPath": "skills/demo-one/SKILL.md"
			    },
			    "demo-two": {
			      "source": "other/repo",
			      "sourceUrl": "https://github.com/purview-dev/demo.git",
			      "sourceType": "github",
			      "skillPath": "skills/demo-two/SKILL.md"
			    }
			  }
			}
			"""
		);

		var catalogue = DemoCatalogue("demo-one", "demo-two", "demo-three");
		var report = SkillCatalogueReportBuilder.Build(
			catalogue,
			InstalledSkills.Read(directory.Path),
			"catalogue.json"
		);

		var project = report.Projects[0];
		await Assert.That(project.Installed).IsTrue();
		await Assert.That(project.Status).IsEqualTo(SkillCatalogueReportBuilder.Partial);
		await Assert.That(project.InstalledSkills).IsEqualTo(0);
		await Assert.That(project.MissingSkills).IsEquivalentTo(["demo-one", "demo-two", "demo-three"]);
		await Assert.That(project.MissingFromDisk).IsEquivalentTo(["demo-one", "demo-two"]);
	}

	[Test]
	public async Task SkillCatalogueReport_GivenExternalSkills_ListsThemAsOtherSkills()
	{
		using TemporaryDirectory directory = new();
		await directory.WriteLockAsync(
			"""
			{
			  "version": 2,
			  "skills": {
			    "external-skill": {
			      "source": "acme/skills",
			      "sourceType": "github",
			      "skillPath": "skills/external-skill/SKILL.md"
			    }
			  }
			}
			"""
		);

		var report = SkillCatalogueReportBuilder.Build(
			DemoCatalogue("demo-one"),
			InstalledSkills.Read(directory.Path),
			"catalogue.json"
		);

		await Assert.That(report.Projects[0].Installed).IsFalse();
		await Assert.That(report.Projects[0].Status).IsEqualTo(SkillCatalogueReportBuilder.NotInstalled);
		await Assert.That(report.OtherSkills).Count().IsEqualTo(1);
		await Assert.That(report.OtherSkills[0].Name).IsEqualTo("external-skill");
		await Assert.That(report.OtherSkills[0].Source).IsEqualTo("acme/skills");
	}

	[Test]
	public async Task SkillSources_NormalizesGithubShorthandAndUrls()
	{
		InstalledSkillEntry entry = new(
			"demo-one",
			null,
			"https://github.com/purview-dev/demo.git",
			"github",
			"skills/demo-one/SKILL.md",
			null,
			null
		);

		await Assert.That(SkillSources.Matches(entry, "purview-dev/demo")).IsTrue();
		await Assert
			.That(SkillSources.NormalizeRepository("git@github.com:Purview-Dev/Demo.git"))
			.IsEqualTo("PURVIEW-DEV/DEMO");
	}

	[Test]
	public async Task SkillsCLI_ParsesStatusesAndFailuresFromJson()
	{
		const string json = /*lang=json,strict*/
			"""
			[
			  { "name": "demo-one", "status": "updated", "source": "purview-dev/demo" },
			  { "name": "demo-two", "status": "failed", "error": "fetch failed" },
			  { "name": "demo-three", "status": "up_to_date" },
			  { "status": "failed", "error": "audit blocked" }
			]
			""";

		var statuses = SkillsCLI.ParseStatuses(new(0, json, string.Empty), "update");

		await Assert.That(statuses).Count().IsEqualTo(4);
		await Assert.That(statuses[0].Status).IsEqualTo("updated");
		await Assert.That(statuses[0].Failed).IsFalse();
		await Assert.That(statuses[1].Failed).IsTrue();
		await Assert.That(statuses[1].Error).IsEqualTo("fetch failed");
		await Assert.That(statuses[3].Name).IsEmpty();
		await Assert.That(statuses[3].Error).IsEqualTo("audit blocked");
	}

	[Test]
	public async Task SkillsCLILocator_PrefersADirectSkillsExecutable()
	{
		var launch = SkillsCLILocator.Locate(findExecutable: name =>
			name switch
			{
				"skills" => "/tools/skills",
				"npx" => "/tools/npx",
				_ => null,
			}
		);

		await Assert.That(launch.FileName).IsEqualTo("/tools/skills");
		await Assert.That(launch.PrefixArguments).IsEmpty();
	}

	[Test]
	public async Task SkillsCLILocator_UsesTheFirstAvailableRunner()
	{
		var launch = SkillsCLILocator.Locate(runnerOverride: "pnpm", findExecutable: name =>
			name == "bunx" ? "/tools/bunx" : null
		);

		await Assert.That(launch.FileName).IsEqualTo("/tools/bunx");
		await Assert.That(launch.PrefixArguments).IsEquivalentTo(["skills@1"]);
		await Assert.That(launch.Display).IsEqualTo("bunx skills");
	}

	[Test]
	public async Task SkillsCLILocator_GivenACommandOverride_SplitsQuotedArguments()
	{
		var launch = SkillsCLILocator.Locate(
			commandOverride: "\"/opt/Program Files/npx\" -y \"skills@1\"",
			findExecutable: name => name == "/opt/Program Files/npx" ? "/opt/Program Files/npx" : null
		);

		await Assert.That(launch.FileName).IsEqualTo("/opt/Program Files/npx");
		await Assert.That(launch.PrefixArguments).IsEquivalentTo(["-y", "skills@1"]);
	}

	[Test]
	public async Task SkillsCommandReport_ToJson_ExposesTheContract()
	{
		SkillsCommandReport report = new()
		{
			Command = "list",
			Succeeded = true,
			ExitCode = 0,
			Catalogue = SkillCatalogueReportBuilder.Build(
				DemoCatalogue("demo-one"),
				InstalledSkills.Read(Path.GetTempPath()),
				"catalogue.json"
			),
		};

		using var document = JsonDocument.Parse(report.ToJson());
		var root = document.RootElement;

		await Assert.That(root.GetProperty("command").GetString()).IsEqualTo("list");
		await Assert.That(root.GetProperty("succeeded").GetBoolean()).IsTrue();
		await Assert.That(root.GetProperty("exitCode").GetInt32()).IsEqualTo(0);
		await Assert.That(root.TryGetProperty("catalogue", out _)).IsTrue();
		await Assert.That(root.GetProperty("projects").GetArrayLength()).IsEqualTo(0);
		await Assert.That(root.GetProperty("skills").GetArrayLength()).IsEqualTo(0);
		await Assert.That(root.GetProperty("errors").GetArrayLength()).IsEqualTo(0);
	}

	static SkillCatalogue DemoCatalogue(params string[] skillNames) =>
		new(
			2,
			[
				new(
					"demo",
					"Demo",
					"purview-dev/demo",
					[.. skillNames.Select(name => new SkillCatalogueSkill(name, null))]
				),
			]
		);

	sealed class TemporaryDirectory : IDisposable
	{
		public TemporaryDirectory()
		{
			Path = System.IO.Path.Combine(
				System.IO.Path.GetTempPath(),
				"purview-build-skills-" + Guid.NewGuid().ToString("N")
			);
			Directory.CreateDirectory(Path);
		}

		public string Path { get; }

		public Task WriteLockAsync(string json) =>
			File.WriteAllTextAsync(System.IO.Path.Combine(Path, "skills-lock.json"), json);

		public void WriteSkillOnDisk(string name)
		{
			var directory = System.IO.Path.Combine(Path, ".agents", "skills", name);
			Directory.CreateDirectory(directory);
			File.WriteAllText(System.IO.Path.Combine(directory, "SKILL.md"), $"# {name}");
		}

		public void Dispose()
		{
			if (Directory.Exists(Path))
				Directory.Delete(Path, recursive: true);
		}
	}
}
