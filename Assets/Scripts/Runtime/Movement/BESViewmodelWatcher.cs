using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>
    /// Runtime self-heal for the Blood Eagle Spinfusor viewmodels. The character
    /// prefabs are periodically delete-and-recreated by the build forges, which
    /// erases the editor-injected VM_/W3P_ weapon nodes. This watcher rebuilds
    /// them at runtime from the canonical Resources visual prefab, so the weapon
    /// always has the exact same LODs, anchors and materials as the editor-injected
    /// version. Idle when the nodes already exist.
    /// </summary>
    public class BESViewmodelWatcher : MonoBehaviour
    {
        const string CanonicalPrefab =
            "Weapons/Spinfusors/SpinfusorBloodEagleVisual";
        // The new asset shares the hand-authored grip origin used by the standard
        // weapon, so no camera-space corrective offset is required.
        static readonly Vector3 FirstPersonMount = Vector3.zero;

        static bool _warnedMissingAssets;
        float _nextCheck;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            var go = new GameObject("BES_ViewmodelWatcher");
            go.hideFlags = HideFlags.HideInHierarchy;
            DontDestroyOnLoad(go);
            go.AddComponent<BESViewmodelWatcher>();
        }

        void Update()
        {
            if (Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + 0.5f;

            var controllers = FindObjectsByType<ViewmodelController>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var vmc in controllers)
                Ensure(vmc);
        }

        static void Ensure(ViewmodelController vmc)
        {
            vmc.Resolve();
            bool changed = false;
            changed |= EnsureNode(vmc.viewmodelSocket, "VM_weapon_spinfusor_be", firstPerson: true);
            changed |= EnsureNode(vmc.weaponSocket3P, "W3P_weapon_spinfusor_be", firstPerson: false);
            if (!changed) return;

            // If the BE spinfusor is already the current weapon, re-select it so
            // ViewmodelController activates the freshly built node.
            var wc = vmc.GetComponent<WeaponController>();
            if (wc != null && wc.Current != null && wc.Current.weaponId == BEDiscCradle.WeaponId)
                wc.SelectSlot(wc.CurrentSlot);
        }

        static bool EnsureNode(Transform socket, string nodeName, bool firstPerson)
        {
            if (socket == null || socket.Find(nodeName) != null) return false;

            GameObject vm = BuildNode(nodeName, firstPerson);
            if (vm == null) return false;
            vm.transform.SetParent(socket, false);
            vm.transform.localPosition = firstPerson ? FirstPersonMount : Vector3.zero;
            return true;
        }

        static GameObject BuildNode(string nodeName, bool firstPerson)
        {
            var source = Resources.Load<GameObject>(CanonicalPrefab);
            if (source == null)
            {
                if (!_warnedMissingAssets)
                {
                    _warnedMissingAssets = true;
                    Debug.LogWarning("[BESViewmodelWatcher] Canonical visual missing at Resources/" +
                                     CanonicalPrefab + " — run Tarsiege/Forge Photoreal Spinfusors.");
                }
                return null;
            }

            var vm = Instantiate(source);
            vm.name = nodeName;
            vm.SetActive(false);

            if (firstPerson)
            {
                foreach (var r in vm.GetComponentsInChildren<Renderer>(true))
                    r.shadowCastingMode = ShadowCastingMode.Off;
            }
            return vm;
        }
    }
}
