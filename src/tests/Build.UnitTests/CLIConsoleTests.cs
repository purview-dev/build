using Purview.Build.Helpers;
using Spectre.Console;

namespace Purview.Build;

public class CLIConsoleTests
{
	[Test]
	[NotInParallel]
	public async Task Write_GivenBracketedText_WritesLiteralTextWithoutMarkupParsing()
	{
		var previous = AnsiConsole.Console;
		using StringWriter writer = new();

		try
		{
			AnsiConsole.Console = AnsiConsole.Create(
				new AnsiConsoleSettings
				{
					Ansi = AnsiSupport.No,
					ColorSystem = ColorSystemSupport.NoColors,
					Interactive = InteractionSupport.No,
					Out = new AnsiConsoleOutput(writer),
				}
			);

			CLIConsole.WriteLine("status [installed] and [not-installed]");
			CLIConsole.WriteRaw("report [partial] with [brackets]");

			var output = writer.ToString();
			await Assert.That(output).Contains("[installed]");
			await Assert.That(output).Contains("[not-installed]");
			await Assert.That(output).Contains("[partial]");
			await Assert.That(output).Contains("[brackets]");
			await Assert
				.That(output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries))
				.Count()
				.IsEqualTo(2);
		}
		finally
		{
			AnsiConsole.Console = previous;
		}
	}
}
