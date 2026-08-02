using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tarsiege.Boundary;

sealed record Rule(string Id, string Title, string Clause, string Why);

sealed record Finding(string RuleId, string File, Role Role, int Line, int Column, string Snippet)
{
    public string Location => $"{File}:{Line}:{Column}";
}

static class Rules
{
    public static readonly IReadOnlyList<Rule> All = new[]
    {
        new Rule("SIM001", "Wall-clock time in simulation", "§C9",
            "The simulation is advanced by an authoritative tick (§C3). Reading Time.deltaTime makes " +
            "the result depend on the frame rate of whichever machine happened to run it, so replay, " +
            "rewind and server/client agreement all stop meaning anything. Take dt from the tick."),

        new Rule("SIM002", "Unseeded randomness in simulation", "§C9",
            "UnityEngine.Random is process-global state the server and the replay cannot share. " +
            "Draw from the tick-seeded DeterministicRng instead, so the same tick draws the same number."),

        new Rule("SIM003", "Direct Instantiate/Destroy in simulation", "§C9",
            "Lifetime is a replicated decision (§C11): spawning straight into the scene produces an " +
            "entity with no stable ID, no entity policy and no late-join story. Go through the spawn service."),

        new Rule("SIM004", "Static GameEvents from simulation", "§C9",
            "A static event bus is unscoped global state, so it cannot be captured, restored or " +
            "rewound, and two worlds in one process bleed into each other. Raise it on the world instead."),

        new Rule("SIM005", "Direct Physics query in simulation", "§C9",
            "A bare Physics.* call binds to the default scene, which defeats rewind, shadow " +
            "simulation and per-world isolation. Query the world's own PhysicsScene."),

        new Rule("SIM006", "NetworkManager reached from simulation", "§C9",
            "Simulation that talks to the transport singleton cannot run headless, in a test, or " +
            "inside a rewind. Depend on the injected session interface."),

        new Rule("SIM007", "Live input read in simulation", "§C9",
            "The simulation consumes a replayable input command, not the device (§C11: only " +
            "CollectsInput roles touch hardware). Reading the device makes the tick unrepeatable."),

        new Rule("BND001", "File has no boundary classification", "§C6",
            "Unclassified code is what makes every count above provisional. Give the path a role in " +
            "Tools/boundary/boundary.json — 'local-only' is a classification, not the absence of one."),
    };

    public static Rule Get(string id) => All.First(r => r.Id == id);

    /// <summary>Types whose static surface is the violation, keyed by simple name.</summary>
    static readonly Dictionary<string, (string RuleId, string MetadataName)> StaticTypes = new(StringComparer.Ordinal)
    {
        ["Time"]           = ("SIM001", "UnityEngine.Time"),
        ["Random"]         = ("SIM002", "UnityEngine.Random"),
        ["GameEvents"]     = ("SIM004", "Tarsiege.GameEvents"),
        ["Physics"]        = ("SIM005", "UnityEngine.Physics"),
        ["Physics2D"]      = ("SIM005", "UnityEngine.Physics2D"),
        ["NetworkManager"] = ("SIM006", "Unity.Netcode.NetworkManager"),
        ["Input"]          = ("SIM007", "UnityEngine.Input"),
        ["Keyboard"]       = ("SIM007", "UnityEngine.InputSystem.Keyboard"),
        ["Mouse"]          = ("SIM007", "UnityEngine.InputSystem.Mouse"),
        ["Gamepad"]        = ("SIM007", "UnityEngine.InputSystem.Gamepad"),
    };

    static readonly HashSet<string> LifetimeMethods = new(StringComparer.Ordinal)
        { "Instantiate", "Destroy", "DestroyImmediate" };

    // Receivers that make a qualified lifetime call unambiguous: Object.Instantiate, GameObject.Destroy.
    static readonly HashSet<string> LifetimeReceivers = new(StringComparer.Ordinal)
        { "Object", "UnityEngine.Object", "GameObject", "UnityEngine.GameObject", "MonoBehaviour", "Component" };

    public static bool TryStaticType(string simpleName, out (string RuleId, string MetadataName) rule) =>
        StaticTypes.TryGetValue(simpleName, out rule);

    public static bool IsLifetimeMethod(string name) => LifetimeMethods.Contains(name);

    public static bool IsLifetimeReceiver(string dottedReceiver) => LifetimeReceivers.Contains(dottedReceiver);
}

sealed class Detector
{
    readonly Workspace _workspace;
    readonly BoundaryConfig _config;

    public Detector(Workspace workspace, BoundaryConfig config)
    {
        _workspace = workspace;
        _config = config;
    }

    public List<Finding> Run()
    {
        var findings = new List<Finding>();

        foreach (var file in _workspace.Files)
        {
            if (file.Role == Role.Unclassified)
            {
                if (_config.Applies("BND001", Role.Unclassified) && !_config.IsExempt(file.RepoRelativePath, "BND001"))
                    findings.Add(new Finding("BND001", file.RepoRelativePath, file.Role, 1, 1, "(whole file)"));
                continue;   // No other rule is meaningful until the role is decided.
            }

            var root = file.Tree.GetRoot();
            var model = _workspace.SemanticAvailable ? _workspace.Compilation.GetSemanticModel(file.Tree) : null;
            var aliases = CollectAliases(root);

            foreach (var node in root.DescendantNodes())
            {
                if (IsInsideNameOf(node)) continue;

                var found = node switch
                {
                    MemberAccessExpressionSyntax member => Inspect(member, model, aliases),
                    InvocationExpressionSyntax invocation => Inspect(invocation, model),
                    _ => null,
                };
                if (found is null) continue;

                var (ruleId, snippet) = found.Value;
                if (!_config.Applies(ruleId, file.Role)) continue;
                if (_config.IsExempt(file.RepoRelativePath, ruleId)) continue;

                var position = node.GetLocation().GetLineSpan().StartLinePosition;
                findings.Add(new Finding(ruleId, file.RepoRelativePath, file.Role,
                    position.Line + 1, position.Character + 1, snippet));
            }
        }

        return findings
            .OrderBy(f => f.File, StringComparer.Ordinal)
            .ThenBy(f => f.Line).ThenBy(f => f.Column).ThenBy(f => f.RuleId, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// <c>Time.deltaTime</c>, <c>UnityEngine.Random.Range</c>, <c>Object.Instantiate</c>.
    /// </summary>
    (string RuleId, string Snippet)? Inspect(
        MemberAccessExpressionSyntax member,
        SemanticModel model,
        IReadOnlyDictionary<string, string> aliases)
    {
        var receiver = DottedName(member.Expression);
        if (receiver is null) return null;

        var simple = LastSegment(receiver);
        if (aliases.TryGetValue(simple, out var aliasTarget)) receiver = aliasTarget;

        // Qualified lifetime call: Object.Instantiate(...), GameObject.Destroy(...).
        if (LifetimeMethodName(member) is { } lifetime && Rules.IsLifetimeReceiver(receiver))
            return ConfirmLifetime(member, model) ? ("SIM003", $"{receiver}.{lifetime}") : null;

        if (!Rules.TryStaticType(simple, out var rule)) return null;

        // `a.Time.deltaTime` is not `UnityEngine.Time` — only a bare or fully-qualified
        // receiver can be. This single check removes most of what a text search would claim.
        if (receiver != simple && receiver != rule.MetadataName) return null;

        return Confirm(member, model, rule.MetadataName)
            ? (rule.RuleId, $"{simple}.{member.Name.Identifier.ValueText}")
            : null;
    }

    /// <summary>Unqualified <c>Destroy(x)</c> / <c>Instantiate(prefab)</c> inherited from Object.</summary>
    (string RuleId, string Snippet)? Inspect(InvocationExpressionSyntax invocation, SemanticModel model)
    {
        if (invocation.Expression is not IdentifierNameSyntax identifier) return null;
        var name = identifier.Identifier.ValueText;
        if (!Rules.IsLifetimeMethod(name)) return null;

        if (model is not null)
            return ConfirmLifetime(invocation, model) ? ("SIM003", $"{name}(…)") : null;

        // Without symbols, the one thing worth excluding is a same-type method of that name —
        // a class with its own Destroy() is not calling Unity's.
        return DeclaresMethod(invocation, name) ? null : ("SIM003", $"{name}(…)");
    }

    bool ConfirmLifetime(SyntaxNode node, SemanticModel model)
    {
        if (model is null) return true;
        var symbol = model.GetSymbolInfo(node is InvocationExpressionSyntax invocation ? invocation.Expression : node).Symbol;
        if (symbol is null) return true;                       // unresolved: keep, report, let a human judge
        return symbol.ContainingType?.ToDisplayString() is "UnityEngine.Object";
    }

    bool Confirm(MemberAccessExpressionSyntax member, SemanticModel model, string metadataName)
    {
        if (model is not null)
        {
            var symbol = model.GetSymbolInfo(member).Symbol;
            if (symbol is not null)
                return symbol.ContainingType?.ToDisplayString() == metadataName;

            var typeSymbol = model.GetSymbolInfo(member.Expression).Symbol;
            if (typeSymbol is not null)
                return typeSymbol is ITypeSymbol type && type.ToDisplayString() == metadataName;
            // fall through to the syntactic check when nothing bound
        }

        // Syntactic fallback: reject if a local, parameter or member of that name is in scope.
        return !IsShadowed(member, LastSegment(DottedName(member.Expression)!));
    }

    static string LifetimeMethodName(MemberAccessExpressionSyntax member) =>
        Rules.IsLifetimeMethod(member.Name.Identifier.ValueText) ? member.Name.Identifier.ValueText : null;

    static bool IsInsideNameOf(SyntaxNode node) =>
        node.Ancestors().OfType<InvocationExpressionSyntax>().Any(invocation =>
            invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" });

    /// <summary>`using Random = System.Random;` retargets a simple name for one file.</summary>
    static Dictionary<string, string> CollectAliases(SyntaxNode root)
    {
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var directive in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
            if (directive.Alias is not null)
                aliases[directive.Alias.Name.Identifier.ValueText] = directive.Name?.ToString() ?? "";
        return aliases;
    }

    /// <summary>The dotted text of a pure identifier chain, or null for anything else.</summary>
    static string DottedName(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        MemberAccessExpressionSyntax member when DottedName(member.Expression) is { } left
            => $"{left}.{member.Name.Identifier.ValueText}",
        _ => null,
    };

    static string LastSegment(string dotted)
    {
        var index = dotted.LastIndexOf('.');
        return index < 0 ? dotted : dotted[(index + 1)..];
    }

    static bool DeclaresMethod(SyntaxNode node, string name) =>
        node.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault() is { } type &&
        type.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == name);

    static bool IsShadowed(SyntaxNode node, string name)
    {
        foreach (var ancestor in node.Ancestors())
        {
            switch (ancestor)
            {
                case BaseMethodDeclarationSyntax method:
                    if (method.ParameterList.Parameters.Any(p => p.Identifier.ValueText == name)) return true;
                    break;

                case ParenthesizedLambdaExpressionSyntax lambda:
                    if (lambda.ParameterList.Parameters.Any(p => p.Identifier.ValueText == name)) return true;
                    break;

                case BlockSyntax block:
                    if (block.Statements.OfType<LocalDeclarationStatementSyntax>()
                            .SelectMany(s => s.Declaration.Variables)
                            .Any(v => v.Identifier.ValueText == name)) return true;
                    break;

                case ForEachStatementSyntax forEach when forEach.Identifier.ValueText == name:
                    return true;

                case TypeDeclarationSyntax type:
                    var fields = type.Members.OfType<FieldDeclarationSyntax>()
                        .SelectMany(f => f.Declaration.Variables)
                        .Any(v => v.Identifier.ValueText == name);
                    var properties = type.Members.OfType<PropertyDeclarationSyntax>()
                        .Any(p => p.Identifier.ValueText == name);
                    return fields || properties;    // the type is the last scope worth walking
            }
        }
        return false;
    }
}
