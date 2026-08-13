using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Adaptive Probe Volume bake, as a forge step so it survives a world regen
    /// (runs after ForgeScene). Batchmode WITHOUT -nographics: the probe bake needs a GPU.
    ///
    /// Decisions (agreed before the first bake):
    /// - Sun and interior punctual lights become Mixed: direct light + shadows stay fully
    ///   realtime (day/night cycle, storm dimming untouched), only indirect is baked.
    ///   The fill directional stays Realtime — it is already a fake bounce term; baking it
    ///   would double-count. Moon/lightning stay Realtime (both were off at the snapshot).
    /// - The bake snapshot is the forged default sun: bootTimeOfDay01 0.638, elevation 46,
    ///   yaw 30, clear weather. Other times of day reuse this bounce; accepted.
    /// - Two tight Local volumes over the bases only (SiteA/SiteB), not the 4 km bowl:
    ///   covers every bookmark APV should move while leaving the open-terrain look — and
    ///   the seven matched bookmarks — on the existing sky-ambient path.
    /// - Terrain does NOT contribute: flagging the 4 km terrain would explode the bake.
    ///   Base floor slabs and aprons supply the ground bounce inside the volumes.
    ///
    /// If the bake fails, APV is switched back off on all three tier assets rather than
    /// left half-enabled (enabled-without-data renders worse, not neutral).
    /// </summary>
    internal static class ApvForge
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";
        const string BakingSetPath = "Assets/Settings/TarsiegeApvBakingSet.asset";
        const string LightingPath = "Assets/Settings/TarsiegeLighting.lighting";
        static readonly Vector2 SiteA = new Vector2(900f, 1000f);
        static readonly Vector2 SiteB = new Vector2(3200f, 3100f);
        // 260 m square, 70 m tall, floor sunk 5 m under the terrain so interior floors
        // (and the ramp aprons) sit inside the volume rather than on its boundary.
        static readonly Vector3 VolumeSize = new Vector3(260f, 70f, 260f);
        const float VolumeSink = 5f;

        /// <summary>
        /// Headless-safe repair of everything the bake needs but ForgeScene destroys.
        ///
        /// ForgeScene rebuilds TarsiegeSandbox.unity from an EMPTY scene, which silently
        /// took the whole probe rig with it: the APV_* ProbeVolumes, the
        /// ProbeVolumePerSceneData the bake writes on save, the m_LightingDataAsset link,
        /// and — because SceneForge.ConfigureLighting news up a fresh asset — the
        /// bakedGI/ProgressiveGPU/IndirectOnly settings on TarsiegeLighting.lighting.
        /// What survived was m_LightProbeSystem=1 on the URP tier assets, so the game
        /// shipped with APV *enabled and empty*: black indirect on every static renderer,
        /// which is the state ApvForge.Run's catch block exists to prevent and could not
        /// catch, because nothing threw. Measured symptom: interiors lit only by skybox
        /// SH — bright floors, black walls and ceilings.
        ///
        /// Two different lifetimes are at play, and only one can be repaired without a GPU:
        /// - APV cell data lives in Assets/Settings/TarsiegeApvBakingSet*.bytes and
        ///   SURVIVES a scene rebuild. Re-placing the volumes and saving re-creates the
        ///   per-scene data, and the existing bounce loads again with no bake.
        /// - The baked reflection probes and ambient probe live in the scene-side
        ///   LightingData.asset, which the rebuild orphans. Its renderer/probe indices
        ///   refer to the destroyed scene, so relinking the stale asset is not safe —
        ///   it has to be re-baked. Until then the scene's Baked probes would sample
        ///   nothing and render black, so they are put back to Realtime/OnAwake here
        ///   (Run flips them back to Baked as part of baking).
        ///
        /// Fails closed the same way Run does: no cell data => APV off on the tier assets
        /// rather than enabled-and-empty.
        /// </summary>
        internal static void EnsureScaffold()
        {
            Scene scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            PlaceProbeVolumes();
            EnsureBakingSet(scene);
            ConfigureLighting();

            // LightingData is gone with the old scene either way, so the baked probes
            // have nothing to sample until BakeApv runs. Realtime/OnAwake is what
            // ArchitectureForge authors its interior probes as, and costs nothing at
            // steady state (one refresh on awake, no per-frame work).
            int realtimed = 0;
            foreach (ReflectionProbe rp in UnityEngine.Object.FindObjectsByType<ReflectionProbe>(
                         FindObjectsInactive.Include))
            {
                if (rp.mode != UnityEngine.Rendering.ReflectionProbeMode.Baked) continue;
                rp.mode = UnityEngine.Rendering.ReflectionProbeMode.Realtime;
                rp.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.OnAwake;
                rp.timeSlicingMode =
                    UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
                realtimed++;
            }

            // The save is what makes ProbeVolumeBakingSet.OnSceneSaving emit
            // ProbeVolumePerSceneData; without it the volumes are inert and the bake
            // refuses the scene.
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("[ApvForge] scaffold scene save failed");

            // Fail closed on what the SCENE ended up carrying, not on what is on disk.
            // The cell payloads survive a rebuild, so an "are the .bytes there" test says
            // yes and leaves APV enabled — but OnSceneSaving only emits the per-scene data
            // during a bake, so a headless re-forge lands exactly in the enabled-and-empty
            // state this method exists to prevent (caught by the scene-durability gate on
            // a real re-forge, after the disk-level test shipped). Cells AND per-scene data
            // are both required before APV is worth switching on.
            bool usable = HasBakedCellData() && HasPerSceneData(scene);
            UrpSetup.SetProbeVolumesEnabled(usable);
            AssetDatabase.SaveAssets();

            Forge.Ok("APV scaffold restored (APV " + (usable ? "on, existing cells" : "OFF, no usable data") +
                     "; " + realtimed + " reflection probes to Realtime). " +
                     "Run BakeApv on a GPU editor to refresh bounce + reflections.");
            if (!usable)
                Debug.LogWarning("[ApvForge] No usable probe data in the scene — APV disabled on " +
                                 "all tiers. Interiors run on the legacy sky-ambient path until " +
                                 "BakeApv runs.");
        }

        /// <summary>
        /// Whether the saved scene actually carries ProbeVolumePerSceneData — the object
        /// ProbeVolumeBakingSet.OnSceneSaving emits, and the thing APV streams cells through.
        /// Without it the ProbeVolumes are inert no matter how much cell data sits on disk.
        /// Matched by type name because the type is internal to the SRP core assembly.
        /// </summary>
        static bool HasPerSceneData(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Component c in root.GetComponentsInChildren<Component>(true))
                    if (c != null && c.GetType().Name == "ProbeVolumePerSceneData")
                        return true;
            return false;
        }

        /// <summary>
        /// Whether the baking set has actual cell payload on disk. File-level on purpose:
        /// ProbeVolumeBakingSet's per-scene cell tables are internal, and this has to work
        /// in a headless boot where no probe volume has been streamed in. It answers
        /// "is there data at all", never "is the data still current" — geometry that moved
        /// since the last bake needs BakeApv regardless, which is why the graph keeps
        /// BakeApv downstream of ForgeScene.
        /// </summary>
        static bool HasBakedCellData()
        {
            if (AssetDatabase.LoadAssetAtPath<ProbeVolumeBakingSet>(BakingSetPath) == null)
                return false;
            // FileInfo rather than LoadAssetAtPath<TextAsset>: the cell payloads are tens
            // of megabytes each and this only needs their length.
            foreach (string suffix in new[] { "-Default.CellData.bytes", ".CellSharedData.bytes" })
            {
                var fi = new System.IO.FileInfo("Assets/Settings/TarsiegeApvBakingSet" + suffix);
                if (!fi.Exists || fi.Length == 0) return false;
            }
            return true;
        }

        internal static void Run()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException(
                    "[ApvForge] Headless graphics device — the probe bake needs a GPU. " +
                    "Run this step WITHOUT -nographics.");

            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            try
            {
                UrpSetup.SetProbeVolumesEnabled(true);
                SetLightsMixed();
                FlagBaseGeometry();
                PlaceProbeVolumes();
                EnsureBakingSet(scene);
                ConfigureLighting();

                // Saving with ProbeVolumes present is what creates ProbeVolumePerSceneData
                // (ProbeVolumeBakingSet.OnSceneSaving); without it the bake refuses the scene.
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene))
                    throw new InvalidOperationException("[ApvForge] scene save failed");

                // The bake also writes an ambient probe + reflection probes into
                // LightingData, and those daylight snapshots override SkyDirector's
                // dynamic day/night ambient forever after (measured: night_sky meanΔ
                // 6→23, planet_vista 2.0→2.9). LightingData cannot be stripped — nulling
                // it (in-editor OR by deleting the folder before the next load) fires
                // lightingDataCleared and APV's handler wipes the probe cells with it.
                // Instead the sky is blacked out for the bake so the baked ambient probe
                // and reflection cubemaps come out ~black: the sun still provides the
                // bounce APV exists for, and the dynamic sky keeps owning ambient. Cost:
                // probes lose the (small) sky-dome bounce term.
                // Reflection probes bake (they are the interiors' specular fill); mode is
                // asserted here because an earlier experiment saved the scene with Custom.
                foreach (ReflectionProbe rp in UnityEngine.Object.FindObjectsByType<ReflectionProbe>(
                             FindObjectsInactive.Include))
                    rp.mode = UnityEngine.Rendering.ReflectionProbeMode.Baked;

                // The bake runs under a BLACKED-OUT sky. Why each piece is the way it is:
                // - LightingData's baked ambient probe overrides the dynamic day/night
                //   ambient and CANNOT be counteracted at runtime (RenderSettings
                //   .ambientProbe/ambientIntensity writes are inert once baked data
                //   exists — measured, in both Skybox and Custom ambient modes). Black
                //   sky => black baked ambient probe => the dynamic sky path keeps
                //   owning what it can still own.
                // - The interiors' fill is the baked REFLECTION probes (interior_hall
                //   1.13 with them, 0.28 without): they capture sun-lit geometry even
                //   under the black sky. SkyDirector fades ReflectionProbe.intensity
                //   with the sun so they do not glow at night.
                // - APV probes carry sun bounce only (no sky term — the cost of the
                //   black sky); SkyDirector.ApplyApvFade fades them at dusk/night.
                Material sky = RenderSettings.skybox;
                float oldExposure = sky != null && sky.HasProperty("_Exposure")
                    ? sky.GetFloat("_Exposure") : -1f;
                float oldAmbient = RenderSettings.ambientIntensity;
                bool baked;
                // try/finally rather than straight-line restore: Lightmapping.Bake() can throw
                // or be cancelled, and this restore is the ONLY thing between a failed bake and
                // a permanently black sky. `sky` is usually the shared TarsiegeSky.mat asset —
                // SkyDirector's DontSave clone only exists once it has run — so an _Exposure of
                // 0 left behind here gets written to disk by the SaveAssets() below. The outer
                // catch disables probe volumes but never touched exposure.
                try
                {
                    if (oldExposure >= 0f) sky.SetFloat("_Exposure", 0f);
                    RenderSettings.ambientIntensity = 0f;
                    DynamicGI.UpdateEnvironment();

                    Debug.Log("[ApvForge] Starting probe bake (sky blacked out)...");
                    baked = UnityEditor.Lightmapping.Bake();
                }
                finally
                {
                    if (oldExposure >= 0f) sky.SetFloat("_Exposure", oldExposure);
                    RenderSettings.ambientIntensity = oldAmbient;
                    DynamicGI.UpdateEnvironment();
                }
                if (!baked)
                    throw new InvalidOperationException("[ApvForge] Lightmapping.Bake() failed");

                if (!EditorSceneManager.SaveScene(scene))
                    throw new InvalidOperationException("[ApvForge] post-bake scene save failed");
                AssetDatabase.SaveAssets();
                Forge.Ok("APV bake complete");
            }
            catch
            {
                // Never leave APV half-on: no data + enabled is worse than legacy probes.
                UrpSetup.SetProbeVolumesEnabled(false);
                AssetDatabase.SaveAssets();
                throw;
            }
        }

        /// <summary>Sun + interior punctual lights to Mixed; every other light untouched.</summary>
        static void SetLightsMixed()
        {
            int mixed = 0;
            foreach (Light light in UnityEngine.Object.FindObjectsByType<Light>(
                         FindObjectsInactive.Include))
            {
                bool isSun = light.type == LightType.Directional && light.name == "Sun";
                // Punctual scene lights are the forged interior/exterior fixture lights.
                // Fill/moon/lightning are directional and deliberately stay Realtime.
                bool isPunctual = light.type == LightType.Point || light.type == LightType.Spot;
                if (!isSun && !isPunctual) continue;
                light.lightmapBakeType = LightmapBakeType.Mixed;
                mixed++;
            }
            Debug.Log($"[ApvForge] {mixed} lights set to Mixed");
        }

        /// <summary>
        /// APV places bricks around geometry flagged ContributeGI. Base meshes get the flag
        /// plus ReceiveGI.LightProbes so no lightmap atlas is ever generated — the bake is
        /// then probes only.
        /// </summary>
        static void FlagBaseGeometry()
        {
            var bounds = ProbeVolumeBoundsXZ();
            int flagged = 0;
            foreach (MeshRenderer mr in UnityEngine.Object.FindObjectsByType<MeshRenderer>(
                         FindObjectsInactive.Exclude))
            {
                // EVERY static renderer receives via probes: any ReceiveGI.Lightmaps
                // renderer would get a lightmap baked for it, and the whole point is a
                // probes-only bake (the LightingData by-products get dropped below).
                mr.receiveGI = ReceiveGI.LightProbes;

                if (mr.gameObject.layer != GameLayers.BaseObject) continue;
                Vector3 p = mr.bounds.center;
                bool inside = false;
                foreach (var b in bounds)
                    if (Mathf.Abs(p.x - b.x) < VolumeSize.x * 0.5f &&
                        Mathf.Abs(p.z - b.y) < VolumeSize.z * 0.5f) { inside = true; break; }
                if (!inside) continue;

                GameObjectUtility.SetStaticEditorFlags(mr.gameObject,
                    GameObjectUtility.GetStaticEditorFlags(mr.gameObject) |
                    StaticEditorFlags.ContributeGI);
                flagged++;
            }
            Debug.Log($"[ApvForge] {flagged} base renderers flagged ContributeGI/LightProbes");
        }

        static Vector2[] ProbeVolumeBoundsXZ() => new[] { SiteA, SiteB };

        static void PlaceProbeVolumes()
        {
            foreach (var (site, name) in new[] { (SiteA, "APV_AlphaBase"), (SiteB, "APV_BetaBase") })
            {
                GameObject go = GameObject.Find(name);
                if (go == null) go = new GameObject(name);
                float ground = Terrain.activeTerrain != null
                    ? Terrain.activeTerrain.SampleHeight(new Vector3(site.x, 0f, site.y)) +
                      Terrain.activeTerrain.GetPosition().y
                    : 0f;
                go.transform.position = new Vector3(
                    site.x, ground - VolumeSink + VolumeSize.y * 0.5f, site.y);

                var pv = go.GetComponent<ProbeVolume>();
                if (pv == null) pv = go.AddComponent<ProbeVolume>();
                pv.mode = ProbeVolume.Mode.Local;
                pv.size = VolumeSize;
                Forge.Ok($"{name} at {go.transform.position} size {VolumeSize}");
            }
        }

        /// <summary>
        /// Single-scene baking set, min probe spacing 1 m. SetDefaults/singleSceneMode are
        /// internal, so this goes through reflection — same policy as the SerializedObject
        /// writes in UrpSetup.
        /// </summary>
        static void EnsureBakingSet(Scene scene)
        {
            var set = AssetDatabase.LoadAssetAtPath<ProbeVolumeBakingSet>(BakingSetPath);
            if (set == null)
            {
                set = ScriptableObject.CreateInstance<ProbeVolumeBakingSet>();
                Invoke(set, "SetDefaults");
                set.name = "TarsiegeApvBakingSet";
                AssetDatabase.CreateAsset(set, BakingSetPath);
            }
            SetField(set, "singleSceneMode", true);
            set.minDistanceBetweenProbes = 1.0f;
            set.simplificationLevels = 3;
            DisableVirtualOffset(set);

            string guid = AssetDatabase.AssetPathToGUID(scene.path);
            if (string.IsNullOrEmpty(guid))
                throw new InvalidOperationException("[ApvForge] no GUID for scene " + scene.path);
            if (!set.TryAddScene(guid))
                Debug.Log("[ApvForge] scene already in baking set");
            EditorUtility.SetDirty(set);
            Forge.Ok(BakingSetPath);
        }

        static void ConfigureLighting()
        {
            var ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(LightingPath);
            if (ls == null)
                throw new InvalidOperationException("[ApvForge] " + LightingPath +
                    " missing — run ForgeScene first.");
            ls.bakedGI = true;
            ls.realtimeGI = false;
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            ls.mixedBakeMode = MixedLightingMode.IndirectOnly;
            // Belt and braces: nothing should hit the atlas (everything ReceiveGI.LightProbes),
            // but if something slips through, keep it cheap.
            ls.lightmapMaxSize = 512;
            ls.lightmapResolution = 2f;
            EditorUtility.SetDirty(ls);
            UnityEditor.Lightmapping.lightingSettings = ls;
            Forge.Ok(LightingPath + " (bakedGI on, GPU, IndirectOnly)");
        }

        /// <summary>
        /// Virtual offset builds a ray-tracing acceleration structure over every contributor
        /// INCLUDING the terrain heightmap — on the 4 km bowl that is a >13.3 GB GraphicsBuffer
        /// and the bake dies in UnifiedRayTracing.GeometryPool. Probe dilation still covers
        /// in-geometry probes; the loss is only the sub-voxel nudge out of thin walls.
        /// settings/virtualOffsetSettings are internal, hence reflection.
        /// </summary>
        static void DisableVirtualOffset(ProbeVolumeBakingSet set)
        {
            FieldInfo settingsField = typeof(ProbeVolumeBakingSet).GetField("settings",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (settingsField == null)
                throw new MissingFieldException("ProbeVolumeBakingSet", "settings");
            object settings = settingsField.GetValue(set);

            FieldInfo voField = settings.GetType().GetField("virtualOffsetSettings",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (voField == null)
                throw new MissingFieldException(settings.GetType().Name, "virtualOffsetSettings");
            object vo = voField.GetValue(settings);
            SetField(vo, "useVirtualOffset", false);
            voField.SetValue(settings, vo);
            settingsField.SetValue(set, settings);
            Debug.Log("[ApvForge] virtual offset disabled (terrain accel structure too large)");
        }

        /// <summary>Diagnostic: report APV runtime state after a capture-style render.</summary>
        internal static void Check()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var prv = ProbeReferenceVolume.instance;
            prv.loadMaxCellsPerFrame = true;

            var go = new GameObject("ApvCheckCam");
            var cam = go.AddComponent<Camera>();
            cam.transform.position = new Vector3(900f, 215f, 1000f);
            var rt = new RenderTexture(256, 256, 24);
            cam.targetTexture = rt;
            for (int i = 0; i < 30; i++) cam.Render();

            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline
                as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            Debug.Log($"[ApvCheck] activeAsset={(rp ? rp.name : "null")} " +
                      $"lightProbeSystem={(rp ? rp.lightProbeSystem.ToString() : "?")}");
            object enabledBySrp = GetProp(prv, "enabledBySRP");
            object sceneDataList = GetProp(prv, "perSceneDataList");
            int sceneDataCount = sceneDataList is System.Collections.ICollection col ? col.Count : -1;
            Debug.Log($"[ApvCheck] isInitialized={prv.isInitialized} " +
                      $"enabledBySRP={enabledBySrp} " +
                      $"DataLoaded={prv.DataHasBeenLoaded()} " +
                      $"perSceneDataCount={sceneDataCount} " +
                      $"shBands={prv.shBands}");
            UnityEngine.Object.DestroyImmediate(go);
            rt.Release();
        }

        // ------------------------------------------------------------- reflection

        static object GetProp(object target, string name)
        {
            PropertyInfo pi = target.GetType().GetProperty(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (pi != null) return pi.GetValue(target);
            FieldInfo fi = target.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return fi != null ? fi.GetValue(target) : "<missing>";
        }

        static void Invoke(object target, string method)
        {
            MethodInfo mi = target.GetType().GetMethod(method,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (mi == null)
                throw new MissingMethodException(target.GetType().Name, method);
            mi.Invoke(target, null);
        }

        static void SetField(object target, string field, object value)
        {
            FieldInfo fi = target.GetType().GetField(field,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null)
                throw new MissingFieldException(target.GetType().Name, field);
            fi.SetValue(target, value);
        }
    }
}
