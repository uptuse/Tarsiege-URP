using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Keeps the approved Heavy/Breaker body for every gameplay armor class, moves
    /// the camera rig to the selected armor's eye height, and applies
    /// the L3 armor-tint unlock as a MaterialPropertyBlock over M_ArmorPlate
    /// renderers + the 1P arms. All lookups are null-tolerant: a capsule-fallback
    /// player (no character prefabs) simply no-ops.
    /// </summary>
    public class ArmorVisualController : MonoBehaviour
    {
        const string SocketPrefix = "ArmorSocket_";
        const string HolderPrefix = "ARM_";

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int RobotBaseColorMapId = Shader.PropertyToID("_BaseColorMap");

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
        // Shared 3P art policy: Light, Medium, and Heavy retain their gameplay
        // definitions but all present with the approved Heavy/Breaker body.
        const string SharedThirdPersonTier = TierPrefix + "Heavy";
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
        [SerializeField] Texture2D _hunterGaleArmorControl;
        [SerializeField] Texture2D _hunterForgeArmorControl;
        [SerializeField] Texture2D _hunterGaleTattooNormal;
        [SerializeField] Texture2D _hunterForgeTattooNormal;
        [SerializeField] Texture2D _tacticalArmorControl;
        [SerializeField] Texture2D _exterminatorArmorControl;
        Texture2D _trooperAlphaTopPaint;
        Texture2D _trooperBetaTopPaint;
        Texture2D _hunterAlphaBasePaint;

        Texture2D _hunterDonorGaleBasePaint;
        Texture2D _hunterDonorForgeBasePaint;
        Texture2D _hunterDonorGaleControl;
        Texture2D _hunterDonorForgeControl;
        Texture2D _hunterDonorGaleNormal;
        Texture2D _hunterDonorForgeNormal;
        Texture2D _hunterBetaBasePaint;
        Texture2D _hunterAlphaPanelBase;
        Texture2D _hunterBetaPanelBase;
        Texture2D _hunterAlphaPanelNormal;
        Texture2D _hunterBetaPanelNormal;
        Texture2D _hunterAlphaPanelMetallicSmoothness;
        Texture2D _hunterBetaPanelMetallicSmoothness;
        Texture2D _hunterAlphaPanelOcclusion;
        Texture2D _hunterBetaPanelOcclusion;
        Texture2D _tacticalAlphaBasePaint;
        Texture2D _tacticalBetaBasePaint;
        Texture2D _exterminatorAlphaBasePaint;
        Texture2D _exterminatorBetaBasePaint;

        /// <summary>Editor-forge hook; runtime callers normally use the serialized data.</summary>
        public void ConfigureArmorPresentation(
            ArtDirectionProfile profile,
            Texture2D hunterControl,
            Texture2D tacticalControl,
            Texture2D exterminatorControl,
            Texture2D hunterGaleControl = null,
            Texture2D hunterForgeControl = null,
            Texture2D hunterGaleNormal = null,
            Texture2D hunterForgeNormal = null)
        {
            _artDirection = profile;
            _hunterArmorControl = hunterControl;
            _hunterGaleArmorControl = hunterGaleControl;
            _hunterForgeArmorControl = hunterForgeControl;
            _hunterGaleTattooNormal = hunterGaleNormal;
            _hunterForgeTattooNormal = hunterForgeNormal;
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

            string want = SharedThirdPersonTier;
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
        static readonly int RobotNormalId = Shader.PropertyToID("_Normal");
        static readonly int WearAmountId = Shader.PropertyToID("_WearAmount");
        static readonly int DirtAmountId = Shader.PropertyToID("_DirtAmount");
        static readonly int PaintRoughnessId = Shader.PropertyToID("_PaintRoughness");
        static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        static readonly int MetallicGlossMapId =
            Shader.PropertyToID("_MetallicGlossMap");
        static readonly int OcclusionMapId = Shader.PropertyToID("_OcclusionMap");
        static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
        static readonly int LiveryPrimaryId = Shader.PropertyToID("_Primary");
        static readonly int LiverySecondaryId = Shader.PropertyToID("_Secondary");
        static readonly int LiveryTertiaryId = Shader.PropertyToID("_Tertiary");
        static readonly int LiveryAccentId = Shader.PropertyToID("_Accent");
        static readonly int LiveryPatternId = Shader.PropertyToID("_Pattern");
        static readonly int LiveryMarkingId = Shader.PropertyToID("_Marking");
        static readonly int LiveryMirrorId = Shader.PropertyToID("_Mirror");
        static readonly int LiveryRoleId = Shader.PropertyToID("_Role");
        static readonly int LiverySecondaryMetallicId =
            Shader.PropertyToID("_SecondaryMetallic");
        static readonly int LiverySecondarySmoothnessId =
            Shader.PropertyToID("_SecondarySmoothness");
        static readonly int LiveryPartMinId = Shader.PropertyToID("_PartMin");
        static readonly int LiveryPartMaxId = Shader.PropertyToID("_PartMax");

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
            if (_avatar == null)
                _avatar = GetComponent<PlayerAvatar>();
            if (_artDirection == null)
                _artDirection = Resources.Load<ArtDirectionProfile>(
                    "Data/Presentation/ArtDirection");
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
                ? _artDirection.ArmorWear(team) : 0.36f;
            float dirt = _artDirection != null
                ? _artDirection.ArmorDirt(team) : 0.24f;
            float paintRoughness = _artDirection != null
                ? _artDirection.ArmorPaintRoughness(team) : 0.62f;

            // Robot bodies use the RGBA control atlas (R secondary ceramic, G service
            // marking, B/A weather channels). Kite's Trooper source is intentionally
            // left on URP/Lit so its vendor metallic/AO/smoothness packing remains
            // untouched; only its base-map is swapped to a hand-directed team albedo.
            // This avoids the old whole-suit multiply that crushed every value toward
            // black and made Light feel unrelated to Medium/Heavy.
            foreach (Transform tier in PaintedTiers())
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
                        if (IsHunterBelt(material))
                        {
                            // The concept's utility webbing is equipment, not armor
                            // ceramic.  An empty indexed block clears any prior team
                            // override while retaining the authored dark-brown PBR mat.
                        }
                        else if (IsHunterShoulderPanel(material))
                        {
                            block.SetColor(BaseColorId,
                                Color.Lerp(Color.white, primary, .55f));
                            block.SetTexture(BaseMapId, HunterPanelTexture(
                                team, "BaseColor"));
                            block.SetTexture(MetallicGlossMapId, HunterPanelTexture(
                                team, "MetallicSmoothness"));
                            block.SetTexture(OcclusionMapId, HunterPanelTexture(
                                team, "Occlusion"));
                        }
                        else if (IsHunterPanel(material))
                        {
                            block.SetColor(BaseColorId, Color.white);
                            block.SetTexture(BaseMapId, HunterPanelTexture(
                                team, "BaseColor"));
                            block.SetTexture(BumpMapId, HunterPanelTexture(
                                team, "NormalGL"));
                            block.SetTexture(MetallicGlossMapId, HunterPanelTexture(
                                team, "MetallicSmoothness"));
                            block.SetTexture(OcclusionMapId, HunterPanelTexture(
                                team, "Occlusion"));
                        }
                        else if (IsHunterSeam(material))
                        {
                            block.SetColor(BaseColorId,
                                new Color(.022f, .030f, .036f, 1f));
                        }
                        else if (IsKiteLightPredatorHead(material))
                        {
                            block.SetColor(BaseColorId,
                                KiteLightPredatorColor(team, material));
                            block.SetColor(LitEmissionColorId,
                                IsKiteLightPredatorVisor(material)
                                    ? KiteLightPredatorEmission(team)
                                    : Color.black);
                        }
                        else if (IsApprovedKiteLight(material))
                        {
                            // The approved faction atlases contain the signed-off
                            // body and segmented helmet palettes. Keep them neutral
                            // here so runtime tinting cannot distort their values.
                            block.SetColor(BaseColorId, Color.white);
                            Texture2D approvedBase = ApprovedKiteLightBase(
                                team, material);
                            if (approvedBase != null)
                                block.SetTexture(BaseMapId, approvedBase);
                            Texture2D approvedNormal = ApprovedKiteLightNormal(
                                team, material);
                            if (approvedNormal != null)
                                block.SetTexture(BumpMapId, approvedNormal);
                            // Light's visor is smoked optical glass, not a
                            // faction-colored lamp. Faction identity stays on
                            // the armor panels while the eye line remains sober.
                            block.SetColor(LitEmissionColorId, Color.black);
                        }
                        else if (IsApprovedRoamerMediumHead(material))
                        {
                            block.SetColor(BaseColorId, Color.white);
                            Texture2D baseMap = ApprovedRoamerMediumHeadTexture(
                                team, "BaseColor");
                            Texture2D normal = ApprovedRoamerMediumHeadTexture(
                                team, "NormalGL");
                            Texture2D metallicSmoothness =
                                ApprovedRoamerMediumHeadTexture(
                                    team, "MetallicSmoothness");
                            Texture2D occlusion = ApprovedRoamerMediumHeadTexture(
                                team, "AO");
                            Texture2D emissionMap =
                                ApprovedRoamerMediumHeadTexture(
                                    team, "Emissive");
                            if (baseMap != null)
                                block.SetTexture(BaseMapId, baseMap);
                            if (normal != null)
                                block.SetTexture(BumpMapId, normal);
                            if (metallicSmoothness != null)
                                block.SetTexture(
                                    MetallicGlossMapId, metallicSmoothness);
                            if (occlusion != null)
                                block.SetTexture(OcclusionMapId, occlusion);
                            if (emissionMap != null)
                                block.SetTexture(EmissionMapId, emissionMap);
                            block.SetColor(LitEmissionColorId, Color.white);
                            block.SetFloat(MetallicId, 1f);
                            block.SetFloat(SmoothnessId, 1f);
                        }
                        else if (IsApprovedRoamerMedium(material))
                        {
                            if (material.HasProperty(LiveryPatternId))
                            {
                                ApplyApprovedRoamerMediumLivery(
                                    block, team, r);
                            }
                            else
                            {
                                // The emissive Line remains URP/Lit; all physical
                                // plates use the production livery shader above.
                                block.SetColor(BaseColorId,
                                    ApprovedRoamerMediumColor(team, material));
                                block.SetColor(LitEmissionColorId,
                                    material.name.IndexOf("_Line",
                                        System.StringComparison.OrdinalIgnoreCase) >= 0
                                        ? emissive * .55f
                                        : Color.black);
                            }
                        }
                        else if (IsApprovedBreakerHeavy(material))
                        {
                            block.SetColor(BaseColorId, Color.white);
                            string faction = team == Team.Beta ? "Forge" : "Gale";
                            const string root =
                                "Textures/Character/BreakerHeavyApproved/";
                            Texture2D baseMap = Resources.Load<Texture2D>(root +
                                "T_Breaker_" + faction + "_BaseColor");
                            Texture2D normal = Resources.Load<Texture2D>(root +
                                "T_Breaker_NormalGL");
                            Texture2D metallicSmoothness = Resources.Load<Texture2D>(
                                root + "T_Breaker_" + faction +
                                "_MetallicSmoothness");
                            Texture2D occlusion = Resources.Load<Texture2D>(root +
                                "T_Breaker_AO");
                            Texture2D emissionMap = Resources.Load<Texture2D>(root +
                                "T_Breaker_" + faction + "_Emissive");
                            if (baseMap != null) block.SetTexture(BaseMapId, baseMap);
                            if (normal != null) block.SetTexture(BumpMapId, normal);
                            if (metallicSmoothness != null)
                                block.SetTexture(MetallicGlossMapId,
                                    metallicSmoothness);
                            if (occlusion != null)
                                block.SetTexture(OcclusionMapId, occlusion);
                            if (emissionMap != null)
                                block.SetTexture(EmissionMapId, emissionMap);
                            block.SetColor(LitEmissionColorId, Color.white);
                            block.SetFloat(MetallicId, 1f);
                            block.SetFloat(SmoothnessId, 1f);
                        }
                        else if (isRobot)
                        {
                            block.SetColor(PaintColorId, primary);
                            block.SetColor(SecondaryPaintColorId, secondary);
                            block.SetColor(MarkingColorId, marking);
                            block.SetColor(RobotEmissiveColorId, emissive);
                            block.SetTexture(
                                ArmorControlId,
                                ControlFor(tier, material, team));
                            Texture2D tattooNormal = NormalFor(tier, material, team);
                            if (tattooNormal != null)
                                block.SetTexture(RobotNormalId, tattooNormal);
                            Texture2D robotBasePaint = RobotBasePaint(tier, material, team);
                            if (robotBasePaint != null)
                                block.SetTexture(RobotBaseColorMapId, robotBasePaint);
                            block.SetFloat(WearAmountId, wear);
                            block.SetFloat(DirtAmountId, dirt);
                            block.SetFloat(PaintRoughnessId, paintRoughness);
                        }
                        else
                        {
                            Texture2D trooperPaint = IsTrooperTop(material)
                                ? TrooperTopPaint(team)
                                : null;
                            if (trooperPaint != null)
                            {
                                block.SetTexture(BaseMapId, trooperPaint);
                                block.SetColor(BaseColorId, Color.white);
                            }
                            else
                            {
                                // The Trooper bottom atlas is the graphite undersuit,
                                // not a team-colour surface. Other legacy Lit pieces keep
                                // their previous conservative tint fallback.
                                bool trooperBottom = material != null &&
                                    material.name.IndexOf("Trooper", System.StringComparison.OrdinalIgnoreCase) >= 0 &&
                                    material.name.IndexOf("Bottom", System.StringComparison.OrdinalIgnoreCase) >= 0;
                                block.SetColor(BaseColorId, trooperBottom
                                    ? new Color(0.72f, 0.74f, 0.76f, 1f)
                                    : primary);
                            }
                            block.SetColor(LitEmissionColorId, emissive);
                        }
                        // Indexed blocks let Hunter's Tactical-UV donor slot use
                        // Tactical's control atlas while its body uses Hunter's.
                        r.SetPropertyBlock(block, materialIndex);
                    }
                }
        }

        IEnumerable<Transform> PaintedTiers()
        {
            foreach (Transform tier in _tiers) yield return tier;
            foreach (Transform tier in _firstPersonTiers) yield return tier;
        }

        static bool IsTrooperTop(Material material)
        {
            if (material == null) return false;
            string name = material.name;
            return name.IndexOf("Trooper", System.StringComparison.OrdinalIgnoreCase) >= 0 &&
                   name.IndexOf("Top", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool IsHunterBelt(Material material)
        {
            return material != null && material.name.IndexOf(
                "Hunter_Belt", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool IsHunterPanel(Material material)
        {
            return material != null && material.name.IndexOf(
                "Hunter_Panel", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool IsHunterShoulderPanel(Material material)
        {
            return material != null && material.name.IndexOf(
                "Hunter_ShoulderPanel",
                System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool IsHunterSeam(Material material)
        {
            return material != null && material.name.IndexOf(
                "Hunter_Seam", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool IsApprovedKiteLight(Material material)
        {
            return material != null && material.name.StartsWith(
                "M_Kite_Light_", System.StringComparison.OrdinalIgnoreCase);
        }

        static bool IsKiteLightPredatorHead(Material material)
        {
            return material != null && material.name.StartsWith(
                "M_Kite_Light_Predator_",
                System.StringComparison.OrdinalIgnoreCase);
        }

        static bool IsKiteLightPredatorVisor(Material material)
        {
            return IsKiteLightPredatorHead(material) && material.name.IndexOf(
                "_Visor_", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static Color KiteLightPredatorColor(Team team, Material material)
        {
            bool forge = team == Team.Beta;
            string name = material.name;
            if (name.IndexOf("_Brow_",
                    System.StringComparison.OrdinalIgnoreCase) >= 0)
                return forge
                    ? new Color(.013f, .010f, .009f, 1f)
                    : new Color(.010f, .014f, .017f, 1f);
            if (name.IndexOf("_Face_",
                    System.StringComparison.OrdinalIgnoreCase) >= 0)
                return forge
                    ? new Color(.175f, .100f, .045f, 1f)
                    : new Color(.125f, .150f, .160f, 1f);
            if (name.IndexOf("_Visor_",
                    System.StringComparison.OrdinalIgnoreCase) >= 0)
                return forge
                    ? new Color(.95f, .16f, .018f, 1f)
                    : new Color(.025f, .68f, .19f, 1f);
            return forge
                ? new Color(.060f, .055f, .050f, 1f)
                : new Color(.055f, .072f, .080f, 1f);
        }

        static Color KiteLightPredatorEmission(Team team)
        {
            return team == Team.Beta
                ? new Color(2.0f, .22f, .015f, 1f)
                : new Color(.03f, 1.6f, .28f, 1f);
        }

        static bool IsApprovedRoamerMedium(Material material)
        {
            return material != null && material.name.StartsWith(
                "M_Roamer_Medium_", System.StringComparison.OrdinalIgnoreCase);
        }

static bool IsApprovedRoamerMediumHead(Material material)
        {
            return material != null && material.name.Equals(
                "M_Roamer_Medium_Head",
                System.StringComparison.OrdinalIgnoreCase);
        }


        static bool IsApprovedBreakerHeavy(Material material)
        {
            return material != null && material.name.StartsWith(
                "M_Breaker_Heavy_", System.StringComparison.OrdinalIgnoreCase);
        }

        static Color ApprovedRoamerMediumColor(Team team, Material material)
        {
            string name = material.name;
            bool forge = team == Team.Beta;
            if (name.IndexOf("_Base", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return forge
                    ? new Color(.035f, .038f, .042f, 1f)
                    : new Color(.035f, .040f, .045f, 1f);
            if (name.IndexOf("_Intake", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return forge
                    ? new Color(.008f, .010f, .012f, 1f)
                    : new Color(.008f, .010f, .012f, 1f);
            if (name.IndexOf("_Line", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return forge
                    ? new Color(.52f, .12f, .018f, 1f)
                    : new Color(.045f, .30f, .12f, 1f);
            if (name.IndexOf("_Secondary", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return forge
                    ? new Color(.11f, .12f, .13f, 1f)
                    : new Color(.07f, .085f, .095f, 1f);
            if (name.IndexOf("_Accent", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return forge
                    ? new Color(.20f, .10f, .045f, 1f)
                    : new Color(.08f, .18f, .12f, 1f);
            if (name.IndexOf("_Keel", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return forge
                    ? new Color(.13f, .075f, .038f, 1f)
                    : new Color(.09f, .10f, .105f, 1f);
            return forge
                ? new Color(.16f, .17f, .18f, 1f)
                : new Color(.72f, .62f, .54f, 1f);
        }

        static void ApplyApprovedRoamerMediumLivery(
            MaterialPropertyBlock block, Team team, Renderer renderer)
        {
            bool forge = team == Team.Beta;
            int role = ApprovedRoamerMediumRole(renderer.name);
            Color body = forge
                ? new Color(.006f, .008f, .011f, 1f)
                : new Color(.022f, .030f, .040f, 1f);
            Color primary = forge
                ? new Color(.083f, .090f, .098f, 1f)
                : new Color(.67f, .63f, .54f, 1f);
            Color secondary = forge
                ? new Color(.012f, .016f, .021f, 1f)
                : new Color(.055f, .066f, .076f, 1f);
            Color tertiary = forge
                ? new Color(.16f, .085f, .032f, 1f)
                : new Color(.020f, .072f, .085f, 1f);
            Color accent = forge
                ? new Color(.31f, .075f, .020f, 1f)
                : new Color(.030f, .085f, .048f, 1f);
            float metallic = forge ? .42f : .16f;
            float smoothness = forge ? .54f : .34f;
            int pattern = role == 0 ? 0 : forge
                ? WardenPattern(role)
                : VanguardPattern(role);
            bool marked = role == 1 || role == 2 || role == 3 || role == 5;
            bool mirror = renderer.name.EndsWith(
                "_R", System.StringComparison.Ordinal);
            Bounds bounds = renderer.bounds;

            block.SetColor(LiveryPrimaryId, role == 0 ? body : primary);
            block.SetColor(LiverySecondaryId, role == 0 ? body : secondary);
            block.SetColor(LiveryTertiaryId, role == 0 ? body : tertiary);
            block.SetColor(LiveryAccentId, accent);
            block.SetFloat(LiveryPatternId, pattern);
            block.SetFloat(LiveryMarkingId, marked ? (forge ? 4f : 5f) : 0f);
            block.SetFloat(LiveryMirrorId, mirror ? 1f : 0f);
            block.SetFloat(LiveryRoleId, role);
            block.SetFloat(MetallicId, role == 0 ? .07f : metallic);
            block.SetFloat(LiverySecondaryMetallicId,
                role == 0 ? .10f : Mathf.Clamp01(metallic + .18f));
            block.SetFloat(SmoothnessId, role == 0 ? .22f : smoothness);
            block.SetFloat(LiverySecondarySmoothnessId,
                role == 0 ? .26f : Mathf.Clamp01(smoothness + .09f));
            block.SetVector(LiveryPartMinId, new Vector4(
                bounds.min.x, bounds.min.y, bounds.min.z, 0f));
            block.SetVector(LiveryPartMaxId, new Vector4(
                bounds.max.x, bounds.max.y, bounds.max.z, 0f));
        }

        static int ApprovedRoamerMediumRole(string name)
        {
            if (name == "MEDIUM_BaseBody") return 0;
            if (name.IndexOf("ChestPlate", System.StringComparison.Ordinal) >= 0)
                return 1;
            if (name.IndexOf("ShoulderShell", System.StringComparison.Ordinal) >= 0)
                return 2;
            if (name.IndexOf("SideShell", System.StringComparison.Ordinal) >= 0)
                return 3;
            if (name.IndexOf("HipShell", System.StringComparison.Ordinal) >= 0 ||
                name.IndexOf("AbdomenShell", System.StringComparison.Ordinal) >= 0)
                return 4;
            if (name.IndexOf("ThighShell", System.StringComparison.Ordinal) >= 0)
                return 5;
            if (name.IndexOf("KneeGuard", System.StringComparison.Ordinal) >= 0)
                return 6;
            if (name.IndexOf("ShinFront", System.StringComparison.Ordinal) >= 0)
                return 7;
            return 3;
        }

        static int VanguardPattern(int role) => role switch
        {
            1 => 18,
            2 => 2,
            3 => 13,
            4 => 19,
            5 => 23,
            6 => 14,
            7 => 6,
            _ => 0,
        };

        static int WardenPattern(int role) => role switch
        {
            1 => 19,
            2 => 27,
            3 => 26,
            4 => 22,
            5 => 25,
            6 => 18,
            7 => 17,
            _ => 0,
        };

static Texture2D ApprovedRoamerMediumHeadTexture(
            Team team, string role)
        {
            const string root =
                "Textures/Character/RoamerMediumApproved/";
            if (role == "NormalGL" || role == "AO")
                return Resources.Load<Texture2D>(
                    root + "T_Roamer_Medium_Head_" + role);
            string faction = team == Team.Beta ? "Forge" : "Gale";
            return Resources.Load<Texture2D>(
                root + "T_Roamer_Medium_Head_" +
                faction + "_" + role);
        }


        static Texture2D ApprovedKiteLightBase(Team team, Material material)
        {
            if (!IsApprovedKiteLight(material)) return null;
            const string root =
                "Textures/Character/KiteLightApproved/";
            string faction = team == Team.Beta ? "Forge" : "Gale";
            if (material.name.IndexOf(
                    "Body_", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return Resources.Load<Texture2D>(root +
                    "T_Kite_Light_" + faction + "_Body_BaseColor");

            string category = null;
            if (material.name.IndexOf("Helmet_Lower",
                    System.StringComparison.OrdinalIgnoreCase) >= 0)
                category = "Lower";
            else if (material.name.IndexOf("Helmet_Snout",
                    System.StringComparison.OrdinalIgnoreCase) >= 0)
                category = "Snout";
            else if (material.name.IndexOf("Helmet_Face",
                    System.StringComparison.OrdinalIgnoreCase) >= 0)
                category = "Face";
            else if (material.name.IndexOf("Helmet_Crown",
                    System.StringComparison.OrdinalIgnoreCase) >= 0)
                category = "Crown";
            else if (material.name.IndexOf("Helmet_Temple",
                    System.StringComparison.OrdinalIgnoreCase) >= 0)
                category = "Temple";
            else if (material.name.IndexOf("Helmet_Visor",
                    System.StringComparison.OrdinalIgnoreCase) >= 0)
                category = "Visor";
            return category == null ? null : Resources.Load<Texture2D>(root +
                "T_Kite_Light_" + faction + "_Helmet_" + category +
                "_BaseColor");
        }

        static Texture2D ApprovedKiteLightNormal(
            Team team, Material material)
        {
            if (!IsApprovedKiteLight(material)) return null;
            const string root =
                "Textures/Character/KiteLightApproved/";
            if (material.name.IndexOf(
                    "Body_", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string faction = team == Team.Beta ? "Forge" : "Gale";
                return Resources.Load<Texture2D>(root +
                    "T_Kite_Light_" + faction + "_Body_NormalGL");
            }
            return Resources.Load<Texture2D>(root +
                "T_Kite_Light_Helmet_NormalGL");
        }

        static bool IsHunterDonor(Material material)
        {
            return material != null && material.name.IndexOf(
                "Hunter_Donor", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }


        Texture2D HunterPanelTexture(Team team, string channel)
        {
            const string root = "Textures/Character/TeamArmor/T_Hunter_Panels_";
            bool beta = team == Team.Beta;
            string faction = beta ? "Forge" : "Gale";
            switch (channel)
            {
                case "BaseColor":
                    if (beta)
                        return _hunterBetaPanelBase ??= Resources.Load<Texture2D>(
                            root + faction + "_BaseColor");
                    return _hunterAlphaPanelBase ??= Resources.Load<Texture2D>(
                        root + faction + "_BaseColor");
                case "NormalGL":
                    if (beta)
                        return _hunterBetaPanelNormal ??= Resources.Load<Texture2D>(
                            root + faction + "_NormalGL");
                    return _hunterAlphaPanelNormal ??= Resources.Load<Texture2D>(
                        root + faction + "_NormalGL");
                case "MetallicSmoothness":
                    if (beta)
                        return _hunterBetaPanelMetallicSmoothness ??=
                            Resources.Load<Texture2D>(
                                root + faction + "_MetallicSmoothness");
                    return _hunterAlphaPanelMetallicSmoothness ??=
                        Resources.Load<Texture2D>(
                            root + faction + "_MetallicSmoothness");
                default:
                    if (beta)
                        return _hunterBetaPanelOcclusion ??= Resources.Load<Texture2D>(
                            root + faction + "_Occlusion");
                    return _hunterAlphaPanelOcclusion ??= Resources.Load<Texture2D>(
                        root + faction + "_Occlusion");
            }
        }

        Texture2D TrooperTopPaint(Team team)
        {
            const string root = "Textures/Character/TeamArmor/";
            if (team == Team.Beta)
            {
                if (_trooperBetaTopPaint == null)
                    _trooperBetaTopPaint = Resources.Load<Texture2D>(
                        root + "T_Trooper_Top_ForgePaint");
                return _trooperBetaTopPaint;
            }
            if (_trooperAlphaTopPaint == null)
                _trooperAlphaTopPaint = Resources.Load<Texture2D>(
                    root + "T_Trooper_Top_GalePaint");
            return _trooperAlphaTopPaint;
        }

        Texture2D RobotBasePaint(Transform tier, Material material, Team team)
        {
            if (tier == null) return null;
            const string root = "Textures/Character/TeamArmor/";
            bool beta = team == Team.Beta;
            if (tier.name.EndsWith("Light", System.StringComparison.Ordinal))
            {
                if (IsHunterDonor(material))
                {
                    if (beta)
                        return _hunterDonorForgeBasePaint ??= Resources.Load<Texture2D>(
                            root + "T_TacticalHunter_BaseColor_ForgePaint");
                    return _hunterDonorGaleBasePaint ??= Resources.Load<Texture2D>(
                        root + "T_TacticalHunter_BaseColor_GalePaint");
                }
                if (beta)
                {
                    if (_hunterBetaBasePaint == null)
                        _hunterBetaBasePaint = Resources.Load<Texture2D>(
                            root + "T_Hunter_BaseColor_ForgePaint_AuthoredV2");
                    return _hunterBetaBasePaint;
                }
                if (_hunterAlphaBasePaint == null)
                    _hunterAlphaBasePaint = Resources.Load<Texture2D>(
                        root + "T_Hunter_BaseColor_GalePaint_AuthoredV2");
                return _hunterAlphaBasePaint;
            }
            if (tier.name.EndsWith("Heavy", System.StringComparison.Ordinal))
            {
                if (beta)
                {
                    if (_exterminatorBetaBasePaint == null)
                        _exterminatorBetaBasePaint = Resources.Load<Texture2D>(
                            root + "T_Exterminator_BaseColor_ForgePaint");
                    return _exterminatorBetaBasePaint;
                }
                if (_exterminatorAlphaBasePaint == null)
                    _exterminatorAlphaBasePaint = Resources.Load<Texture2D>(
                        root + "T_Exterminator_BaseColor_GalePaint");
                return _exterminatorAlphaBasePaint;
            }
            if (tier.name.EndsWith("Medium", System.StringComparison.Ordinal))
            {
                if (beta)
                {
                    if (_tacticalBetaBasePaint == null)
                        _tacticalBetaBasePaint = Resources.Load<Texture2D>(
                            root + "T_Tactical_BaseColor_ForgePaint");
                    return _tacticalBetaBasePaint;
                }
                if (_tacticalAlphaBasePaint == null)
                    _tacticalAlphaBasePaint = Resources.Load<Texture2D>(
                        root + "T_Tactical_BaseColor_GalePaint");
                return _tacticalAlphaBasePaint;
            }
            return null;
        }

        Texture2D ControlFor(Transform tier, Material material, Team team)
        {
            if (IsHunterDonor(material))
            {
                const string root = "Textures/Character/TeamArmor/";
                if (team == Team.Beta)
                    return _hunterDonorForgeControl ??= Resources.Load<Texture2D>(
                        root + "T_TacticalHunter_Forge_ArmorControl");
                return _hunterDonorGaleControl ??= Resources.Load<Texture2D>(
                    root + "T_TacticalHunter_Gale_ArmorControl");
            }
            if (tier != null && tier.name.EndsWith(
                    "Light", System.StringComparison.Ordinal))
            {
                if (team == Team.Alpha && _hunterGaleArmorControl != null)
                    return _hunterGaleArmorControl;
                if (team == Team.Beta && _hunterForgeArmorControl != null)
                    return _hunterForgeArmorControl;
                return _hunterArmorControl;
            }
            if (tier != null && tier.name.EndsWith(
                    "Heavy", System.StringComparison.Ordinal))
                return _exterminatorArmorControl;
            return _tacticalArmorControl;
        }

        Texture2D NormalFor(Transform tier, Material material, Team team)
        {
            if (tier == null || !tier.name.EndsWith(
                    "Light", System.StringComparison.Ordinal))
                return null;
            if (IsHunterDonor(material))
            {
                const string root = "Textures/Character/TeamArmor/";
                if (team == Team.Beta)
                    return _hunterDonorForgeNormal ??= Resources.Load<Texture2D>(
                        root + "T_TacticalHunter_Forge_NormalGL");
                return _hunterDonorGaleNormal ??= Resources.Load<Texture2D>(
                    root + "T_TacticalHunter_Gale_NormalGL");
            }
            if (team == Team.Alpha) return _hunterGaleTattooNormal;
            if (team == Team.Beta) return _hunterForgeTattooNormal;
            return null;
        }

        static bool IsUnderWeaponSocket(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
                if (p.name == "WeaponSocket_R" || p.name == "ViewmodelSocket") return true;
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
