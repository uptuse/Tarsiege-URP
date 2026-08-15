using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Swaps the visible weapon models on weapon change. All variants are
    /// pre-instantiated by CharacterForge (no runtime instantiation):
    ///  - 1P: children "VM_&lt;viewmodelId&gt;" under CameraRig/FirstPersonRig/ViewmodelSocket.
    ///  - 3P: children "W3P_&lt;viewmodelId&gt;" under the body's WeaponSocket_R.
    /// The active viewmodel's "MuzzleVisual" child is exposed for muzzle-flash FX
    /// placement only — the ballistic muzzle on CameraRig is untouched.
    /// viewmodelId comes from WeaponDefinition.viewmodelId, falling back to a
    /// built-in weaponId mapping. Missing sockets (character fetch failed) no-op.
    /// </summary>
    public class ViewmodelController : MonoBehaviour
    {
        [Tooltip("1P viewmodel socket. Auto-resolved from a 'ViewmodelSocket' child.")]
        public Transform viewmodelSocket;
        [Tooltip("Complete 1P arms-and-weapon rig. Weapon framing moves this root as one unit.")]
        public Transform firstPersonRig;
        [Tooltip("3P weapon socket. Auto-resolved from a 'WeaponSocket_R' child.")]
        public Transform weaponSocket3P;

        /// <summary>Barrel tip of the ACTIVE 1P viewmodel — muzzle-flash FX anchor.</summary>
        public Transform MuzzleVisual { get; private set; }

        /// <summary>Active resolved viewmodel id ("" = none).</summary>
        public string CurrentViewmodelId { get; private set; } = "";

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        const string TeamWeaponMaterial = "M_WF_TeamPaint";

        // Fallback mapping used when WeaponDefinition.viewmodelId is empty.
        static readonly Dictionary<string, string> DefaultViewmodels =
            new Dictionary<string, string>
            {
                { "Chaingun", "gun_chaingun" },
                { "Blaster", "gun_blaster" },
                { "LaserRifle", "gun_laser" },
                { "Spinfusor", "gun_spinfusor" },
                // The spinfusor model is now unmistakably a disc launcher (visible
                // disc in an open cradle), so the GL no longer borrows it.
                { "GrenadeLauncher", "gun_grenade" },
                { "Plasma", "gun_plasma" },
                { "Mortar", "gun_mortar" },
                { "MissileLauncher", "weapon_generic" },
                { "Shocklance", "weapon_generic" },
                { "Elf", "weapon_generic" },
                { "RepairTool", "weapon_generic" },
                { "TargetingLaser", "weapon_generic" }
                // HandGrenade / Mine / VehicleBlaster / HavocBomb: no viewmodel.
            };

        WeaponController _weapons;
        WeaponPresentation _activeFirstPerson;
        WeaponPresentation _activeThirdPerson;
        bool _subscribed;
        Team _lastWeaponPaintTeam = (Team)(-1);

        void Awake() => _weapons = GetComponent<WeaponController>();

        void OnEnable() => Subscribe();

        void Start()
        {
            Resolve();
            Subscribe();
            if (_weapons != null) OnWeaponChanged(_weapons.Current);
        }

        void OnDisable()
        {
            if (_weapons != null && _subscribed)
            {
                _weapons.WeaponChanged -= OnWeaponChanged;
                _weapons.Fired -= OnFired;
                _subscribed = false;
            }
        }

        void LateUpdate()
        {
            BindLeftHandTarget(viewmodelSocket, _activeFirstPerson);
            BindLeftHandTarget(weaponSocket3P, _activeThirdPerson);
            RefreshTeamWeaponPaint(false);
        }

        void Subscribe()
        {
            if (_weapons != null && !_subscribed)
            {
                _weapons.WeaponChanged += OnWeaponChanged;
                _weapons.Fired += OnFired;
                _subscribed = true;
            }
        }

        /// <summary>Find sockets by the names CharacterForge uses. Re-callable.</summary>
        public void Resolve()
        {
            if (firstPersonRig == null)
                firstPersonRig = FindDeep(transform, "FirstPersonRig");
            if (viewmodelSocket == null)
                viewmodelSocket = FindActiveDeep(firstPersonRig != null ? firstPersonRig : transform,
                    "ViewmodelSocket");
            if (weaponSocket3P == null)
                weaponSocket3P = FindDeep(transform, "WeaponSocket_R");
        }

        /// <summary>
        /// Re-point the 3P socket at a newly activated armor-tier body. Each TIER_*
        /// body carries its own WeaponSocket_R, so a name search from the player root
        /// is ambiguous — ArmorVisualController hands us the winning root directly.
        ///
        /// Re-running OnWeaponChanged is not optional: CharacterForge builds every
        /// tier with W3P_tf_weapon_a active and the rest inactive, so without it,
        /// switching armor while carrying anything else shows the wrong 3P weapon.
        /// </summary>
        public void RebindThirdPerson(Transform activeBodyRoot)
        {
            if (activeBodyRoot == null) return;
            weaponSocket3P = FindDeep(activeBodyRoot, "WeaponSocket_R");
            if (_weapons != null) OnWeaponChanged(_weapons.Current);
        }

        /// <summary>Rebind both presentation rigs after an armor-tier switch.</summary>
        public void RebindArmorTier(Transform activeFirstPersonTier,
                                    Transform activeThirdPersonTier)
        {
            if (activeFirstPersonTier != null)
                viewmodelSocket = FindDeep(activeFirstPersonTier, "ViewmodelSocket");
            if (activeThirdPersonTier != null)
                weaponSocket3P = FindDeep(activeThirdPersonTier, "WeaponSocket_R");
            if (_weapons != null) OnWeaponChanged(_weapons.Current);
        }

        /// <summary>
        /// Re-resolve and re-show the current weapon's viewmodel. For runtime
        /// injectors (BES watcher, gun feel-test director) after they add socket
        /// nodes or repoint a def's viewmodelId — WeaponChanged only fires on slot
        /// changes, so without this a same-slot swap never becomes visible.
        /// </summary>
        public void RefreshViewmodel()
        {
            if (_weapons != null) OnWeaponChanged(_weapons.Current);
        }

        /// <summary>Effective viewmodel id for a weapon def ("" = none).</summary>
        public static string ResolveViewmodelId(WeaponDefinition def)
        {
            if (def == null) return "";
            if (!string.IsNullOrEmpty(def.viewmodelId)) return def.viewmodelId;
            return DefaultViewmodels.TryGetValue(def.weaponId, out string id) ? id : "";
        }

        void OnWeaponChanged(WeaponDefinition def)
        {
            string id = ResolveViewmodelId(def);
            CurrentViewmodelId = id;

            MuzzleVisual = null;
            _activeFirstPerson = null;
            _activeThirdPerson = null;
            Transform active1P = ShowOnly(viewmodelSocket, "VM_", id);
            if (active1P != null)
            {
                WeaponPresentation presentation =
                    active1P.GetComponent<WeaponPresentation>();
                if (presentation != null)
                {
                    presentation.ApplyFirstPersonRigPose(firstPersonRig);
                    MuzzleVisual = presentation.muzzleVisual;
                    _activeFirstPerson = presentation;
                    BindLeftHandTarget(viewmodelSocket, presentation);
                }
                else MuzzleVisual = FindDeep(active1P, "MuzzleVisual");
            }
            ShowOnly(weaponSocket3P, "W3P_", id);

            Transform active3P = weaponSocket3P != null
                ? weaponSocket3P.Find("W3P_" + id)
                : null;
            if (active3P != null)
            {
                WeaponPresentation presentation = active3P.GetComponent<WeaponPresentation>();
                if (presentation != null)
                {
                    _activeThirdPerson = presentation;
                    BindLeftHandTarget(weaponSocket3P, presentation);
                }
            }

            if (id == "weapon_generic" && def != null)
                TintGeneric(def);
            RefreshTeamWeaponPaint(true);
        }

        /// <summary>
        /// The Spinfusor is faction equipment, but its disc remains common ammunition.
        /// Only slots using M_WF_TeamPaint receive the armor palette through a
        /// per-material-index property block; graphite, steel, glow and the orange disc
        /// are deliberately untouched.
        /// </summary>
        void RefreshTeamWeaponPaint(bool force)
        {
            if (CurrentViewmodelId != "gun_spinfusor") return;
            PlayerAvatar avatar = GetComponent<PlayerAvatar>();
            Team team = avatar != null ? avatar.team : Team.Alpha;
            if (!force && team == _lastWeaponPaintTeam) return;
            _lastWeaponPaintTeam = team;

            var block = new MaterialPropertyBlock();
            block.SetColor(BaseColorId, TeamUtil.BodyPaintColor(team));
            ApplyTeamWeaponPaint(viewmodelSocket != null
                ? viewmodelSocket.Find("VM_gun_spinfusor") : null, block);
            ApplyTeamWeaponPaint(weaponSocket3P != null
                ? weaponSocket3P.Find("W3P_gun_spinfusor") : null, block);
        }

        static void ApplyTeamWeaponPaint(Transform weapon, MaterialPropertyBlock block)
        {
            if (weapon == null) return;
            foreach (Renderer renderer in weapon.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                    if (materials[i] != null && materials[i].name.StartsWith(TeamWeaponMaterial, System.StringComparison.Ordinal))
                        renderer.SetPropertyBlock(block, i);
            }
        }

        void OnFired(WeaponDefinition def)
        {
            string id = ResolveViewmodelId(def);
            NotifyFired(viewmodelSocket != null ? viewmodelSocket.Find("VM_" + id) : null);
            NotifyFired(weaponSocket3P != null ? weaponSocket3P.Find("W3P_" + id) : null);
        }

        static void NotifyFired(Transform weapon)
        {
            if (weapon == null) return;
            WeaponPresentation presentation = weapon.GetComponent<WeaponPresentation>();
            if (presentation != null)
            {
                presentation.NotifyFired();
                return;
            }
        }

        static void BindLeftHandTarget(Transform socket, WeaponPresentation presentation)
        {
            if (socket == null || presentation == null || presentation.gripL == null) return;
            presentation.ResolveReachableGrip(socket.GetComponentInParent<Animator>());
            Transform target = socket.Find("LeftHandIKTarget");
            if (target == null) return;
            target.SetPositionAndRotation(presentation.gripL.position,
                                          presentation.gripL.rotation);
        }

        /// <summary>Activate socket child named prefix+id, hide the rest.</summary>
        static Transform ShowOnly(Transform socket, string prefix, string id)
        {
            if (socket == null) return null;
            Transform active = null;
            string wanted = prefix + id;
            for (int i = 0; i < socket.childCount; i++)
            {
                Transform child = socket.GetChild(i);
                if (!child.name.StartsWith(prefix)) continue; // Foregrip etc.
                bool on = id.Length > 0 && child.name == wanted;
                if (child.gameObject.activeSelf != on) child.gameObject.SetActive(on);
                if (on) active = child;
            }
            return active;
        }

        /// <summary>Per-weapon deterministic tint on the shared generic viewmodel.</summary>
        void TintGeneric(WeaponDefinition def)
        {
            float hue = Mathf.Abs(def.weaponId.GetHashCode() % 1000) / 1000f;
            Color tint = Color.HSVToRGB(hue, 0.35f, 0.55f);
            var mpb = new MaterialPropertyBlock();
            mpb.SetColor(BaseColorId, tint);
            ApplyTint(viewmodelSocket, "VM_weapon_generic", mpb);
            ApplyTint(weaponSocket3P, "W3P_weapon_generic", mpb);
        }

        static void ApplyTint(Transform socket, string childName, MaterialPropertyBlock mpb)
        {
            if (socket == null) return;
            Transform child = socket.Find(childName);
            if (child == null) return;
            foreach (var r in child.GetComponentsInChildren<Renderer>(true))
                r.SetPropertyBlock(mpb);
        }

        static Transform FindDeep(Transform t, string childName)
        {
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                if (c.name == childName) return c;
                Transform found = FindDeep(c, childName);
                if (found != null) return found;
            }
            return null;
        }

        static Transform FindActiveDeep(Transform t, string childName)
        {
            if (t == null || !t.gameObject.activeInHierarchy) return null;
            if (t.name == childName) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform found = FindActiveDeep(t.GetChild(i), childName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
