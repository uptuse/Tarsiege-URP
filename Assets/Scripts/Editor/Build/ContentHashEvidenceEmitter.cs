using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Emits the canonical simulation-content identity from one clean Unity checkout.
    /// The output path must live outside that checkout so the verifier can re-check
    /// the checkout's Git cleanliness after Unity exits.
    /// </summary>
    public static class ContentHashEvidenceEmitter
    {
        const int Schema = 1;
        const string Kind = "tarsiege.simulation-content-hash-emission";
        const string OutputArgument = "-contentHashEvidenceOut";

        [Serializable]
        sealed class Emission
        {
            public int schema;
            public string kind;
            public bool fixture;
            public string run_id;
            public string emitted_at;
            public string unity_version;
            public Checkout checkout;
            public Manifest manifest;
        }

        [Serializable]
        sealed class Checkout
        {
            public string root;
            public string commit;
            public string tree;
            public bool clean;
        }

        [Serializable]
        sealed class Manifest
        {
            public int format_version;
            public int entry_count;
            public string content_hash;
        }

        /// <summary>
        /// Unity batch entry point. Invoke with -contentHashEvidenceOut ABSOLUTE.json.
        /// </summary>
        public static void Emit()
        {
            string output = RequireArgument(OutputArgument);
            EmitTo(output);
        }

public static void EmitTo(string outputPath)
        {
            if (string.IsNullOrWhiteSpace(outputPath) || !Path.IsPathRooted(outputPath))
                throw new InvalidOperationException(
                    OutputArgument + " must be a non-empty absolute path.");

            string suppliedRoot = Normalize(Path.GetDirectoryName(Application.dataPath));
            // Git resolves macOS path aliases such as /var -> /private/var. Use its
            // canonical top level as the emitted checkout identity instead of comparing
            // the two lexical spellings and refusing a valid clean worktree.
            string root = Normalize(RunGit(suppliedRoot, "rev-parse", "--show-toplevel"));
            string output = Path.GetFullPath(outputPath);
            if (!output.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Content-hash evidence output must end in .json.");
            if (IsInside(root, output) || IsInside(suppliedRoot, output))
                throw new InvalidOperationException(
                    "Content-hash evidence output must be outside the Unity checkout.");
            if (File.Exists(output))
                throw new InvalidOperationException(
                    "Content-hash evidence output already exists; refusing overwrite: " + output);

            string commit = RequireLowerHex(
                RunGit(root, "rev-parse", "HEAD"), 40, "Git commit");
            string tree = RequireLowerHex(
                RunGit(root, "rev-parse", "HEAD^{tree}"), 40, "Git tree");
            string dirty = RunGit(root, "status", "--porcelain", "--untracked-files=all");
            if (!string.IsNullOrEmpty(dirty))
            {
                string first = dirty.Split(new[] { '\r', '\n' },
                    StringSplitOptions.RemoveEmptyEntries)[0];
                throw new InvalidOperationException(
                    "Content-hash evidence requires a clean checkout; first change: " + first);
            }

            Tarsiege.Simulation.SimulationContentManifest canonical =
                Tarsiege.CanonicalManifestSource.Build();
            string contentHash = RequireLowerHex(
                canonical.Hash.ToString(), 64, "canonical content hash");

            var emission = new Emission
            {
                schema = Schema,
                kind = Kind,
                fixture = false,
                run_id = CreateRunId(root),
                emitted_at = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                unity_version = Application.unityVersion,
                checkout = new Checkout
                {
                    root = root,
                    commit = commit,
                    tree = tree,
                    clean = true,
                },
                manifest = new Manifest
                {
                    format_version = canonical.FormatVersion,
                    entry_count = canonical.Entries.Count,
                    content_hash = contentHash,
                },
            };

            string parent = Path.GetDirectoryName(output);
            if (string.IsNullOrEmpty(parent))
                throw new InvalidOperationException("Evidence output has no parent directory.");
            Directory.CreateDirectory(parent);
            string temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(
                    temporary,
                    JsonUtility.ToJson(emission, true) + Environment.NewLine,
                    new UTF8Encoding(false));
                File.Move(temporary, output);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }

            UnityEngine.Debug.Log(
                "[ContentHashEvidence] emitted " + output +
                " manifest=" + contentHash +
                " entries=" + canonical.Entries.Count);
        }

        static string RequireArgument(string name)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            for (int i = 0; i < arguments.Length - 1; i++)
                if (string.Equals(arguments[i], name, StringComparison.Ordinal))
                    return arguments[i + 1];
            throw new InvalidOperationException("Missing required argument " + name + ".");
        }

        static string CreateRunId(string root)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(root);
            byte[] digest;
            using (SHA256 sha = SHA256.Create())
                digest = sha.ComputeHash(bytes);
            var suffix = new StringBuilder(16);
            for (int i = 0; i < 8; i++)
                suffix.Append(digest[i].ToString("x2"));
            return "contenthash-" + suffix;
        }

static string RunGit(string root, params string[] arguments)
        {
            var start = new ProcessStartInfo
            {
                FileName = "git",
                WorkingDirectory = root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            var command = new StringBuilder();
            for (int i = 0; i < arguments.Length; i++)
            {
                if (i > 0) command.Append(' ');
                command.Append(Quote(arguments[i]));
            }
            start.Arguments = command.ToString();

            using (Process process = Process.Start(start))
            {
                if (process == null)
                    throw new InvalidOperationException("Could not start Git.");
                Task<string> stdout = process.StandardOutput.ReadToEndAsync();
                Task<string> stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(30000))
                {
                    process.Kill();
                    process.WaitForExit();
                    throw new InvalidOperationException("Git timed out: " + command);
                }
                if (!Task.WaitAll(new Task[] { stdout, stderr }, 5000))
                    throw new InvalidOperationException(
                        "Git output pipes did not close after process exit: " + command);
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(
                        "Git exited " + process.ExitCode + ": " + stderr.Result.Trim());
                return stdout.Result.Trim();
            }
        }

        static string Quote(string value) =>
            "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        static string RequireLowerHex(string value, int length, string label)
        {
            if (value == null || value.Length != length)
                throw new InvalidOperationException(label + " must contain " + length + " hex digits.");
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                    throw new InvalidOperationException(label + " must be lowercase hexadecimal.");
            }
            return value;
        }

        static string Normalize(string path) =>
            Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        static bool IsInside(string root, string candidate)
        {
            string prefix = root + Path.DirectorySeparatorChar;
            return candidate.StartsWith(prefix, PathComparison);
        }

        static StringComparison PathComparison =>
            Application.platform == RuntimePlatform.WindowsEditor
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
    }
}
