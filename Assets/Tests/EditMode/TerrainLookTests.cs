using NUnit.Framework;
using Tarsiege.EditorBuild;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    [Category("TerrainLook")]
    public sealed class TerrainLookTests
    {
        /// <summary>
        /// Every field AestheticForge would overwrite, pinned to the code defaults.
        ///
        /// This is not a style test. AestheticForge emits ArtDirection.asset from a bare
        /// CreateInstance, and Forge.CreateAsset CopySerialized's it over the existing asset — so
        /// the C# initializers ARE what the next forge writes, and anything tuned only in the
        /// .asset is one ForgeAesthetics run from deletion. That gap was live: the asset carried
        /// 650/400/165/0.52 against constants reading 2400/850/260/0.14, i.e. the entire
        /// atmosphere pass was one run of the env-reforge chain from being erased.
        ///
        /// The earlier version of this test only compared the two mean free paths, which is why
        /// the other three could drift unnoticed.
        /// </summary>
        [Test]
        public void FogProfile_IsTheAuthoredRuntimeSourceOfTruth()
        {
            var profile = Resources.Load<ArtDirectionProfile>(
                "Data/Presentation/ArtDirection");
            Assert.NotNull(profile, "Run ForgeAesthetics before atmosphere validation.");

            Assert.AreEqual(ArtDirectionProfile.DefaultClearMeanFreePath,
                profile.clearMeanFreePath, 0.01f, "Fog distance drifted from the code default.");
            Assert.AreEqual(ArtDirectionProfile.DefaultStormMeanFreePath,
                profile.stormMeanFreePath, 0.01f);
            Assert.AreEqual(ArtDirectionProfile.DefaultFogBaseHeight,
                profile.fogBaseHeight, 0.01f, "Valley haze pooling drifted.");
            Assert.AreEqual(ArtDirectionProfile.DefaultFogFalloff,
                profile.fogFalloff, 0.01f);
            Assert.AreEqual(ArtDirectionProfile.DefaultFogSkyStrength,
                profile.fogSkyStrength, 0.001f,
                "Aerial perspective drifted; far hills stop dissolving into the sky.");

            Color fog = ArtDirectionProfile.DefaultClearFog;
            Assert.AreEqual(fog.r, profile.clearFog.r, 0.001f, "clearFog.r drifted.");
            Assert.AreEqual(fog.g, profile.clearFog.g, 0.001f, "clearFog.g drifted.");
            Assert.AreEqual(fog.b, profile.clearFog.b, 0.001f, "clearFog.b drifted.");

            Assert.Greater(profile.clearMeanFreePath, profile.stormMeanFreePath);
        }

        /// <summary>
        /// THE MAP PIN. The heightmap IS the TerrainCollider, so this is the gameplay gate:
        /// skiing reads this surface and nothing else.
        ///
        /// TarsiegeTerrain.asset is gitignored (~750 MB), so the map is not stored anywhere — it
        /// exists only as a function of the forge source plus seed 1337, and until this test
        /// nothing in the repo could tell you it had moved. A forge run that re-rolled the map
        /// once got misdiagnosed as a hydraulic-erosion regression; it reproduced identically at
        /// zero droplets, because re-forging was the cause.
        ///
        /// <b>Changing the terrain is allowed. Changing it silently is not.</b> When this goes
        /// red, run the TerrainFingerprint step, read Artifacts/terrain/fingerprint.json, and if
        /// the new shape is wanted, update every constant below IN THE SAME COMMIT — the
        /// derived numbers are here so a re-bless shows what actually moved rather than just
        /// that something did.
        ///
        /// Skips rather than fails without a forged terrain: a fresh clone legitimately has no
        /// TerrainData (it is regenerated, not cloned), and a gate that reds on every clone gets
        /// blessed into meaninglessness.
        /// </summary>
        [Test]
        public void TerrainMap_IsPinnedToTheApprovedShape()
        {
            // Quantised-ushort canonical form, NOT a hash of raw GetHeights floats. An earlier
            // raw-float figure (18a4582a...) is recorded in the terrain-look handoff and does not
            // correspond to this encoding — do not "restore" it.
            // Proven to bite: temporarily setting this to a wrong value fails with
            // "THE MAP MOVED", job b3eb0bee, 2026-08-13. A gate nobody has seen red is not a gate.
            const string ExpectedHeightHash = "8daa330847f9e5706bccc9df62b41a4b";

            // Both plateaus are clamped by TerrainForge to 0.30 / 0.40 of the 600 m range with a
            // 180-300 m feather. Bases must not move even when terrain around them does.
            const float ExpectedSiteA = 180.0037f;
            const float ExpectedSiteB = 239.9927f;

            // Percent per band, edges TerrainFingerprint.BandEdgesDeg = 8 / 25.84 / 47.16 / 60 / 75.
            // The middle band is the pump band: exactly the ground PlayerMotor.SteepFactor lets
            // carving generate speed on. It is the number that says whether the map still skis.
            var expectedBands = new[] { 16.5225f, 53.3275f, 23.0975f, 5.5925f, 1.46f, 0f };

            // Rock + scree splat weight along the authored valley centreline. Painted rock
            // DISPLACES the heightmap, so this near zero is what proves TerrainSurfaceForge's
            // valley guard still holds and the racing groove has not craggd up. Note this is a
            // stricter measure than the handoff's rock-only 0.002 figure.
            const float ExpectedSkiLineRock = 0.0118f;

            if (TerrainFingerprint.Load() == null)
            {
                Assert.Ignore("No TerrainData at " + TerrainForge.TerrainPath +
                              " — it is gitignored and regenerated. Run ForgeTerrain to pin.");
            }

            TerrainFingerprint.Report r = TerrainFingerprint.Measure();

            Assert.AreEqual(2049, r.heightmapResolution,
                "Heightmap resolution is a gameplay change: it sets the 2 m post spacing that " +
                "bounds how fine terrain geometry can be, and GroundProbe averages below it.");
            Assert.AreEqual(ExpectedHeightHash, r.heightHash,
                "THE MAP MOVED. See Artifacts/terrain/fingerprint.json for what changed; the " +
                "assertions below narrow it down.");

            Assert.AreEqual(ExpectedSiteA, r.siteAHeight, 0.01f, "Alpha plateau moved.");
            Assert.AreEqual(ExpectedSiteB, r.siteBHeight, 0.01f, "Beta plateau moved.");
            Assert.LessOrEqual(r.siteARingDeviation, 0.01f,
                "Alpha's 60 m build ring is no longer flat.");
            Assert.LessOrEqual(r.siteBRingDeviation, 0.01f,
                "Beta's 60 m build ring is no longer flat.");

            Assert.AreEqual(expectedBands.Length, r.bandPercent.Length);
            for (int i = 0; i < expectedBands.Length; i++)
            {
                Assert.AreEqual(expectedBands[i], r.bandPercent[i], 0.25f,
                    "Slope band " + i + " moved; the map skis differently.");
            }

            Assert.AreEqual(ExpectedSkiLineRock, r.skiLineRockShare, 0.002f,
                "Rock/scree on the ski line changed — check the valley guard.");
            Assert.Greater(r.skiLineSamples, 0, "Ski-line sampling found no valley path.");
        }

        [Test]
        public void TerrainLook_RemainsSinglePassAndBindsEcology()
        {
            var terrain = AssetDatabase.LoadAssetAtPath<TerrainData>(
                "Assets/Settings/TarsiegeTerrain.asset");
            Assert.NotNull(terrain, "Run ForgeTerrain before terrain-look validation.");
            Assert.AreEqual(4, terrain.terrainLayers.Length,
                "A fifth layer adds a second terrain pass.");

            TerrainLayer drySoil = terrain.terrainLayers[1];
            Assert.NotNull(drySoil.diffuseTexture);
            StringAssert.Contains("dirt_floor", drySoil.diffuseTexture.name);
            Assert.NotNull(drySoil.maskMapTexture,
                "Dry soil must retain authored height/roughness data.");
            Assert.Less(drySoil.tileSize.x, 64f,
                "Dry soil may not become another physical macro layer.");

            var material = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/M_TerrainTriplanar.mat");
            Assert.NotNull(material);
            Assert.AreEqual("Tarsiege/TerrainTriplanar", material.shader.name);
            Assert.NotNull(material.GetTexture("_TarsiegeEcologyMap"));
            Assert.AreEqual(1f, material.GetFloat("_EcologyEnabled"), 0.001f);
            Assert.AreEqual(12f, material.GetFloat("_ParallaxMaxSteps"), 0.001f,
                "The 4-step option remains an experiment until GPU profiling approves it.");
        }

        [Test]
        public void EcologyMap_IsMipmappedSrgbAndTerrainScale()
        {
            const string path = "Assets/Settings/TarsiegeTerrainEcology.png";
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.NotNull(texture, "ForgeTerrain must bake the ecology map.");
            Assert.NotNull(importer);
            Assert.AreEqual(512, texture.width);
            Assert.AreEqual(512, texture.height);
            Assert.IsTrue(importer.sRGBTexture, "RGB stores an authored colour palette.");
            Assert.IsTrue(importer.mipmapEnabled, "Aerial views must not shimmer.");
            Assert.AreEqual(TextureWrapMode.Clamp, importer.wrapMode);
        }

        [Test]
        public void GrassGeometry_IsDisabled()
        {
            var terrain = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainForge.TerrainPath);
            Assert.NotNull(terrain, "Run ForgeTerrain before grass validation.");
            Assert.AreEqual(0, terrain.detailPrototypes.Length,
                "Geometry grass is disabled; terrain must not retain detail prototypes.");
        }
    }
}
