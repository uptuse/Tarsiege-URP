using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Tarsiege.Boundary;

sealed record SourceFile(string RepoRelativePath, SyntaxTree Tree, Role Role);

/// <summary>
/// The parsed project.
///
/// Parsing is always available and needs nothing but the source tree, so the gate runs on any
/// machine. A semantic model is layered on top <i>opportunistically</i>: when Unity's managed
/// assemblies happen to be on disk we bind every candidate to a real symbol and drop anything
/// that is not genuinely the Unity API. Without them the detector falls back to a scope-aware
/// syntactic match, which is weaker than symbol binding but still far tighter than a grep.
///
/// The gate must never *require* Unity — that is the whole point of it existing outside the
/// Editor — so semantic mode strictly removes false positives and never adds findings.
/// </summary>
sealed class Workspace
{
    public IReadOnlyList<SourceFile> Files { get; }
    public Compilation Compilation { get; }
    public bool SemanticAvailable { get; }
    public string SemanticNote { get; }

    Workspace(IReadOnlyList<SourceFile> files, Compilation compilation, bool semantic, string note)
    {
        Files = files;
        Compilation = compilation;
        SemanticAvailable = semantic;
        SemanticNote = note;
    }

    // No preprocessor symbols: `#if UNITY_EDITOR` regions are inactive, which is the shipping
    // player configuration and the one §C9 is written about. Override with --define.
    public static Workspace Load(string repoRoot, string unityRoot, BoundaryConfig config, IEnumerable<string> defines)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: defines);

        var files = new List<SourceFile>();
        foreach (var root in config.Roots)
        {
            var absolute = Path.Combine(repoRoot, root);
            if (!Directory.Exists(absolute)) continue;

            foreach (var path in Directory.EnumerateFiles(absolute, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
            {
                var relative = Relative(repoRoot, path);
                if (IsUnityExcluded(relative)) continue;

                var text = File.ReadAllText(path);
                var tree = CSharpSyntaxTree.ParseText(text, parseOptions, path: relative);
                files.Add(new SourceFile(relative, tree, config.RoleOf(relative)));
            }
        }

        var (references, note) = ResolveReferences(repoRoot, unityRoot);
        var compilation = CSharpCompilation.Create(
            "Tarsiege.BoundaryAnalysis",
            files.Select(f => f.Tree),
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        // One crisp probe decides the mode: if the type the rules are written about cannot be
        // resolved, every symbol lookup would silently return null and quietly disable the gate.
        var semantic = compilation.GetTypeByMetadataName("UnityEngine.Time") is not null;

        return new Workspace(files, compilation, semantic,
            semantic ? note : $"{note} — UnityEngine.Time did not resolve, using syntactic matching");
    }

    /// <summary>Unity itself ignores these, so a gate that reads them would report dead code.</summary>
    static bool IsUnityExcluded(string relativePath) =>
        relativePath.Split('/').Any(segment =>
            segment.EndsWith("~", StringComparison.Ordinal) ||
            segment.StartsWith(".", StringComparison.Ordinal));

    static (List<MetadataReference> References, string Note) ResolveReferences(string repoRoot, string unityRoot)
    {
        var references = new List<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string path)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            // Referencing the project's own compiled output alongside its source makes every
            // project type ambiguous, so those are skipped deliberately.
            if (name.StartsWith("Tarsiege.", StringComparison.OrdinalIgnoreCase)) return;
            if (!seen.Add(name)) return;
            try { references.Add(MetadataReference.CreateFromFile(path)); }
            catch (Exception) { seen.Remove(name); }
        }

        // Base class library from the runtime executing this tool.
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
            foreach (var path in tpa.Split(Path.PathSeparator))
                if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    Add(path);

        var sources = new List<string>();

        // Unity's own managed assemblies — read off disk, never executed.
        if (!string.IsNullOrEmpty(unityRoot))
        {
            foreach (var dir in new[]
                     {
                         Path.Combine(unityRoot, "Resources", "Scripting", "Managed", "UnityEngine"),
                         Path.Combine(unityRoot, "Managed", "UnityEngine"),
                     })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var dll in Directory.EnumerateFiles(dir, "*.dll")) Add(dll);
                sources.Add("UnityEngine modules");
                break;
            }
        }

        // Package assemblies (Netcode, Input System, …) from the last successful compile.
        var scriptAssemblies = Path.Combine(repoRoot, "Library", "ScriptAssemblies");
        if (Directory.Exists(scriptAssemblies))
        {
            foreach (var dll in Directory.EnumerateFiles(scriptAssemblies, "*.dll")) Add(dll);
            sources.Add("Library/ScriptAssemblies");
        }

        var note = sources.Count > 0
            ? $"semantic model from {string.Join(" + ", sources)}"
            : "no reference assemblies found";
        return (references, note);
    }

    internal static string Relative(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }
}
