using ModularPipelines.Context;
using ModularPipelines.DotNet.Options;
using System.Diagnostics.CodeAnalysis;

namespace Purview.Build.Modules;

[ModuleCategory("Build")]
[DependsOn<CleanArtifactsModule>(Optional = true)]
public sealed class RestoreModule(IOptions<BuildSettings> settings) : Module<CommandResult>
{
	protected override async Task<CommandResult> ExecuteAsync(
		[NotNull] IModuleContext context,
		CancellationToken cancellationToken
	)
	{
		ModuleProgress.Starting(context, nameof(RestoreModule));

		if (settings.Value.ProjectType == ProjectType.Web)
		{
			return await context
				.Shell.RunAsync(
					BunCLIOptions.FromCommand(settings.Value.WebInstallCommand),
					cancellationToken: cancellationToken
				);
		}

		// For non-web projects, perform a .NET restore
		return await context
			.Tools.DotNet
			.RestoreAsync(
				new DotNetRestoreOptions { ProjectSolution = settings.Value.Solution },
				cancellationToken: cancellationToken
			);
	}
}
