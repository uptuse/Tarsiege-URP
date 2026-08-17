using System;
using UnityEngine;
using Tarsiege.Simulation;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege
{
    public interface IDamageable
    {
        void ApplyDamage(in DamageInfo info);
    }

    public interface IImpulseReceiver
    {
        /// <summary>impulse in N·s applied at origin; receiver converts by its own mass.</summary>
        void AddImpulse(Vector3 impulseNs, Vector3 origin);
        float Mass { get; }
    }

    public enum HealthCategory
    {
        Player,
        BaseObject,
        Vehicle,
        Deployable,
        Dummy
    }

    public class Health : MonoBehaviour, IDamageable
    {
        [SimField(SimFieldClass.SimConfig)]
        public float maxHealth = 100f;

        [SimField(SimFieldClass.SimState)]
        public Team team = Team.Neutral;

        [SimField(SimFieldClass.SimConfig)]
        public HealthCategory category = HealthCategory.Player;
        [Tooltip("Label used by the kill feed, e.g. 'Beta Sentry Turret'.")]
        [SimField(SimFieldClass.Presentation)]
        public string displayName = "";
        [Tooltip("If false, object stays in scene at 0 hp (disabled-repairable pattern).")]
        [SimField(SimFieldClass.SimConfig)]
        public bool destroyOnDeath = true;

        [field: SimField(SimFieldClass.SimState)]
        public float Current { get; private set; }

        /// <summary>
        /// C5: the tick this object crossed to zero, 0 while alive. Latched by the death
        /// transition, cleared by revive. Predicted freely — it rolls back.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        ulong _deathTick;

        /// <summary>
        /// C5: the tick authority committed the despawn, 0 until then. Authority only, at
        /// or before the confirmation frontier — which is what makes death reversible.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        ulong _despawnCommitTick;

        public SimTick DeathTick => new SimTick(_deathTick);
        public SimTick DespawnCommitTick => new SimTick(_despawnCommitTick);

        /// <summary>Whether the death transition has fired and not been revived.</summary>
        public bool IsDead => _deathTick != 0UL;

        /// <summary>
        /// C5 milestone 4: the session's damage/death egress, or null in an unbound
        /// composition. Injected at bind by <see cref="SimulationDamageEgress.BindHealth"/>
        /// — never read from a static host singleton, which MIGRATION_PLAN §6's ruling
        /// forbids this file specifically (the §C9 role table classifies it *simulation*).
        /// </summary>
        [SimField(SimFieldClass.SimConfig)]
        ISimulationDamageEgress _egress;

        /// <summary>
        /// C5 milestone 4: this object's stable simulation identity, 0 when it has none.
        /// A committed event's payload requires a nonzero victim, so a Health with no
        /// identity cannot leave through the commit channel and keeps the legacy raise.
        /// </summary>
        [SimField(SimFieldClass.SimConfig)]
        ulong _boundEntity;

        public ulong BoundEntity => _boundEntity;

        /// <summary>
        /// Bind — called by the session, not by this object. Rebinding to a different
        /// entity is refused rather than silently accepted: two identities for one Health
        /// would put two victims in the kill feed for one death.
        /// </summary>
        public void BindSimulationEgress(ISimulationDamageEgress egress, ulong entity)
        {
            if (egress == null) throw new ArgumentNullException(nameof(egress));
            if (entity == 0UL)
                throw new ArgumentOutOfRangeException(nameof(entity));
            if (_boundEntity != 0UL && _boundEntity != entity)
                throw new InvalidOperationException(
                    $"{name}: Health is already bound to entity {_boundEntity}; " +
                    "one Health carries one identity for the life of a session.");
            _egress = egress;
            _boundEntity = entity;
        }

        public void UnbindSimulationEgress()
        {
            RecordTombstone();
            _egress = null;
            _boundEntity = 0UL;
        }

        /// <summary>
        /// THE SESSION'S UNBIND RECORD (R27 §2(b)). Written at BOTH unbind sites, because an
        /// identity that vanishes by either route is equally unresolvable at the commit drain
        /// and the drain cannot tell which route it took.
        ///
        /// <para>The four cached fields are exactly what the kill feed needs and nothing more:
        /// the id to match on, the TEAM and CATEGORY that decide scoring and objective credit,
        /// and the display token that names the line. They are cached HERE, at unbind, rather
        /// than carried on the wire — R27 §2 rejected payload self-sufficiency, and R27bis made
        /// the boundary explicit: every field in the retired-victim channel comes from this
        /// record, never from a payload.</para>
        ///
        /// <para>Called before the fields are cleared, obviously, and harmless when this Health
        /// never had an identity — <see cref="HealthTombstones.Record"/> ignores entity 0.</para>
        /// </summary>
        void RecordTombstone() =>
            HealthTombstones.Record(_boundEntity, team, category, displayName);

        /// <summary>
        /// Authority-only despawn commit, reached from <c>DeathStateCommitSystem</c> at
        /// <see cref="SimStage.DamageImpulseAndDeathState"/> and from nowhere else. The
        /// decision itself belongs to <see cref="DeathCommitment.CanCommitDespawn"/>; this
        /// method only adds the policy question the predicate cannot see — whether this
        /// entity despawns on death at all (F17: that is what <see cref="destroyOnDeath"/>
        /// has always meant on all twelve prefabs that serialize it).
        /// </summary>
        public bool TryCommitDespawn(SimTick frontier, out string code)
        {
            if (!destroyOnDeath)
            {
                code = "death.policy_keeps_entity";
                return false;
            }

            HealthState state = CaptureSimulationState();
            if (!DeathCommitment.CanCommitDespawn(state, frontier, out code)) return false;

            _despawnCommitTick = frontier.Value;
            return true;
        }

        /// <summary>
        /// STAYS `Current > 0f`, and must NOT become `!IsDead`. `Repair` raises Current
        /// above zero one frame before the revive threshold clears the death, so the two
        /// predicates deliberately disagree during that window; collapsing them silently
        /// changes revive behaviour on generators, switches and turrets, all of which
        /// subscribe to <see cref="Revived"/>.
        /// </summary>
        public bool IsAlive => Current > 0f;
        public float Fraction => maxHealth > 0f ? Current / maxHealth : 0f;

        /// <summary>Single-slot pre-damage modifier (e.g. shield pack). Returns modified info.</summary>
        [SimField(SimFieldClass.DerivedCache)]
        public Func<DamageInfo, DamageInfo> damageModifier;

        [field: SimField(SimFieldClass.Presentation)]
        public event Action<DamageInfo> Damaged;
        [field: SimField(SimFieldClass.Presentation)]
        public event Action<Health, DamageInfo> Died;
        [field: SimField(SimFieldClass.Presentation)]
        public event Action<Health> Revived;
        /// <summary>
        /// D-3 M4 — raised at the single removal site, immediately before the GameObject is
        /// destroyed, on BOTH branches (the authority's committed despawn and the ungoverned
        /// immediate removal). Fires exactly once per body. See <c>ExecuteDespawn</c>.
        /// </summary>
        [field: SimField(SimFieldClass.Presentation)]
        public event Action<Health> DespawnExecuted;
        [field: SimField(SimFieldClass.Presentation)]
        public event Action<float, float> Changed; // (current, max)

        /// <summary>
        /// The replicated team changed — raised ONLY by <see cref="RestoreSimulationState"/>,
        /// i.e. only on a peer receiving the authority's answer.
        ///
        /// <para>WHY THIS EXISTS. <c>Health.team</c> is the only team any peer is ever told:
        /// it is a <c>SimState</c> byte inside baseline component 3, and
        /// <c>BaselineApplySystem</c> restores that component on every full and every masked
        /// delta for owners and remote proxies alike. The other four copies —
        /// <c>PlayerAvatar.team</c>, <c>TargetableEntity.team</c>, <c>WeaponController._team</c>
        /// and <c>MissileLock.team</c> — are <c>SimConfig</c>, are not replicated, and on a
        /// client were only ever set by a local guess. The moment the authority assigns team by
        /// any rule a client cannot re-derive (a roster, a balancer, a team switch), that guess
        /// is wrong and <c>TeamMarkers</c> paints enemies as friends. This is the notification
        /// that lets the arriving authoritative value fan out to them, with no new protocol
        /// atom: the byte was already on the wire, nobody was listening to it.</para>
        ///
        /// <para>Classified Presentation like every other event here, and the classification is
        /// honest: the delegate carries no authority and decides nothing. It announces that an
        /// authoritative value has ALREADY been written. Nothing in the simulation may treat it
        /// as an input.</para>
        ///
        /// <para>Raised after every field of the restore has landed, so a handler never observes
        /// a half-applied state. Later components in the same apply pass (weapons, ammo, packs)
        /// carry no team, so a handler that writes team cannot be overwritten by them.</para>
        /// </summary>
        [field: SimField(SimFieldClass.Presentation)]
        public event Action<Team> TeamChanged;

        void Awake()
        {
            Current = maxHealth;
            if (string.IsNullOrEmpty(displayName)) displayName = gameObject.name;
        }

        void OnEnable() => RegistryOf<Health>.Register(this);

        void OnDisable()
        {
            RegistryOf<Health>.Unregister(this);
            // The session's bound-Health map must not outlive the object: a stale entry
            // would let the death-state system walk a destroyed Health, and would let a
            // reused entity id resolve to last life's body in the commit window.
            //
            // THE TOMBSTONE IS WRITTEN FIRST, and this is the site that actually fired at
            // Artifacts/d-1-b1-switch/runs/clean-20-01 t = 48.71 s: the B1 dummy's Health went
            // through here, the identity vanished, and the ObjectDestroyed already in the
            // committed-event log had nothing left to resolve against. R27 §2(b).
            RecordTombstone();
            _egress?.UnbindHealth(this);
            _egress = null;
            _boundEntity = 0UL;
        }

        /// <summary>
        /// The commit window's victim/attacker lookup (C5 milestone 4).
        ///
        /// <para>Avatars do NOT enter the lifecycle backend — they are NGO-spawned player
        /// objects registered through <c>SimulationHostBootstrap.RegisterAvatar</c>, not
        /// pooled content — so <c>IEntityInstanceResolver</c> cannot see them and an
        /// ObjectDestroyed naming an avatar victim would fail closed on a live kill. This
        /// is the second seam, and it is a REGISTRY WALK IN THE COMMIT WINDOW by design:
        /// MIGRATION_PLAN §2.1 names exactly that as the right home for a presentation
        /// lookup that used to sit inside the tick.</para>
        /// </summary>
        public static bool TryFindBound(ulong entity, out Health health)
        {
            health = null;
            if (entity == 0UL) return false;
            System.Collections.Generic.List<Health> items = RegistryOf<Health>.Items;
            for (int i = 0; i < items.Count; i++)
            {
                Health candidate = items[i];
                if (candidate == null || candidate._boundEntity != entity) continue;
                health = candidate;
                return true;
            }
            return false;
        }

        public float TypeMultiplier(DamageType type)
        {
            switch (category)
            {
                case HealthCategory.BaseObject:
                    if (type == DamageType.Explosive) return 1.5f;
                    if (type == DamageType.Kinetic) return 0.5f;
                    return 1f;
                case HealthCategory.Vehicle:
                    return type == DamageType.Explosive ? 1.25f : 1f;
                default:
                    return 1f;
            }
        }

        /// <summary>
        /// THE DAMAGE INGRESS GATE — may THIS peer decide that something took a hit?
        ///
        /// <para>Fail-open on an unbound composition, Server-only on a bound one. Offline,
        /// the listen host and the dedicated server all compose as
        /// <c>SimulationAuthority.Server</c>, so the only peer this ever stops is a client:
        /// a <c>PredictingOwner</c> or an <c>Observer</c>, which is exactly the set that
        /// must be TOLD who took damage rather than working it out locally.</para>
        ///
        /// <para><b>It is deliberately the SAME predicate turrets and inventory stations
        /// already fire through, not a second one.</b> Re-deriving "may I act" here would
        /// put a second <c>SimulationAuthority</c> literal in Runtime for one question, and
        /// the §C11 inventory in <c>D3bHostNeverPredictsTests</c> exists precisely so that a
        /// new literal is a reviewed event. There is one, in
        /// <c>TurretBrain.IsFiringAuthority</c>, and it is pinned. The property's NAME is
        /// now narrower than its job — that is a naming defect worth fixing in a milestone
        /// that owns the pin, and it is not worth moving the pin as a drive-by here.</para>
        /// </summary>
        static bool IsDamageIngressAuthority => TurretBrain.IsFiringAuthority;

        /// <summary>
        /// <b>THE GATE IS HERE AND NOT AT THE CALLERS, and the reason is momentum.</b>
        ///
        /// <para>Five sites reach damage — <c>Projectile</c>, <c>Explosion</c>,
        /// <c>HitscanWeaponDef</c>, <c>HomingMissile</c>, <c>DeployableMine</c> — and each
        /// of them deals IMPULSE beside the damage, through <c>IImpulseReceiver</c> and
        /// <c>Rigidbody.AddForce</c>, on a path that does not pass through this method at
        /// all. Returning early at those call sites would have gated the shove along with
        /// the hit, and the shove is the game: a client that stopped feeling its own disc
        /// jump until the server's correction arrived would be the input-latency regression
        /// the contract names as a design regression rather than a fix. Gating the arithmetic
        /// that decides HEALTH, in the one place all five converge, leaves every impulse
        /// exactly where it was.</para>
        ///
        /// <para>The second reason is that a gate at five call sites is five gates, and a
        /// sixth caller is one edit away. <c>DamageIngressAuthorityTests</c> pins the caller
        /// inventory so a new one is a reviewed event rather than a silent hole.</para>
        ///
        /// <para><b>The presentation residue, named rather than discovered later.</b> The
        /// cues that hang off <see cref="Damaged"/> — the HUD hit flash, the weapon-feel
        /// shake, the music director — no longer fire on a CLIENT. In practice that costs
        /// almost nothing today, because a client never resolved an incoming hit in the
        /// first place: weapons are not predicted (§C15.3 predicts the owner's motor and
        /// nothing else), so the only damage a client ever computed locally was its own
        /// landing and void damage, and it computed those as a guess the next delta
        /// overwrote. The health BAR is unaffected — <c>HudScreen</c> polls
        /// <see cref="Fraction"/>, which the replicated restore writes. The honest fix for
        /// the cues is a replicated damage cue beside the existing beam and tracer ones,
        /// and it is deliberately NOT smuggled in here.</para>
        ///
        /// <para><b>What this does NOT claim.</b> <see cref="Repair"/> is not gated — it is
        /// not an ingress and a client's repair beam still writes locally, drifting until the
        /// next masked delta carries the authority's value. Naming it here rather than
        /// widening the gate: healing yourself on your own screen is a display error, taking
        /// a kill on your own screen is an authority error, and only the second one is what
        /// "server-authoritative" is a claim about.</para>
        /// </summary>
        public void ApplyDamage(in DamageInfo rawInfo)
        {
            // FIRST, before any decision at all: an unauthorized peer must not latch a
            // death, must not emit a committed event, must not raise Died into seven
            // subscribers and must not remove a body. Every one of those is downstream.
            if (!IsDamageIngressAuthority) return;

            var info = rawInfo;
            if (!IsAlive)
            {
                // Dead-but-repairable objects still take impulse-free hits silently.
                return;
            }
            info.amount *= TypeMultiplier(info.type);
            if (category == HealthCategory.BaseObject && info.bonusVsStructures > 0f)
                info.amount *= 1f + info.bonusVsStructures;
            if (info.selfInflicted) info.amount *= 0.3f;
            if (damageModifier != null) info = damageModifier(info);

            Current = Mathf.Max(0f, Current - info.amount);
            Damaged?.Invoke(info);
            Changed?.Invoke(Current, maxHealth);

            bool lethal = Current <= 0f;

            // C5 milestone 4. The EXECUTING tick, from the pipeline's stepping context via
            // the injected egress window — 0 when this damage did not happen inside a tick.
            // Both the death latch and the committed-event key take THIS value and no other.
            SimTick tick = _egress != null ? _egress.ExecutingTick : default;
            if (lethal && tick.Value != 0UL) LatchDeathAt(tick);

            // Layer 3 egress. The two static raises below are the §C5 violation milestone 5
            // made reachable; when the session can carry them, they leave as committed
            // events and CommitAdapterSystem raises the SAME statics inside the commit
            // window. When it cannot — an unbound composition, a Health with no identity, a
            // hit applied outside the tick — the legacy direct raise stands, exactly as it
            // always has, and it is legal there because the guard only forbids the crossing
            // INSIDE a tick.
            bool egressed = tick.Value != 0UL && _egress != null && _egress.CanEmit &&
                            _boundEntity != 0UL;

            if (!info.selfInflicted && IsPlayerSourced(info.source))
            {
                // IsPlayerSourced STAYS HERE, and that is a deviation from MIGRATION_PLAN
                // §2.1 worth naming: the plan wants this predicate evaluated in the commit
                // adapter, which would delete the registry walk from the tick. It cannot be,
                // because the LANDED DamageDealtPayload carries no attacker field — adding
                // one is a protocol atom, and this milestone's atom budget is ZERO.
                bool emitted = egressed && _egress.TryEmitDamageDealt(
                    new EntityId(_boundEntity), info.hitPoint, info.amount, lethal);
                if (!emitted) GameEvents.RaiseDamageDealt(info.hitPoint, info.amount, lethal);
            }

            if (lethal)
            {
                // A C# event, not a static: legal in-tick, and the seven Died subscribers
                // keep their notification on the tick the death happened rather than one
                // commit later.
                Died?.Invoke(this, info);

                bool emitted = egressed && _egress.TryEmitObjectDestroyed(
                    new EntityId(_boundEntity), AttackerEntityOf(info.source), info);
                if (!emitted) GameEvents.RaiseObjectDestroyed(this, info);

                // D-3 M4, F17's pair. The in-tick `Destroy(gameObject)` that used to stand
                // here is GONE for everything the commit window governs: removing the body
                // on the death tick made the despawn irreversible one stage before the
                // authority had committed it, and raced the drain that still had to resolve
                // this victim (R27 §2(c)). Governed removal now happens at
                // CommitConfirmedEffects, AFTER the drain, in DespawnExecutionSystem.
                //
                // THE FALLBACK IS NOT A HEDGE, IT IS THE OTHER HALF OF THE BOUNDARY.
                // `DefersDespawn` is true only while the pipeline is executing a
                // non-replayed tick this peer is the authority for — the one condition
                // under which something WILL come back for the body. Everything else keeps
                // the removal it has always had: a Health with no simulation identity, a
                // session with no sim host at all (the offline-stepping fallback), damage
                // applied outside a tick, a predicting peer, a replayed tick. Deleting the
                // line unconditionally would strand every unbound `destroyOnDeath` object —
                // Drone, Dep_Mine, Dep_Satchel — at 0 hp forever with no removal path.
                if (destroyOnDeath && !(egressed && _egress.DefersDespawn))
                    ExecuteDespawn();
            }
        }

        /// <summary>
        /// D-3 M4 — the AUTHORITY's removal of a body whose despawn is committed, reached
        /// from <c>DespawnExecutionSystem</c> at <see cref="SimStage.CommitConfirmedEffects"/>
        /// and from nowhere else. Refuses when nothing has been committed, so "execute" can
        /// never mean "decide": the decision is <see cref="TryCommitDespawn"/>'s, made a
        /// stage earlier against the confirmation frontier.
        /// </summary>
        public bool TryExecuteCommittedDespawn()
        {
            if (_despawnCommitTick == 0UL) return false;
            ExecuteDespawn();
            return true;
        }

        /// <summary>
        /// THE ONE REMOVAL SITE, and therefore the one place the notification can be honest.
        ///
        /// <para><see cref="DespawnExecuted"/> is raised BEFORE the destruction, while
        /// <see cref="BoundEntity"/>, <see cref="team"/> and <see cref="displayName"/> are
        /// still readable — a subscriber handed a destroyed object could only re-derive them
        /// by guessing. It is the seam that lets <c>VehicleStation</c> stop inferring death
        /// from Unity's fake-null: an owner is TOLD its charge is gone, by the code that
        /// removed it, rather than noticing later that a reference went null (C-D3-3 — "a
        /// station rewritten to poll something else is the same defect with a new
        /// predicate").</para>
        /// </summary>
        void ExecuteDespawn()
        {
            DespawnExecuted?.Invoke(this);
            Destroy(gameObject);
        }

        /// <summary>
        /// The killer's stable identity, or 0 when the blow has none the session can name.
        /// <see cref="SimulationEventPayloads.ObjectDestroyedPayload"/> declares zero as
        /// "no attributable attacker", so an unbound shooter degrades to an unattributed
        /// kill rather than to a fabricated one.
        /// </summary>
        static EntityId AttackerEntityOf(GameObject source)
        {
            if (source == null) return default;
            Health attacker = source.GetComponentInParent<Health>();
            return attacker != null && attacker.BoundEntity != 0UL
                ? new EntityId(attacker.BoundEntity)
                : default;
        }

        /// <summary>
        /// The latch, through <see cref="DeathCommitment.LatchDeath"/> and nowhere else —
        /// idempotent under replay, because re-executing the lethal tick must not move the
        /// latch or a replayed tick's exact hash would differ from its first execution.
        /// </summary>
        void LatchDeathAt(SimTick tick) =>
            _deathTick = DeathCommitment.LatchDeath(CaptureSimulationState(), tick).DeathTick;

        /// <summary>
        /// The revive half of the same discipline. Refuses after a committed despawn, which
        /// is why <see cref="TryCommitDespawn"/> asks <see cref="destroyOnDeath"/> first:
        /// an avatar that committed a despawn could never respawn into its own body.
        /// </summary>
        void ClearDeathLatch()
        {
            if (_deathTick == 0UL) return;
            _deathTick = DeathCommitment.ClearDeath(CaptureSimulationState(), out _).DeathTick;
        }

        /// <summary>True when the damage source is the local player, or a vehicle they occupy.</summary>
        static bool IsPlayerSourced(GameObject source)
        {
            if (source == null) return false;
            if (source.GetComponentInParent<PlayerAvatar>() != null) return true;

            // Piloted vehicle: the (hidden) avatar rides somewhere under the vehicle root.
            var avatars = RegistryOf<PlayerAvatar>.Items;
            for (int i = 0; i < avatars.Count; i++)
            {
                var a = avatars[i];
                if (a != null && a.transform.root == source.transform.root) return true;
            }
            return false;
        }

        /// <summary>Heal by amount; revives a dead-but-present object once past reviveThreshold fraction.</summary>
        public void Repair(float amount, float reviveThreshold = 0.2f)
        {
            bool wasDead = !IsAlive;
            Current = Mathf.Min(maxHealth, Current + amount);
            Changed?.Invoke(Current, maxHealth);
            if (wasDead && Fraction >= reviveThreshold)
            {
                // A COMMITTED DESPAWN IS NOT REVIVABLE, and saying so here is the point.
                //
                // `DeathCommitment.ClearDeath` already refuses once `_despawnCommitTick` is set
                // — "revive the despawned is a lifecycle spawn, not a health change" — but it
                // refuses SILENTLY, returning the state unchanged through an `out` code this
                // caller discarded. So the latch correctly stayed set and `Revived` fired anyway,
                // announcing a revive that did not happen to every subscriber: generators,
                // switches, turrets and the HUD. A repair beam held on a body between its commit
                // and `DespawnExecutionSystem`'s removal one stage later is exactly the window
                // that produces it, at 60 raises per second.
                //
                // Asking the predicate rather than the field would be tidier; it is deliberately
                // NOT done, because `CanCommitDespawn`/`ClearDeath` take a HealthState and
                // capturing one per repair tick to ask a question about a single ulong is a cost
                // this path pays every tick a beam is held.
                if (_despawnCommitTick != 0UL) return;

                // C5 milestone 4: the revive clears the latch BEFORE the notification, so
                // no subscriber can observe a revived object that still reports IsDead.
                // Both respawn paths reach this line — the offline RespawnManager through a
                // fresh avatar and the networked ServerRespawnRoutine through Repair on the
                // same one — so there is one latch/clear discipline and not two.
                ClearDeathLatch();
                Revived?.Invoke(this);
            }
        }

        /// <summary>
        /// Writes a health value with no transition semantics at all — the number and
        /// <see cref="Changed"/>, nothing else. Used by content setup
        /// (<c>VehicleRoot</c> sizing a vehicle from its definition) rather than by play.
        /// A death or a revive must go through <see cref="ApplyDamage"/> or
        /// <see cref="Repair"/>, which own the latch.
        /// </summary>
        public void SetHealth(float value)
        {
            Current = Mathf.Clamp(value, 0f, maxHealth);
            Changed?.Invoke(Current, maxHealth);
        }

public HealthState CaptureSimulationState()
        {
            return new HealthState
            {
                Current = Current,
                Team = (byte)team,
                MaxHealthAtCapture = maxHealth,
                DeathTick = _deathTick,
                DespawnCommitTick = _despawnCommitTick
            };
        }

    

        /// <summary>
        /// A SILENT STATE WRITE, and it must stay one. This is the rewind primitive: it is
        /// reached from the wire apply, from that apply's ROLLBACK when it faults, and from
        /// tick-0 divergence seeding, and it cannot tell those three apart. So it announces
        /// nothing but <see cref="TeamChanged"/> (which is a re-file, not a transition), and
        /// the caller that DOES know it is applying the authority's answer says so afterwards
        /// through <see cref="AnnounceReplicatedTransition"/>.
        ///
        /// <para>Splitting the two is the whole point. A Died raised from here would also fire
        /// on the rollback of a rejected baseline — a death the authority never sent, undone
        /// one line later — which is exactly what <c>C5HealthDeathTests</c> pins against.</para>
        /// </summary>
        public void RestoreSimulationState(in HealthState state)
        {
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new ArgumentException(
                    $"Invalid health state: {validation.Code}", nameof(state));
            if (BitConverter.SingleToInt32Bits(maxHealth) !=
                BitConverter.SingleToInt32Bits(state.MaxHealthAtCapture))
                throw new InvalidOperationException(
                    $"Health config mismatch: live max {maxHealth} differs from " +
                    $"capture max {state.MaxHealthAtCapture}.");

            Team previousTeam = team;

            Current = state.Current;
            team = (Team)state.Team;
            _deathTick = state.DeathTick;
            _despawnCommitTick = state.DespawnCommitTick;

            // Last, and only on an actual change: every field above has landed, and a restore
            // that repeats the current team must not re-run a fan-out that would then write
            // this same field back and recurse.
            if (team != previousTeam) TeamChanged?.Invoke(team);
        }

        /// <summary>
        /// PRESENTATION-SIDE REPLICATION SEAM (§C6) — the authority's answer has landed, tell
        /// the listeners what it MEANT.
        ///
        /// <para><b>The gap this closes.</b> Wave 2 put the damage ingress behind
        /// <c>TurretBrain.IsFiringAuthority</c>, so on a client nothing local decides health any
        /// more and <see cref="RestoreSimulationState"/> became the ONLY way a number reaches
        /// this component. That restore raised nothing. The health bar survived because
        /// <c>HudScreen</c> polls <see cref="Fraction"/>; everything driven by a transition did
        /// not — a remote player's death animation never played and a revive never cleared it.
        /// The doc block that described this seam had been sitting above
        /// <see cref="SetHealth"/>, attached to the wrong member, describing behaviour no code
        /// performed.</para>
        ///
        /// <para><b>Called by the ONE caller that knows this is an arrival</b> —
        /// <c>BaselineApplySystem.Apply</c>, after a fully successful apply and outside its
        /// rollback scope, via <c>NetworkPlayerOwnership.PublishReplicatedHealthTransition</c>.
        /// It is not folded into the restore itself because the restore is also the rewind
        /// (see there): a rejected baseline rolls back, and a Died/Revived pair straddling that
        /// rollback would be a kill nobody sent.</para>
        ///
        /// <para><b>WHAT IT RAISES, AND WHAT IT REFUSES TO RAISE.</b>
        /// <list type="bullet">
        /// <item><see cref="Changed"/> on any change of the number — the same event a local
        /// write raises, carrying the same pair.</item>
        /// <item><see cref="Died"/> on a downward crossing and <see cref="Revived"/> on an
        /// upward one, on the SAME predicate the local paths use
        /// (<see cref="IsAlive"/>, i.e. <c>Current &gt; 0</c>) so a client and the authority
        /// cannot disagree about what counts as a death. The revive deliberately does NOT
        /// re-apply <see cref="Repair"/>'s 0.2 revive threshold: the authority already applied
        /// its own revive policy before it sent this number, and a client re-deciding would be
        /// a second opinion about the authority's answer.</item>
        /// <item><b>NOT <see cref="Damaged"/>.</b> A replicated value carries no attacker, no
        /// hit point and no damage type. <c>HudScreen.OnLocalDamaged</c> reads
        /// <c>info.hitPoint</c> to point the directional hit indicator, so an empty
        /// <see cref="DamageInfo"/> would not be "no information" — it would be an arrow
        /// confidently pointing at the world origin. <see cref="ApplyDamage"/>'s own note
        /// already rules that the honest fix for the damage cues is a replicated damage cue
        /// beside the existing beam and tracer ones; this is that ruling being kept, not
        /// rediscovered.</item>
        /// <item><b>NOT the <c>GameEvents</c> statics.</b> <c>RaiseObjectDestroyed</c> is the
        /// kill feed's publisher and it carries attribution this has none of; the committed
        /// event channel owns that crossing.</item>
        /// </list></para>
        ///
        /// <para><b>Why firing these on a non-authority peer is safe — the audit, so it is not
        /// re-litigated.</b> <see cref="Died"/> has three gameplay subscribers and none of them
        /// can act here. <c>NetworkPlayerOwnership.OnServerAvatarDied</c> is subscribed only
        /// under <c>IsServer</c> AND re-checks <c>IsServer</c> on entry, so it cannot start a
        /// server respawn on a client. <c>RespawnManager.OnPlayerDied</c> subscribes only to the
        /// avatar it instantiated itself, and it retires that avatar the moment the session
        /// starts. <c>VehicleRoot.OnDied</c> ejects and detonates — and is unreachable, because
        /// <c>HealthStateAdapter</c> is only ever built into <c>AvatarStateAdapterSet</c>, so
        /// the only bodies this path restores are player avatars. Everything else on these two
        /// events is presentation: the 3P death/revive animation, the destroyed tint, the power
        /// re-file. <b>A listen host reaches none of it</b> — only non-server player objects
        /// register with the baseline applier, so the host raises Died once, from
        /// <see cref="ApplyDamage"/>, exactly as it always did.</para>
        ///
        /// <para>NOTHING IN THE SIMULATION MAY READ THIS. The asmdef ladder already guarantees
        /// it (<c>Tarsiege.Simulation</c> cannot see this assembly) and no sim-side reader may
        /// be added: this is a display of the server's answer, never an input to anyone's
        /// authority.</para>
        /// </summary>
        /// <param name="previous">
        /// This component's state as captured immediately BEFORE the restore. The crossing is a
        /// comparison, so the caller has to have kept it; passing the post-restore state would
        /// make every announcement a no-op and the seam silently dead again.
        /// </param>
        public void AnnounceReplicatedTransition(in HealthState previous)
        {
            bool wasAlive = previous.Current > 0f;

            // Bit comparison rather than float !=, the same idiom the config check above uses:
            // it is NaN-safe, and a restore that repeats the current value must announce
            // nothing at all — deltas repeat unchanged components constantly.
            if (BitConverter.SingleToInt32Bits(previous.Current) !=
                BitConverter.SingleToInt32Bits(Current))
                Changed?.Invoke(Current, maxHealth);

            // Exclusive by construction: a value cannot cross both ways in one apply, and an
            // apply that crosses neither (a scratch, a repeat) announces no transition. That
            // is what makes this idempotent under a repeated baseline.
            if (wasAlive && !IsAlive) Died?.Invoke(this, default);
            else if (!wasAlive && IsAlive) Revived?.Invoke(this);
        }
    }
}
