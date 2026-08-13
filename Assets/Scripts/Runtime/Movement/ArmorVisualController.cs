using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Swaps the bone-attached armor kit (ARM_Light/ARM_Medium/ARM_Heavy holders
    /// under ArmorSocket_* transforms, forged by ArmorKitForge) when the motor's
    /// armor changes, moves the camera rig to the armor's eye height, and applies
    /// the L3 armor-tint unlock as a MaterialPropertyBlock over M_ArmorPlate
    /// renderers + the 1P arms. All lookups are null-tolerant: a capsule-fallback
    /// player (no character prefabs) simply no-ops.
    /// </summary>
    public class ArmorVisualController : MonoBehaviour
    {
        const string SocketPrefix = "ArmorSocket_";
        const string HolderPrefix = "ARM_";

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        // Index 0 = default (no tint). Order matters: SettingsScreen cycles by index.
        // Expressed as pure lookups rather than a static array so no mutable static
        // survives a play session (StaticResetTests audits the assembly for those).
        public const int TintCount = 5;

        public static string TintName(int index) => index switch
        {
            1 => "Crimson",
            2 => "Gold",
            3 => "Forest",
            4 => "Graphite",
            _ => "Default",
        };

        public static Color TintColor(int index) => index switch
        {
            1 => new Color(0.85f, 0.30f, 0.28f),
            2 => new Color(0.92f, 0.78f, 0.35f),
            3 => new Color(0.42f, 0.62f, 0.40f),
            4 => new Color(0.35f, 0.37f, 0.42f),
            _ => Color.white,
        };

        const string TierPrefix = "TIER_";
        // Temporary 1P policy: every armor class uses the approved Light skeleton.
        // Hand recipes are authored in one bone space until per-tier retargeting is
        // deliberately reintroduced. Third-person bodies still follow the loadout.
        const string SharedFirstPersonTier = TierPrefix + "Light";

        PlayerMotor _motor;
        PlayerAvatar _avatar;
        CameraModeController _camMode;
        PlayerAnimationDriver _animDriver;
        ViewmodelController _viewmodel;
        readonly List<Transform> _sockets = new List<Transform>();
        readonly List<Transform> _tiers = new List<Transform>();
        readonly List<Transform> _firstPersonTiers = new List<Transform>();
        Transform _activeTier;
        Transform _activeFirstPersonTier;
        Transform _firstPersonRig;
        bool _subscribed;
        bool _resolved;
        Team _appliedTeam;
        bool _hasAppliedTeam;

        [Header("Photoreal two-tone armor")]
        [SerializeField] ArtDirectionProfile _artDirection;
        [SerializeField] Texture2D _hunterArmorControl;
        [SerializeField] Texture2D _tacticalArmorControl;
        [SerializeField] Texture2D _exterminatorArmorControl;

        /// <summary>Editor-forge hook; runtime callers normally use the serialized data.</summary>
        public void ConfigureArmorPresentation(
            ArtDirectionProfile profile,
            Texture2D hunterControl,
            Texture2D tacticalControl,
            Texture2D exterminatorControl)
        {
            _artDirection = profile;
            _hunterArmorControl = hunterControl;
            _tacticalArmorControl = tacticalControl;
            _exterminatorArmorControl = exterminatorControl;
        }

        void Awake()
        {
            _motor = GetComponent<PlayerMotor>();
            _avatar = GetComponent<PlayerAvatar>();
            _camMode = GetComponent<CameraModeController>();
            _animDriver = GetComponent<PlayerAnimationDriver>();
            _viewmodel = GetComponent<ViewmodelController>();
            if (_artDirection == null)
                _artDirection = Resources.Load<ArtDirectionProfile>(
                    "Data/Presentation/ArtDirection");
        }

        void OnEnable() => Subscribe();

        void Start()
        {
            Subscribe();
            if (_motor != null && _motor.armor != null) OnArmorChanged(_motor.armor);
        }

        void LateUpdate()
        {
            // PlayerAvatar.team is intentionally a plain serialized field. Detect
            // live faction reassignment here so team switching remains immediate
            // without expanding the gameplay API.
            if (_avatar != null && (!_hasAppliedTeam || _avatar.team != _appliedTeam))
                ApplyTeamPaint();
        }

        void OnDisable()
        {
            if (_motor != null) _motor.ArmorChanged -= OnArmorChanged;
            _subscribed = false;
        }

        void Subscribe()
        {
            if (_subscribed || _motor == null) return;
            _motor.ArmorChanged += OnArmorChanged;
            _subscribed = true;
        }

        void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            Transform body = FindDeep(transform, "ThirdPersonBody");
            if (body != null)
            {
                foreach (var t in body.GetComponentsInChildren<Transform>(true))
                    if (t.name.StartsWith(SocketPrefix, System.StringComparison.Ordinal))
                        _sockets.Add(t);

                // Direct children only: one whole-body model per armor class.
                foreach (Transform t in body)
                    if (t.name.StartsWith(TierPrefix, System.StringComparison.Ordinal))
                        _tiers.Add(t);
            }
            _firstPersonRig = FindDeep(transform, "FirstPersonRig");
            if (_firstPersonRig != null)
                foreach (Transform t in _firstPersonRig)
                    if (t.name.StartsWith(TierPrefix, System.StringComparison.Ordinal))
                        _firstPersonTiers.Add(t);
        }

        /// <summary>
        /// Activate the tier body matching this armor and re-point everything that
        /// caches a reference into it. Idempotent — Start() and the first station
        /// refit both land on Medium, and a no-op swap must not thrash the animator.
        /// </summary>
        void SwapTierModel(ArmorDefinition def)
        {
            if (_tiers.Count == 0) return;   // capsule fallback build: nothing to swap

            string want = TierPrefix +
                (def != null && !string.IsNullOrEmpty(def.name) ? def.name : "Medium");
            Transform target = null, fallback = null;
            foreach (Transform t in _tiers)
            {
                if (t.name == want) target = t;
                if (t.name == TierPrefix + "Medium") fallback = t;
            }
            if (target == null) target = fallback ?? _tiers[0];
            Transform firstPersonTarget = FindTier(
                _firstPersonTiers, SharedFirstPersonTier);
            if (firstPersonTarget == null)
                firstPersonTarget = FindTier(_firstPersonTiers, want);
            if (firstPersonTarget == null)
                firstPersonTarget = FindTier(_firstPersonTiers, TierPrefix + "Medium");
            if (target == _activeTier && firstPersonTarget == _activeFirstPersonTier) return;

            _activeTier = target;
            _activeFirstPersonTier = firstPersonTarget;
            foreach (Transform t in _tiers) t.gameObject.SetActive(t == target);
            foreach (Transform t in _firstPersonTiers)
                t.gameObject.SetActive(t == firstPersonTarget);

            // Order matters: the animator must rebind before the viewmodel asks the
            // new body for its socket, and the renderer sweep comes last so it sees
            // the settled hierarchy.
            if (_animDriver != null) _animDriver.ResolveAnimators();
            if (_viewmodel != null)
                _viewmodel.RebindArmorTier(firstPersonTarget, target);
            if (_camMode != null) _camMode.RefreshRenderers();
        }

        static Transform FindTier(List<Transform> tiers, string name)
        {
            foreach (Transform tier in tiers)
                if (tier.name == name) return tier;
            return null;
        }

        /// <summary>
        /// Camera height is authored per armor (Light 1.7 / Medium 1.8 / Heavy 1.95).
        /// The 1P arms hang off cameraRig, so they ride along. The capsule needs no
        /// work here: PlayerMotor.ApplyArmor sets radius/height/center/step BEFORE
        /// raising ArmorChanged, so it is already correct by the time we run.
        /// </summary>
        void ApplyEyeHeight(ArmorDefinition def)
        {
            if (def == null || _avatar == null || _avatar.cameraRig == null) return;
            _avatar.cameraRig.localPosition = new Vector3(0f, def.eyeHeight, 0f);
            if (_camMode != null) _camMode.chaseHeight = def.eyeHeight;
        }

        static readonly int PaintColorId = Shader.PropertyToID("_PaintColor");
        static readonly int SecondaryPaintColorId =
            Shader.PropertyToID("_SecondaryPaintColor");
        // Two names, deliberately. SG_TarsiegeRobotArmor exposes "_EmissiveColor"; URP/Lit
        // exposes "_EmissionColor". A single id was used for both, spelled the Lit way, so
        // every write to a robot-armor body silently hit a property that does not exist and
        // the team emissive trim has never once rendered — both teams kept the baked orange
        // at alpha 0. Renaming the shared const would have fixed the robot path and broken
        // the Lit path in the same edit.
        static readonly int RobotEmissiveColorId = Shader.PropertyToID("_EmissiveColor");
        static readonly int LitEmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int MarkingColorId = Shader.PropertyToID("_MarkingColor");
        static readonly int ArmorControlId = Shader.PropertyToID("_ArmorControl");
        static readonly int WearAmountId = Shader.PropertyToID("_WearAmount");
        static readonly int DirtAmountId = Shader.PropertyToID("_DirtAmount");
        static readonly int PaintRoughnessId = Shader.PropertyToID("_PaintRoughness");

        /// <summary>
        /// Paints every tier body in this player's faction colours. Applied to ALL
        /// tiers, not just the active one, so a tier that gets switched on later is
        /// already the right colour — and via MaterialPropertyBlock, so all three
        /// share one material asset and add no draw calls.
        ///
        /// Public so a future team-change (team swap, spectator, a Beta-side player)
        /// can re-run it without touching any asset.
        /// </summary>
        public void ApplyTeamPaint()
        {
            Resolve();
            if (_tiers.Count == 0 || _avatar == null) return;

            Team team = _avatar.team;
            _appliedTeam = team;
            _hasAppliedTeam = true;
            Color primary = _artDirection != null
                ? _artDirection.ArmorPrimary(team)
                : TeamUtil.BodyPaintColor(team);
            Color secondary = _artDirection != null
                ? _artDirection.ArmorSecondary(team)
                : TeamUtil.BodySecondaryPaintColor(team);
            Color emissive = _artDirection != null
                ? _artDirection.ArmorEmissive(team)
                : TeamUtil.BodyEmissiveColor(team);
            Color marking = _artDirection != null
                ? _artDirection.ArmorMarking(team)
                : secondary;
            float wear = _artDirection != null
                ? _artDirection.fieldMaintainedWear : 0.32f;
            float dirt = _artDirection != null
                ? _artDirection.fieldMaintainedDirt : 0.26f;
            float paintRoughness = _artDirection != null
                ? _artDirection.armorPaintRoughness : 0.58f;

            // _PaintColor is the robot shadergraph's masked paint channel; _BaseColor
            // covers the Sci-Fi Trooper tier, which is plain HDRP/Lit and has no paint
            // mask. The two blocks must stay SEPARATE: the robot graph also feeds
            // _BaseColor into its albedo, so pushing the (dark) team colour there
            // multiplied the whole suit toward black — the body read as a silhouette
            // with glowing trim. Robots get paint-channel only; the Trooper tints its
            // whole albedo because that is all it has.
            foreach (Transform tier in _tiers)
                foreach (var r in tier.GetComponentsInChildren<Renderer>(true))
                {
                    // Weapons hang off WeaponSocket_R inside the tier and keep their
                    // own materials — the block's _PaintColor would mean nothing to
                    // them, but _EmissiveColor would wash out their glow.
                    if (IsUnderWeaponSocket(r.transform)) continue;
                    Material[] materials = r.sharedMaterials;
                    for (int materialIndex = 0;
                         materialIndex < materials.Length;
                         materialIndex++)
                    {
                        Material material = materials[materialIndex];
                        bool isRobot = material != null &&
                                       material.HasProperty(PaintColorId);
                        var block = new MaterialPropertyBlock();
                        if (isRobot)
                        {
                            block.SetColor(PaintColorId, primary);
                            block.SetColor(SecondaryPaintColorId, secondary);
                            block.SetColor(MarkingColorId, marking);
                            block.SetColor(RobotEmissiveColorId, emissive);
                            block.SetTexture(
                                ArmorControlId,
                                ControlFor(tier, material));
                            block.SetFloat(WearAmountId, wear);
                            block.SetFloat(DirtAmountId, dirt);
                            block.SetFloat(PaintRoughnessId, paintRoughness);
                        }
                        else
                        {
                            block.SetColor(BaseColorId, primary);
                            block.SetColor(LitEmissionColorId, emissive);
                        }
                        // Indexed blocks let Hunter's Tactical-UV donor slot use
                        // Tactical's control atlas while its body uses Hunter's.
                        r.SetPropertyBlock(block, materialIndex);
                    }
                }
        }

        Texture2D ControlFor(Transform tier, Material material)
        {
            if (material != null &&
                material.name.IndexOf(
                    "Hunter_Donor", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return _tacticalArmorControl;
            if (tier != null && tier.name.EndsWith(
                    "Light", System.StringComparison.Ordinal))
                return _hunterArmorControl;
            if (tier != null && tier.name.EndsWith(
                    "Heavy", System.StringComparison.Ordinal))
                return _exterminatorArmorControl;
            return _tacticalArmorControl;
        }

        static bool IsUnderWeaponSocket(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
                if (p.name == "WeaponSocket_R") return true;
            return false;
        }

        void OnArmorChanged(ArmorDefinition def)
        {
            Resolve();
            SwapTierModel(def);
            ApplyEyeHeight(def);
            ApplyTeamPaint();

            // From here down is the bone-attached armor-kit system, which is soft
            // disabled (ArmorKitForge.Enabled = false) so Attach() creates no sockets.
            if (_sockets.Count == 0) return;
            string kit = def != null && !string.IsNullOrEmpty(def.name) ? def.name : "Medium";
            string want = HolderPrefix + kit;

            foreach (Transform socket in _sockets)
            {
                for (int i = 0; i < socket.childCount; i++)
                {
                    Transform child = socket.GetChild(i);
                    if (!child.name.StartsWith(HolderPrefix, System.StringComparison.Ordinal))
                        continue;
                    child.gameObject.SetActive(child.name == want);
                }
            }

            // The renderer set under ThirdPersonBody changed: re-sweep so 1P
            // shadows-only / 3P visible switching covers the new kit.
            if (_camMode != null) _camMode.RefreshRenderers();

            ApplyTint();
        }

        /// <summary>Re-apply the tint (called by SettingsScreen on palette change).</summary>
        public void ReapplyTint()
        {
            Resolve();
            if (_sockets.Count == 0) return;
            ApplyTint();
        }

        void ApplyTint()
        {
            int level = Progression.Level(ProfileStore.Current.xp);
            int index = Progression.IsUnlocked(UnlockId.ArmorTints, level)
                ? Mathf.Clamp(ProfileStore.Current.armorTintIndex, 0, TintCount - 1)
                : 0;
            Color tint = TintColor(index);

            var mpb = new MaterialPropertyBlock();
            bool apply = index > 0;
            if (apply) mpb.SetColor(BaseColorId, tint);

            foreach (Transform socket in _sockets)
                foreach (var r in socket.GetComponentsInChildren<Renderer>(true))
                {
                    var mat = r.sharedMaterial;
                    if (mat == null || !mat.name.StartsWith("M_ArmorPlate",
                            System.StringComparison.Ordinal))
                        continue;
                    r.SetPropertyBlock(apply ? mpb : null);
                }

            if (_firstPersonRig != null)
            {
                foreach (Transform tier in _firstPersonTiers)
                    foreach (var r in tier.GetComponentsInChildren<Renderer>(true))
                        if (!IsUnderViewmodelSocket(r.transform))
                            r.SetPropertyBlock(apply ? mpb : null);
            }
        }

        static bool IsUnderViewmodelSocket(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
                if (p.name == "ViewmodelSocket") return true;
            return false;
        }

        static Transform FindDeep(Transform root, string childName)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == childName) return t;
            return null;
        }
    }
}
