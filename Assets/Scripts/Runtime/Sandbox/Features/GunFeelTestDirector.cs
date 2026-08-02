using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>
    /// Sandbox gun feel-test harness. Loads every FT_* prefab GunGauntletForge left in
    /// Resources/FeelTestGuns and lets the player wear them over the REAL weapon
    /// loadout: cycling injects the selected gun as VM_ft_&lt;slug&gt; /
    /// W3P_ft_&lt;slug&gt; nodes (the exact contract ViewmodelController +
    /// BESViewmodelWatcher already use), points every equipped WeaponDefinition's
    /// viewmodelId at it, and restores the authored ids on reset/teardown. Firing is
    /// whatever the current weapon really does — this swaps silhouettes, not ballistics
    /// — so muzzle flash lands on the FT gun's MuzzleVisual and WeaponController.Fired
    /// drives its Fire animation state when the import shipped one.
    ///
    /// Keys: ] next gun, [ previous, \ back to stock, P step animation states,
    /// - / = pull/push the 1P mount (persisted; the feel pass wants guns further
    /// forward than the stock mounts so the silhouette reads).
    ///
    /// Deliberately a DontDestroyOnLoad watcher, not a scene object: the sandbox scene
    /// is contested by three lanes, and the character prefabs are periodically
    /// re-forged, so nodes are re-ensured by sweep exactly like BESViewmodelWatcher.
    /// </summary>
    public class GunFeelTestDirector : MonoBehaviour
    {
        const string ResourceDir = "FeelTestGuns";
        const string IdPrefix = "ft_";
        const string ForwardPref = "FT_ForwardOffset";

        // Calibrated in-game against the stock chaingun (2026-08-02 feel pass): the
        // ViewmodelSocket rides the right HAND, whose grip axis pitches ~35° up, and
        // stock meshes bake the compensation in. Imported guns are +Z-muzzle, so the
        // mount supplies most of the counter-pitch (20° keeps a little cant so the
        // silhouette reads instead of foreshortening into the crosshair), plus lift
        // and a deliberate forward push — the user wants these further out than the
        // stock mounts so the whole profile is visible.
        const float DefaultForward = 0.38f;
        const float MountPitch = 20f;
        static readonly Vector3 MountLateral = new Vector3(-0.04f, 0.10f, 0f);

        static GunFeelTestDirector _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (Application.isBatchMode) return;   // headless soaks / CI never feel guns
            // Dev harness, not player UI (playtest F0002: the banner leaked into normal
            // play and the main menu, overlapping the speedometer). Only exists when
            // the dev-HUD gate is on: TARSIEGE_DEV_HUD=1 or -devhud.
            if (!DevHud.Enabled) return;
            if (_instance != null) return;
            if (Resources.LoadAll<GameObject>(ResourceDir).Length == 0) return; // forge not run

            var go = new GameObject("GunFeelTestDirector");
            go.hideFlags = HideFlags.HideInHierarchy;
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<GunFeelTestDirector>();
        }

        GameObject[] _guns;
        int _index = -1;
        int _animCursor;
        float _forward;
        float _nextSweep;

        readonly Dictionary<WeaponDefinition, string> _originalIds = new();
        readonly Dictionary<WeaponController, System.Action<WeaponDefinition>> _fireHooks = new();

        void Awake()
        {
            _guns = Resources.LoadAll<GameObject>(ResourceDir)
                .OrderBy(g => g.name, System.StringComparer.OrdinalIgnoreCase)
                .ToArray();
            _forward = PlayerPrefs.GetFloat(ForwardPref, DefaultForward);
        }

        FeelTestGunInfo Info(GameObject prefab) => prefab.GetComponent<FeelTestGunInfo>();
        GameObject CurrentPrefab => _index >= 0 && _index < _guns.Length ? _guns[_index] : null;

        void Update()
        {
            if (_guns.Length == 0) return;

            // Input System package only in this project — legacy UnityEngine.Input
            // THROWS here, which silently killed this entire Update (keys and the
            // self-heal sweep) until the exception spam was spotted in play mode.
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null)
            {
                if (kb.rightBracketKey.wasPressedThisFrame) Select(_index + 1);
                if (kb.leftBracketKey.wasPressedThisFrame)
                    Select(_index < 0 ? _guns.Length - 1 : _index - 1);
                if (kb.backslashKey.wasPressedThisFrame) Restore();
                if (kb.pKey.wasPressedThisFrame) StepAnimation();
                if (kb.minusKey.wasPressedThisFrame) NudgeForward(-0.02f);
                if (kb.equalsKey.wasPressedThisFrame) NudgeForward(+0.02f);
            }

            if (_index >= 0 && Time.unscaledTime >= _nextSweep)
            {
                _nextSweep = Time.unscaledTime + 0.5f;
                Apply(force: false);
            }
        }

        void Select(int index)
        {
            _index = ((index % _guns.Length) + _guns.Length) % _guns.Length;
            _animCursor = 0;
            // Force: defs are shared assets, so by the time the second controller is
            // swept the ids already match and per-vmc "changed" would miss it.
            Apply(force: true);
        }

        void NudgeForward(float delta)
        {
            _forward = Mathf.Clamp(_forward + delta, 0f, 0.5f);
            PlayerPrefs.SetFloat(ForwardPref, _forward);
            foreach (ViewmodelController vmc in AllViewmodels())
            {
                Transform node = vmc.viewmodelSocket != null && CurrentPrefab != null
                    ? vmc.viewmodelSocket.Find("VM_" + IdPrefix + Info(CurrentPrefab).slug)
                    : null;
                if (node != null)
                    node.localPosition = MountLateral + new Vector3(0f, 0f, _forward);
            }
        }

        static ViewmodelController[] AllViewmodels() =>
            FindObjectsByType<ViewmodelController>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

        /// <summary>
        /// Idempotent sweep: make sure the selected gun exists in every socket, every
        /// equipped def points at it, fire hooks are attached, and the controllers have
        /// re-resolved. Runs on selection and on a 0.5 s heartbeat so respawns, armor
        /// tier swaps and forge-rebuilt rigs self-heal, BES-watcher style.
        /// </summary>
        void Apply(bool force)
        {
            GameObject prefab = CurrentPrefab;
            if (prefab == null) return;
            FeelTestGunInfo info = Info(prefab);
            string id = IdPrefix + info.slug;

            foreach (ViewmodelController vmc in AllViewmodels())
            {
                vmc.Resolve();
                bool changed = false;
                changed |= EnsureNode(vmc.viewmodelSocket, "VM_" + id, prefab, firstPerson: true);
                // 3P copies only where a 1P rig exists (the local player). The sandbox
                // fields 32 bot avatars; multiplying a 100k-tri feel-test mesh across
                // every bot's hand socket is a frame-rate cliff, not a feel signal.
                if (vmc.viewmodelSocket != null)
                    changed |= EnsureNode(vmc.weaponSocket3P, "W3P_" + id, prefab, firstPerson: false);

                var wc = vmc.GetComponent<WeaponController>();
                if (wc != null)
                {
                    foreach (WeaponDefinition def in wc.Slots)
                    {
                        if (def == null) continue;
                        if (!_originalIds.ContainsKey(def)) _originalIds[def] = def.viewmodelId;
                        if (def.viewmodelId != id) { def.viewmodelId = id; changed = true; }
                    }
                    HookFire(wc, vmc);
                }

                if (changed || force)
                {
                    vmc.RefreshViewmodel();
                    var cam = vmc.GetComponent<CameraModeController>();
                    if (cam != null) cam.RefreshRenderers();
                }
            }
        }

        bool EnsureNode(Transform socket, string nodeName, GameObject prefab, bool firstPerson)
        {
            if (socket == null || socket.Find(nodeName) != null) return false;

            GameObject vm = Instantiate(prefab);
            vm.name = nodeName;
            vm.SetActive(false);
            vm.transform.SetParent(socket, false);
            if (firstPerson)
            {
                vm.transform.localPosition = MountLateral + new Vector3(0f, 0f, _forward);
                vm.transform.localRotation = Quaternion.Euler(MountPitch, 0f, 0f);
            }
            else
            {
                vm.transform.localPosition = Vector3.zero;
            }

            if (firstPerson)
                foreach (Renderer r in vm.GetComponentsInChildren<Renderer>(true))
                    r.shadowCastingMode = ShadowCastingMode.Off;
            return true;
        }

        void HookFire(WeaponController wc, ViewmodelController vmc)
        {
            if (_fireHooks.ContainsKey(wc)) return;
            System.Action<WeaponDefinition> hook = _ => OnFired(vmc);
            wc.Fired += hook;
            _fireHooks[wc] = hook;
        }

        void OnFired(ViewmodelController vmc)
        {
            GameObject prefab = CurrentPrefab;
            if (prefab == null || vmc == null) return;
            FeelTestGunInfo info = Info(prefab);
            if (!info.HasFire) return;
            string id = IdPrefix + info.slug;
            Trigger(vmc.viewmodelSocket, "VM_" + id);
            Trigger(vmc.weaponSocket3P, "W3P_" + id);
        }

        static void Trigger(Transform socket, string nodeName)
        {
            if (socket == null) return;
            Transform node = socket.Find(nodeName);
            if (node == null || !node.gameObject.activeInHierarchy) return;
            var animator = node.GetComponentInChildren<Animator>();
            if (animator != null && animator.isActiveAndEnabled)
                animator.SetTrigger(FeelTestGunInfo.FireTrigger);
        }

        void StepAnimation()
        {
            GameObject prefab = CurrentPrefab;
            if (prefab == null) return;
            FeelTestGunInfo info = Info(prefab);
            if (info.animStates == null || info.animStates.Length == 0) return;

            _animCursor = (_animCursor + 1) % info.animStates.Length;
            string state = info.animStates[_animCursor];
            string id = IdPrefix + info.slug;
            foreach (ViewmodelController vmc in AllViewmodels())
            {
                Transform node = vmc.viewmodelSocket != null
                    ? vmc.viewmodelSocket.Find("VM_" + id) : null;
                if (node == null || !node.gameObject.activeInHierarchy) continue;
                var animator = node.GetComponentInChildren<Animator>();
                if (animator != null && animator.isActiveAndEnabled)
                    animator.Play(state, 0, 0f);
            }
        }

        /// <summary>Put every def's authored viewmodel back and re-show stock models.</summary>
        void Restore()
        {
            _index = -1;
            foreach (var kv in _originalIds)
                if (kv.Key != null) kv.Key.viewmodelId = kv.Value;
            _originalIds.Clear();

            foreach (ViewmodelController vmc in AllViewmodels())
            {
                vmc.RefreshViewmodel();
                var cam = vmc.GetComponent<CameraModeController>();
                if (cam != null) cam.RefreshRenderers();
            }
        }

        void OnDestroy()
        {
            // Defs are shared ScriptableObject assets; leaving overrides on them would
            // leak "ft_*" ids into the next play session (and, in-editor, onto disk if
            // anything marks them dirty). Always hand the originals back.
            foreach (var kv in _originalIds)
                if (kv.Key != null) kv.Key.viewmodelId = kv.Value;
            _originalIds.Clear();

            foreach (var kv in _fireHooks)
                if (kv.Key != null) kv.Key.Fired -= kv.Value;
            _fireHooks.Clear();
        }

        void OnGUI()
        {
            if (_guns.Length == 0) return;

            string line;
            if (_index < 0)
            {
                line = "GUN FEEL TEST  —  ] to start cycling " + _guns.Length + " guns";
            }
            else
            {
                FeelTestGunInfo info = Info(_guns[_index]);
                int anims = info.animStates != null ? info.animStates.Length : 0;
                line = $"GUN FEEL TEST  {_index + 1}/{_guns.Length}  —  {info.displayName}" +
                       $"   ·   anims: {anims}{(info.HasFire ? " (fire wired)" : "")}" +
                       $"   ·   fwd {_forward:0.00}m" +
                       "   ·   [ ] cycle · \\ stock · P anim · -/= fwd";
            }

            var style = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
            };
            style.normal.textColor = new Color(1f, 0.92f, 0.6f, 0.95f);

            var rect = new Rect(0f, Screen.height - 52f, Screen.width, 22f);
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(Screen.width * 0.5f - 460f, rect.y - 3f, 920f, 26f),
                            Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(rect, line, style);
        }
    }
}
