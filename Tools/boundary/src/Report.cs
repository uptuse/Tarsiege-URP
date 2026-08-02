using System.Text;
using System.Text.Json;

namespace Tarsiege.Boundary;

sealed record Analysis(
    Workspace Workspace,
    BoundaryConfig Config,
    IReadOnlyList<Finding> Findings,
    Baseline Baseline,
    Comparison Comparison)
{
    public IEnumerable<IGrouping<string, Finding>> ByRule =>
        Findings.GroupBy(f => f.RuleId).OrderBy(g => g.Key, StringComparer.Ordinal);

    public IReadOnlyDictionary<Role, int> RoleCounts =>
        Workspace.Files.GroupBy(f => f.Role).ToDictionary(g => g.Key, g => g.Count());
}

static class Report
{
    public static string Text(Analysis analysis, bool listFindings)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Tarsiege simulation boundary — §C9");
        sb.AppendLine();
        sb.AppendLine($"  {analysis.Workspace.Files.Count} files scanned · {analysis.Workspace.SemanticNote}");
        sb.Append("  ");
        sb.AppendLine(string.Join(" · ", analysis.RoleCounts
            .OrderByDescending(kv => kv.Value)
            .Select(kv => $"{kv.Value} {kv.Key.ToString().ToLowerInvariant()}")));
        sb.AppendLine();

        if (analysis.Findings.Count == 0)
        {
            sb.AppendLine("  No findings.");
            return sb.ToString();
        }

        sb.AppendLine($"  {"Rule",-8} {"Title",-38} {"Files",6} {"Found",7} {"Allowed",8}");
        sb.AppendLine($"  {new string('─', 8)} {new string('─', 38)} {new string('─', 6)} {new string('─', 7)} {new string('─', 8)}");
        foreach (var group in analysis.ByRule)
        {
            var rule = Rules.Get(group.Key);
            var allowed = analysis.Baseline.Files.Sum(f => f.Value.TryGetValue(group.Key, out var c) ? c : 0);
            var severity = analysis.Config.IsError(group.Key) ? "" : "  (warn)";
            sb.AppendLine($"  {group.Key,-8} {Truncate(rule.Title, 38),-38} {group.Select(f => f.File).Distinct().Count(),6} {group.Count(),7} {allowed,8}{severity}");
        }
        sb.AppendLine();

        if (listFindings)
        {
            foreach (var group in analysis.ByRule)
            {
                sb.AppendLine($"  {group.Key} — {Rules.Get(group.Key).Title}");
                foreach (var finding in group.Take(200))
                    sb.AppendLine($"    {finding.Location}  {finding.Snippet}");
                if (group.Count() > 200) sb.AppendLine($"    … {group.Count() - 200} more");
                sb.AppendLine();
            }
        }

        var comparison = analysis.Comparison;
        if (comparison.HasRegressions)
        {
            sb.AppendLine($"  REGRESSION — {comparison.Regressions.Sum(r => r.Excess)} finding(s) above baseline:");
            sb.AppendLine();
            foreach (var regression in comparison.Regressions)
            {
                sb.AppendLine($"    {regression.File}");
                sb.AppendLine($"      {regression.RuleId} {Rules.Get(regression.RuleId).Title}: {regression.Actual} found, {regression.Allowed} allowed");
                foreach (var finding in regression.Findings.Take(10))
                    sb.AppendLine($"        line {finding.Line}: {finding.Snippet}");
                sb.AppendLine();
            }
            sb.AppendLine("  Run `Tools/boundary/boundary explain <rule>` for what to do instead.");
        }
        else
        {
            sb.AppendLine($"  No regression against baseline ({analysis.Baseline.Total} recorded).");
        }

        if (comparison.Improvements.Count > 0)
        {
            var removed = comparison.Improvements.Sum(i => i.Removed);
            sb.AppendLine($"  {removed} finding(s) below baseline in {comparison.Improvements.Count} place(s) — " +
                          "re-record with `boundary baseline --update` to lock the improvement in.");
        }

        return sb.ToString();
    }

    /// <summary>A section for docs/STATUS.generated.md, replacing the grep-derived table.</summary>
    public static string Markdown(Analysis analysis)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Simulation-boundary debt (§C9)");
        sb.AppendLine();
        sb.AppendLine($"Measured by `Tools/boundary/boundary` — Roslyn over {analysis.Workspace.Files.Count} files, " +
                      $"{analysis.Workspace.SemanticNote}. Comments, strings, doc blocks, `nameof` and shadowed " +
                      "identifiers are excluded, so these are references the compiler agrees exist.");
        sb.AppendLine();

        sb.AppendLine("| Role | Files |");
        sb.AppendLine("|---|---:|");
        foreach (var (role, count) in analysis.RoleCounts.OrderByDescending(kv => kv.Value))
            sb.AppendLine($"| {role.ToString().ToLowerInvariant()} | {count} |");
        sb.AppendLine();

        sb.AppendLine("| Rule | Violation | Findings | Files | Baseline |");
        sb.AppendLine("|---|---|---:|---:|---:|");
        foreach (var group in analysis.ByRule)
        {
            var rule = Rules.Get(group.Key);
            var allowed = analysis.Baseline.Files.Sum(f => f.Value.TryGetValue(group.Key, out var c) ? c : 0);
            sb.AppendLine($"| `{group.Key}` | {rule.Title} | {group.Count()} | {group.Select(f => f.File).Distinct().Count()} | {allowed} |");
        }
        sb.AppendLine();
        sb.AppendLine(analysis.Comparison.HasRegressions
            ? $"**Above baseline by {analysis.Comparison.Regressions.Sum(r => r.Excess)}.** New gameplay is bypassing the boundary."
            : "**At or below baseline.**");
        return sb.ToString();
    }

    public static string Json(Analysis analysis) => JsonSerializer.Serialize(new
    {
        semantic = analysis.Workspace.SemanticAvailable,
        semanticNote = analysis.Workspace.SemanticNote,
        filesScanned = analysis.Workspace.Files.Count,
        roles = analysis.RoleCounts.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
        totals = analysis.ByRule.ToDictionary(g => g.Key, g => g.Count()),
        baselineTotal = analysis.Baseline.Total,
        regressions = analysis.Comparison.Regressions.Select(r => new { r.File, r.RuleId, r.Allowed, r.Actual, r.Excess }),
        improvements = analysis.Comparison.Improvements.Select(i => new { i.File, i.RuleId, i.Allowed, i.Actual }),
        findings = analysis.Findings.Select(f => new { f.RuleId, f.File, f.Line, f.Column, f.Snippet, Role = f.Role.ToString() }),
    }, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>GitHub Actions annotations — regressions only, so a PR is told what it added.</summary>
    public static string GitHub(Analysis analysis)
    {
        var sb = new StringBuilder();
        foreach (var regression in analysis.Comparison.Regressions)
        foreach (var finding in regression.Findings)
        {
            var rule = Rules.Get(finding.RuleId);
            sb.AppendLine($"::error file={finding.File},line={finding.Line},col={finding.Column}," +
                          $"title={finding.RuleId} {rule.Title} ({rule.Clause})::" +
                          $"{Escape(finding.Snippet)} — {Escape(rule.Why)}");
        }
        return sb.ToString();
    }

    static string Escape(string text) => text.Replace("\n", " ").Replace("\r", "").Replace("::", ":");

    static string Truncate(string text, int width) =>
        text.Length <= width ? text : text[..(width - 1)] + "…";
}
