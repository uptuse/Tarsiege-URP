using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Tarsiege.Boundary;

/// <summary>
/// The role a file plays relative to the authoritative simulation. Which rules apply to a
/// file is decided entirely by this, so the role table in boundary.json is the architectural
/// statement and everything downstream is bookkeeping.
/// </summary>
enum Role
{
    Unclassified,
    Simulation,
    Presentation,
    Infrastructure,
    Harness,
}

sealed class RoleGroup
{
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("patterns")] public List<string> Patterns { get; set; } = new();
}

sealed class RuleConfig
{
    [JsonPropertyName("appliesTo")] public List<string> AppliesTo { get; set; } = new();
    [JsonPropertyName("severity")] public string Severity { get; set; } = "error";
}

sealed class Exemption
{
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("rule")] public string Rule { get; set; } = "";
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
}

sealed class BoundaryConfig
{
    [JsonPropertyName("roots")] public List<string> Roots { get; set; } = new();
    [JsonPropertyName("roles")] public List<RoleGroup> Roles { get; set; } = new();
    [JsonPropertyName("rules")] public Dictionary<string, RuleConfig> Rules { get; set; } = new();
    [JsonPropertyName("exemptions")] public List<Exemption> Exemptions { get; set; } = new();

    static readonly JsonSerializerOptions ReadOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    public static BoundaryConfig Load(string path)
    {
        var config = JsonSerializer.Deserialize<BoundaryConfig>(File.ReadAllText(path), ReadOptions)
                     ?? throw new InvalidDataException($"{path} did not parse into a configuration.");
        config.Compile();
        return config;
    }

    // Compiled in declaration order. First match wins, so a narrow pattern only overrides a
    // broad one when it is written above it — which is why boundary.json orders the groups
    // from most specific to least.
    List<(Role Role, Regex Pattern, string Source)> _matchers = new();
    readonly Dictionary<string, HashSet<string>> _exemptions = new(StringComparer.OrdinalIgnoreCase);

    void Compile()
    {
        _matchers = new List<(Role, Regex, string)>();
        foreach (var group in Roles)
        {
            if (!TryParseRole(group.Role, out var role))
                throw new InvalidDataException($"boundary.json: unknown role '{group.Role}'.");
            foreach (var pattern in group.Patterns)
                _matchers.Add((role, new Regex(GlobToRegex(pattern), RegexOptions.IgnoreCase), pattern));
        }

        foreach (var exemption in Exemptions)
        {
            if (string.IsNullOrWhiteSpace(exemption.Reason))
                throw new InvalidDataException(
                    $"boundary.json: exemption for {exemption.File}/{exemption.Rule} has no reason. " +
                    "An exemption without an argument is a baseline entry in disguise.");
            if (!_exemptions.TryGetValue(exemption.File, out var rules))
                _exemptions[exemption.File] = rules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            rules.Add(exemption.Rule);
        }
    }

    static bool TryParseRole(string text, out Role role) =>
        Enum.TryParse(text, ignoreCase: true, out role) && role != Role.Unclassified;

    public Role RoleOf(string repoRelativePath)
    {
        foreach (var (role, pattern, _) in _matchers)
            if (pattern.IsMatch(repoRelativePath))
                return role;
        return Role.Unclassified;
    }

    public bool IsExempt(string repoRelativePath, string ruleId) =>
        _exemptions.TryGetValue(repoRelativePath, out var rules) && rules.Contains(ruleId);

    public bool Applies(string ruleId, Role role)
    {
        if (!Rules.TryGetValue(ruleId, out var rule)) return false;
        return rule.AppliesTo.Any(name => string.Equals(name, role.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    public bool IsError(string ruleId) =>
        Rules.TryGetValue(ruleId, out var rule) &&
        string.Equals(rule.Severity, "error", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Path globs: <c>**/</c> spans any number of directories, <c>*</c> and <c>?</c> stay
    /// within one segment.
    /// </summary>
    internal static string GlobToRegex(string glob)
    {
        var sb = new StringBuilder("^");
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            if (c == '*')
            {
                var doubled = i + 1 < glob.Length && glob[i + 1] == '*';
                if (doubled && i + 2 < glob.Length && glob[i + 2] == '/')
                {
                    sb.Append("(?:[^/]*/)*");   // **/ — zero or more directories
                    i += 2;
                }
                else if (doubled)
                {
                    sb.Append(".*");
                    i += 1;
                }
                else
                {
                    sb.Append("[^/]*");
                }
            }
            else if (c == '?') sb.Append("[^/]");
            else sb.Append(Regex.Escape(c.ToString()));
        }
        return sb.Append('$').ToString();
    }
}
