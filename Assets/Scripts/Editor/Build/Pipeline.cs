using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Headless one-shot build pipeline. Each public method is a zero-arg batchmode
    /// entry point: Unity -batchmode -executeMethod Tarsiege.EditorBuild.Pipeline.&lt;Step&gt;
    /// (no -quit; the Guard calls EditorApplication.Exit itself).
    ///
    /// Canonical full re-forge chain (v2 — meshes/materials are delete-then-create,
    /// so everything downstream must re-run after any upstream touch):
    ///   ConfigureProject → FetchCharacter → ForgeAudio → ForgeSky → ForgeMeshes →
    ///   ForgeMaterials → ForgeCharacter → ForgeGrass → ForgeTerrain → SetupUrp →
    ///   ForgeGameAssets → ForgeCredits → ForgeUiSkin → ForgePrefabs → ForgeArchitecture →
    ///   ForgeScene → RunSmoke.
    /// (Screenshot runs after RunSmoke for visual verification.)
    /// </summary>
    public static class Pipeline
    {
        public static void ConfigureProject() => Guard(ProjectConfigurator.Run);
        public static void SetupUrp() => Guard(UrpSetup.Run);
        public static void FetchAssets() => Guard(AssetFetcher.Run);
        public static void ForgeTerrain() => Guard(TerrainForge.Run);
        // Read-only: measures the baked TerrainData into Artifacts/terrain/fingerprint.json.
        // Asserts nothing — TerrainLookTests owns the pin, this produces the numbers you read
        // when the pin goes red.
        public static void TerrainFingerprint() => Guard(EditorBuild.TerrainFingerprint.Run);
        // Packs the terrain material palette into Texture2DArrays. Must precede ForgeTerrain,
        // which binds them into the terrain material.
        public static void ForgeTerrainArrays() => Guard(TerrainLayerArrayForge.Run);
        public static void ForgeGrass() => Guard(GrassForge.Run);
        public static void ForgeMaterials() => Guard(MaterialForge.Run);
        public static void UpgradePlaneMaterials() => Guard(PlaneMaterialUpgrade.Run);
        public static void UpgradeTerrainSurfaces() => Guard(TerrainSurfaceUpgrade.Run);
        public static void RepaintTerrainSurfaces() => Guard(() =>
        {
            TerrainSurfaceUpgrade.Run();
            TerrainForge.RepaintExisting();
        });
        public static void BakeDecals() => Guard(DecalAtlasBaker.Run);
        public static void BakeVfxTextures() => Guard(VfxTextureBaker.Run);
        public static void ForgeAudio() => Guard(AudioForge.Run);
        public static void ForgeSky() => Guard(SkyForge.Run);
        /// <summary>Curated Fab-export packs (rock kit wave 1) from ThirdPartyStaging/Fab.</summary>
        public static void ForgeFab() => Guard(FabForge.Run);
        /// <summary>CGPitbull ship visuals onto vehicle rigs + Sparrow/R35 vehicles.</summary>
        public static void ForgeShipVisuals() => Guard(ShipVisualForge.Run);
        /// <summary>Particle Pack / War FX payloads into the pooled FX prefabs.</summary>
        public static void ForgeVfxSwap() => Guard(VfxSwapForge.Run);
        /// <summary>Layered Broadside explosions into FX_Explosion_S/M/L.</summary>
        public static void ForgeExplosionFx() => Guard(ExplosionFxForge.Run);
        /// <summary>Looped exhaust flames on every vehicle thrust node.</summary>
        public static void ForgeExhaustFx() => Guard(ExhaustFxForge.Run);
        public static void ForgeMeshes() => Guard(MeshForge.Run);
        public static void ForgeGameAssets() => Guard(AssetForge.Run);
        /// <summary>Third-party attribution → Resources asset + THIRD_PARTY.md. Cheap; run before any commit that adds a third-party source.</summary>
        public static void ForgeCredits() => Guard(CreditsForge.Run);

        /// <summary>Imported base structures (shield generator, relay tower, turret rig) -> Resources prefabs.</summary>
        public static void ForgeBaseStructures() => Guard(BaseStructureForge.Run);

        /// <summary>Fits the imported base art onto Generator / BaseTurret. Also chained from PrefabForge.Run.</summary>
        public static void ForgeBaseVisuals() => Guard(BaseVisualForge.Run);

        // Triage first, credits second: WeaponImportForge writes the licence records that
        // CreditsForge merges, so running them the other way round credits the previous batch.
        public static void TriageWeapons() => Guard(() =>
        {
            WeaponImportForge.Run();
            CreditsForge.Run();
        });

        /// <summary>Feel-test gun gauntlet (assumes staging already triaged).</summary>
        public static void ForgeGunGauntlet() => Guard(GunGauntletForge.Run);

        /// <summary>Disposable ski-glue feel course (gitignored ThirdParty prefab, no scene contact).</summary>
        public static void ForgeSkiGlueGauntlet() => Guard(SkiGlueGauntletForge.Run);

        /// <summary>Locked-in feel-test guns as real viewmodels. Also chained from CharacterForge.Run.</summary>
        public static void ForgeLockedGuns() => Guard(LockedGunForge.Run);

        /// <summary>Turntable renders of every gun prefab for Tools/gun-viewer. Needs graphics.</summary>
        public static void ForgeGunViewer() => Guard(GunViewerForge.Run);
        /// <summary>Smooth decimated collision proxies for heavy imported colliders.</summary>
        public static void ForgeCollisionProxies() => Guard(CollisionProxyForge.Run);
        /// <summary>Optional SunGraphica UI skin. Exits cleanly (with an actionable warning) when the source archive is absent.</summary>
        public static void ForgeUiSkin() => Guard(UiSkinForge.Run);
        // PrefabForge.Run itself re-applies the imported ship visuals, VFX payloads
        // and exhaust flames it would otherwise destroy (see the chain at the end of
        // its Run) — every entry point inherits that, so nothing is chained here.
        public static void ForgePrefabs() => Guard(PrefabForge.Run);

        [MenuItem("Let Gravity Wait/Pipeline/Forge Prefabs")]
        public static void ForgePrefabsInEditor()
        {
            PrefabForge.Run();
            AssetDatabase.SaveAssets();
            Debug.Log("[Forge] Prefabs (+imported visuals/FX) completed cleanly in the active Editor.");
        }
        public static void ForgeArchitecture() => Guard(ArchitectureForge.Run);

        /// <summary>Site C base complex (ForgeComplex_C): shells, decks and the eight-primitive ski circuit. Emits a PREFAB; ForgeScene places it.</summary>
        public static void ForgeBaseComplex() => Guard(BaseComplexForge.Run);

        /// <summary>Fable 5 / The Reliquary: one huge objective-centred interior movement landscape.</summary>
        public static void ForgeReliquary() => Guard(ReliquaryBaseForge.Run);
        public static void ForgeCliffs() => Guard(CliffForge.Run);

        /// <summary>Horizon backdrop bands. Emits MESHES; ForgeScene places them.</summary>
        public static void ForgeMountainRing() => Guard(MountainRingForge.Run);

        /// <summary>Heightmap collar seating the Citadel Gate into the wall (zero runtime cost).</summary>
        public static void ForgeCitadelCarve() => Guard(CitadelCarveForge.Run);

        public static void ForgeAesthetics() => Guard(AestheticForge.Run);
        public static void ForgeScene() => Guard(SceneForge.Run);

        /// <summary>Furnace Nine: targeted rebuild of the compact close-quarters arena.</summary>
        public static void ForgeCloseQuartersArena() => Guard(CloseQuartersArenaForge.Run);

        /// <summary>
        /// Manifest closure step 2: stamps permanent stable ids onto the scene's
        /// static map colliders and re-emits the map collider revision asset that
        /// manifest row 6101 hashes. Chained from SceneForge.Run's tail, so this
        /// entry point exists for a targeted re-run, not for the normal chain.
        /// </summary>
        public static void ForgeColliderIdentity() => Guard(ColliderIdentityForge.Run);

        /// <summary>Exports deterministic world AABBs for the E6 offline occlusion-cost model.</summary>
        public static void ExportRelevancyGeometry() => Guard(RelevancyGeometryExporter.Run);

        /// <summary>D-9 shipping artifact for Health-owned scene entities (opens the sandbox scene).</summary>
        public static void ForgeMapInitialPopulation() => Guard(() =>
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                "Assets/Scenes/TarsiegeSandbox.unity",
                UnityEditor.SceneManagement.OpenSceneMode.Single);
            Tarsiege.Editor.MapInitialPopulationForge.Run();
        });

        /// <summary>
        /// Adds missing spawn markers to the saved scene in place. ForgeScene rebuilds
        /// from an empty scene, so this is the step to use when the scene carries work
        /// that is not yet reproducible from the forge.
        /// </summary>
        public static void PatchSpawnPoints() => Guard(SceneForge.PatchSpawnPoints);

        [MenuItem("Let Gravity Wait/Pipeline/Patch Spawn Points")]
        static void PatchSpawnPointsInEditor() => SceneForge.PatchSpawnPoints();
        // Needs a GPU: run WITHOUT -nographics. Runs after ForgeScene in the regen chain.
        public static void BakeApv() => Guard(ApvForge.Run);
        public static void CheckApv() => Guard(ApvForge.Check);
        public static void EmitProtocolGoldenVectors() =>
            Guard(() => UnityEngine.Debug.Log(
                "[EmitProtocolGoldenVectors] wrote " + ProtocolGoldenVectors.Emit()));

        public static void RunSmoke() => Guard(SmokeRunner.Run);
        public static void Screenshot() => Guard(ScreenshotTool.Run);

        /// <summary>
        /// Dumps compile errors for every shader under Assets/Shaders. Batch-mode logs
        /// report only "All subshaders removed" with no detail, which is useless for
        /// fixing a hand-written shader; ShaderUtil has the actual messages.
        /// </summary>
        public static void ReportShaderErrors() => Guard(() =>
        {
            int broken = 0;
            foreach (string guid in UnityEditor.AssetDatabase.FindAssets(
                         "t:Shader", new[] { "Assets/Shaders" }))
            {
                string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (shader == null) continue;
                var messages = UnityEditor.ShaderUtil.GetShaderMessages(shader);
                if (messages == null || messages.Length == 0) continue;
                broken++;
                Debug.Log("[ShaderCheck] " + path + " — " + messages.Length + " message(s)");
                foreach (var m in messages)
                    Debug.Log(string.Format("[ShaderCheck]   {0}({1}): {2}",
                        string.IsNullOrEmpty(m.file) ? path : m.file, m.line, m.message));
            }
            Debug.Log("[ShaderCheck] Shaders with messages: " + broken);
        });
        // Needs a GPU: run WITHOUT -nographics.
        public static void RecordCliffFlythrough() => Guard(FlythroughRecorder.RunCliffOrbit);
        public static void FetchCharacter() => Guard(CharacterFetch.Run);
        public static void ForgeCharacter() => Guard(CharacterForge.Run);
        public static void ForgeSpinfusorVisuals() => Guard(SpinfusorVisualForge.Run);
        public static void CheckRobotImport() => Guard(CharacterForge.CheckRobots);

        public static void ForgePhotorealEnvironment() => Guard(() =>
        {
            AestheticForge.Run();
            CliffForge.Run();
            TerrainForge.Run();
            UrpSetup.Run();
            SceneForge.Run();
        });

        // MUST run after ForgeCharacter: BloodEagleForge injects the Blood Eagle
        // Spinfusor's viewmodel into the two character prefabs, and CharacterForge
        // delete-and-recreates those, erasing the injection. (BESViewmodelWatcher in
        // the scene also heals this at runtime; this keeps the built prefabs correct.)
        public static void ForgeBloodEagle() => Guard(BloodEagleForge.Run);

        // Armor-kit calibration loop in one editor boot: meshes are delete-then-create,
        // so character + prefabs must re-forge in the same run to keep references live.
        public static void ForgeArmorChain() => Guard(() =>
        {
            MeshForge.Run();
            MaterialForge.Run();
            CharacterForge.Run();
            PrefabForge.Run();
        });

        static void Guard(Action step)
        {
            try
            {
                step();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[Forge] Step completed cleanly.");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError("[Forge] STEP FAILED: " + e);
                EditorApplication.Exit(1);
            }
        }
    }

    /// <summary>Shared helpers for all forges. Idempotent asset creation + logging.</summary>
    internal static class Forge
    {
        /// <summary>Absolute filesystem path of the project root (parent of Assets/).</summary>
        internal static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;

        internal static void Ok(string assetPath) => Debug.Log("[Forge] OK " + assetPath);

        internal static string ToAbsolute(string assetPath) =>
            Path.Combine(ProjectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));

        /// <summary>Create an Assets/-relative folder chain if missing.</summary>
        internal static void EnsureFolder(string assetFolder)
        {
            assetFolder = assetFolder.TrimEnd('/');
            if (string.IsNullOrEmpty(assetFolder) || AssetDatabase.IsValidFolder(assetFolder))
                return;
            string[] parts = assetFolder.Split('/');
            string current = parts[0]; // "Assets"
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        /// <summary>
        /// Create or update an asset without changing its GUID. Preserving the existing object is
        /// essential: delete-then-create invalidates every serialized scene and prefab reference
        /// whenever an individual forge step is run.
        /// </summary>
        internal static T CreateAsset<T>(T obj, string assetPath) where T : UnityEngine.Object
        {
            string dir = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            EnsureFolder(dir);

            UnityEngine.Object existingObject =
                AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (existingObject is T existing)
            {
                if (!ReferenceEquals(existing, obj))
                {
                    EditorUtility.CopySerialized(obj, existing);
                    existing.name = obj.name;
                    UnityEngine.Object.DestroyImmediate(obj);
                }
                EditorUtility.SetDirty(existing);
                Ok(assetPath);
                return existing;
            }

            // Type changes cannot be copied in place; this is the only case that needs replacement.
            if (existingObject != null)
                AssetDatabase.DeleteAsset(assetPath);
            AssetDatabase.CreateAsset(obj, assetPath);
            Ok(assetPath);
            return obj;
        }

        /// <summary>Write raw bytes to an Assets/-relative path and import it.</summary>
        internal static void WriteBytesAndImport(string assetPath, byte[] bytes)
        {
            string dir = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            EnsureFolder(dir);
            File.WriteAllBytes(ToAbsolute(assetPath), bytes);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            Ok(assetPath);
        }

        /// <summary>Encode a Texture2D to PNG at an Assets/-relative path and import it.</summary>
        internal static void WritePngAndImport(string assetPath, Texture2D tex)
        {
            WriteBytesAndImport(assetPath, tex.EncodeToPNG());
        }

        /// <summary>
        /// Set a SerializedProperty by path with a null-guard: logs and skips when the
        /// property does not exist in this Unity/HDRP version. Never throws.
        /// </summary>
        internal static bool SetProp(SerializedObject so, string path, Action<SerializedProperty> setter)
        {
            try
            {
                SerializedProperty p = so.FindProperty(path);
                if (p == null)
                {
                    Debug.LogWarning("[Forge] Serialized property not found (skipped): " + path);
                    return false;
                }
                setter(p);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] Failed setting property " + path + ": " + e.Message);
                return false;
            }
        }

        /// <summary>Generate a small solid-color texture (used as fallback when downloads are missing).</summary>
        internal static Texture2D SolidTexture(Color color, int size = 128)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color32[size * size];
            Color32 c = color;
            for (int i = 0; i < px.Length; i++) px[i] = c;
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }
    }
}
