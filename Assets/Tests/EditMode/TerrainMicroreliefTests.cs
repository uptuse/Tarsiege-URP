using NUnit.Framework;
using Tarsiege.EditorBuild;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class TerrainMicroreliefTests
    {
        [Test]
        public void UpsamplePreservesEveryMacroPost()
        {
            var source = new float[,]
            {
                { 0.0f, 0.1f, 0.2f },
                { 0.3f, 0.4f, 0.5f },
                { 0.6f, 0.7f, 0.8f },
            };

            float[,] result = TerrainForge.UpsampleHeights(source, 5);

            for (int z = 0; z < 3; z++)
                for (int x = 0; x < 3; x++)
                    Assert.That(result[z * 2, x * 2], Is.EqualTo(source[z, x]).Within(1e-7f));
            Assert.That(result[1, 1], Is.EqualTo(0.2f).Within(1e-7f));
        }

        [Test]
        public void GroundUvMatchesVisibleTileSizeAndOffset()
        {
            var layer = new TerrainForge.LayerDef(
                "fixture", 20f, Color.white, new Vector2(5f, 7f),
                1f, 0f, Vector4.one,
                TerrainForge.SurfaceFamily.BaseGround, 0.6f);

            Vector2 uv = TerrainSurfaceForge.LayerUv(new Vector2(15f, 13f), layer);

            Assert.That(uv.x, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(uv.y, Is.EqualTo(1f).Within(1e-6f));
        }

        [Test]
        public void GroundReliefNeverDigsAndPreservesDistinctSourceHeights()
        {
            Assert.That(TerrainSurfaceForge.GroundRelief(0.10f, 0.20f, 0.90f), Is.Zero);
            float low = TerrainSurfaceForge.GroundRelief(0.35f, 0.20f, 0.90f);
            float middle = TerrainSurfaceForge.GroundRelief(0.55f, 0.20f, 0.90f);
            float high = TerrainSurfaceForge.GroundRelief(0.75f, 0.20f, 0.90f);
            Assert.That(low, Is.GreaterThan(0f));
            Assert.That(middle, Is.GreaterThan(low));
            Assert.That(high, Is.GreaterThan(middle));
            Assert.That(high, Is.LessThan(1f));
            Assert.That(TerrainSurfaceForge.GroundRelief(1f, 0.20f, 0.90f), Is.EqualTo(1f));
        }

        [Test]
        public void GroundMipRetainsTwoMetreFormsOnTheOneMetreGrid()
        {
            Assert.That(TerrainSurfaceForge.PickGroundMip(10, 2048, 26f, 1f), Is.EqualTo(6));
            Assert.That(TerrainSurfaceForge.PickGroundMip(10, 2048, 90f, 1f), Is.EqualTo(4));
        }

        [Test]
        public void GradientLimiterBoundsEveryStepInBothDirections()
        {
            // A spike and a pit: the pass gained a signed component, so the Lipschitz
            // bound has to hold for cuts too — a sharp-edged pit snags a skier exactly
            // like a sharp-edged step.
            var detail = new float[7, 7];
            detail[2, 2] = 1f;
            detail[4, 4] = -1f;

            TerrainSurfaceForge.LimitDetailGradient(detail, 0.2f);

            for (int y = 0; y < 7; y++)
                for (int x = 0; x < 7; x++)
                {
                    if (x + 1 < 7)
                        Assert.That(Mathf.Abs(detail[y, x] - detail[y, x + 1]), Is.LessThanOrEqualTo(0.20001f));
                    if (y + 1 < 7)
                        Assert.That(Mathf.Abs(detail[y, x] - detail[y + 1, x]), Is.LessThanOrEqualTo(0.20001f));
                }
            Assert.That(detail[2, 2], Is.EqualTo(0.2f).Within(1e-6f));
        }

        [Test]
        public void SignedReliefRaisesFullyAndCutsOnlyPartly()
        {
            // Raises get the layer's whole amplitude; cuts are deliberately shallower.
            Assert.That(TerrainSurfaceForge.Signed(1f, 2f), Is.EqualTo(2f).Within(1e-6f));
            Assert.That(TerrainSurfaceForge.Signed(0f, 2f), Is.Zero);
            float cut = TerrainSurfaceForge.Signed(-1f, 2f);
            Assert.That(cut, Is.LessThan(0f));
            Assert.That(Mathf.Abs(cut), Is.LessThan(2f));
        }

        [Test]
        public void GroundOctavesProjectAtTheirOwnTileSize()
        {
            var layer = new TerrainForge.LayerDef(
                "fixture", 20f, Color.white, Vector2.zero,
                1f, 0f, Vector4.one,
                TerrainForge.SurfaceFamily.BaseGround, 0.6f);

            Vector2 coarse = TerrainSurfaceForge.LayerUvScaled(new Vector2(40f, 0f), layer, 40f);
            Vector2 fine = TerrainSurfaceForge.LayerUvScaled(new Vector2(40f, 0f), layer, 10f);

            // Same world point, different octave: the finer octave advances faster in UV,
            // which is exactly why summing them yields more than one feature size.
            Assert.That(coarse.x, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(fine.x, Is.EqualTo(4f).Within(1e-6f));
        }

        [Test]
        public void SelectiveExclusionsProtectOnlyFootprintsAndShortFeathers()
        {
            var box = TerrainSurfaceForge.ReliefExclusion.Box(
                Vector2.zero, Vector2.right, new Vector2(5f, 3f), 4f);
            Assert.That(box.Weight(Vector2.zero), Is.Zero);
            Assert.That(box.Weight(new Vector2(7f, 0f)), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(box.Weight(new Vector2(10f, 0f)), Is.EqualTo(1f));

            var ring = TerrainSurfaceForge.ReliefExclusion.Ring(Vector2.zero, 9f, 11f, 4f);
            Assert.That(ring.Weight(new Vector2(10f, 0f)), Is.Zero);
            Assert.That(ring.Weight(Vector2.zero), Is.EqualTo(1f));
        }

        [Test]
        public void SurfaceFamiliesCarryTheLockedAmplitudePolicy()
        {
            TerrainForge.LayerDef ground = TerrainForge.LayerDefinition(0);
            TerrainForge.LayerDef macro = TerrainForge.LayerDefinition(1);
            TerrainForge.LayerDef cliff = TerrainForge.LayerDefinition(2);
            TerrainForge.LayerDef worn = TerrainForge.LayerDefinition(3);

            Assert.That(ground.surfaceFamily, Is.EqualTo(TerrainForge.SurfaceFamily.BaseGround));
            Assert.That(ground.maxSurfaceLift, Is.EqualTo(1.10f));
            Assert.That(macro.surfaceFamily, Is.EqualTo(TerrainForge.SurfaceFamily.MacroVisual));
            Assert.That(macro.maxSurfaceLift, Is.Zero);
            Assert.That(cliff.surfaceFamily, Is.EqualTo(TerrainForge.SurfaceFamily.Cliff));
            Assert.That(cliff.maxSurfaceLift, Is.EqualTo(62f));
            Assert.That(worn.surfaceFamily, Is.EqualTo(TerrainForge.SurfaceFamily.WornGround));
            Assert.That(worn.maxSurfaceLift, Is.EqualTo(2.00f));
        }

        [Test]
        public void CliffMipSelectionRemainsOnTheLegacyTwoMetreGrid()
        {
            // 112 m / 2048 source: the legacy 2 m rule selects the 32 px mip (level 6).
            Assert.That(TerrainSurfaceForge.PickCliffMipForTests(10, 2048, 112f), Is.EqualTo(6));
        }

        [Test]
        public void GeneratedAssetsCarryTheFinishedResolution()
        {
            TerrainData terrain = AssetDatabase.LoadAssetAtPath<TerrainData>(
                "Assets/Settings/TarsiegeTerrain.asset");
            Texture2D ao = AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/Settings/TarsiegeTerrainAO.png");

            Assert.That(terrain, Is.Not.Null);
            Assert.That(terrain.heightmapResolution, Is.EqualTo(4097));
            Assert.That(terrain.alphamapResolution, Is.EqualTo(1024));
            Assert.That(terrain.terrainLayers, Has.Length.EqualTo(4));
            Assert.That(ao, Is.Not.Null);
            Assert.That(ao.width, Is.EqualTo(2048));
            Assert.That(ao.height, Is.EqualTo(2048));
        }

        [Test]
        public void ApprovedLockMatchesCurrentPolicyAndGeneratedTerrain()
        {
            Assert.DoesNotThrow(TerrainMicroreliefGuard.RequireApprovedAndGenerated);
        }

        [Test]
        public void AnyPolicyMutationChangesTheApprovalFingerprint()
        {
            string descriptor = TerrainForge.CurrentMicroreliefPolicyDescriptor();
            string approved = TerrainMicroreliefGuard.ComputeFingerprint(descriptor);
            string changed = TerrainMicroreliefGuard.ComputeFingerprint(
                descriptor + "\nunauthorised-change");

            Assert.That(changed, Is.Not.EqualTo(approved));
        }

        [Test]
        public void TerrainMaterialCarriesNoRendererOnlyRelief()
        {
            // The renderer-only "visual relief" overlay displaced rendered vertices
            // without touching TerrainData: the camera saw ground the collider did not
            // have. Removed in favour of baking texture relief into the heightmap.
            // A leftover property on the shader means the overlay came back.
            Material material = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/M_TerrainTriplanar.mat");
            Assert.That(material, Is.Not.Null);
            Assert.That(material.HasProperty("_VisualReliefStrength"), Is.False);
            Assert.That(material.HasProperty("_TarsiegeVisualHeightMap"), Is.False);
        }
    }
}
