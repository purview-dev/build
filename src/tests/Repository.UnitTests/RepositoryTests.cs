using System.Text.RegularExpressions;

namespace Purview.Build.Repository;

/// <summary>
/// Repository-level invariants: the documentation, skills and workflow surfaces stay linked and
/// pinned, and the checked-in repository files remain complete.
/// </summary>
public partial class RepositoryTests
{
	static string Root { get; } = FindRepositoryRoot();

	[Test]
	public async Task WikiSidebar_ListsEveryPageAndEveryLinkResolves()
	{
		var wiki = Path.Combine(Root, "docs", "wiki");
		var sidebar = await File.ReadAllTextAsync(Path.Combine(wiki, "_Sidebar.md"));
		var links = MarkdownLinks(sidebar).ToList();
		var pages = Directory
			.EnumerateFiles(wiki, "*.md")
			.Select(file => Path.GetFileName(file))
			.Where(name => !string.Equals(name, "_Sidebar.md", StringComparison.Ordinal))
			.OrderBy(name => name, StringComparer.Ordinal)
			.ToArray();

		await Assert.That(links.OrderBy(link => link, StringComparer.Ordinal)).IsEquivalentTo(pages);
		foreach (var link in links)
			await Assert
				.That(File.Exists(Path.Combine(wiki, link)))
				.IsTrue()
				.Because($"the wiki sidebar links to '{link}', which does not exist.");
	}

	[Test]
	public async Task WikiPages_EveryRelativeMarkdownLinkResolves()
	{
		var wiki = Path.Combine(Root, "docs", "wiki");
		List<string> broken = [];

		foreach (var file in Directory.EnumerateFiles(wiki, "*.md"))
		{
			var markdown = await File.ReadAllTextAsync(file);
			foreach (var target in MarkdownLinks(markdown))
			{
				if (
					target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
					|| target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
					|| target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
					|| target.StartsWith('#', StringComparison.Ordinal)
				)
					continue;

				var pathPart = target.Split('#')[0];
				if (pathPart.Length == 0)
					continue;

				var resolved = Path.GetFullPath(Path.Combine(wiki, pathPart.Replace('/', Path.DirectorySeparatorChar)));
				if (!File.Exists(resolved) && !Directory.Exists(resolved))
					broken.Add($"{Path.GetFileName(file)} -> {target}");
			}
		}

		await Assert.That(broken).IsEmpty().Because("broken wiki links:\n" + string.Join('\n', broken));
	}

	[Test]
	public async Task AgentsSkillTable_ListsEveryAuthoredSkill()
	{
		var agents = await File.ReadAllTextAsync(Path.Combine(Root, "AGENTS.md"));
		var listed = AgentSkillRowPattern()
			.Matches(agents)
			.Select(match => match.Groups["name"].Value)
			.OrderBy(name => name, StringComparer.Ordinal)
			.ToArray();
		var actual = Directory
			.EnumerateDirectories(Path.Combine(Root, "skills"))
			.Select(directory => Path.GetFileName(directory))
			.OrderBy(name => name, StringComparer.Ordinal)
			.ToArray();

		await Assert.That(listed).IsEquivalentTo(actual);
	}

	[Test]
	public async Task WorkflowUses_EveryExternalActionIsPinnedToACommitSha()
	{
		var manifests = Directory
			.EnumerateFiles(Path.Combine(Root, ".github", "workflows"), "*.yml")
			.Concat(Directory.EnumerateFiles(Path.Combine(Root, "actions"), "action.yml", SearchOption.AllDirectories));
		List<string> unpinned = [];

		foreach (var manifest in manifests)
		{
			foreach (var line in await File.ReadAllLinesAsync(manifest))
			{
				if (!line.TrimStart().StartsWith("uses:", StringComparison.Ordinal))
					continue;

				var value = line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Split('#')[0].Trim();
				if (
					value.StartsWith("./", StringComparison.Ordinal)
					|| (
						value.StartsWith("purview-dev/build/", StringComparison.Ordinal)
						&& value.EndsWith("@main", StringComparison.Ordinal)
					)
				)
					continue;

				if (!PinnedActionPattern().IsMatch(value))
					unpinned.Add($"{Path.GetRelativePath(Root, manifest)}: {value}");
			}
		}

		await Assert
			.That(unpinned)
			.IsEmpty()
			.Because("actions without a commit-SHA pin:\n" + string.Join('\n', unpinned));
	}

	static IEnumerable<string> MarkdownLinks(string markdown) =>
		MarkdownLinkPattern()
			.Matches(markdown)
			.Select(match => match.Groups["target"].Value.Trim())
			.Where(target => target.Length > 0);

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

	[GeneratedRegex(@"\]\((?<target>[^)]+)\)")]
	private static partial Regex MarkdownLinkPattern();

	[GeneratedRegex(@"^\|\s*`skills/(?<name>[^/]+)/`\s*\|", RegexOptions.Multiline)]
	private static partial Regex AgentSkillRowPattern();

	[GeneratedRegex(@"^[^@]+@[0-9a-f]{40}$")]
	private static partial Regex PinnedActionPattern();
}
