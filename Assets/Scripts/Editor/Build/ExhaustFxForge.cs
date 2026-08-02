using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Adds a looped War FX flame payload under every FX_Thrust* node of the four
    /// flyable vehicle prefabs — visible engine exhaust to match the new ship
    /// hulls. Foreign scripts/colliders are stripped (same pooled-FX hygiene as
    /// VfxSwapForge); systems loop and play on awake so VehicleJetRig's node
    /// toggling keeps working. Idempotent via the payload child name.
    /// </summary>
    internal static class ExhaustFxForge
    {
        const string VehicleDir = "Assets/Resources/Prefabs/Vehicles/";
        const string Flame = "Assets/JMO Assets/WarFX/_Effects/Fire/WFX_FlameThrower Looped.prefab";
        const string PayloadName = "ExhaustFlame";

        static readonly string[] Vehicles =
            { "Vehicle_Shrike", "Vehicle_Havoc", "Vehicle_Sparrow", "Vehicle_R35" };

        internal static void Run()
        {
            var flame = AssetDatabase.LoadAssetAtPath<GameObject>(Flame);
            if (flame == null)
            {
                Debug.LogWarning("[ExhaustFxForge] flame prefab missing: " + Flame);
                return;
            }
            int added = 0;
            foreach (string v in Vehicles)
            {
                string path = VehicleDir + v + ".prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) continue;
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    // Snapshot first: destroying old payloads invalidates entries in
                    // the live GetComponentsInChildren array mid-iteration.
                    var thrustNodes = new List<Transform>();
                    foreach (var tr0 in root.GetComponentsInChildren<Transform>(true))
                        if (tr0.name.StartsWith("FX_Thrust")) thrustNodes.Add(tr0);
                    foreach (var tr in thrustNodes)
                    {
                        var old = tr.Find(PayloadName);
                        if (old != null) Object.DestroyImmediate(old.gameObject);

                        var fx = (GameObject)PrefabUtility.InstantiatePrefab(flame);
                        PrefabUtility.UnpackPrefabInstance(fx, PrefabUnpackMode.Completely,
                            InteractionMode.AutomatedAction);
                        fx.name = PayloadName;
                        fx.transform.SetParent(tr, false);
                        fx.transform.localPosition = Vector3.zero;
                        // Thrust nodes face backward along -Z; the flame streams away.
                        fx.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                        fx.transform.localScale = Vector3.one * 0.22f;

                        foreach (var mb in fx.GetComponentsInChildren<MonoBehaviour>(true))
                            if (mb != null) Object.DestroyImmediate(mb);
                        foreach (var col in fx.GetComponentsInChildren<Collider>(true))
                            Object.DestroyImmediate(col);
                        foreach (var ps in fx.GetComponentsInChildren<ParticleSystem>(true))
                        {
                            var main = ps.main;
                            main.playOnAwake = true;
                            main.loop = true;
                            var r = ps.GetComponent<ParticleSystemRenderer>();
                            if (r != null)
                                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        }
                        added++;
                    }
                    PrefabUtility.SaveAsPrefabAsset(root, path, out _);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            AssetDatabase.SaveAssets();
            Forge.Ok("ExhaustFx: " + added + " thrust flames added");
        }
    }
}
