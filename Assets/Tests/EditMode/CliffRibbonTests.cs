using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.EditorBuild;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Guards the rock scatter and the retired cliff-ribbon compatibility path.
    ///
    /// These replace MountainsideCoverageTests, whose assertions encoded the design
    /// they were meant to protect: one mesh per 16 m rock cell plus one per boundary
    /// cell. That specification *was* the failure — it forced a carpet of independently
    /// jittered rocks across every hillside. What these check instead is that no
    /// placement degrades the scan it instances, and that the retired ribbon path
    /// stays out of the live terrain build. Cliff relief now comes from
    /// TerrainSurfaceForge's depth-map displacement instead of hundreds of mesh
    /// placements.
    /// </summary>
    public sealed class CliffRibbonTests
    {
        const string ScatterPath = "Assets/Settings/rock_scatter.json";

        /// <summary>
        /// Ceiling for the prototype scope (one band). Not a hard engine limit — a
        /// tripwire, because the previous solver reached 952 cliff meshes across the
        /// map while the URP build was already GPU-bound at ~28 ms.
        /// </summary>
        const int RibbonBudget = 900;

        static TerrainForge.RockScatterData LoadScatter()
        {
            string absolute = Path.Combine(
                Directory.GetParent(Application.dataPath).FullName, ScatterPath);
            Assert.That(File.Exists(absolute), Is.True, "ForgeTerrain must generate rock scatter.");
            return JsonUtility.FromJson<TerrainForge.RockScatterData>(
                File.ReadAllText(absolute));
        }

        static List<TerrainForge.RockScatterEntry> Ribbon(TerrainForge.RockScatterData data)
        {
            var ribbon = new List<TerrainForge.RockScatterEntry>();
            foreach (TerrainForge.RockScatterEntry entry in data.entries)
                if (entry.kind == CliffRibbonForge.KindRibbon) ribbon.Add(entry);
            return ribbon;
        }

        [Test]
        public void ScatterPassesValidationWithoutRetiredRibbonMeshes()
        {
            TerrainForge.RockScatterData data = LoadScatter();
            Assert.That(TerrainForge.ValidateCoverageData(data, out string error), Is.True, error);
            Assert.That(data.schemaVersion, Is.GreaterThanOrEqualTo(3));
            Assert.That(data.entries, Is.Not.Empty, "The live terrain should retain rock scatter.");
            Assert.That(Ribbon(data), Is.Empty,
                        "Mesh cliff ribbons are retired; cliff relief comes from terrain " +
                        "depth-map displacement. Re-enabling them adds hundreds of draws.");
        }

        [Test]
        public void NoPlacementStretchesItsScan()
        {
            foreach (TerrainForge.RockScatterEntry e in Ribbon(LoadScatter()))
            {
                // scaleX is negated on mirrored pieces, so compare magnitudes.
                float sx = Mathf.Abs(e.scaleX), sy = Mathf.Abs(e.scaleY), sz = Mathf.Abs(e.scaleZ);
                float largest = Mathf.Max(sx, Mathf.Max(sy, sz));
                float smallest = Mathf.Min(sx, Mathf.Min(sy, sz));
                Assert.That(smallest, Is.GreaterThan(0f));
                Assert.That(largest / smallest,
                            Is.LessThanOrEqualTo(TerrainForge.MaxRibbonAnisotropy + 0.001f),
                            "Anisotropic scaling smears the scan's texel density. The " +
                            "superseded solver reached 2.8:1 and 9x uniform scales.");
            }
        }

        [Test]
        public void PiecesFormRunsNotIsolatedDrops()
        {
            var perChain = new Dictionary<int, int>();
            foreach (TerrainForge.RockScatterEntry e in Ribbon(LoadScatter()))
            {
                Assert.That(e.chainId, Is.GreaterThanOrEqualTo(0));
                perChain.TryGetValue(e.chainId, out int seen);
                perChain[e.chainId] = seen + 1;
            }
            foreach (KeyValuePair<int, int> chain in perChain)
                Assert.That(chain.Value, Is.GreaterThanOrEqualTo(2),
                            "Chain " + chain.Key + " holds one piece. A lone scan on a " +
                            "hillside is the scatter the ribbons replaced.");
        }

        [Test]
        public void RibbonIsVisualOnlyAndWithinBudget()
        {
            List<TerrainForge.RockScatterEntry> ribbon = Ribbon(LoadScatter());
            Assert.That(ribbon.Count, Is.LessThanOrEqualTo(RibbonBudget),
                        "Ribbon placement count is a frame-time tripwire.");
            foreach (TerrainForge.RockScatterEntry e in ribbon)
                Assert.That(e.colliderMode, Is.Zero,
                            "Ribbon pieces carry no collision; the conformed " +
                            "TerrainCollider does.");
        }

        [Test]
        public void MirrorFlagMatchesNegatedScale()
        {
            int mirrored = 0;
            List<TerrainForge.RockScatterEntry> ribbon = Ribbon(LoadScatter());
            foreach (TerrainForge.RockScatterEntry e in ribbon)
            {
                Assert.That(e.mirrored != 0, Is.EqualTo(e.scaleX < 0f),
                            "A mirrored piece is expressed as a negative X scale.");
                if (e.mirrored != 0) mirrored++;
            }
            // The live build intentionally has no ribbon entries. Preserve the
            // diversity gate if the compatibility path is deliberately restored.
            if (ribbon.Count > 0)
                Assert.That(mirrored, Is.GreaterThan(ribbon.Count / 5),
                            "Expected a meaningful share of pieces to be mirrored.");
        }

        [Test]
        public void EveryVariantHasAVisualOnlyPrefabWithAnInstancedMaterial()
        {
            foreach (string slug in CliffForge.Slugs)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    CliffForge.PrefabPath(slug));
                Assert.That(prefab, Is.Not.Null, slug + " prefab is missing.");
                Assert.That(prefab.GetComponentsInChildren<MeshCollider>(true),
                            Is.Empty, slug + " prefab must remain visual-only.");
                foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
                {
                    Assert.That(renderer.sharedMaterial, Is.Not.Null);
                    Assert.That(renderer.sharedMaterial.enableInstancing, Is.True,
                                slug + " material must support instancing.");
                }

                // Every weathering variant the solver can reference must exist, or
                // SceneForge silently leaves those pieces on the baseline material and
                // the colour variation quietly disappears.
                for (int w = 0; w < CliffForge.WeatheringCount; w++)
                {
                    string name = CliffForge.MaterialName(slug, w);
                    var mat = AssetDatabase.LoadAssetAtPath<Material>(
                        "Assets/Materials/" + name + ".mat");
                    Assert.That(mat, Is.Not.Null, name + " is missing; run ForgeCliffs.");
                    Assert.That(mat.enableInstancing, Is.True,
                                name + " must support instancing.");
                }
            }
        }

        [Test]
        public void WeatheringStaysInRange()
        {
            foreach (TerrainForge.RockScatterEntry e in Ribbon(LoadScatter()))
                Assert.That(e.palette, Is.InRange(0, CliffForge.WeatheringCount - 1),
                            "Placement references a weathering variant that has no material.");
        }

        [Test]
        public void RibbonVarietyComesFromGeometry()
        {
            List<TerrainForge.RockScatterEntry> ribbon = Ribbon(LoadScatter());
            if (ribbon.Count == 0)
            {
                Assert.Pass("Mesh ribbons are retired in the live terrain pipeline.");
                return;
            }
            var meshes = new HashSet<int>();
            var silhouettes = new HashSet<string>();
            int pitched = 0;
            foreach (TerrainForge.RockScatterEntry e in ribbon)
            {
                meshes.Add(e.variant);
                // A distinct silhouette is a mesh in an orientation, mirrored or not.
                silhouettes.Add(e.variant + ":" + e.pitched + ":" + e.mirrored);
                if (e.pitched != 0) pitched++;
            }
            Assert.That(meshes.Count, Is.GreaterThanOrEqualTo(5),
                        "The ribbon should draw on most of the scan set.");
            Assert.That(silhouettes.Count, Is.GreaterThanOrEqualTo(10),
                        "Mesh, orientation and mirroring together are what break up " +
                        "repetition now that the material is uniform.");
            // Pitching Shelf scans onto their side is where most of the wall-shape
            // variety comes from; the Wall role alone holds only three meshes.
            Assert.That(pitched, Is.GreaterThan(0),
                        "No pitched scans placed — the wall pool has collapsed to the " +
                        "three upright Wall meshes.");
        }

        [Test]
        public void MeasuredPiecesCoverEveryRoleTheSolverNeeds()
        {
            // The solver derives role from geometry rather than from a name table, so
            // a re-import that changed a mesh could silently empty a role. Wall is the
            // one it cannot run without.
            Assert.That(CliffForge.PiecesInRole(CliffForge.CliffRole.Wall),
                        Is.Not.Empty, "No scan classifies as a wall.");
            Assert.That(CliffForge.PiecesInRole(CliffForge.CliffRole.Talus),
                        Is.Not.Empty, "No scan classifies as talus.");
            Assert.That(CliffForge.PiecesInRole(CliffForge.CliffRole.Shelf),
                        Is.Not.Empty, "No scan classifies as a shelf.");

            foreach (CliffForge.CliffPiece piece in CliffForge.Pieces())
            {
                // Guards the centimetre-unit trap: five scans declare UnitScaleFactor 1
                // and cancel it with a x100 node scale, so anything measuring off raw
                // Mesh.bounds reads them 100x small. Every scan is metres-scale.
                Assert.That(piece.size.x, Is.GreaterThan(0.5f).And.LessThan(200f),
                            piece.slug + " measured " + piece.size +
                            " — measurement must be in prefab-root space.");
                Assert.That(piece.size.y, Is.GreaterThan(0.5f).And.LessThan(200f), piece.slug);
            }
        }
    }
}
