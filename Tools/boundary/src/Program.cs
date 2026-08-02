namespace Tarsiege.Boundary;

static class Program
{
    static int Main(string[] args)
    {
        try { return Run(args); }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"boundary: {ex.Message}");
            return 2;
        }
    }

    static int Run(string[] args)
    {
        var options = CommandLine.Parse(args);
        if (options.ShowHelp) { Console.WriteLine(CommandLine.Usage); return 0; }

        if (options.Command == "explain") return Explain(options.Argument);

        var toolDir = Path.Combine(options.RepoRoot, "Tools", "boundary");
        var configPath = options.ConfigPath ?? Path.Combine(toolDir, "boundary.json");
        var baselinePath = options.BaselinePath ?? Path.Combine(toolDir, "baseline.json");

        var config = BoundaryConfig.Load(configPath);
        var workspace = Workspace.Load(options.RepoRoot, options.UnityRoot, config, options.Defines);

        if (workspace.Files.Count == 0)
        {
            Console.Error.WriteLine($"boundary: no .cs files under {string.Join(", ", config.Roots)}.");
            return 2;
        }

        var findings = new Detector(workspace, config).Run();
        var baseline = Baseline.Load(baselinePath);
        var comparison = Comparison.Between(baseline, findings, config);
        var analysis = new Analysis(workspace, config, findings, baseline, comparison);

        switch (options.Command)
        {
            case "baseline":
                if (!options.Update)
                {
                    Console.WriteLine($"Baseline holds {baseline.Total} finding(s) across {baseline.Files.Count} file(s).");
                    Console.WriteLine($"Current tree has {findings.Count(f => config.IsError(f.RuleId))} error-severity finding(s).");
                    Console.WriteLine("Pass --update to re-record.");
                    return 0;
                }
                Baseline.From(findings.Where(f => config.IsError(f.RuleId)), Workspace.Relative(options.RepoRoot, configPath))
                        .Save(baselinePath);
                Console.WriteLine($"Recorded {findings.Count(f => config.IsError(f.RuleId))} finding(s) to " +
                                  $"{Workspace.Relative(options.RepoRoot, baselinePath)}.");
                return 0;

            case "report":
                Console.Write(Emit(analysis, options.Format, listFindings: true));
                return 0;

            case "check":
                Console.Write(Emit(analysis, options.Format, listFindings: options.Verbose));
                return comparison.HasRegressions ? 1 : 0;

            default:
                Console.Error.WriteLine($"boundary: unknown command '{options.Command}'.");
                Console.Error.WriteLine(CommandLine.Usage);
                return 2;
        }
    }

    static string Emit(Analysis analysis, string format, bool listFindings) => format switch
    {
        "text" => Report.Text(analysis, listFindings),
        "markdown" or "md" => Report.Markdown(analysis),
        "json" => Report.Json(analysis) + "\n",
        "github" => Report.GitHub(analysis) + Report.Text(analysis, listFindings: false),
        _ => throw new ArgumentException($"unknown --format '{format}' (text, markdown, json, github)"),
    };

    static int Explain(string ruleId)
    {
        var rules = string.IsNullOrWhiteSpace(ruleId)
            ? Rules.All
            : Rules.All.Where(r => string.Equals(r.Id, ruleId, StringComparison.OrdinalIgnoreCase)).ToList();

        if (rules.Count == 0)
        {
            Console.Error.WriteLine($"boundary: no rule '{ruleId}'. Known: {string.Join(", ", Rules.All.Select(r => r.Id))}");
            return 2;
        }

        foreach (var rule in rules)
        {
            Console.WriteLine($"{rule.Id}  {rule.Title}   [{rule.Clause}]");
            foreach (var line in Wrap(rule.Why, 88)) Console.WriteLine($"    {line}");
            Console.WriteLine();
        }
        return 0;
    }

    static IEnumerable<string> Wrap(string text, int width)
    {
        var line = new System.Text.StringBuilder();
        foreach (var word in text.Split(' '))
        {
            if (line.Length > 0 && line.Length + word.Length + 1 > width)
            {
                yield return line.ToString();
                line.Clear();
            }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0) yield return line.ToString();
    }
}

sealed class CommandLine
{
    public string Command { get; private set; } = "check";
    public string Argument { get; private set; } = "";
    public string RepoRoot { get; private set; } = Directory.GetCurrentDirectory();
    public string UnityRoot { get; private set; } = "";
    public string ConfigPath { get; private set; }
    public string BaselinePath { get; private set; }
    public string Format { get; private set; } = "text";
    public bool Update { get; private set; }
    public bool Verbose { get; private set; }
    public bool ShowHelp { get; private set; }
    public List<string> Defines { get; } = new();

    public const string Usage = """
        Tarsiege simulation-boundary gate (§C9) — Roslyn analysis with no Unity Editor.

          Tools/boundary/boundary check    [--format text|markdown|json|github] [--verbose]
          Tools/boundary/boundary report   [--format text|markdown|json|github]
          Tools/boundary/boundary baseline [--update]
          Tools/boundary/boundary explain  [RULE]

        check      analyse and compare to baseline.json; exit 1 on any error-severity regression
        report     print the full finding list; always exits 0
        baseline   show, or with --update re-record, the permitted debt
        explain    what a rule means and what to do instead

        Options
          --format F      output shape (default text). `github` also emits Actions annotations.
          --verbose       list every finding, not just regressions
          --define SYM    add a preprocessor symbol; by default none are set, which analyses
                          the shipping player configuration (#if UNITY_EDITOR regions excluded)
          --config PATH   override boundary.json
          --baseline PATH override baseline.json
        """;

    public static CommandLine Parse(string[] args)
    {
        var options = new CommandLine();
        var positional = new List<string>();

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-h" or "--help": options.ShowHelp = true; break;
                case "--update": options.Update = true; break;
                case "--verbose" or "-v": options.Verbose = true; break;
                case "--format": options.Format = Next(args, ref i, "--format"); break;
                case "--define": options.Defines.Add(Next(args, ref i, "--define")); break;
                case "--config": options.ConfigPath = Next(args, ref i, "--config"); break;
                case "--baseline": options.BaselinePath = Next(args, ref i, "--baseline"); break;
                case "--repo": options.RepoRoot = Next(args, ref i, "--repo"); break;
                case "--unity-root": options.UnityRoot = Next(args, ref i, "--unity-root"); break;
                default:
                    if (args[i].StartsWith('-')) throw new ArgumentException($"unknown option '{args[i]}'");
                    positional.Add(args[i]);
                    break;
            }
        }

        if (positional.Count > 0) options.Command = positional[0];
        if (positional.Count > 1) options.Argument = positional[1];
        return options;
    }

    static string Next(string[] args, ref int i, string name) =>
        ++i < args.Length ? args[i] : throw new ArgumentException($"{name} needs a value");
}
