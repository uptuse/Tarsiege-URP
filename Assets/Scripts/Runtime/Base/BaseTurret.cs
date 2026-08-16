using System;
using Tarsiege.Simulation;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege
{
    /// <summary>
    /// The physical turret mount: yaw/pitch traversal, energy, and firing through its
    /// TurretBarrelDef. Health + EnergyPool + PoweredObject + RepairableSwitch siblings
    /// are added by the forge. Targeting decisions live in TurretBrain.
    /// </summary>
    public class BaseTurret : MonoBehaviour, IBoundProjectileOwner
    {
        [Header("Rig (forge-wired)")]
        [SimField(SimFieldClass.SimConfig)] public Transform yawPivot;
        [SimField(SimFieldClass.SimConfig)] public Transform pitchPivot;
        [SimField(SimFieldClass.SimConfig)] public Transform muzzle;

        [Header("Config")]
        [SimField(SimFieldClass.SimConfig)] public TurretBarrelDef barrel;
        [SimField(SimFieldClass.SimConfig)] public Team team = Team.Beta;

        [SimField(SimFieldClass.DerivedCache)] Health _health;
        [SimField(SimFieldClass.DerivedCache)] EnergyPool _energy;
        [SimField(SimFieldClass.DerivedCache)] PoweredObject _powered;
        [SimField(SimFieldClass.DerivedCache)] RepairableSwitch _switch;

        // ------------------------------------------------ the bound projectile seam
        //
        // Non-serialized by construction: these are installed at bind time by
        // SimulationHostBootstrap (scene-authored turrets) or by PackController's deploy
        // path (Dep_Turret), never authored. That matters twice over — a serialized field
        // here would enter MapInitialPopulationCanonicalizer's root-component encoding for
        // every base turret in the scene, and it would enter
        // NetworkPrefabCanonicalizer's digest for Dep_Turret.

        [SimField(SimFieldClass.SimConfig)] IEntityLifecycle _entityLifecycle;
        [SimField(SimFieldClass.SimConfig)] IEntityInstanceResolver _instanceResolver;
        [SimField(SimFieldClass.SimConfig)] EntityId _ownerEntity;
        /// <summary>
        /// THIS turret's own launch sequence. Monotonic for the life of the binding, and
        /// spent even by a refused shot — a sequence that rewinds on refusal is a sequence
        /// two shots can share, and two shots that share a sequence derive one entity id.
        /// </summary>
        [SimField(SimFieldClass.SimState)] ulong _shotSequence;

        public EnergyPool Energy => _energy;

        /// <summary>
        /// True once this turret can mint projectile identity. A false here is what keeps
        /// an unbound composition — every EditMode fixture, the offline sandbox, and the
        /// gun-feel harness — on the legacy pooled path, by construction rather than by
        /// remembering to opt out.
        /// </summary>
        public bool HasBoundProjectileLifecycle => _entityLifecycle != null;

        /// <summary>The turret's own durable entity id, or default when unbound.</summary>
        public EntityId OwnerEntity => _ownerEntity;

        /// <summary>Shots this turret has spent a launch sequence on. Diagnostic.</summary>
        public ulong LaunchSequence => _shotSequence;

        /// <summary>
        /// Installs the durable-identity seam, the exact shape
        /// <c>PackController.BindEntityLifecycle</c> is for an avatar. Once bound, this
        /// turret's shots become simulation entities and — for a projectile prefab with a
        /// §C11 ledger row — NGO spawns, so a client finally sees them.
        ///
        /// <para>Two callers, one method: <c>SimulationHostBootstrap</c> binds the
        /// scene-authored base turrets with their bit-49 scene ids at session bind, and
        /// <c>PackController</c> binds a freshly deployed Dep_Turret with the bit-50 id
        /// the deploy already derived. Rebinding to the SAME lifecycle is idempotent, which
        /// is what lets the scene sweep run more than once; rebinding to a different one
        /// throws, because two sessions over one turret is a composition defect.</para>
        ///
        /// <para><b>A NEW OWNER RESETS THE SHOT STATE, and that is not tidiness.</b>
        /// Dep_Turret comes out of <c>ObjectPool</c>, so one C# object serves many deployed
        /// turrets over a match. A re-rented turret that kept the previous tenant's
        /// <see cref="_shotSequence"/> would be harmless; one that kept its
        /// <see cref="_liveShots"/> would try to despawn a dead tenant's rounds under a new
        /// owner id and hold a slot open for rounds that no longer exist. That is the
        /// pooled-reuse identity leak <c>LifecycleEntityTag</c>'s own comment describes,
        /// one component over.</para>
        /// </summary>
        public void BindEntityLifecycle(
            IEntityLifecycle lifecycle,
            IEntityInstanceResolver resolver,
            EntityId owner)
        {
            if (lifecycle == null) throw new ArgumentNullException(nameof(lifecycle));
            if (resolver == null) throw new ArgumentNullException(nameof(resolver));
            if (owner.Value == 0UL) throw new ArgumentOutOfRangeException(nameof(owner));
            if (_entityLifecycle != null && !ReferenceEquals(_entityLifecycle, lifecycle))
                throw new InvalidOperationException(
                    "BaseTurret is already bound to a different lifecycle.");

            if (_ownerEntity.Value != owner.Value)
            {
                _shotSequence = 0UL;
                _liveShots.Clear();
            }

            _entityLifecycle = lifecycle;
            _instanceResolver = resolver;
            _ownerEntity = owner;
        }

        /// <summary>
        /// Releases a binding owned by a session that is ending. Idempotent, and a NO-OP
        /// for any other session's binding.
        ///
        /// <para><b>A SCENE OUTLIVES ITS SESSION</b>, and a base turret is the clearest
        /// case in the game: role transitions, reconnects and repeated-session PlayMode
        /// fixtures all destroy the host while the six forged turrets stay exactly where
        /// they are. Two failures follow from not releasing, and both are quiet. A turret
        /// still holding a dead session's lifecycle would, in the window before the next
        /// session composes, pass its own <c>_entityLifecycle != null</c> check and spawn a
        /// round into a torn-down backend. And the next <see cref="BindEntityLifecycle"/>
        /// would see a DIFFERENT lifecycle and throw, taking the new session's bind down
        /// with it.</para>
        ///
        /// <para>The ownership test is <c>ReferenceEquals</c> against the caller's own
        /// lifecycle, exactly as <c>GroundProbe.UnbindWorldQuery</c> tests the world it is
        /// handed: a session may only release what it installed, so a stale teardown can
        /// never unbind a live session's turret.</para>
        /// </summary>
        public void UnbindEntityLifecycle(IEntityLifecycle lifecycle)
        {
            if (lifecycle == null || !ReferenceEquals(_entityLifecycle, lifecycle)) return;
            _entityLifecycle = null;
            _instanceResolver = null;
            _ownerEntity = default;
            _shotSequence = 0UL;
            // The rounds themselves are gone with the backend: TryResetSession released
            // every slot and despawned every NetworkObject. Clearing the list without
            // issuing despawns is therefore correct, and issuing them would be requests
            // against a backend that has already reset.
            _liveShots.Clear();
        }

        void Awake()
        {
            _health = GetComponent<Health>();
            _energy = GetComponent<EnergyPool>();
            _powered = GetComponent<PoweredObject>();
            _switch = GetComponent<RepairableSwitch>();
            if (_health != null && _health.team != Team.Neutral)
                team = _health.team;
        }

        /// <summary>Alive + powered + functional (tracking allowed).</summary>
        public bool IsOperational =>
            (_health == null || _health.IsAlive) &&
            (_powered == null || _powered.IsPowered) &&
            (_switch == null || _switch.IsFunctional);

        /// <summary>Operational and enough energy for one shot.</summary>
        public bool CanFire =>
            IsOperational && barrel != null && barrel.projectile != null &&
            _energy != null && _energy.Value >= barrel.energyPerShot;

        /// <summary>Rotate yaw pivot around world up and pitch pivot within clamp toward the point.</summary>
        public void AimTowards(Vector3 worldPoint, float dt)
        {
            if (barrel == null || dt <= 0f) return;

            if (yawPivot != null)
            {
                Vector3 flat = MathsUtil.Horizontal(worldPoint - yawPivot.position);
                if (flat.sqrMagnitude > 1e-4f)
                {
                    float desiredYaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
                    float yaw = Mathf.MoveTowardsAngle(yawPivot.eulerAngles.y, desiredYaw,
                        barrel.traverseYawSpeed * dt);
                    yawPivot.rotation = Quaternion.Euler(0f, yaw, 0f);
                }
            }

            if (pitchPivot != null)
            {
                Vector3 to = worldPoint - pitchPivot.position;
                float horiz = MathsUtil.Horizontal(to).magnitude;
                float desiredElev = Mathf.Atan2(to.y, Mathf.Max(0.001f, horiz)) * Mathf.Rad2Deg;
                desiredElev = Mathf.Clamp(desiredElev, barrel.minPitch, barrel.maxPitch);

                float currentElev = -NormalizeAngle(pitchPivot.localEulerAngles.x);
                float elev = Mathf.MoveTowardsAngle(currentElev, desiredElev, barrel.pitchSpeed * dt);
                elev = Mathf.Clamp(elev, barrel.minPitch, barrel.maxPitch);
                pitchPivot.localRotation = Quaternion.Euler(-elev, 0f, 0f);
            }
        }

        /// <summary>Angle in degrees between the muzzle forward and the direction to the point.</summary>
        public float AimError(Vector3 worldPoint)
        {
            if (muzzle == null) return 180f;
            Vector3 to = worldPoint - muzzle.position;
            if (to.sqrMagnitude < 1e-6f) return 0f;
            return Vector3.Angle(muzzle.forward, to);
        }

        /// <summary>Drain energy and fire the barrel's projectile from the muzzle.</summary>
        public void Fire(TargetableEntity target)
        {
            if (muzzle == null || barrel == null || barrel.projectile == null) return;
            if (!CanFire) return;
            if (!_energy.TryDrain(barrel.energyPerShot)) return;

            var ctx = new FireContext
            {
                origin = muzzle.position,
                direction = muzzle.forward,
                shooterVelocity = Vector3.zero,
                team = team,
                owner = gameObject,
                lockTarget = target,
                energyPool = _energy
            };

            // The bound branch first, and it RETURNS rather than falling through: never
            // Instantiate or step legacy inside a bound session is the established branch
            // discipline (ProjectileWeaponDef.TryFireBound states it in full). A refused
            // bound shot is a lost shot, not a legacy shot.
            if (TryFireBound(in ctx)) return;

            barrel.projectile.Fire(in ctx);
        }

        /// <summary>
        /// The bound branch. Returns true when the shot became a simulation entity —
        /// and, for a projectile prefab with a §C11 ledger row, an NGO spawn every client
        /// can see.
        ///
        /// <para><b>What this fixes.</b> A turret built its <see cref="FireContext"/> with
        /// no <c>shooterEntity</c> and no <c>projectileOwner</c>, so
        /// <c>ProjectileWeaponDef.TryFireBound</c> declined by construction and every
        /// turret shot took <c>ObjectPool.Rent</c>. On a listen host that is invisible
        /// because the host also renders; on a dedicated server the shot existed on the
        /// server alone — lethal on every peer, drawn on none. Six base turrets and every
        /// deployed clamp turret were firing ghost rounds.</para>
        ///
        /// <para><b>Why the turret does not simply borrow the avatar's path.</b> That path
        /// enrols the projectile in <c>PackControllerState</c>, a governed protocol-frozen
        /// struct sized for players. <see cref="BoundProjectileSpawn"/> is the half a
        /// turret may have: identity, placement and the lifecycle request, with no
        /// capture. See its remarks for why the two cannot collide.</para>
        ///
        /// <para><b>Every condition below is a fact about the COMPOSITION, not a
        /// preference.</b> No binding means nothing to derive identity from; an
        /// unmigrated (homing) barrel is F7's and not this wave's — the Missile sentry
        /// therefore stays on the legacy path exactly as the player's Missile Launcher
        /// does; an unregistered weapon token means the backend has no catalog entry and
        /// would refuse the spawn by name mid-match. Any one of them false and the legacy
        /// path is not a fallback, it is the only correct path.</para>
        ///
        /// <para><b>WHAT THIS DOES NOT CLAIM: the round is still LEGACY-DRIVEN.</b> The
        /// instance comes from the lifecycle backend — that is what gives it a
        /// <c>NetworkObject</c>, an NGO spawn at the right muzzle, a replicated transform
        /// and a remote impact cue — but the flight itself is stepped by
        /// <c>Projectile.Update</c> exactly as it was yesterday, NOT by
        /// <c>ProjectileSystem</c>. That is deliberate and it is the honest half of this
        /// design: <c>ProjectileSystem</c> walks <c>AvatarGameplayActorSet</c>, so a
        /// <c>LaunchBound</c> round with no avatar owner would be spawned and then never
        /// stepped — a turret shell hanging in the air. Turret ballistics, sweep and
        /// damage are therefore byte-identical to before this change; only WHO OWNS THE
        /// INSTANCE moved. Making turret fire tick-driven (and with it replay-stable, and
        /// with it eligible for <c>ProjectileState</c> capture) is F3's, and this wave
        /// deliberately does not pretend to have done it. <c>Projectile</c> spells the
        /// split out at <c>BindLifecycleRelease</c>.</para>
        ///
        /// <para><b>The tick is honestly approximate.</b> A turret is not a simulation
        /// system, so there is no executing tick to read and this uses the host's last
        /// COMMITTED tick. That value is a freshness salt inside the request sequence and
        /// nothing else — uniqueness comes from <see cref="_shotSequence"/>, which is
        /// monotonic and never rewinds.</para>
        /// </summary>
        bool TryFireBound(in FireContext ctx)
        {
            if (_entityLifecycle == null || _instanceResolver == null) return false;
            if (_ownerEntity.Value == 0UL) return false;
            if (!ProjectileCatalog.IsMigrated(barrel.projectile)) return false;
            if (!WeaponTypeIds.TryFromLegacyWeaponId(
                    barrel.projectile.weaponId, out StableContentId content))
                return false;

            Vector3 direction = ctx.direction.sqrMagnitude > 1e-6f
                ? ctx.direction.normalized
                : Vector3.forward;
            Quaternion rotation = Quaternion.LookRotation(direction);
            Vector3 velocity = direction * barrel.projectile.muzzleSpeed;

            if (_liveShots.Count >= MaxLiveShots)
            {
                // Refuse the SHOT by name rather than grow: a lifecycle round is live on
                // every peer, so silently dropping the bookkeeping would leave a
                // NetworkObject nobody ever despawns. Reaching this means releases are not
                // coming back, which is a defect worth a log line rather than a leak.
                Debug.LogWarning(
                    "[BaseTurret] " + name + ": shot refused, " + MaxLiveShots +
                    " lifecycle rounds already live.");
                return true;
            }

            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            ulong tick = host != null ? host.CurrentSimTick : 0UL;

            // The sequence is spent BEFORE the request and never rewound, including on a
            // refusal: two shots that share a sequence derive one entity id.
            _shotSequence++;
            if (!BoundProjectileSpawn.TrySpawn(
                    _entityLifecycle,
                    _instanceResolver,
                    _ownerEntity,
                    _shotSequence,
                    0,                  // pellet 0: one body per turret shot
                    tick,
                    content.Value,
                    ctx.origin,
                    rotation,
                    out GameObject instance,
                    out EntityId entity,
                    out string refusal))
            {
                Debug.LogWarning(
                    "[BaseTurret] " + name + ": bound shot refused: " + refusal);
                return true;    // refused BY NAME — a refused shot is not a legacy shot
            }

            var projectile = instance.GetComponent<Projectile>();
            if (projectile == null) projectile = instance.AddComponent<Projectile>();
            projectile.Launch(barrel.projectile, ctx, velocity);
            projectile.BindLifecycleRelease(this, entity.Value);
            TrackShot(entity.Value, content.Value);
            return true;
        }

        // ------------------------------------------------ IBoundProjectileOwner

        /// <summary>
        /// One live turret round: what to despawn, and with which content id. Deliberately
        /// NOT a captured collection — see <see cref="TryFireBound"/> on why a turret's
        /// rounds are outside <c>ProjectileState</c> this wave.
        /// </summary>
        struct LiveShot
        {
            public ulong Entity;
            public uint Content;
        }

        /// <summary>
        /// Live rounds this turret must still despawn. Small by construction: the fastest
        /// barrel (AA, 0.67 s) with the longest lifetime (mortar, 14 s) cannot exceed a
        /// couple of dozen, and <see cref="MaxLiveShots"/> refuses the shot rather than
        /// growing without bound — an unbounded list on a turret that never gets its
        /// releases back is a leak that only shows up in a soak.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        readonly System.Collections.Generic.List<LiveShot> _liveShots =
            new System.Collections.Generic.List<LiveShot>(8);

        /// <summary>
        /// Hard ceiling on a single turret's in-flight lifecycle rounds. Chosen well above
        /// any barrel's fire-rate × lifetime product, so reaching it means releases are not
        /// coming back and the right answer is to refuse loudly rather than accumulate.
        /// </summary>
        public const int MaxLiveShots = 32;

        void TrackShot(ulong entity, uint content)
        {
            _liveShots.Add(new LiveShot { Entity = entity, Content = content });
        }

        /// <inheritdoc />
        public void ReleaseProjectile(ulong entity)
        {
            for (int i = 0; i < _liveShots.Count; i++)
            {
                if (_liveShots[i].Entity != entity) continue;
                LiveShot shot = _liveShots[i];
                _liveShots.RemoveAt(i);
                DespawnShot(shot);
                return;
            }
            // Not tracked: a session teardown or a rollback already removed it. A no-op by
            // contract, exactly as PackController.ReleaseProjectile is.
        }

        void DespawnShot(in LiveShot shot)
        {
            if (_entityLifecycle == null || shot.Entity == 0UL || shot.Content == 0U)
                return;

            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            ulong tick = host != null ? host.CurrentSimTick : 0UL;

            // A FRESH sequence, exactly as PackController.DespawnProjectileInstance takes
            // one: the lifecycle service keys idempotence on the sequence alone, so a
            // despawn reusing the spawn's number is swallowed as a duplicate and the
            // entity never leaves.
            _shotSequence++;
            EntityLifecycleResult result = _entityLifecycle.Apply(
                new EntityLifecycleRequest(
                    EntityLifecycleKind.Despawn,
                    new EntityId(shot.Entity),
                    null,
                    new StableContentId(shot.Content),
                    new SimTick(tick),
                    ProjectileEventIdentity.DeriveRequestSequence(
                        _ownerEntity, _shotSequence, 0, tick)));

            if (!result.Applied && !result.WasDuplicate &&
                result.RejectionCode != "lifecycle.entity_not_active")
                throw new InvalidOperationException(
                    "Turret projectile despawn refused: " + result.RejectionCode);
        }

        static float NormalizeAngle(float degrees)
        {
            degrees %= 360f;
            if (degrees > 180f) degrees -= 360f;
            return degrees;
        }
    }
}
