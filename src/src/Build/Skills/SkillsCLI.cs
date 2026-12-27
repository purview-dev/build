using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Purview.Build.Skills;

/// <summary>Captured output of one child process.</summary>
public sealed record ProcessOutput(int ExitCode, string StandardOutput, string StandardError);

/// <summary>How to invoke the skills CLI on this machine.</summary>
public sealed record SkillsCLILaunch(
	string FileName,
	IReadOnlyList<string> PrefixArguments,
	string Display
);

/// <summary>
/// Locates the skills CLI: a directly installed <c>skills</c> executable first, then the configured
/// package runner and the standard runners, matching the build SDK's resolution order.
/// </summary>
public static class SkillsCLILocator
{
	public const string DefaultRunner = "npx";

	public const string DefaultPackage = "skills@1";

	static readonly string[] RunnerCandidates = ["npx", "bunx", "bun", "pnpm", "yarn", "deno"];

	public static SkillsCLILaunch Locate(
		string? commandOverride = null,
		string? runnerOverride = null,
		Func<string, string?>? findExecutable = null
	)
	{
		findExecutable ??= FindExecutable;

		if (!string.IsNullOrWhiteSpace(commandOverride))
		{
			var tokens = SplitCommandLine(commandOverride);
			if (tokens.Count == 0)
				throw new InvalidOperationException("The --skills-command value cannot be empty.");

			var resolved =
				findExecutable(tokens[0])
				?? (File.Exists(tokens[0]) ? Path.GetFullPath(tokens[0]) : null)
				?? throw new InvalidOperationException(
					$"The --skills-command executable '{tokens[0]}' was not found."
				);

			return new(resolved, tokens.Skip(1).ToArray(), commandOverride.Trim());
		}

		var direct = findExecutable("skills");
		if (direct is not null)
			return new(direct, [], "skills");

		var configuredRunner = string.IsNullOrWhiteSpace(runnerOverride)
			? DefaultRunner
			: runnerOverride.Trim();

		List<string> runners = [configuredRunner];
		foreach (
			var candidate in RunnerCandidates.Where(candidate =>
				!string.Equals(candidate, configuredRunner, StringComparison.OrdinalIgnoreCase)
			)
		)
		{
			runners.Add(candidate);
		}

		foreach (var runner in runners)
		{
			var executable = findExecutable(runner);
			if (executable is null)
				continue;

			if (string.Equals(runner, "skills", StringComparison.OrdinalIgnoreCase))
				return new(executable, [], "skills");

			return new(executable, RunnerArguments(runner), $"{runner} skills");
		}

		throw new InvalidOperationException(
			"Cannot run the skills CLI: none of 'skills' or the package runners "
				+ $"({string.Join(", ", runners)}) was found on PATH. Install Node.js (which provides "
				+ "'npx'), install the skills CLI with 'npm install -g skills', or pass --skills-command."
		);
	}

	static IReadOnlyList<string> RunnerArguments(string runner) =>
		runner.ToUpperInvariant() switch
		{
			"NPX" => ["-y", DefaultPackage],
			"BUNX" => [DefaultPackage],
			"BUN" => ["x", DefaultPackage],
			"PNPM" => ["dlx", DefaultPackage],
			"YARN" => ["dlx", DefaultPackage],
			"DENO" => ["run", "-A", $"npm:{DefaultPackage}"],
			_ => [DefaultPackage],
		};

	public static string? FindExecutable(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return null;

		var isWindows = OperatingSystem.IsWindows();
		var hasSeparator =
			name.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal)
			|| name.Contains(Path.AltDirectorySeparatorChar, StringComparison.Ordinal)
			|| Path.IsPathRooted(name);

		if (hasSeparator)
			return FindFile(name, isWindows);

		var path = Environment.GetEnvironmentVariable("PATH");
		if (string.IsNullOrWhiteSpace(path))
			return null;

		foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
		{
			var candidate = Path.Combine(directory.Trim().Trim('"'), name);
			var found = FindFile(candidate, isWindows);
			if (found is not null)
				return found;
		}

		return null;
	}

	static string? FindFile(string path, bool isWindows)
	{
		if (!isWindows)
			return File.Exists(path) ? Path.GetFullPath(path) : null;

		var extensions = Path.HasExtension(path) ? [string.Empty] : WindowsExtensions();
		foreach (var extension in extensions)
		{
			var candidate = path + extension;
			if (File.Exists(candidate))
				return Path.GetFullPath(candidate);
		}

		return null;
	}

	static string[] WindowsExtensions()
	{
		var pathExt = Environment.GetEnvironmentVariable("PATHEXT");
		var extensions = string.IsNullOrWhiteSpace(pathExt)
			? [".COM", ".EXE", ".BAT", ".CMD"]
			: pathExt.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

		return [.. extensions, string.Empty];
	}

	public static IReadOnlyList<string> SplitCommandLine(string commandLine)
	{
		ArgumentNullException.ThrowIfNull(commandLine);

		List<string> tokens = [];
		StringBuilder current = new();
		var inQuotes = false;
		var hasToken = false;

		foreach (var character in commandLine)
		{
			if (character == '"')
			{
				inQuotes = !inQuotes;
				hasToken = true;
				continue;
			}

			if (char.IsWhiteSpace(character) && !inQuotes)
			{
				if (hasToken)
				{
					tokens.Add(current.ToString());
					current.Clear();
					hasToken = false;
				}

				continue;
			}

			current.Append(character);
			hasToken = true;
		}

		if (hasToken)
			tokens.Add(current.ToString());

		return tokens;
	}
}

/// <summary>Runs child processes and captures their UTF-8 stdout and stderr.</summary>
public static class SkillsProcessRunner
{
	public static async Task<ProcessOutput> RunAsync(
		string fileName,
		IReadOnlyList<string> arguments,
		string workingDirectory,
		CancellationToken cancellationToken = default
	)
	{
		ArgumentNullException.ThrowIfNull(fileName);
		ArgumentNullException.ThrowIfNull(arguments);
		ArgumentNullException.ThrowIfNull(workingDirectory);

		try
		{
			ProcessStartInfo startInfo = new()
			{
				WorkingDirectory = workingDirectory,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				UseShellExecute = false,
				CreateNoWindow = true,
				StandardOutputEncoding = Encoding.UTF8,
				StandardErrorEncoding = Encoding.UTF8,
			};

			if (OperatingSystem.IsWindows() && IsBatchFile(fileName))
			{
				startInfo.FileName = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe";
				startInfo.Arguments = $"/d /s /c \"{BuildCommandLine(fileName, arguments)}\"";
			}
			else
			{
				startInfo.FileName = fileName;
				foreach (var argument in arguments)
					startInfo.ArgumentList.Add(argument);
			}

			using var process =
				Process.Start(startInfo)
				?? throw new InvalidOperationException($"Could not start '{fileName}'.");

			var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
			var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

			try
			{
				await process.WaitForExitAsync(cancellationToken);
			}
			catch (OperationCanceledException)
			{
				try
				{
					process.Kill(entireProcessTree: true);
				}
				catch (InvalidOperationException) { }
				catch (Win32Exception) { }

				throw;
			}

			return new(
				process.ExitCode,
				await outputTask,
				await errorTask
			);
		}
		catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
		{
			throw new InvalidOperationException(
				$"Could not run '{fileName}': {exception.Message}",
				exception
			);
		}
	}

	static bool IsBatchFile(string fileName) =>
		fileName.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
		|| fileName.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

	static string BuildCommandLine(string fileName, IReadOnlyList<string> arguments)
	{
		StringBuilder builder = new();
		builder.Append(QuoteWindowsArgument(fileName));
		foreach (var argument in arguments)
		{
			builder.Append(' ');
			builder.Append(QuoteWindowsArgument(argument));
		}

		return builder.ToString();
	}

	static string QuoteWindowsArgument(string argument)
	{
		if (argument.Length == 0)
			return "\"\"";

		if (!argument.Any(character => char.IsWhiteSpace(character) || character == '"'))
			return argument;

		StringBuilder builder = new();
		builder.Append('"');
		var backslashes = 0;
		foreach (var character in argument)
		{
			if (character == '\\')
			{
				backslashes++;
				continue;
			}

			if (character == '"')
			{
				builder.Append('\\', (backslashes * 2) + 1);
				builder.Append('"');
				backslashes = 0;
				continue;
			}

			builder.Append('\\', backslashes);
			backslashes = 0;
			builder.Append(character);
		}

		builder.Append('\\', backslashes * 2);
		builder.Append('"');

		return builder.ToString();
	}
}

/// <summary>Wraps the skills CLI commands the tool needs.</summary>
public sealed class SkillsCLI
{
	readonly SkillsCLILaunch _launch;
	readonly Func<
		string,
		IReadOnlyList<string>,
		string,
		CancellationToken,
		Task<ProcessOutput>
	> _run;

	public SkillsCLI(SkillsCLILaunch launch, Func<string, IReadOnlyList<string>, string, CancellationToken, Task<ProcessOutput>>? run = null)
	{
		ArgumentNullException.ThrowIfNull(launch);

		_launch = launch;
		_run = run ?? SkillsProcessRunner.RunAsync;
	}

	public string Display => _launch.Display;

	public static SkillsCLI Locate(string? commandOverride = null, string? runnerOverride = null) =>
		new(SkillsCLILocator.Locate(commandOverride, runnerOverride));

	public Task<ProcessOutput> AddAsync(
		string repository,
		IReadOnlyList<string> skillNames,
		string workingDirectory,
		CancellationToken cancellationToken = default
	)
	{
		ArgumentNullException.ThrowIfNull(repository);
		ArgumentNullException.ThrowIfNull(skillNames);
		ArgumentNullException.ThrowIfNull(workingDirectory);

		List<string> arguments = ["add", repository];
		foreach (var skillName in skillNames)
		{
			arguments.Add("--skill");
			arguments.Add(skillName);
		}

		arguments.Add("-y");
		arguments.Add("--json");

		return RunAsync(arguments, workingDirectory, cancellationToken);
	}

	public Task<ProcessOutput> RemoveAsync(
		IReadOnlyList<string> skillNames,
		string workingDirectory,
		CancellationToken cancellationToken = default
	)
	{
		ArgumentNullException.ThrowIfNull(skillNames);
		ArgumentNullException.ThrowIfNull(workingDirectory);

		List<string> arguments = ["remove", .. skillNames, "-y", "--json"];
		return RunAsync(arguments, workingDirectory, cancellationToken);
	}

	public Task<ProcessOutput> UpdateAsync(
		string workingDirectory,
		CancellationToken cancellationToken = default
	)
	{
		ArgumentNullException.ThrowIfNull(workingDirectory);

		return RunAsync(
			["update", "-p", "-y", "--discover", "--json"],
			workingDirectory,
			cancellationToken
		);
	}

	public Task<ProcessOutput> CheckAsync(
		string workingDirectory,
		CancellationToken cancellationToken = default
	)
	{
		ArgumentNullException.ThrowIfNull(workingDirectory);

		return RunAsync(["check", "-p", "--json"], workingDirectory, cancellationToken);
	}

	Task<ProcessOutput> RunAsync(
		IReadOnlyList<string> arguments,
		string workingDirectory,
		CancellationToken cancellationToken
	)
	{
		List<string> complete = [.. _launch.PrefixArguments, .. arguments];
		return _run(_launch.FileName, complete, workingDirectory, cancellationToken);
	}

	public static IReadOnlyList<SkillCLIStatus> ParseStatuses(
		ProcessOutput output,
		string command
	)
	{
		ArgumentNullException.ThrowIfNull(output);
		ArgumentNullException.ThrowIfNull(command);

		var standardOutput = output.StandardOutput.Trim();
		if (standardOutput.Length == 0)
		{
			if (output.ExitCode != 0)
				throw new InvalidOperationException(
					$"skills {command} failed with exit code {output.ExitCode}: {Describe(output)}"
				);

			return [];
		}

		try
		{
			using var document = JsonDocument.Parse(standardOutput);
			if (document.RootElement.ValueKind != JsonValueKind.Array)
				throw new InvalidOperationException(
					$"skills {command} returned JSON that is not an array."
				);

			List<SkillCLIStatus> statuses = [];
			foreach (var element in document.RootElement.EnumerateArray())
			{
				if (element.ValueKind != JsonValueKind.Object)
					continue;

				statuses.Add(
					new()
					{
						Name = ReadString(element, "name") ?? string.Empty,
						Status = ReadString(element, "status") ?? string.Empty,
						Source = ReadString(element, "source"),
						Error = ReadError(element),
						Reason = ReadString(element, "reason"),
					}
				);
			}

			return statuses;
		}
		catch (JsonException exception)
		{
			throw new InvalidOperationException(
				$"skills {command} returned unreadable JSON ({exception.Message}): {Excerpt(standardOutput)}",
				exception
			);
		}
	}

	static string Excerpt(string text) =>
		text.Length <= 500 ? text : text[..500] + "…";

	static string? ReadString(JsonElement element, string property) =>
		element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
			? value.GetString()
			: null;

	static string? ReadError(JsonElement element)
	{
		if (!element.TryGetProperty("error", out var error))
			return null;

		return error.ValueKind switch
		{
			JsonValueKind.String => error.GetString(),
			JsonValueKind.Object => ReadString(error, "message") ?? error.GetRawText(),
			_ => null,
		};
	}

	public static string Describe(ProcessOutput output)
	{
		ArgumentNullException.ThrowIfNull(output);

		var standardError = output.StandardError.Trim();
		if (standardError.Length > 0)
			return standardError;

		var standardOutput = output.StandardOutput.Trim();
		return standardOutput.Length > 0 ? Excerpt(standardOutput) : "no output.";
	}
}
