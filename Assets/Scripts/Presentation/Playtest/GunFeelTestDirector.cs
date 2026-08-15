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
    /// Keys: ] next gun, [ previous, \ back to stock, P step animation states.
    /// The 1P mount is dialled in live and persisted — arrows move, SHIFT+arrows rotate,
    /// -/= push and pull along the barrel, ,/. roll, ;/' resize, 0 resets. Every adjust
    /// key repeats when held, because finding where a gun sits right is a sweep, not a
    /// guess, and tapping 2° at a time across 30 guns is the reason this pass stalls. The
    /// settled numbers are logged as a ready-to-paste Default* block.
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
        const string RightPref = "FT_MountRight";
        const string UpPref = "FT_MountUp";
        const string PitchPref = "FT_MountPitch";
        const string YawPref = "FT_MountYaw";
        const string RollPref = "FT_MountRoll";
        const string ScalePref = "FT_MountScale";
        const string VersionPref = "FT_MountVersion";
        /// <summary>Bump when the Default* block below changes; stale prefs reset once.</summary>
        const int MountVersion = 2;

        const float MoveStep = 0.02f;      // metres per press
        const float AngleStep = 2f;        // degrees per press
        const float ScaleStep = 0.05f;     // multiplier per press
        // Held-key repeat. The delay is long enough that a tap is still one step.
        const float RepeatDelay = 0.35f;
        const float RepeatRate = 0.04f;

        // Ascend-shaped default: the reference screenshot puts the weapon in the LOWER
        // RIGHT, big enough that the receiver owns the corner and the barrel runs up
        // toward the crosshair. The previous defaults came from a different question —
        // "can I see the whole silhouette" — and parked guns small and centred, which
        // reads as a held prop rather than a shouldered weapon.
        //
        // The socket rides the right HAND, whose grip axis pitches ~35° up and which the
        // stock meshes bake compensation into; imported guns are +Z-muzzle, so the mount
        // still supplies counter-pitch, just far less of it now that the gun sits low and
        // right instead of centred. These are a starting point to tune from, not a
        // calibration — every key below moves them live.
        const float DefaultForward = 0.30f;
        const float DefaultRight = 0.16f;
        const float DefaultUp = -0.11f;
        const float DefaultPitch = 6f;
        const float DefaultYaw = -5f;    // barrel angles in toward the crosshair
        const float DefaultRoll = 0f;
        const float DefaultScale = 1.35f;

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
            if (_instance != null) return;

            // Say WHY when the harness is absent. Both skips below used to be silent
            // returns, and the result was a build where 30 forged guns simply were not
            // there, with nothing in the log to explain it — indistinguishable from the
            // feature having been deleted. One line beats an afternoon of archaeology.
            // Log, never UI: F0002 is about the banner leaking, not about Player.log.
            int available = Resources.LoadAll<GameObject>(ResourceDir).Length;
            if (!DevHud.Enabled)
            {
                if (available > 0)
                    Debug.Log($"[FeelTest] {available} guns forged but the dev HUD is OFF, so the " +
                              "harness is not running. Relaunch with -devhud (Tools/play.sh does " +
                              "this) or set TARSIEGE_DEV_HUD=1.");
                return;
            }
            if (available == 0)
            {
                Debug.LogWarning("[FeelTest] dev HUD is on but Resources/" + ResourceDir +
                                 " is empty — run Tools/forge.sh TriageWeapons ForgeGunGauntlet " +
                                 "(the prefabs are gitignored and do not survive a clean).");
                return;
            }

            var go = new GameObject("GunFeelTestDirector");
            go.hideFlags = HideFlags.HideInHierarchy;
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<GunFeelTestDirector>();
        }

        GameObject[] _guns;
        int _index = -1;
        int _animCursor;
        Vector3 _mountPos;        // x right, y up, z forward — metres, live-editable
        Vector3 _mountEuler;      // x pitch, y yaw, z roll — degrees, live-editable
        float _mountScale;        // multiplier on the forged size
        bool _mountDirty;         // an adjust burst is in progress; log when it settles
        float _nextSweep;

        readonly Dictionary<UnityEngine.InputSystem.Controls.KeyControl, float> _nextRepeat = new();

        readonly Dictionary<WeaponDefinition, string> _originalIds = new();
        readonly Dictionary<WeaponController, System.Action<WeaponDefinition>> _fireHooks = new();

        void Awake()
        {
            _guns = Resources.LoadAll<GameObject>(ResourceDir)
                .OrderBy(g => g.name, System.StringComparer.OrdinalIgnoreCase)
                .ToArray();
            LoadMount();
        }

        void LoadMount()
        {
            // Saved prefs outrank defaults — which means a NEW default set would never be
            // seen by anyone who has already tuned, and "I changed the defaults" would look
            // like "nothing happened". Bump MountVersion whenever the defaults move and the
            // stale tuning is dropped exactly once.
            if (PlayerPrefs.GetInt(VersionPref, 0) != MountVersion)
            {
                PlayerPrefs.SetInt(VersionPref, MountVersion);
                ResetMount();
                return;
            }

            _mountPos = new Vector3(
                PlayerPrefs.GetFloat(RightPref, DefaultRight),
                PlayerPrefs.GetFloat(UpPref, DefaultUp),
                PlayerPrefs.GetFloat(ForwardPref, DefaultForward));
            _mountEuler = new Vector3(
                PlayerPrefs.GetFloat(PitchPref, DefaultPitch),
                PlayerPrefs.GetFloat(YawPref, DefaultYaw),
                PlayerPrefs.GetFloat(RollPref, DefaultRoll));
            _mountScale = PlayerPrefs.GetFloat(ScalePref, DefaultScale);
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

                // Arrows move the gun, Shift+arrows turn it. Arrows are free here (nothing
                // in Runtime binds them) and WASD stays under the left hand, so the gun can
                // be dialled in while actually moving — a viewmodel that reads right standing
                // still and wrong at 200 km/h is the failure this harness exists to catch.
                bool rotate = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                bool held = false;
                held |= Repeat(kb.minusKey, () => Move(new Vector3(0f, 0f, -MoveStep)));
                held |= Repeat(kb.equalsKey, () => Move(new Vector3(0f, 0f, +MoveStep)));
                held |= Repeat(kb.leftArrowKey, () => { if (rotate) Turn(new Vector3(0f, -AngleStep, 0f)); else Move(new Vector3(-MoveStep, 0f, 0f)); });
                held |= Repeat(kb.rightArrowKey, () => { if (rotate) Turn(new Vector3(0f, +AngleStep, 0f)); else Move(new Vector3(+MoveStep, 0f, 0f)); });
                held |= Repeat(kb.upArrowKey, () => { if (rotate) Turn(new Vector3(-AngleStep, 0f, 0f)); else Move(new Vector3(0f, +MoveStep, 0f)); });
                held |= Repeat(kb.downArrowKey, () => { if (rotate) Turn(new Vector3(+AngleStep, 0f, 0f)); else Move(new Vector3(0f, -MoveStep, 0f)); });
                held |= Repeat(kb.commaKey, () => Turn(new Vector3(0f, 0f, -AngleStep)));
                held |= Repeat(kb.periodKey, () => Turn(new Vector3(0f, 0f, +AngleStep)));
                held |= Repeat(kb.semicolonKey, () => Rescale(-ScaleStep));
                held |= Repeat(kb.quoteKey, () => Rescale(+ScaleStep));
                if (kb.digit0Key.wasPressedThisFrame) ResetMount();

                // One log line per burst, not per step: the point is a number to paste
                // into GunGauntletForge, and 40 of them while a key is held is noise.
                if (_mountDirty && !held) { _mountDirty = false; LogMount(); }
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

        /// <summary>
        /// Step a key's action on press, then again on a repeat cadence while it is held.
        /// Returns true while the key is down, so the caller knows a burst is in progress.
        /// </summary>
        bool Repeat(UnityEngine.InputSystem.Controls.KeyControl key, System.Action step)
        {
            if (key == null) return false;
            if (key.wasPressedThisFrame)
            {
                step();
                _nextRepeat[key] = Time.unscaledTime + RepeatDelay;
                return true;
            }
            if (!key.isPressed) { _nextRepeat.Remove(key); return false; }
            if (_nextRepeat.TryGetValue(key, out float due) && Time.unscaledTime >= due)
            {
                step();
                _nextRepeat[key] = Time.unscaledTime + RepeatRate;
            }
            return true;
        }

        void Move(Vector3 delta)
        {
            _mountPos += delta;
            // Generous but bounded: past this the gun is behind the camera or across the
            // screen, which is lost-the-gun territory rather than a tuning choice.
            _mountPos = new Vector3(
                Mathf.Clamp(_mountPos.x, -0.6f, 0.6f),
                Mathf.Clamp(_mountPos.y, -0.6f, 0.6f),
                Mathf.Clamp(_mountPos.z, -0.3f, 1.0f));
            Commit();
        }

        void Turn(Vector3 eulerDelta)
        {
            _mountEuler += eulerDelta;
            // Wrapped, not clamped: rotation is cyclic, and a gun that needs 170° of yaw
            // to sit right is a model authored backwards, not a user error to block.
            _mountEuler = new Vector3(Wrap(_mountEuler.x), Wrap(_mountEuler.y), Wrap(_mountEuler.z));
            Commit();
        }

        void Rescale(float delta)
        {
            _mountScale = Mathf.Clamp(_mountScale + delta, 0.25f, 4f);
            Commit();
        }

        void Commit()
        {
            SaveMount();
            PushMount();
            _mountDirty = true;
        }

        void ResetMount()
        {
            _mountPos = new Vector3(DefaultRight, DefaultUp, DefaultForward);
            _mountEuler = new Vector3(DefaultPitch, DefaultYaw, DefaultRoll);
            _mountScale = DefaultScale;
            SaveMount();
            PushMount();
            LogMount();
        }

        static float Wrap(float degrees)
        {
            degrees %= 360f;
            if (degrees > 180f) degrees -= 360f;
            if (degrees < -180f) degrees += 360f;
            return degrees;
        }

        void SaveMount()
        {
            PlayerPrefs.SetFloat(RightPref, _mountPos.x);
            PlayerPrefs.SetFloat(UpPref, _mountPos.y);
            PlayerPrefs.SetFloat(ForwardPref, _mountPos.z);
            PlayerPrefs.SetFloat(PitchPref, _mountEuler.x);
            PlayerPrefs.SetFloat(YawPref, _mountEuler.y);
            PlayerPrefs.SetFloat(RollPref, _mountEuler.z);
            PlayerPrefs.SetFloat(ScalePref, _mountScale);
        }

        /// <summary>Apply the current mount to every live 1P node of the selected gun.</summary>
        void PushMount()
        {
            GameObject prefab = CurrentPrefab;
            if (prefab == null) return;
            string nodeName = "VM_" + IdPrefix + Info(prefab).slug;
            foreach (ViewmodelController vmc in AllViewmodels())
            {
                Transform node = vmc.viewmodelSocket != null
                    ? vmc.viewmodelSocket.Find(nodeName) : null;
                if (node != null) MountOnto(node);
            }
        }

        void MountOnto(Transform node)
        {
            node.localPosition = _mountPos;
            node.localRotation = Quaternion.Euler(_mountEuler);
            // Scale multiplies the size GunGauntletForge already normalised each gun to,
            // so the per-gun Length proportions the table encodes survive the fine-tune.
            node.localScale = Vector3.one * _mountScale;
        }

        /// <summary>The settled mount, shaped to paste straight back into the source.</summary>
        void LogMount()
        {
            GameObject prefab = CurrentPrefab;
            string who = prefab != null ? Info(prefab).slug : "(no gun selected)";
            Debug.Log($"[FeelTest] mount {who}: " +
                      $"right {_mountPos.x:0.000}  up {_mountPos.y:0.000}  fwd {_mountPos.z:0.000}  ·  " +
                      $"pitch {_mountEuler.x:0.#}°  yaw {_mountEuler.y:0.#}°  roll {_mountEuler.z:0.#}°  ·  " +
                      $"scale {_mountScale:0.00}\n" +
                      $"    DefaultRight = {_mountPos.x:0.###}f; DefaultUp = {_mountPos.y:0.###}f; " +
                      $"DefaultForward = {_mountPos.z:0.###}f;\n" +
                      $"    DefaultPitch = {_mountEuler.x:0.#}f; DefaultYaw = {_mountEuler.y:0.#}f; " +
                      $"DefaultRoll = {_mountEuler.z:0.#}f; DefaultScale = {_mountScale:0.##}f;");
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
            if (firstPerson) MountOnto(vm.transform);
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
                       $"   ·   R {_mountPos.x:0.00} U {_mountPos.y:0.00} F {_mountPos.z:0.00}" +
                       $"   ·   P {_mountEuler.x:0.#}° Y {_mountEuler.y:0.#}° R {_mountEuler.z:0.#}°" +
                       $"   ·   ×{_mountScale:0.00}";
            }

            // The legend is its own line now. Six adjust axes do not fit beside the
            // readout, and a control nobody can find is a control that does not exist.
            const string keys = "[ ] cycle  ·  \\ stock  ·  P anim  ·  ←→↑↓ move  ·  " +
                                "SHIFT+←→↑↓ rotate  ·  -/= fwd/back  ·  ,/. roll  ·  " +
                                "; ' size  ·  0 reset   (hold to sweep)";

            var style = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
            };
            style.normal.textColor = new Color(1f, 0.92f, 0.6f, 0.95f);

            var keyStyle = new GUIStyle(style) { fontSize = 11, fontStyle = FontStyle.Normal };
            keyStyle.normal.textColor = new Color(1f, 0.92f, 0.6f, 0.7f);

            var rect = new Rect(0f, Screen.height - 52f, Screen.width, 22f);
            var keyRect = new Rect(0f, Screen.height - 32f, Screen.width, 18f);
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(Screen.width * 0.5f - 460f, rect.y - 3f, 920f, 45f),
                            Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(rect, line, style);
            GUI.Label(keyRect, keys, keyStyle);
        }
    }
}
