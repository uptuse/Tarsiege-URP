using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Tags the bodies of everything hostile to the local player with the
    /// <see cref="HostileHighlight.RenderingLayer"/> bit so
    /// <c>TarsiegeHostileHighlightFeature</c> can draw the additive rim over them. Runs in
    /// LateUpdate beside <see cref="TeamMarkers"/> and uses the same "actionable hostile"
    /// rules: mobile units only, alive, cloaked contacts only while a sensor holds them.
    /// Team is re-read every frame, so a replicated team change or a spectator swap
    /// re-tags immediately and nothing is cached against a team.
    ///
    /// What gets tagged — the silhouette, not the greeble: an avatar body is ~13–23
    /// SkinnedMeshRenderers of armour skin under LOD groups plus ~245 MeshRenderers of
    /// weapon/jetpack detail totalling 1.5M vertices (the 2026-09-02 fps collapse). Only
    /// the skinned armour is tagged, so the rim pass redraws at most ~70K vertices per
    /// hostile and follows the body's LOD selection. Vehicles tag their hull-scale mesh
    /// renderers; the companion drone tags everything on it.
    ///
    /// Presentation-only: a rendering-layer bit changes what is drawn over an enemy,
    /// never whether it can be hit. Nothing here touches gameplay state.
    /// </summary>
    public class HostileHighlighter : MonoBehaviour
    {
        [Tooltip("Hostiles inside this camera distance (m) get the rim. Bodies are distance-culled at 600 m anyway.")]
        public float range = 650f;
        [Tooltip("Vehicle renderers with a largest bounds extent below this (m) are greeble, not silhouette — skipped.")]
        public float vehicleMinExtent = 1.0f;
        [Tooltip("Drone / deployable renderers with a largest bounds extent below this (m) are skipped.")]
        public float droneMinExtent = 0.1f;
        [Tooltip("Seconds between renderer-set rebuilds per hostile (catches runtime-spawned attachments and armour swaps).")]
        public float rebindInterval = 2f;

        sealed class Entry
        {
            public Renderer[] renderers = System.Array.Empty<Renderer>();
            public bool tagged;
            public float nextRebind;
            public int seenFrame;
        }

        readonly Dictionary<TargetableEntity, Entry> _entries =
            new Dictionary<TargetableEntity, Entry>(32);
        readonly List<TargetableEntity> _stale = new List<TargetableEntity>(8);
        readonly List<Renderer> _scratch = new List<Renderer>(64);

        void LateUpdate()
        {
            PlayerAvatar local = LocalPlayerContext.Avatar;
            Camera cam = Camera.main;
            int frame = Time.frameCount;
            int tagged = 0;

            if (local != null && cam != null)
            {
                Vector3 eye = cam.transform.position;
                float range2 = range * range;
                var items = RegistryOf<TargetableEntity>.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    TargetableEntity target = items[i];
                    if (target == null || target == local.targetable) continue;

                    bool want = target.IsAlive &&
                                TeamUtil.IsHostile(local.team, target.team) &&
                                TeamMarkers.IsMobileUnit(target) &&
                                (!target.IsCloaked || SensorNetwork.Detects(local.team, target)) &&
                                (target.transform.position - eye).sqrMagnitude <= range2;

                    if (!_entries.TryGetValue(target, out Entry entry))
                    {
                        if (!want) continue;
                        entry = new Entry();
                        _entries.Add(target, entry);
                    }
                    entry.seenFrame = frame;

                    if (want && Time.unscaledTime >= entry.nextRebind)
                        Rebind(target, entry);
                    SetTagged(entry, want);
                    if (entry.tagged) tagged += entry.renderers.Length;
                }
            }

            // Anything not visited this frame has despawned, died out of the registry, or
            // there is no local player to be hostile to: drop the bit and forget it.
            foreach (var kv in _entries)
            {
                if (kv.Value.seenFrame == frame) continue;
                SetTagged(kv.Value, false);
                _stale.Add(kv.Key);
            }
            for (int i = 0; i < _stale.Count; i++) _entries.Remove(_stale[i]);
            _stale.Clear();

            HostileHighlight.SetTaggedCount(tagged);
        }

        void OnDisable()
        {
            foreach (var kv in _entries) SetTagged(kv.Value, false);
            _entries.Clear();
            HostileHighlight.SetTaggedCount(0);
        }

        void Rebind(TargetableEntity target, Entry entry)
        {
            bool wasTagged = entry.tagged;
            SetTagged(entry, false);
            _scratch.Clear();
            Collect(target, _scratch);
            entry.renderers = _scratch.ToArray();
            _scratch.Clear();
            entry.nextRebind = Time.unscaledTime + Mathf.Max(0.25f, rebindInterval);
            if (wasTagged) SetTagged(entry, true);
        }

        void Collect(TargetableEntity target, List<Renderer> into)
        {
            if (target.kind == TargetKind.Infantry)
            {
                Transform body = FindDeep(target.transform, "ThirdPersonBody");
                if (body != null)
                {
                    foreach (var skin in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        into.Add(skin);
                    if (into.Count > 0) return;
                }
                // Capsule-fallback build or an unexpected rig: take whatever draws.
                foreach (var r in target.GetComponentsInChildren<Renderer>(true))
                    if (IsSilhouetteRenderer(r, 0f)) into.Add(r);
                return;
            }

            float minExtent = target.kind == TargetKind.Deployable ? droneMinExtent : vehicleMinExtent;
            foreach (var r in target.GetComponentsInChildren<Renderer>(true))
                if (IsSilhouetteRenderer(r, minExtent)) into.Add(r);
        }

        static bool IsSilhouetteRenderer(Renderer r, float minExtent)
        {
            if (r == null) return false;
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer ||
                r is BillboardRenderer) return false;
            if (minExtent <= 0f || r is SkinnedMeshRenderer) return true;
            Vector3 e = r.bounds.extents;
            return Mathf.Max(e.x, Mathf.Max(e.y, e.z)) >= minExtent;
        }

        static void SetTagged(Entry entry, bool on)
        {
            if (entry.tagged == on) return;
            Renderer[] set = entry.renderers;
            for (int i = 0; i < set.Length; i++)
            {
                Renderer r = set[i];
                if (r == null) continue;
                if (on) r.renderingLayerMask |= HostileHighlight.RenderingLayer;
                else r.renderingLayerMask &= ~HostileHighlight.RenderingLayer;
            }
            entry.tagged = on;
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform hit = FindDeep(root.GetChild(i), name);
                if (hit != null) return hit;
            }
            return null;
        }
    }
}
