using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege
{
    /// <summary>Team check for force-field pass-through: same team = friendly = pass.</summary>
    public static class ForceFieldTeamProbe
    {
        public static bool IsFriendly(Collider col, Team team)
        {
            if (col == null) return false;
            var health = col.GetComponentInParent<Health>();
            return health != null && health.team == team;
        }
    }

    /// <summary>
    /// Swept spherecast shared by Projectile and HomingMissile. Passes through the
    /// owner root (while ignoreOwner) and friendly force fields.
    ///
    /// <para>NOT MIGRATED IN C5 MILESTONE 5, deliberately (finding F7): this static is
    /// shared with <see cref="HomingMissile"/>, so moving it onto
    /// <c>ISimWorldQuery.SphereCast</c> would change the missile's collision path in a
    /// milestone whose evidence is about projectiles. It stays the one <c>SIM005</c>
    /// finding billed to this file, and the bound projectile reaches PhysX through it
    /// exactly as the legacy one does. Named residual, not an oversight.</para>
    /// </summary>
    public static class ProjectileSweep
    {
        public static bool Sweep(Vector3 from, Vector3 to, float radius, Transform ownerRoot,
            bool ignoreOwner, Team team, out RaycastHit hit)
        {
            hit = default;
            Vector3 delta = to - from;
            float dist = delta.magnitude;
            if (dist < 1e-5f) return false;
            Vector3 dir = delta / dist;

            Vector3 origin = from;
            float remaining = dist;
            for (int i = 0; i < 4 && remaining > 0f; i++)
            {
                if (!Physics.SphereCast(origin, radius, dir, out RaycastHit h, remaining,
                        GameLayers.ProjectileHitMask, QueryTriggerInteraction.Ignore))
                    return false;

                bool passThrough = false;
                if (ignoreOwner && ownerRoot != null && h.collider.transform.root == ownerRoot)
                    passThrough = true;
                else if (h.collider.gameObject.layer == GameLayers.ForceField &&
                         ForceFieldTeamProbe.IsFriendly(h.collider, team))
                    passThrough = true;

                if (!passThrough)
                {
                    hit = h;
                    return true;
                }

                float advance = h.distance + radius + 0.05f;
                origin += dir * advance;
                remaining -= advance;
            }
            return false;
        }
    }

    /// <summary>
    /// Manually integrated projectile: pos += v·dt, v.y −= g·dt, swept SphereCast
    /// collision, bounce/fuse/sticky rules, splash or direct damage on detonation.
    ///
    /// <para><b>TWO DRIVERS, ONE SET OF RULES (C5 milestone 5).</b> With a bound session
    /// the projectile is simulation state: <see cref="ProjectileState"/> holds its
    /// position and velocity as integer millimetres, its deadlines as absolute ticks and
    /// its identity as a derived bit-50 <see cref="EntityId"/>, and
    /// <see cref="ProjectileSystem"/> steps it once per authoritative tick at
    /// <c>SimStage.ProjectilesAndCollisions</c>. With NO bound session — EditMode
    /// fixtures, offline tools, turret and vehicle shooters that have no per-shooter
    /// projectile owner — <see cref="Update"/> keeps the pre-C5 wall-clock path unchanged.
    /// The branch is <see cref="IsBound"/> and nothing else, so a composition can never be
    /// half-migrated.</para>
    ///
    /// <para><b>Why both, rather than one.</b> The legacy path is not kept for sentiment:
    /// an unbound composition has no tick to step on, no lifecycle to spawn through and
    /// nothing to be deterministic against, and a bound projectile stepped from
    /// <c>Update</c> would burn its lifetime at the frame rate — the exact defect the
    /// migration removes. The two never run for the same projectile: <c>Update</c> returns
    /// immediately when bound, and the system only ever walks bound ones.</para>
    ///
    /// <para>Pooled: <see cref="Launch"/> and <see cref="LaunchBound"/> fully
    /// re-initialize, including clearing the bound flag, so a rented instance can never
    /// inherit the previous tenant's driver.</para>
    /// </summary>
    public class Projectile : MonoBehaviour
    {
        /// <summary>
        /// 0.15 s of owner pass-through at 60 Hz. The legacy path measures the same window
        /// in wall clock (`Time.time - _launchTime < 0.15f`); nine ticks is 0.15 s exactly,
        /// so the two agree at the tick boundary and differ by at most one tick (16.7 ms)
        /// on where inside a frame the comparison lands. Declared, not slipped in as
        /// rounding (MIGRATION_PLAN §2.3, behaviour-preservation register).
        /// </summary>
        public const ulong OwnerIgnoreTicks = 9UL;

        [Tooltip("FX prefab name under Resources FX dir spawned on detonation.")]
        public string explosionFxName = "FX_Explosion_M";

        ProjectileWeaponDef _def;
        Vector3 _velocity;
        GameObject _owner;
        Transform _ownerRoot;
        Team _team;
        int _bouncesLeft;
        float _launchTime;
        float _fuseAt;      // <0 = no fuse
        float _dieAt;
        bool _impactFuseArmed;
        ushort _boundTickRate;
        bool _resting;
        bool _detonated;
        TrailRenderer _trail;

        // ------------------------------------------------------------- the bound half
        [SimField(SimFieldClass.SimState)]
        ProjectileState _state;
        [SimField(SimFieldClass.SimConfig)]
        bool _bound;
        [SimField(SimFieldClass.SimConfig)]
        ulong _entity;
        // Widened from a concrete PackController to the one-method seam so a TURRET can
        // own a lifecycle-spawned round too (see IBoundProjectileOwner). PackController
        // satisfies it with the ReleaseProjectile it already had; nothing about the
        // avatar path changed.
        [SimField(SimFieldClass.SimConfig)]
        IBoundProjectileOwner _projectileOwner;

        public Vector3 Velocity => _velocity;

        /// <summary>True when this projectile is stepped by the tick, not by Update.</summary>
        public bool IsBound => _bound;

        /// <summary>Durable identity, or 0 on the legacy path.</summary>
        public ulong Entity => _entity;

        /// <summary>The captured flight state. Meaningful only while <see cref="IsBound"/>.</summary>
        public ProjectileState CaptureSimulationState() => _state;

        /// <summary>
        /// Restores flight state and re-mirrors the transform from it. The integers are
        /// the authority; the transform is presentation and the sweep's query origin, so
        /// a restore that moved the state and not the transform would sweep from last
        /// tick's position for exactly one tick.
        /// </summary>
        public void RestoreSimulationState(in ProjectileState state)
        {
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new System.ArgumentException(
                    $"Invalid projectile state: {validation.Code}", nameof(state));
            _state = state;
            _detonated = state.ImpactResolved;
            MirrorTransformFromState();
        }

        public void Launch(ProjectileWeaponDef def, in FireContext ctx, Vector3 velocity)
        {
            LaunchCommon(def, ctx, velocity);
            _bound = false;
            _entity = 0UL;
            _projectileOwner = null;
            _state = ProjectileState.Default;

            _launchTime = Time.time;
            _fuseAt = def != null && def.fuseSeconds > 0f &&
                !def.fuseStartsOnFirstImpact ? Time.time + def.fuseSeconds : -1f;
            _dieAt = Time.time + LifetimeSeconds(def);
        }

        /// <summary>
        /// Declares that this LEGACY-driven projectile is nevertheless a lifecycle
        /// instance, so <see cref="Detonate"/> returns it through the entity lifecycle
        /// rather than straight to the pool.
        ///
        /// <para><b>Why a legacy-driven projectile can be a lifecycle instance at all.</b>
        /// The two halves are independent and were only ever bundled by accident:
        /// <c>_bound</c> decides WHO STEPS the flight (the authoritative tick, or
        /// <see cref="Update"/>), while the lifecycle decides WHO OWNS THE INSTANCE (the
        /// backend, or the raw pool). A turret's round is spawned by the backend — which
        /// is what gives it a <c>NetworkObject</c> and therefore a client that can see it
        /// — but it is fired from <c>TurretBrain.Update</c>, not from a pipeline stage, so
        /// nothing steps it inside the tick and claiming <c>_bound</c> would freeze it in
        /// the air. Splitting the two is what makes the turret visible this wave without
        /// pretending turret fire is tick-driven; making it tick-driven is F3's.</para>
        ///
        /// <para>Call AFTER <see cref="Launch"/>, which clears the owner.</para>
        /// </summary>
        public void BindLifecycleRelease(IBoundProjectileOwner owner, ulong entity)
        {
            if (owner == null) throw new System.ArgumentNullException(nameof(owner));
            if (entity == 0UL) throw new System.ArgumentOutOfRangeException(nameof(entity));
            if (_bound)
                throw new System.InvalidOperationException(
                    "A tick-stepped projectile already releases through its owner; " +
                    "BindLifecycleRelease is the LEGACY-driven instance's seam.");
            _projectileOwner = owner;
            _entity = entity;
        }

        /// <summary>
        /// The bound launch. Everything wall-clock becomes a tick here and is never
        /// recomputed: <see cref="ProjectileState.FromLaunch"/> does the seconds-to-ticks
        /// conversion once, and the result is captured state.
        ///
        /// <para>ONE ExpiryTick CARRIES BOTH DEADLINES, and that is a preservation rather
        /// than a simplification: the legacy <c>Update</c> took the identical action on the
        /// fuse and on the lifetime — <c>Detonate(position, null, Vector3.up)</c> — and
        /// whichever came first won. The earlier of the two is therefore the only deadline
        /// any branch could ever observe.</para>
        /// </summary>
        public void LaunchBound(
            ProjectileWeaponDef def,
            in FireContext ctx,
            Vector3 velocity,
            EntityId entity,
            ulong launchSequence,
            ushort pelletIndex,
            uint weaponContentId,
            IBoundProjectileOwner projectileOwner)
        {
            if (def == null) throw new System.ArgumentNullException(nameof(def));
            if (ctx.shooterEntity == 0UL)
                throw new System.ArgumentOutOfRangeException(nameof(ctx));
            if (ctx.tickRate == 0)
                throw new System.ArgumentOutOfRangeException(nameof(ctx));

            LaunchCommon(def, ctx, velocity);
            _bound = true;
            _entity = entity.Value;
            _projectileOwner = projectileOwner;
            _boundTickRate = ctx.tickRate;

            // The legacy clock fields are left at values no bound branch reads, and are
            // reset rather than left stale so a pooled instance cannot carry a previous
            // tenant's wall-clock deadline into a legacy re-launch.
            _launchTime = 0f;
            _fuseAt = -1f;
            _dieAt = 0f;

            // An impact-armed fuse has no launch deadline. Until the first bounce,
            // ExpiryTick carries only the safety lifetime; ArmImpactFuse replaces it
            // with the earlier impact-relative deadline.
            double fuse = def.fuseSeconds > 0f && !def.fuseStartsOnFirstImpact
                ? def.fuseSeconds : 0d;
            double life = LifetimeSeconds(def);
            double deadline = fuse > 0d && fuse < life ? fuse : life;

            _state = ProjectileState.FromLaunch(
                new EntityId(ctx.shooterEntity),
                launchSequence,
                pelletIndex,
                weaponContentId,
                SimVectors.ToSim(ctx.origin),
                SimVectors.ToSim(velocity),
                new SimTick(ctx.simTick),
                deadline,
                ctx.tickRate);

            MirrorTransformFromState();
        }

        void LaunchCommon(ProjectileWeaponDef def, in FireContext ctx, Vector3 velocity)
        {
            _def = def;
            _velocity = velocity;
            _owner = ctx.owner;
            _ownerRoot = ctx.owner != null ? ctx.owner.transform.root : null;
            _team = ctx.team;
            _bouncesLeft = def != null ? def.bounces : 0;
            _resting = false;
            _detonated = false;
            _impactFuseArmed = false;
            _boundTickRate = 0;

            if (_velocity.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.LookRotation(_velocity.normalized);

            if (_trail == null) _trail = GetComponentInChildren<TrailRenderer>();
            if (_trail != null) _trail.Clear();

            ProjectileFlightFx flightFx = GetComponent<ProjectileFlightFx>();
            if (flightFx != null && ctx.HasVisualOrigin)
                flightFx.BeginAtVisualOrigin(ctx.VisualOrigin);
        }

        static float LifetimeSeconds(ProjectileWeaponDef def) =>
            def != null && def.lifetime > 0f ? def.lifetime : 8f;

        void Update()
        {
            // A bound projectile is stepped by ProjectileSystem inside the authoritative
            // tick. Stepping it here as well would advance it twice and at the frame rate,
            // which is the whole defect the migration removes.
            if (_bound) return;

            if (_def == null || _detonated) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // One clock read per unbound frame, threaded to every comparison that needs
            // it — including OnImpact/ArmImpactFuse, whose unbound branch would otherwise
            // be a fifth independent Time.time site inside one frame's worth of stepping.
            float now = Time.time;

            if (_fuseAt > 0f && now >= _fuseAt)
            {
                Detonate(transform.position, null, Vector3.up);
                return;
            }
            if (now >= _dieAt)
            {
                Detonate(transform.position, null, Vector3.up);
                return;
            }
            if (_resting) return;

            _velocity.y -= _def.projectileGravity * dt;

            Vector3 prev = transform.position;
            Vector3 next = prev + _velocity * dt;
            bool ignoreOwner = now - _launchTime < 0.15f;

            if (ProjectileSweep.Sweep(prev, next, _def.projectileRadius, _ownerRoot,
                    ignoreOwner, _team, out RaycastHit hit))
            {
                OnImpact(hit, default, false, now);
            }
            else
            {
                transform.position = next;
                if (_velocity.sqrMagnitude > 1e-4f)
                    transform.rotation = Quaternion.LookRotation(_velocity.normalized);
            }
        }

        /// <summary>
        /// One authoritative tick of bound flight. Same rules as <see cref="Update"/>, in
        /// the same order, with every wall-clock comparison replaced by a tick comparison
        /// and every position by its millimetre integer.
        ///
        /// <para>Returns false once the projectile is finished (detonated or despawned),
        /// so the system can drop it from the walk without a second liveness query.</para>
        /// </summary>
        public bool StepBoundTick(in SimTime time)
        {
            if (!_bound) return false;
            if (_def == null || _detonated || _state.ImpactResolved) return false;

            if (_state.HasExpired(time.Tick))
            {
                DetonateBound(transform.position, null, Vector3.up);
                return false;
            }
            if (_resting) return true;

            Vector3 prev = StatePosition();
            _state.Integrate(_def.projectileGravity, time.TickSeconds);
            Vector3 next = StatePosition();

            // The mirrored float velocity is what the impulse and the bounce reflection
            // read; it is DERIVED from the integers every tick rather than integrated
            // alongside them, so the two can never drift apart.
            _velocity = StateVelocity();

            bool ignoreOwner = time.Tick.Value < _state.SpawnTick + OwnerIgnoreTicks;

            if (ProjectileSweep.Sweep(prev, next, _def.projectileRadius, _ownerRoot,
                    ignoreOwner, _team, out RaycastHit hit))
            {
                OnImpact(hit, time.Tick, true, 0f);
                return !_detonated && !_state.ImpactResolved;
            }

            MirrorTransformFromState();
            return true;
        }

        Vector3 StatePosition() => new Vector3(
            ProjectileState.ToMetres(_state.PositionXMillimetres),
            ProjectileState.ToMetres(_state.PositionYMillimetres),
            ProjectileState.ToMetres(_state.PositionZMillimetres));

        Vector3 StateVelocity() => new Vector3(
            ProjectileState.ToMetres(_state.VelocityXMillimetresPerSecond),
            ProjectileState.ToMetres(_state.VelocityYMillimetresPerSecond),
            ProjectileState.ToMetres(_state.VelocityZMillimetresPerSecond));

        void WriteStatePosition(Vector3 position)
        {
            _state.PositionXMillimetres = ProjectileState.ToMillimetres(position.x);
            _state.PositionYMillimetres = ProjectileState.ToMillimetres(position.y);
            _state.PositionZMillimetres = ProjectileState.ToMillimetres(position.z);
        }

        void WriteStateVelocity(Vector3 velocity)
        {
            _state.VelocityXMillimetresPerSecond = ProjectileState.ToMillimetres(velocity.x);
            _state.VelocityYMillimetresPerSecond = ProjectileState.ToMillimetres(velocity.y);
            _state.VelocityZMillimetresPerSecond = ProjectileState.ToMillimetres(velocity.z);
        }

        void MirrorTransformFromState()
        {
            if (!_bound) return;
            transform.position = StatePosition();
            Vector3 velocity = StateVelocity();
            if (velocity.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.LookRotation(velocity.normalized);
        }

        /// <summary>
        /// Shared impact handling for both stepping modes. It carries BOTH clocks —
        /// <paramref name="boundTick"/> for the authoritative path and
        /// <paramref name="unboundNow"/> for the legacy frame path — because the only
        /// thing downstream that needs a clock (the impact fuse) needs a different one
        /// per mode. The unused one is ignored, never read: a bound caller passes 0f.
        /// </summary>
        void OnImpact(RaycastHit hit, SimTick boundTick, bool hasBoundTick, float unboundNow)
        {
            if (_def.sticky)
            {
                Rest(hit);
                return;
            }

            if (_def.fuseSeconds > 0f)
            {
                if (_def.fuseStartsOnFirstImpact && !_impactFuseArmed)
                    ArmImpactFuse(boundTick, hasBoundTick, unboundNow);
                // Timed projectiles never impact-detonate: bounce while allowed, else rest.
                if (_bouncesLeft > 0) Bounce(hit);
                else Rest(hit);
                return;
            }

            bool damageable = hit.collider.GetComponentInParent<Health>() != null;
            if (damageable || _bouncesLeft <= 0)
            {
                if (_bound) DetonateBound(hit.point, hit.collider, hit.normal);
                else Detonate(hit.point, hit.collider, hit.normal);
            }
            else
            {
                Bounce(hit);
            }
        }

        void ArmImpactFuse(SimTick boundTick, bool hasBoundTick, float unboundNow)
        {
            _impactFuseArmed = true;
            if (!_bound)
            {
                // unboundNow is Update's single clock read for this frame, not a fresh
                // one: the unbound path is only ever reached from there, and re-reading
                // Time.time here would be both a redundant wall-clock site and a value
                // from a marginally later instant than the sweep that produced the hit.
                _fuseAt = unboundNow + _def.fuseSeconds;
                return;
            }

            if (!hasBoundTick || _boundTickRate == 0) return;
            ulong ticks = SecondsToTicks(_def.fuseSeconds, _boundTickRate);
            ulong deadline = boundTick.Value + ticks;
            // Lifetime remains the hard safety ceiling. In normal mortar flight the
            // first bounce happens far earlier, so the full authored fuse is preserved.
            if (_state.ExpiryTick == 0UL || deadline < _state.ExpiryTick)
                _state.ExpiryTick = deadline;
        }

        static ulong SecondsToTicks(double seconds, ushort tickRate)
        {
            if (seconds <= 0d || tickRate == 0) return 1UL;
            ulong ticks = (ulong)(seconds * tickRate + 0.5d);
            return ticks > 0UL ? ticks : 1UL;
        }

        void Bounce(RaycastHit hit)
        {
            _bouncesLeft--;
            _velocity = Vector3.Reflect(_velocity, hit.normal) * _def.bounciness;
            Vector3 position = hit.point + hit.normal * (_def.projectileRadius + 0.02f);
            transform.position = position;
            if (!_bound) return;
            WriteStateVelocity(_velocity);
            WriteStatePosition(position);
        }

        void Rest(RaycastHit hit)
        {
            _resting = true;
            _velocity = Vector3.zero;
            Vector3 position = hit.point + hit.normal * _def.projectileRadius;
            transform.position = position;
            if (!_bound) return;
            WriteStateVelocity(Vector3.zero);
            WriteStatePosition(position);
        }

        /// <summary>
        /// The pre-C5 detonation, unchanged, for unbound compositions. The damage
        /// arithmetic below is SHARED with the bound path — only who ends the
        /// projectile's life differs (an ObjectPool return here, a lifecycle despawn
        /// there), which is what keeps the two from becoming two combat models.
        /// </summary>
        void Detonate(Vector3 point, Collider hitCollider, Vector3 normal)
        {
            if (_detonated) return;
            _detonated = true;

            ApplyDetonationDamage(point, hitCollider, normal);
            SpawnImpactCue(point, normal, hitCollider);

            // The tail is the ONE thing that differs when a legacy-driven round is
            // nevertheless a lifecycle instance (BindLifecycleRelease): returning a
            // backend-owned instance straight to the pool would leak the backend slot and
            // leave its NetworkObject spawned — a turret round frozen in mid-air on every
            // client, forever. Damage and cue happen first on both branches, exactly as
            // DetonateBound orders them and for the same reason.
            IBoundProjectileOwner owner = _projectileOwner;
            ulong entity = _entity;
            _projectileOwner = null;
            _entity = 0UL;
            if (owner != null && entity != 0UL) owner.ReleaseProjectile(entity);
            else ObjectPool.Return(gameObject);
        }

        /// <summary>
        /// The bound detonation. Same damage, same cue, and then the despawn goes through
        /// the entity lifecycle instead of the pool.
        ///
        /// <para><b>ORDER IS LOAD-BEARING.</b> Damage first, despawn last: a despawn that
        /// ran first would remove the entity every event this blast produces names as its
        /// key source, and <c>CommittedEventLog</c> rejects a zero or unknown source by
        /// name. The <see cref="ProjectileState.ImpactResolved"/> latch is set BEFORE the
        /// damage, not after, so the re-entrant blast (<c>Health.Died</c> →
        /// <c>VehicleRoot.OnDied</c> → a second explosion) cannot walk back into this
        /// projectile and resolve it twice.</para>
        /// </summary>
        void DetonateBound(Vector3 point, Collider hitCollider, Vector3 normal)
        {
            if (_detonated || _state.ImpactResolved) return;
            _detonated = true;
            _state.ImpactResolved = true;
            WriteStatePosition(point);

            ApplyDetonationDamage(point, hitCollider, normal);
            SpawnImpactCue(point, normal, hitCollider);

            IBoundProjectileOwner owner = _projectileOwner;
            ulong entity = _entity;
            _bound = false;
            _entity = 0UL;
            _projectileOwner = null;
            if (owner != null && entity != 0UL) owner.ReleaseProjectile(entity);
            else ObjectPool.Return(gameObject);
        }

        /// <summary>
        /// THE SHARED ARITHMETIC. Splash goes through <c>Explosion.Apply</c>, which is
        /// C5 milestone 3's deterministic selection when a session is bound — canonical
        /// §C6 order, one pass — and the legacy PhysX walk when none is. So a bound
        /// projectile's blast resolves its victims in the same order on every peer without
        /// this file knowing how that is done, and an unbound one behaves exactly as it
        /// did before C5.
        /// </summary>
        void ApplyDetonationDamage(Vector3 point, Collider hitCollider, Vector3 normal)
        {
            if (_def.splashRadius > 0f)
            {
                Explosion.Apply(point + normal * 0.05f, _def.damage, _def.splashRadius,
                    _def.impulseNs, _def.damageType, _team, _owner, _def.bonusVsStructures);
                return;
            }

            if (hitCollider == null) return;

            Vector3 vdir = _velocity.sqrMagnitude > 1e-4f ? _velocity.normalized : transform.forward;
            Vector3 impulse = vdir * _def.impulseNs;

            var health = hitCollider.GetComponentInParent<Health>();
            if (health != null && !FriendlyFire.BlocksDamage(_owner, _team, health))
            {
                bool self = _ownerRoot != null && health.transform.root == _ownerRoot;
                health.ApplyDamage(new DamageInfo
                {
                    amount = _def.damage,
                    type = _def.damageType,
                    impulse = impulse,
                    hitPoint = point,
                    source = _owner,
                    sourceTeam = _team,
                    selfInflicted = self,
                    bonusVsStructures = _def.bonusVsStructures
                });
            }

            var receiver = hitCollider.GetComponentInParent<IImpulseReceiver>();
            if (receiver != null)
            {
                receiver.AddImpulse(impulse, point);
            }
            else
            {
                var rb = hitCollider.attachedRigidbody;
                if (rb != null) rb.AddForce(impulse, ForceMode.Impulse);
            }
        }

        void SpawnImpactCue(Vector3 point, Vector3 normal, Collider hitCollider)
        {
            var impact = new ImpactContext(point, normal, _velocity,
                _def != null ? Mathf.Max(_def.damage, _def.impulseNs * 0.05f) : 0f,
                _team, ImpactPresentation.Classify(hitCollider), hitCollider);
            ImpactPresentation.Spawn(impact, explosionFxName);
        }

        /// <summary>
        /// Ends a bound projectile WITHOUT detonating it — the rollback case. A projectile
        /// the restored snapshot does not contain never existed on the timeline being
        /// replayed, so it must not deal damage or play a cue on its way out; its owner
        /// has already issued the lifecycle despawn.
        /// </summary>
        public void CancelBound()
        {
            _bound = false;
            _entity = 0UL;
            _projectileOwner = null;
            _detonated = true;
            _state = ProjectileState.Default;
        }
    }
}
