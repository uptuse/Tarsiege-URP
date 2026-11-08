using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Triage for externally sourced weapon models — the front door for bulk Sketchfab /
    /// Fab downloads before any of them earn a place in the weapon pipeline.
    ///
    /// The problem this solves: shopping for silhouettes at volume means most candidates
    /// are unusable, and the reasons are invisible in a web viewer. A model renders
    /// beautifully on sketchfab.com and then turns out to have no UV0 (so no material can
    /// ever be generated for it), or a ShareAlike licence (so it cannot ship in a
    /// proprietary build), or 340k triangles, or a 4 cm bounding box. Opening thirty of
    /// those by hand is a day; this reads the descriptor and tells you in a second.
    ///
    /// It deliberately does NOT import anything into the weapon pipeline. WeaponVisualForge
    /// owns that, and it consumes Blender builds with a strict contract (globalScale 100,
    /// {Variant}_{Category}_LOD{n} sub-object names, Euler(-90,180,0) into +Z-muzzle weapon
    /// space). Nothing downloaded from the internet satisfies that contract. The output here
    /// is a verdict and a measurement sheet, so the survivors can be routed through Blender
    /// and come out the far side as first-class generated weapons.
    ///
    /// Two channels, mirroring CreditsForge's reasoning about what survives a clean clone:
    ///   1. WEAPON_TRIAGE.md at the repo root — the human report.
    ///   2. Assets/Scripts/Editor/Build/WeaponImports.json — machine-readable licence
    ///      records, COMMITTED. The models themselves land under Assets/ThirdParty/Weapons/
    ///      which .gitignore drops, so the licence data has to live outside that tree or it
    ///      vanishes with the binaries. CreditsForge merges this file into the credits
    ///      table; see CreditsForge.MergeImportedWeapons.
    ///
    /// Usage:
    ///   1. Drop Sketchfab/Fab downloads into ThirdPartyStaging/Weapons/, one .zip or one
    ///      extracted folder per model.
    ///   2. Tarsiege/Weapons/Triage Imported Weapons  (or Pipeline.TriageWeapons in batch)
    ///   3. Read WEAPON_TRIAGE.md.
    /// </summary>
    internal static class WeaponImportForge
    {
        const string StagingRoot = "ThirdPartyStaging/Weapons";
        const string DestRoot = "Assets/ThirdParty/Weapons";
        const string ReportPath = "WEAPON_TRIAGE.md";
        const string RecordsPath = "Assets/Scripts/Editor/Build/WeaponImports.json";

        // ------------------------------------------------------------------ thresholds
        //
        // Sourced from the AAA first-person viewmodel budget: a shipped low-poly sits at
        // 8k-20k tris and reads at ~30k density off the normal bake, with hero weapons
        // running to ~50k on PC. The band below is deliberately wider than that at both
        // ends — this is a triage gate, not a shipping gate, and decimation is cheap.
        // Below TriFloor a model is almost always an untextured blockout; above TriCeiling
        // it is a render-only portfolio piece with the high-poly never baked down.
        const int TriFloor = 4_000;
        const int TriCeiling = 80_000;

        // Their Spinfusor runs 7 slots (Metal/Paint/Polymer/Accent/Secondary/Glass/Glow).
        // Much past that and the model was authored per-part with no atlas discipline,
        // which turns into a draw call per part on a viewmodel rendered every frame.
        const int SlotCeiling = 10;

        // Real weapons in metres. Bounded to what a HELD weapon actually measures — pistol
        // ~0.25, SMG ~0.6, rifle ~1.0, sniper ~1.4 — rather than to what is merely plausible
        // for a 3D model. The first pass used 0.15-2.0 and waved through a 0.35 m "sniper
        // rifle" and a 1.77 m "SMG", which is the exact mistake the check exists to catch: a
        // model can be inside a generous band and still be 3x off for what it depicts.
        // A warn here is cheap; the report prints the real size next to it either way.
        const float LengthFloor = 0.35f;
        const float LengthCeiling = 1.6f;
        const float TargetLength = 0.85f;

        // ===================================================================== entry point

        /// <summary>
        /// Deliberately runs CreditsForge too, exactly as Pipeline.TriageWeapons does.
        /// Triage WRITES the licence records that the credits table READS, so a menu item
        /// that ran only the first half left THIRD_PARTY.md and the shipped Credits.asset
        /// asserting the previous batch — stale authors, and rows for models already
        /// deleted. Two entry points that disagree is the precise failure CreditsForge
        /// exists to prevent, so they do not get to disagree.
        /// </summary>
        [MenuItem("Let Gravity Wait/Weapons/Triage Imported Weapons")]
        internal static void RunFromMenu()
        {
            Run();
            CreditsForge.Run();
            AssetDatabase.SaveAssets();
        }

        internal static void Run()
        {
            // Drop the cached sources map. It is static, so it otherwise survives every
            // menu invocation until the next domain reload — meaning you add a uid to
            // WeaponSources.json, re-run, and silently get the OLD map with no indication
            // anything was ignored. Re-reading one small file per run costs nothing.
            _sources = null;

            string staging = Path.Combine(Forge.ProjectRoot, StagingRoot);
            if (!Directory.Exists(staging))
            {
                Directory.CreateDirectory(staging);
                Debug.LogWarning(
                    "[WeaponTriage] Created " + StagingRoot + ". Drop one .zip or one extracted "
                    + "folder per model in there and re-run. Prefer the Sketchfab 'Original' / "
                    + "'Source' download over the autoconverted glTF — see the format ranking in "
                    + "PickModelFile.");
                return;
            }

            List<Candidate> candidates = Discover(staging);
            if (candidates.Count == 0)
            {
                Debug.LogWarning("[WeaponTriage] Nothing in " + StagingRoot + ".");
                return;
            }

            // Three passes, and the split is not cosmetic. AssetImporter.GetAtPath returns
            // null for a file the AssetDatabase has not imported yet, so staging has to be
            // pure filesystem IO, then one Refresh, and only then can import settings be
            // touched or a mesh descriptor be read. Doing it in one loop silently no-ops
            // every importer tweak.
            var results = new List<Result>();
            foreach (Candidate c in candidates)
            {
                try { results.Add(Stage(c)); }
                catch (Exception e)
                {
                    // One malformed download must never take the batch down with it —
                    // the whole point is surviving a folder of unknown-quality content.
                    results.Add(Result.Failed(c, "threw during staging: " + e.Message));
                    Debug.LogError("[WeaponTriage] " + c.Slug + ": " + e);
                }
            }

            AssetDatabase.Refresh();

            foreach (Result r in results)
            {
                if (r.Verdict == Verdict.Reject) continue;
                try
                {
                    Configure(r);
                    Measure(r);
                }
                catch (Exception e)
                {
                    r.Notes.Add("threw during measurement: " + e.Message);
                    Debug.LogError("[WeaponTriage] " + r.Candidate.Slug + ": " + e);
                }
            }

            foreach (Result r in results) Decide(r);

            WriteReport(results);
            WriteRecords(results);

            int pass = results.Count(r => r.Verdict == Verdict.Pass);
            int warn = results.Count(r => r.Verdict == Verdict.Warn);
            Debug.Log($"[WeaponTriage] {results.Count} candidates: {pass} pass, {warn} warn, "
                      + $"{results.Count - pass - warn} reject. -> {ReportPath}");
        }

        // ====================================================================== discovery

        sealed class Candidate
        {
            internal string Slug;       // stable id, kebab-case
            internal string SourceDir;  // extracted folder in staging
        }

        static List<Candidate> Discover(string staging)
        {
            var list = new List<Candidate>();

            // Recursive, not top-level. The real shape of a Sketchfab download is
            // <model>/source/<name>.zip — the mesh is nested one level inside the folder
            // you dropped in, so a TopDirectoryOnly sweep finds the folder, finds no model
            // in it, and rejects a perfectly good asset.
            ExtractZipsUnder(staging, depth: 0);

            foreach (string dir in Directory.GetDirectories(staging))
                list.Add(new Candidate { Slug = Slugify(Path.GetFileName(dir)), SourceDir = dir });

            return list;
        }

        /// <summary>
        /// Extract every .zip in the tree, in place, then rescan — archives nest (a zip
        /// containing a zip is rare but real). Depth-capped because a self-referential
        /// archive would otherwise spin forever.
        /// </summary>
        static void ExtractZipsUnder(string root, int depth)
        {
            if (depth > 3) return;
            bool extractedAny = false;

            foreach (string arc in Directory.GetFiles(root, "*.*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(arc).ToLowerInvariant();
                if (ext != ".zip" && ext != ".7z" && ext != ".rar") continue;

                string dest = Path.Combine(Path.GetDirectoryName(arc)!,
                                           Path.GetFileNameWithoutExtension(arc));
                if (Directory.Exists(dest)) continue;
                try
                {
                    if (ext == ".zip")
                        System.IO.Compression.ZipFile.ExtractToDirectory(arc, dest);
                    else if (!ExtractWithSevenZip(arc, dest))
                        continue;   // reported by the helper; PickModelFile explains it downstream

                    Debug.Log("[WeaponTriage] extracted " + Path.GetFileName(arc));
                    extractedAny = true;
                }
                catch (Exception e)
                {
                    // Not fatal: unpack by hand next to the archive and re-run.
                    Debug.LogWarning("[WeaponTriage] could not extract " + Path.GetFileName(arc)
                                     + " (" + e.Message + "). Extract it manually next to the "
                                     + "archive and re-run.");
                }
            }

            if (extractedAny) ExtractZipsUnder(root, depth + 1);
        }

        /// <summary>
        /// .7z / .rar via the 7-Zip CLI. Absolute paths are probed rather than trusting PATH:
        /// Unity on macOS is launched from the Finder/Hub, which does not inherit the shell
        /// profile, so /opt/homebrew/bin is routinely absent from the editor's PATH even
        /// though `7zz` works fine in a terminal. Returns false (with a warning) when no
        /// binary is found — never throws, so one sealed archive cannot stop the batch.
        /// </summary>
        static bool ExtractWithSevenZip(string archive, string dest)
        {
            string[] candidates =
            {
                "/opt/homebrew/bin/7zz", "/usr/local/bin/7zz",
                "/opt/homebrew/bin/7z",  "/usr/local/bin/7z", "/usr/bin/7z", "7zz", "7z",
            };

            foreach (string exe in candidates)
            {
                if (exe.StartsWith("/", StringComparison.Ordinal) && !File.Exists(exe)) continue;
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo(exe)
                    {
                        // -y assume yes, -o output dir (no space after -o, that is 7-Zip syntax)
                        Arguments = "x -y \"" + archive + "\" -o\"" + dest + "\"",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    using var p = System.Diagnostics.Process.Start(psi);
                    if (p == null) continue;
                    p.StandardOutput.ReadToEnd();
                    string err = p.StandardError.ReadToEnd();
                    p.WaitForExit(120_000);

                    if (p.HasExited && p.ExitCode == 0) return true;

                    Debug.LogWarning("[WeaponTriage] " + exe + " failed on "
                                     + Path.GetFileName(archive) + ": " + err.Trim());
                    return false;
                }
                catch (Exception)
                {
                    // Wrong candidate (not installed / not executable) — try the next one.
                }
            }

            Debug.LogWarning("[WeaponTriage] no 7-Zip binary found for "
                             + Path.GetFileName(archive) + " — `brew install sevenzip`.");
            return false;
        }

        static string Slugify(string raw)
        {
            string s = Regex.Replace(raw.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
            return string.IsNullOrEmpty(s) ? "unnamed" : s;
        }

        // ========================================================================= triage

        enum Verdict { Pass, Warn, Reject }

        sealed class Result
        {
            internal Candidate Candidate;
            internal Verdict Verdict = Verdict.Pass;
            internal readonly List<string> Notes = new();

            internal LicenseInfo License = new();
            internal string ModelFile = "";      // source path of the chosen model
            internal string ModelFormat = "";
            internal string AssetPath = "";      // Assets/-relative, after copy

            internal int Triangles;
            internal int Vertices;
            internal int SubMeshes;   // total submeshes == material slots
            internal int Meshes;      // distinct mesh objects == separable parts
            internal bool HasUv0, HasUv1, HasNormals, HasTangents, IsSkinned;
            internal bool HasNormalMap;
            internal Vector3 Size;
            internal string LongAxis = "?";
            internal bool Measured;

            /// <summary>faceCount from the Sketchfab listing; 0 when unknown. Cross-checked
            /// against the measured triangle count to catch a download that is not the model
            /// the listing advertises.</summary>
            internal int ListedFaces;

            internal static Result Failed(Candidate c, string why)
            {
                var r = new Result { Candidate = c, Verdict = Verdict.Reject };
                r.Notes.Add(why);
                return r;
            }
        }

        /// <summary>Pass 1 — filesystem only. No AssetDatabase call may depend on an import.</summary>
        static Result Stage(Candidate c)
        {
            var r = new Result { Candidate = c };

            // API first, license.txt second. A Sketchfab download contains ONLY source/ and
            // textures/ — there is no licence file in the zip, so parsing alone can never
            // resolve a Sketchfab model. The grant lives on the listing, and the listing has
            // a public API. license.txt parsing stays as the fallback because downloads from
            // everywhere else (Fab, itch, direct) frequently DO ship one.
            if (Sources().TryGetValue(c.Slug, out string uid))
                r.License = FetchFromSketchfab(uid, r.Notes, out r.ListedFaces);
            if (string.IsNullOrEmpty(r.License?.Type))
                r.License = ParseLicense(c.SourceDir, r.Notes);

            string model = PickModelFile(c.SourceDir, out string format, r.Notes);
            if (model == null)
            {
                r.Verdict = Verdict.Reject;
                return r;
            }
            r.ModelFile = model;
            r.ModelFormat = format;

            r.HasNormalMap = HasNormalMapTexture(c.SourceDir);

            // Copy into the project so Unity actually imports it. Assets/ThirdParty/ is
            // gitignored, which is correct: re-downloadable content, recipe committed.
            string assetPath = DestRoot + "/" + c.Slug + "/" + Path.GetFileName(model);
            string abs = Forge.ToAbsolute(assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(abs)!);
            File.Copy(model, abs, true);
            r.AssetPath = assetPath;

            return r;
        }

        /// <summary>
        /// Pass 2 — import settings, after the Refresh that made the importer exist.
        ///
        /// Materials are off on purpose. Every one of these gets re-textured downstream, and
        /// importing the source materials just litters the project with URP-incompatible
        /// Standard shaders that have to be cleaned up later.
        /// </summary>
        static void Configure(Result r)
        {
            if (AssetImporter.GetAtPath(r.AssetPath) is not ModelImporter importer)
            {
                // Expected for .glb/.gltf with no glTFast, and for .blend with no Blender
                // on PATH. Measure() turns the empty import into the actual verdict.
                r.Notes.Add("no ModelImporter bound — Unity did not recognise this format.");
                return;
            }

            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importCameras = false;
            importer.importLights = false;
            importer.useFileScale = true;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.SaveAndReimport();
        }

        /// <summary>
        /// Format preference, most to least useful for this project.
        ///
        /// .blend and .fbx win because they are what the author actually uploaded — the
        /// Sketchfab "Original / Source" download is the uploaded file at full texture
        /// resolution, while every autoconverted format is derived from Sketchfab's
        /// PROCESSED scene and is offered in resolution-capped variants (the optimised GLB
        /// export is explicitly 1K). Downloading the converted file to save a step throws
        /// away the 4K bakes that are the entire reason the model looks AAA.
        ///
        /// .blend additionally lands you directly in the pipeline that already exists here
        /// (Tools/blender/), where the LOD naming and weapon-space rotation WeaponVisualForge
        /// requires can be applied at export instead of fought in Unity.
        ///
        /// glTF/GLB is ranked last and flagged, because Unity has NO built-in glTF importer —
        /// a .glb dropped in this project imports as nothing at all. It needs glTFast
        /// (com.unity.cloud.gltfast), which is not in Packages/manifest.json today.
        /// </summary>
        static string PickModelFile(string dir, out string format, List<string> notes)
        {
            string[] ranked = { ".blend", ".fbx", ".obj", ".dae", ".glb", ".gltf" };

            foreach (string ext in ranked)
            {
                string hit = Directory
                    .GetFiles(dir, "*" + ext, SearchOption.AllDirectories)
                    .OrderBy(p => p.Length)   // prefer the top-level file over LOD siblings
                    .FirstOrDefault();
                if (hit == null) continue;

                format = ext.TrimStart('.');

                if (ext == ".blend")
                    notes.Add("blend source — Unity needs Blender installed on PATH to import "
                              + "it; better still, export FBX from Blender against the "
                              + "WeaponVisualForge contract (globalScale 100, +Z muzzle).");
                if (ext == ".glb" || ext == ".gltf")
                    notes.Add("glTF only — Unity has no built-in glTF importer, so this will "
                              + "not import. Add com.unity.cloud.gltfast, or re-download the "
                              + "'Original/Source' file instead (also avoids Sketchfab's "
                              + "resolution-capped autoconvert).");
                if (ext == ".obj")
                    notes.Add("OBJ carries no rig and no animation data (tangents are "
                              + "recalculated on import, so ignore the tangents=True below). "
                              + "Parts still arrive separable via o/g groups.");

                return hit;
            }

            format = "";

            // Distinguish "this download has no mesh" from "the mesh is inside an archive
            // I cannot open". ZipFile handles .zip only; .7z and .rar need external tooling
            // that is not guaranteed present, and reporting those as an empty download sends
            // you off to re-download something that was fine all along.
            string[] sealedArchives = Directory
                .GetFiles(dir, "*.*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
                         || f.EndsWith(".rar", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (sealedArchives.Length > 0)
                notes.Add("model is sealed inside " + Path.GetFileName(sealedArchives[0])
                          + " — .7z/.rar need external tooling (`brew install sevenzip`). "
                          + "Extract it in place and re-run; the download itself is fine.");
            else
                notes.Add("no model file found (.blend/.fbx/.obj/.dae/.glb/.gltf)");

            return null;
        }

        /// <summary>
        /// A download with no normal map is the single strongest signal that the high-poly
        /// was never baked — i.e. exactly the "looks great in the viewer, flat in engine"
        /// failure. Codex can generate albedo/roughness/metallic all day; it cannot invent
        /// the surface detail that a bake carries.
        /// </summary>
        static bool HasNormalMapTexture(string dir) =>
            Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories).Any(f =>
            {
                string n = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                string e = Path.GetExtension(f).ToLowerInvariant();
                bool isImage = e is ".png" or ".jpg" or ".jpeg" or ".tga" or ".tif" or ".tiff" or ".exr";
                return isImage && (n.Contains("normal") || n.EndsWith("_nrm") || n.EndsWith("_n")
                                   || n.Contains("_nor") || n.Contains("bump"));
            });

        // ==================================================================== measurement

        /// <summary>
        /// Reads the mesh DESCRIPTOR, never the mesh data — HasVertexAttribute, GetIndexCount
        /// and bounds all work on non-readable imported meshes, so triage never has to flip
        /// Read/Write Enabled on (which doubles memory and would then ship that way if
        /// anyone forgot to turn it back off).
        /// </summary>
        static void Measure(Result r)
        {
            if (string.IsNullOrEmpty(r.AssetPath)) return;

            UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath(r.AssetPath);
            if (all == null || all.Length == 0)
            {
                r.Notes.Add("imported to nothing — Unity has no importer for this format");
                return;
            }

            var bounds = new Bounds();
            bool boundsInit = false;

            foreach (UnityEngine.Object o in all)
            {
                if (o is GameObject go && go.GetComponentInChildren<SkinnedMeshRenderer>(true) != null)
                    r.IsSkinned = true;

                if (o is not Mesh mesh) continue;

                r.Meshes++;
                r.SubMeshes += mesh.subMeshCount;
                r.Vertices += mesh.vertexCount;

                for (int i = 0; i < mesh.subMeshCount; i++)
                {
                    if (mesh.GetTopology(i) != MeshTopology.Triangles) continue;
                    r.Triangles += (int)(mesh.GetIndexCount(i) / 3);
                }

                r.HasUv0 |= mesh.HasVertexAttribute(VertexAttribute.TexCoord0);
                r.HasUv1 |= mesh.HasVertexAttribute(VertexAttribute.TexCoord1);
                r.HasNormals |= mesh.HasVertexAttribute(VertexAttribute.Normal);
                r.HasTangents |= mesh.HasVertexAttribute(VertexAttribute.Tangent);

                if (!boundsInit) { bounds = mesh.bounds; boundsInit = true; }
                else bounds.Encapsulate(mesh.bounds);
            }

            r.Size = bounds.size;
            r.LongAxis = r.Size.x >= r.Size.y && r.Size.x >= r.Size.z ? "X"
                       : r.Size.y >= r.Size.z ? "Y" : "Z";
            r.Measured = true;
        }

        // ======================================================================= verdicts

        static void Decide(Result r)
        {
            void Reject(string why) { r.Verdict = Verdict.Reject; r.Notes.Add("BLOCKER: " + why); }
            void Warn(string why)
            {
                if (r.Verdict != Verdict.Reject) r.Verdict = Verdict.Warn;
                r.Notes.Add("warn: " + why);
            }

            // ---------------------------------------------------------------- licence
            // Ordered by how hard the block is. NC and ND are absolute; SA is a judgement
            // call that this tool refuses to make quietly.
            //
            // Tokenised, NOT substring-matched. "ND" is a substring of "StaNDard License" —
            // the licence string on every Fab download — so Contains() would reject the
            // entire paid catalogue as NoDerivatives. Splitting on the CC code's own
            // separators is the only safe read.
            var clauses = new HashSet<string>(
                (r.License.Type ?? "").ToUpperInvariant().Split('-', ' ', '_', '.'));

            if (clauses.Contains("NC"))
                Reject("non-commercial licence (" + r.License.Type + ") — cannot ship.");
            else if (clauses.Contains("ND"))
                Reject("NoDerivatives licence (" + r.License.Type + ") — re-texturing IS a "
                       + "derivative, so the whole plan is forbidden, not just redistribution.");
            else if (clauses.Contains("SA"))
                Reject("ShareAlike licence (" + r.License.Type + ") — copyleft obligations on "
                       + "derivatives are incompatible with a proprietary build. Skip it.");
            else if (string.IsNullOrEmpty(r.License.Type))
                Warn("no license.txt found — licence UNKNOWN. Fill it in by hand before this "
                     + "ships; CreditsForge marks it unverified and CreditsTests will fail.");

            // ---------------------------------------------------------------- geometry
            if (!r.Measured)
            {
                if (r.Verdict != Verdict.Reject) Reject("could not be measured (see notes).");
                return;
            }

            if (!r.HasUv0)
                Reject("no UV0 — nothing can ever be textured onto this. Codex cannot generate "
                       + "a UV layout, only maps that need one.");

            if (r.Triangles == 0)
                Reject("no triangle geometry.");

            if (!r.HasNormalMap)
                Warn("no normal map in the download — likely never baked from a high-poly, "
                     + "which is where the AAA read actually comes from.");

            if (r.Triangles > 0 && r.Triangles < TriFloor)
                Warn($"{r.Triangles:N0} tris is below the {TriFloor:N0} floor — probably a "
                     + "blockout or a stylised low-poly.");
            if (r.Triangles > TriCeiling)
                Warn($"{r.Triangles:N0} tris is above the {TriCeiling:N0} ceiling — an unbaked "
                     + "high-poly. Usable, but it needs a decimate + bake pass first.");

            if (r.SubMeshes > SlotCeiling)
                Warn($"{r.Meshes} parts / {r.SubMeshes} submeshes (> {SlotCeiling}) — one draw "
                     + "call each before batching. Read this as a TRADE-OFF, not a defect: a "
                     + "heavily-parted weapon is exactly what gives you an animatable mag, bolt "
                     + "and charging handle, which a single welded mesh never can. Budget a "
                     + "merge pass over the static parts and keep the moving ones split.");

            // Does the file on disk match the page it came from? A large divergence means the
            // download is a different LOD, a partial extract, or simply not that model.
            // Sketchfab counts faces and this counts triangles, so quads inflate the ratio —
            // 2x is normal for a quad mesh, which is why the gate sits well outside it.
            if (r.ListedFaces > 0 && r.Triangles > 0)
            {
                float ratio = (float)r.Triangles / r.ListedFaces;
                if (ratio < 0.5f || ratio > 2.6f)
                    Warn($"measured {r.Triangles:N0} tris vs {r.ListedFaces:N0} faces listed on "
                         + $"Sketchfab ({ratio:0.##}x) — verify this download is the model the "
                         + "listing advertises.");
            }

            if (!r.HasNormals) Warn("no vertex normals.");
            if (r.IsSkinned) Warn("skinned mesh — carries a rig that will not match the "
                                  + "Terraformer FP setup. Expect retarget work.");

            float longest = Mathf.Max(r.Size.x, Mathf.Max(r.Size.y, r.Size.z));
            if (longest < LengthFloor || longest > LengthCeiling)
                Warn($"longest axis is {longest:0.###} m — wrong units. Scale by "
                     + $"{(longest > 0f ? TargetLength / longest : 0f):0.####} to reach "
                     + $"~{TargetLength:0.##} m.");

            // Bounds cannot tell you which END is the muzzle, so this reports the axis and
            // stops short of prescribing the full rotation.
            if (r.LongAxis != "Z")
                Warn($"long axis is {r.LongAxis}, project weapon space is +Z-muzzle — needs a "
                     + "reorient (WeaponVisualForge applies Euler(-90,180,0) to its own builds).");
        }

        // ======================================================================== reports

        static void WriteReport(List<Result> results)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Weapon import triage");
            sb.AppendLine();
            sb.AppendLine("<!-- GENERATED by Tarsiege.EditorBuild.WeaponImportForge. Re-run:");
            sb.AppendLine("       Unity -batchmode -executeMethod Tarsiege.EditorBuild.Pipeline.TriageWeapons -->");
            sb.AppendLine();
            sb.AppendLine($"Staged in `{StagingRoot}`, copied to `{DestRoot}` (gitignored).");
            sb.AppendLine();

            sb.AppendLine("| Model | Verdict | Tris | Parts | Slots | UV0 | Nrm map | Size (m) | Axis | Licence |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
            foreach (Result r in results.OrderBy(r => r.Verdict).ThenBy(r => r.Candidate.Slug))
            {
                string size = r.Measured
                    ? $"{r.Size.x:0.##}×{r.Size.y:0.##}×{r.Size.z:0.##}" : "—";
                sb.AppendLine($"| {r.Candidate.Slug} | **{r.Verdict.ToString().ToUpperInvariant()}** "
                    + $"| {(r.Measured ? r.Triangles.ToString("N0") : "—")} "
                    + $"| {(r.Measured ? r.Meshes.ToString() : "—")} "
                    + $"| {(r.Measured ? r.SubMeshes.ToString() : "—")} "
                    + $"| {(r.Measured ? (r.HasUv0 ? "yes" : "**NO**") : "—")} "
                    + $"| {(r.HasNormalMap ? "yes" : "**no**")} | {size} | {r.LongAxis} "
                    + $"| {(string.IsNullOrEmpty(r.License.Type) ? "**unknown**" : r.License.Type)} |");
            }
            sb.AppendLine();

            foreach (Result r in results.OrderBy(r => r.Verdict).ThenBy(r => r.Candidate.Slug))
            {
                sb.AppendLine("## " + r.Candidate.Slug);
                sb.AppendLine();
                sb.AppendLine($"- Verdict: **{r.Verdict.ToString().ToUpperInvariant()}**");
                if (!string.IsNullOrEmpty(r.License.Title))
                    sb.AppendLine($"- Title: {r.License.Title}");
                if (!string.IsNullOrEmpty(r.License.Author))
                    sb.AppendLine($"- Author: {r.License.Author}");
                if (!string.IsNullOrEmpty(r.License.SourceUrl))
                    sb.AppendLine($"- Source: <{r.License.SourceUrl}>");
                if (!string.IsNullOrEmpty(r.ModelFormat))
                    sb.AppendLine($"- Format taken: `{r.ModelFormat}`");
                if (r.Measured)
                    sb.AppendLine($"- Geometry: {r.Triangles:N0} tris, {r.Vertices:N0} verts, "
                        + $"{r.Meshes} parts, {r.SubMeshes} submeshes, uv0={r.HasUv0} "
                        + $"uv1={r.HasUv1} tangents={r.HasTangents} skinned={r.IsSkinned}");
                if (!string.IsNullOrEmpty(r.License.Attribution))
                {
                    sb.AppendLine("- Required credit:");
                    sb.AppendLine();
                    sb.AppendLine("  > " + r.License.Attribution);
                }
                sb.AppendLine();
                if (r.Notes.Count > 0)
                {
                    foreach (string n in r.Notes) sb.AppendLine("- " + n);
                    sb.AppendLine();
                }
            }

            File.WriteAllText(Path.Combine(Forge.ProjectRoot, ReportPath), sb.ToString());
            Debug.Log("[Forge] OK " + ReportPath);
        }

        /// <summary>
        /// Committed licence records. Everything under Assets/ThirdParty/ is gitignored, so
        /// on a clean clone the models are gone and this file is the ONLY memory that the
        /// project ever owed someone a credit. Same reasoning as THIRD_PARTY.md.
        /// </summary>
        static void WriteRecords(List<Result> results)
        {
            var payload = new ImportRecordList
            {
                items = results
                    .Where(r => r.Verdict != Verdict.Reject)
                    .Select(r => new ImportRecord
                    {
                        id = "weapon-" + r.Candidate.Slug,
                        title = string.IsNullOrEmpty(r.License.Title)
                            ? r.Candidate.Slug : r.License.Title,
                        author = string.IsNullOrEmpty(r.License.Author)
                            ? "Unknown — not recorded in the download" : r.License.Author,
                        license = string.IsNullOrEmpty(r.License.Type)
                            ? "Unverified" : r.License.Type,
                        licenseUrl = r.License.LicenseUrl ?? "",
                        sourceUrl = r.License.SourceUrl ?? "",
                        attribution = r.License.Attribution ?? "",
                        requiresAttribution = r.License.RequiresAttribution,
                        licenseVerified = !string.IsNullOrEmpty(r.License.Type),
                        assetPath = r.AssetPath,
                    })
                    .ToArray(),
            };

            File.WriteAllText(Forge.ToAbsolute(RecordsPath),
                              JsonUtility.ToJson(payload, true));
            AssetDatabase.ImportAsset(RecordsPath, ImportAssetOptions.ForceUpdate);
            Debug.Log("[Forge] OK " + RecordsPath);
        }

        // ================================================================ licence parsing

        // ============================================================== Sketchfab lookup

        const string SourcesPath = "Assets/Scripts/Editor/Build/WeaponSources.json";
        const string ApiRoot = "https://api.sketchfab.com/v3/models/";

        static Dictionary<string, string> _sources;

        static Dictionary<string, string> Sources()
        {
            if (_sources != null) return _sources;
            _sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            string abs = Forge.ToAbsolute(SourcesPath);
            if (!File.Exists(abs)) return _sources;
            try
            {
                var list = JsonUtility.FromJson<SourceList>(File.ReadAllText(abs));
                foreach (SourceEntry e in list?.items ?? Array.Empty<SourceEntry>())
                    if (!string.IsNullOrEmpty(e?.folder) && !string.IsNullOrEmpty(e.uid))
                        _sources[Slugify(e.folder)] = e.uid;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[WeaponTriage] " + SourcesPath + " unreadable: " + e.Message);
            }
            return _sources;
        }

        /// <summary>
        /// Resolve the grant from the listing. Network failure is a warning, never a throw —
        /// triage still has real work to do on the geometry, and a machine offline should
        /// get a measured report with an unknown licence rather than nothing at all.
        /// </summary>
        static LicenseInfo FetchFromSketchfab(string uid, List<string> notes, out int listedFaces)
        {
            listedFaces = 0;
            var info = new LicenseInfo();
            try
            {
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                string json = http.GetStringAsync(ApiRoot + uid).GetAwaiter().GetResult();
                var m = JsonUtility.FromJson<SfModel>(json);
                if (m?.license == null)
                {
                    notes.Add("Sketchfab API returned no licence block for " + uid + ".");
                    return info;
                }

                listedFaces = m.faceCount;

                info.Title = m.name ?? "";
                info.Author = m.user?.displayName ?? "";
                info.SourceUrl = m.viewerUrl ?? "";
                info.LicenseUrl = m.license.url ?? "";
                info.Type = CodeFromSlug(m.license.slug, m.license.label);
                info.RequiresAttribution =
                    info.Type.IndexOf("BY", StringComparison.OrdinalIgnoreCase) >= 0;

                // Rebuilt in Sketchfab's own credit form. CC BY 4.0 asks for title, author,
                // source and licence to travel together; this is that sentence.
                if (info.RequiresAttribution)
                    info.Attribution = $"This work is based on \"{info.Title}\" ({info.SourceUrl}) "
                        + $"by {info.Author} ({m.user?.profileUrl}) licensed under {info.Type} "
                        + $"({info.LicenseUrl})";
            }
            catch (Exception e)
            {
                notes.Add("Sketchfab API lookup failed for " + uid + " (" + e.Message
                          + ") — licence unresolved, geometry below is still valid.");
            }
            return info;
        }

        /// <summary>
        /// Sketchfab's licence slug ("by", "by-sa", "cc0") into the CC code the verdict gate
        /// tokenises. Kept explicit rather than string-built so an unrecognised slug falls
        /// through to the human-readable label and gets flagged instead of silently passing.
        /// </summary>
        static string CodeFromSlug(string slug, string label)
        {
            switch ((slug ?? "").ToLowerInvariant())
            {
                case "by": return "CC-BY-4.0";
                case "by-sa": return "CC-BY-SA-4.0";
                case "by-nd": return "CC-BY-ND-4.0";
                case "by-nc": return "CC-BY-NC-4.0";
                case "by-nc-sa": return "CC-BY-NC-SA-4.0";
                case "by-nc-nd": return "CC-BY-NC-ND-4.0";
                case "cc0": return "CC0-1.0";
                default: return string.IsNullOrEmpty(label) ? "" : label;
            }
        }

        [Serializable] sealed class SourceEntry { public string folder; public string uid; }
        [Serializable] sealed class SourceList { public SourceEntry[] items; }
        [Serializable] sealed class SfUser { public string displayName; public string profileUrl; }
        [Serializable] sealed class SfLicense
        {
            public string label; public string fullName; public string url; public string slug;
        }
        [Serializable] sealed class SfModel
        {
            public string name; public string viewerUrl;
            public SfUser user; public SfLicense license;
            public int faceCount; public int vertexCount;
        }

        internal sealed class LicenseInfo
        {
            internal string Title = "";
            internal string Author = "";
            internal string SourceUrl = "";
            internal string Type = "";
            internal string LicenseUrl = "";
            internal string Attribution = "";
            internal bool RequiresAttribution;
        }

        /// <summary>
        /// Sketchfab ships a license.txt inside every CC download. Its exact layout is not
        /// documented anywhere official, so this parses defensively: field-per-line with a
        /// tolerant "label: value" regex, plus a separate sweep for the ready-made credit
        /// sentence. Anything it cannot find comes back empty and Decide() downgrades the
        /// verdict rather than inventing a licence.
        /// </summary>
        internal static LicenseInfo ParseLicense(string dir, List<string> notes)
        {
            var info = new LicenseInfo();

            string file = Directory
                .GetFiles(dir, "*.txt", SearchOption.AllDirectories)
                .FirstOrDefault(f =>
                {
                    string n = Path.GetFileName(f).ToLowerInvariant();
                    return n.Contains("license") || n.Contains("licence");
                });

            if (file == null) return info;

            string text = File.ReadAllText(file);

            info.Title = Field(text, "title");
            info.Author = StripUrl(Field(text, "author"));
            info.SourceUrl = FirstUrl(Field(text, "source"));
            info.Type = Field(text, "license type");
            info.LicenseUrl = FirstUrl(Field(text, "license type"));

            if (string.IsNullOrEmpty(info.Type))
            {
                // Some variants only name the licence in prose.
                Match m = Regex.Match(text, @"\bCC[- ]?(BY(?:[- ]?(?:NC|ND|SA))*|0)[- ]?[\d.]*",
                                      RegexOptions.IgnoreCase);
                // TrimEnd('.') because the version matcher is greedy and swallows the full
                // stop when the code is named mid-sentence ("released under CC0 1.0.").
                if (m.Success) info.Type = m.Value.ToUpperInvariant().Replace(' ', '-').TrimEnd('.');
            }
            else
            {
                // "CC-BY-4.0 (http://creativecommons.org/...)" -> keep the code only.
                info.Type = Regex.Replace(info.Type, @"\s*\(.*", "").Trim();
            }

            string requires = Field(text, "requires attribution");
            info.RequiresAttribution = requires.StartsWith("y", StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(info.Type)
                    && info.Type.IndexOf("BY", StringComparison.OrdinalIgnoreCase) >= 0);

            // The verbatim credit sentence Sketchfab pre-writes. Preferred over anything
            // reconstructed from fields — CC BY 4.0 wants the credit as given.
            Match credit = Regex.Match(text, @"^This work is based on .+$",
                                       RegexOptions.Multiline);
            if (credit.Success) info.Attribution = credit.Value.Trim();
            else if (info.RequiresAttribution && !string.IsNullOrEmpty(info.Author))
                info.Attribution = $"\"{info.Title}\" by {info.Author}, licensed under {info.Type}";

            if (string.IsNullOrEmpty(info.Type))
                notes.Add("found " + Path.GetFileName(file) + " but could not read a licence "
                          + "code from it — check it by hand.");

            return info;
        }

        static string Field(string text, string label)
        {
            Match m = Regex.Match(
                text, @"^\s*[\*\-]?\s*" + Regex.Escape(label) + @"\s*:\s*(.+)$",
                RegexOptions.Multiline | RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        static string FirstUrl(string s)
        {
            Match m = Regex.Match(s ?? "", @"https?://[^\s)]+");
            return m.Success ? m.Value : "";
        }

        static string StripUrl(string s) =>
            string.IsNullOrEmpty(s) ? "" : Regex.Replace(s, @"\s*\(https?://[^)]*\)", "").Trim();

        // =========================================================== serialisation shapes

        [Serializable]
        internal sealed class ImportRecord
        {
            public string id;
            public string title;
            public string author;
            public string license;
            public string licenseUrl;
            public string sourceUrl;
            public string attribution;
            public bool requiresAttribution;
            public bool licenseVerified;
            public string assetPath;
        }

        [Serializable]
        internal sealed class ImportRecordList
        {
            public ImportRecord[] items = Array.Empty<ImportRecord>();
        }

        /// <summary>Read the committed records back. Empty when triage has never run.</summary>
        internal static ImportRecord[] LoadRecords()
        {
            string abs = Forge.ToAbsolute(RecordsPath);
            if (!File.Exists(abs)) return Array.Empty<ImportRecord>();
            try
            {
                var list = JsonUtility.FromJson<ImportRecordList>(File.ReadAllText(abs));
                return list?.items ?? Array.Empty<ImportRecord>();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[WeaponTriage] " + RecordsPath + " is unreadable: " + e.Message);
                return Array.Empty<ImportRecord>();
            }
        }
    }
}
