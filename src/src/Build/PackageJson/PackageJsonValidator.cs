namespace Purview.Build.PackageJson;

/// <summary>
/// Evaluates every applicable rule against one <c>package.json</c> and composes the report.
/// </summary>
/// <remarks>
/// Unlike the release-eligibility evaluator this is a gate: an error-level finding fails whatever
/// asked for the check, because "is this file good enough to publish" is the question being
/// answered. Findings are normalised to <see cref="PackageJsonValidationSettings.PrivateSeverity"/>
/// for a private file and <see cref="PackageJsonValidationSettings.PublicSeverity"/> for a public
/// one. Warning-level findings still fail when
/// <see cref="PackageJsonValidationSettings.TreatWarningsAsErrors"/> says so.
/// </remarks>
static class PackageJsonValidator
{
	public static PackageJsonValidationReport Validate(
		PackageJsonValidationSettings settings,
		PackageJsonValidationContext context
	)
	{
		ArgumentNullException.ThrowIfNull(settings);
		ArgumentNullException.ThrowIfNull(context);

		HashSet<string> disabled = [with(StringComparer.OrdinalIgnoreCase), .. settings.DisabledRules];
		var severity = context.Document.IsPrivate
			? settings.PrivateSeverity
			: settings.PublicSeverity;

		List<PackageJsonRuleResult> results = [with(PackageJsonRules.All.Count)];
		foreach (var rule in PackageJsonRules.All)
		{
			results.Add(
				disabled.Contains(rule.Id)
					? PackageJsonRuleResult.Skipped(rule.Id, "Disabled by PackageJson:DisabledRules.")
					: ApplyVisibilitySeverity(rule.Evaluate(context), severity)
			);
		}

		return PackageJsonValidationReport.From(context, results, settings.TreatWarningsAsErrors);
	}

	static PackageJsonRuleResult ApplyVisibilitySeverity(
		PackageJsonRuleResult result,
		PackageJsonSeverity severity
	) =>
		result.Outcome is PackageJsonRuleOutcome.Fail or PackageJsonRuleOutcome.Warning
			? result with
			{
				Outcome = severity == PackageJsonSeverity.Error
					? PackageJsonRuleOutcome.Fail
					: PackageJsonRuleOutcome.Warning,
			}
			: result;
}
