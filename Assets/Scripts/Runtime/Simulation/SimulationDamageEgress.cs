using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege
{
    /// <summary>
    /// C5 milestone 4 — how damage and death LEAVE the tick.
    ///
    /// <para>Before this milestone <c>Health.ApplyDamage</c> raised two static
    /// <see cref="GameEvents"/> directly (<c>RaiseDamageDealt</c>, <c>RaiseObjectDestroyed</c>).
    /// That was legal while every damage path ran in <c>Update</c>; milestone 5 moved the
    /// projectile into the tick and made it a §C5 layer violation the host latches fatal
    /// on. The destination is NOT "somewhere outside the tick": it is the commit window
    /// the C4 adapter already owns. <c>Health</c> emits the two LANDED committed event
    /// types into the log, and <c>CommitAdapterSystem</c> raises the same two statics at
    /// <see cref="SimStage.CommitConfirmedEffects"/> inside
    /// <c>SimTickScope.EnterCommitWindow()</c> — the crossing the guard already sanctions.
    /// No sixth event type is introduced; the five landed types cover this milestone.</para>
    ///
    /// <para><b>THE TICK, AND WHY IT COMES FROM HERE.</b> <c>SimulationHost.Advance</c>
    /// commits <c>_tick</c> only after the whole pipeline succeeds, so the host's
    /// <c>CurrentTick</c> is the PREVIOUS tick while systems run and the EXECUTING tick is
    /// <c>_tick.Next()</c>, which reaches systems as <c>context.Time.Tick</c>. That is the
    /// value <see cref="OpenTick"/> stamps and the only value this type ever reports —
    /// exactly the <c>WeaponController._stepTick</c> pattern, stamped once at the top of a
    /// step rather than read per call. It is NEVER <c>SimTickScope</c> (a diagnostic whose
    /// own file argues its legitimacy from "no branch of any tick depends on it") and never
    /// the host's committed <c>CurrentTick</c>.</para>
    ///
    /// <para><b>WHY A WINDOW AND NOT AN AMBIENT.</b> <c>Health</c> is not a stepped system,
    /// so it cannot stamp its own tick; and MIGRATION_PLAN §6's ruling forbids it reading a
    /// host-published global. So the window is opened and closed BY THE PIPELINE — see
    /// <c>DamageEgressWindowSystem</c> (stage 1) and <c>DeathStateCommitSystem</c> (stage 7,
    /// which closes it after the last stage that can produce damage) — and reaches
    /// <c>Health</c> by injection at bind. Damage applied outside those stages sees a closed
    /// window, reports tick 0, and takes the legacy direct-raise path, which is legal
    /// outside a tick and is what unbound compositions have always done.</para>
    ///
    /// <para><b>THE EDITOR-ONLY GUARD, RECORDED.</b> <c>GameEvents.RequireOutsideSimulationTick</c>
    /// is wrapped in <c>#if UNITY_EDITOR</c>. A player build therefore does NOT throw on the
    /// pre-milestone raise — it silently crosses a boundary the design forbids. The latch
    /// this milestone closes is an EDITOR-ONLY SYMPTOM of a defect that ships. Whether the
    /// guard itself should also exist in players is a separate question and deliberately not
    /// this milestone's change.</para>
    /// </summary>
    public interface ISimulationDamageEgress
    {
        /// <summary>True only while the pipeline is between stage 1 and the end of stage 7.</summary>
        bool IsOpen { get; }

        /// <summary>The EXECUTING tick while <see cref="IsOpen"/>; tick 0 otherwise.</summary>
        SimTick ExecutingTick { get; }

        /// <summary>True when this egress can actually record events (a router is bound).</summary>
        bool CanEmit { get; }

        /// <summary>
        /// D-3 M4 (F17 pair). True only while the pipeline is executing a tick THIS PEER IS
        /// THE AUTHORITY FOR — the one condition under which <c>DespawnExecutionSystem</c>
        /// will later remove a committed-despawn body. <c>Health.ApplyDamage</c> reads it to
        /// decide whether its removal is DEFERRED into the commit-window discipline or taken
        /// immediately, and the answer comes from the PIPELINE for the same reason
        /// <see cref="ExecutingTick"/> does: <c>Health</c> is not a stepped system and may
        /// not read a host global (MIGRATION_PLAN §6).
        ///
        /// <para>False outside a tick, false during replay, false on a predicting peer, and
        /// false in an eventless or unbound composition — every case in which nothing would
        /// ever come back to remove the body. That is the whole boundary, and it is why
        /// deleting <c>Health</c>'s immediate <c>Destroy</c> does not strand a Drone, a
        /// Dep_Mine or a Dep_Satchel at 0 hp forever.</para>
        /// </summary>
        bool DefersDespawn { get; }

        /// <summary>
        /// Record §C5 layer-3 <c>DamageDealt</c>. Returns false when the event could not be
        /// recorded, and a false return means the caller must NOT assume the presentation
        /// happened — <c>Health</c> treats it as "this damage did not leave through the
        /// commit channel" and says so rather than silently losing a hit marker.
        /// </summary>
        bool TryEmitDamageDealt(EntityId victim, Vector3 hitPoint, float amount, bool lethal);

        /// <summary>Record §C5 layer-3 <c>ObjectDestroyed</c>. Key source is the VICTIM.</summary>
        bool TryEmitObjectDestroyed(EntityId victim, EntityId attacker, in DamageInfo info);

        /// <summary>Bind a <see cref="Health"/> to the stable identity the session gave it.</summary>
        void BindHealth(EntityId entity, Health health);

        /// <summary>Drop a binding; idempotent.</summary>
        void UnbindHealth(Health health);
    }

    /// <summary>
    /// The one production implementation. Presentation-classified throughout: nothing here
    /// is captured, restored or hashed — the committed-event log downstream argues the same
    /// classification for the same reason (§C6: a layer-3 effect that fed back into
    /// simulation state would not be layer 3).
    /// </summary>
    public sealed class SimulationDamageEgress : ISimulationDamageEgress
    {
        [SimField(SimFieldClass.Presentation)]
        readonly SimulationEventRouter _router;
        [SimField(SimFieldClass.Presentation)]
        readonly IAuthoritativeLifecycleOrdering _lifecycleOrdering;
        [SimField(SimFieldClass.Presentation)]
        readonly ISimDiagnostics _diagnostics;
        [SimField(SimFieldClass.Presentation)]
        readonly Dictionary<ulong, Health> _bound = new Dictionary<ulong, Health>();
        [SimField(SimFieldClass.Presentation)]
        readonly List<ulong> _boundOrder = new List<ulong>();

        [SimField(SimFieldClass.TickScratch)]
        SimTick _tick;
        [SimField(SimFieldClass.TickScratch)]
        bool _open;
        [SimField(SimFieldClass.TickScratch)]
        bool _defersDespawn;

        [SimField(SimFieldClass.Presentation)]
        long _damageEvents;
        [SimField(SimFieldClass.Presentation)]
        long _destroyedEvents;
        [SimField(SimFieldClass.Presentation)]
        long _refusedEvents;
        [SimField(SimFieldClass.Presentation)]
        long _releasedIdentities;
        [SimField(SimFieldClass.Presentation)]
        long _unknownReleases;

        /// <param name="router">
        /// The session's one <see cref="ISimEventSink"/>. Null in a bound-but-eventless
        /// composition (the 4-argument <c>BindSession</c> overload), where
        /// <see cref="CanEmit"/> is false and every <c>Health</c> keeps the legacy raise —
        /// fail-closed by saying so, not by absorbing the work.
        /// </param>
        /// <param name="diagnostics">
        /// D-8. Where a lifecycle-ordering refusal is REPORTED before it is thrown. Null in
        /// every composition that carries no diagnostics sink, and null is not a downgrade:
        /// the refusal still throws, so a session without a sink loses the COUNT and never
        /// the fail-closed behaviour.
        /// </param>
        public SimulationDamageEgress(
            SimulationEventRouter router,
            IAuthoritativeLifecycleOrdering lifecycleOrdering = null,
            ISimDiagnostics diagnostics = null)
        {
            _router = router;
            _lifecycleOrdering = lifecycleOrdering;
            _diagnostics = diagnostics;
        }

        public bool IsOpen => _open;
        public SimTick ExecutingTick => _open ? _tick : default;
        public bool CanEmit => _router != null;

        public bool EnforcesLifecycleOrdering => _lifecycleOrdering != null;

        public bool DefersDespawn => _open && _defersDespawn;

        /// <summary>Committed <c>DamageDealt</c> events recorded since bind. Diagnostic.</summary>
        public long DamageEventCount => _damageEvents;

        /// <summary>Committed <c>ObjectDestroyed</c> events recorded since bind. Diagnostic.</summary>
        public long ObjectDestroyedEventCount => _destroyedEvents;

        /// <summary>Emissions the log or the allocator refused, by any reason. Diagnostic.</summary>
        public long RefusedEventCount => _refusedEvents;

        /// <summary>Healths carrying simulation identity in this session. Diagnostic.</summary>
        public int BoundHealthCount => _boundOrder.Count;

        /// <summary>
        /// Opened by <c>DamageEgressWindowSystem</c> at stage 1 with the pipeline's own
        /// <c>context.Time.Tick</c>. Tick 0 is the "no tick" sentinel and cannot open a
        /// window — the host never executes it, so seeing it means the context is not the
        /// pipeline's.
        /// </summary>
        /// <param name="defersDespawn">
        /// D-3 M4. Whether <c>DespawnExecutionSystem</c> will run for this tick — i.e.
        /// whether this peer is the AUTHORITY and the tick is not a replay. It DEFAULTS TO
        /// FALSE on purpose: a caller that does not state authority gets the pre-M4
        /// behaviour (immediate removal), because the failure mode worth being loud about is
        /// a body nothing ever removes, not a body removed a tick early.
        /// </param>
        public void OpenTick(SimTick tick, bool defersDespawn = false)
        {
            if (tick.Value == 0UL)
                throw new ArgumentOutOfRangeException(
                    nameof(tick), "tick 0 is the 'no tick' sentinel; the pipeline never executes it");
            _tick = tick;
            _open = true;
            _defersDespawn = defersDespawn;

            // THE TOMBSTONE RING'S CLOCK, advanced from the pipeline's own tick and from
            // nowhere else. This is the only site in the unbind path that has a tick at all:
            // OnDisable fires at end-of-frame with no context, so a tombstone stamped there
            // would have to invent an age. Stamping it from a wall clock instead would be the
            // §C16 circularity D-2 spent a bundle removing from the ingress path.
            HealthTombstones.Advance(tick);
        }

        /// <summary>Closed by <c>DeathStateCommitSystem</c> after the last damage stage.</summary>
        public void CloseTick()
        {
            _open = false;
            _tick = default;
            _defersDespawn = false;
        }

        public void BindHealth(EntityId entity, Health health)
        {
            if (health == null) throw new ArgumentNullException(nameof(health));
            if (entity.Value == 0UL)
                throw new ArgumentOutOfRangeException(
                    nameof(entity), "a Health with no stable identity cannot emit a committed event");

            if (_bound.TryGetValue(entity.Value, out Health existing) && existing == health) return;

            // D-8 FIRST, AND THE ORDER IS THE ATOMICITY. TryBegin is the only step here
            // that can refuse, and it refuses by throwing. Asking it before the maps are
            // touched is what makes this method all-or-nothing: a refusal now leaves the
            // egress exactly as it found it. Before this, the refusal fired between the
            // map write and BindSimulationEgress, so `_bound` was left carrying an entity
            // whose Health had never been told its own identity — and the death-state
            // walk reads BoundEntitiesAscending and then that Health's BoundEntity, so it
            // would have resolved a listed entity to id 0.
            // RESERVED, and this is the one call site in the session that says so. Everything
            // that binds a Health here is an identity the roster or the map bounds — 64
            // avatars, 25 scene-authored healths — never a rate of fire, and a refusal here
            // is a player who cannot join or an avatar registered half-way. The lifecycle
            // backend keeps the contended default, because a projectile refused a slot is one
            // dropped round. Deployables and vehicles reach this method on an entity the
            // backend already began, so TryBegin finds their slot and is idempotent: they
            // spend backend capacity, never the reserve.
            if (_lifecycleOrdering != null &&
                !_lifecycleOrdering.TryBegin(
                    entity, LifecycleAdmission.Reserved, out SimDiagnosticCode orderingCode))
                throw OrderingFailure(entity, "begin", orderingCode);

            if (!_bound.ContainsKey(entity.Value)) InsertOrdered(entity.Value);
            _bound[entity.Value] = health;
            health.BindSimulationEgress(this, entity.Value);
        }

        public void UnbindHealth(Health health)
        {
            if (health == null) return;
            ulong entity = health.BoundEntity;
            if (entity == 0UL) return;
            if (_bound.TryGetValue(entity, out Health existing) && existing != health) return;
            _bound.Remove(entity);
            _boundOrder.Remove(entity);
        }

        /// <summary>
        /// THE PLAYER LEFT WHILE ALIVE. Drops the binding and completes the identity's D-8
        /// lifecycle in one step, because doing either one alone is a bug.
        ///
        /// <para><b>The leak this closes.</b> A player who DIES walks the whole declared
        /// chain — final state, committed effects, despawn — so their slot retires and the
        /// respawn reuses it at the next generation; death/respawn was already steady-state.
        /// A player who DISCONNECTS walked none of it: <c>UnregisterAvatar</c> dropped the
        /// colliders, the command route and the actors, and left an identity the guard still
        /// believed was LIVE. A live generation is never evictable — deliberately, that is
        /// what makes reclaim safe — so the slot was gone for the life of the process. At 64
        /// players with a full roster turnover every 20 minutes that is one slot every 19 s:
        /// beyond a single playtest, and squarely inside a weekend of uptime.</para>
        ///
        /// <para><b>Why a synthetic despawn rather than a "forget this identity" door.</b> A
        /// disconnecting player HAS left the world; completing their lifecycle describes what
        /// happened, and the retired slot it leaves is indistinguishable from the one a real
        /// despawn leaves — including still refusing a later emission on that generation. A
        /// forget-door would be a way to make a LIVE identity vanish without walking the
        /// chain, which is precisely the surface that could erase an ordering violation in
        /// flight. <c>TryReleaseIdentity</c> walks; it cannot jump.</para>
        ///
        /// <para><b>Unbind first, then release, and the order is the point.</b> Between the
        /// two steps the identity would otherwise be retired but still listed in
        /// <see cref="BoundEntitiesAscending"/>, and the death-state walk reads that list and
        /// calls <see cref="RequireFinalState"/> — which, on a slot already at Despawn, is a
        /// refusal, and a refusal there THROWS. Dropping the binding first means nothing can
        /// reach the identity after it is complete.</para>
        ///
        /// <para><b>It does not throw, and that is not a softened guard.</b> Release is not an
        /// emission — there is no ordering to violate in "this entity is gone" — so an
        /// identity the table does not hold (already reclaimed, or never begun, as on a
        /// PredictingOwner session where nothing binds) is a counted no-op. Every genuine
        /// EMISSION path is untouched: <see cref="RequireFinalState"/>,
        /// <see cref="RequireCommittedEffects"/> and <see cref="RequireDespawn"/> still refuse
        /// an unknown identity and still throw, and an out-of-order despawn is still refused.
        /// Throwing from here would also mean throwing out of a disconnect handler, turning
        /// one player's departure into everybody's fatal — the exact blast radius the avatar
        /// registration unwind was written to remove.</para>
        /// </summary>
        /// <returns>True when a live identity was completed by this call. False when there
        /// was nothing to complete — no binding, or a chain some other path already finished
        /// (the player who disconnects in the same tick they die).</returns>
        public bool ReleaseBoundIdentity(Health health)
        {
            if (health == null) return false;
            ulong entity = health.BoundEntity;
            if (entity == 0UL) return false;
            if (_bound.TryGetValue(entity, out Health existing) && existing != health)
                return false;

            _bound.Remove(entity);
            _boundOrder.Remove(entity);

            // THE HEALTH'S OWN IDENTITY GOES TOO, through the sanctioned second unbind site
            // (R27 §2(b) — the tombstone is written at BOTH, because the commit drain cannot
            // tell which route an identity vanished by). Dropping the map without this would
            // strand a RECYCLED NetworkObject: `BindHealthIdentity` refuses to rebind a Health
            // that still carries an id, so the avatar would come back registered everywhere
            // except here, silently, for the rest of its life. Re-recording the same
            // tombstone is an in-place overwrite and entity 0 is ignored, so the OnDisable
            // that follows a destroy is a no-op rather than a duplicate.
            health.UnbindSimulationEgress();

            if (_lifecycleOrdering == null) return false;

            var id = new EntityId(entity);
            if (!_lifecycleOrdering.TryGetCurrent(id, out _, out byte ordinal))
            {
                _unknownReleases++;
                return false;
            }
            if (ordinal == (byte)3) return false;   // already complete; nothing owed

            if (!_lifecycleOrdering.TryReleaseIdentity(id, out SimDiagnosticCode code))
            {
                // Reported, never absorbed silently and never rethrown as a host fatal: the
                // only way to get here is a table that stopped holding the identity between
                // the two calls above, which is bookkeeping, not an ordering violation a
                // player caused.
                if (_diagnostics != null)
                {
                    _diagnostics.Counter(SimMetrics.LifecycleOrderingViolations, 1L);
                    _diagnostics.Trace(SimMetrics.LifecycleOrderingViolations, id, (long)code);
                }
                _unknownReleases++;
                return false;
            }

            _releasedIdentities++;
            return true;
        }

        /// <summary>Live identities completed by a disconnect rather than a despawn. Diagnostic.</summary>
        public long ReleasedIdentityCount => _releasedIdentities;

        /// <summary>Releases that found no identity to complete. Diagnostic.</summary>
        public long UnknownReleaseCount => _unknownReleases;



        public bool HasCompletedDespawn(EntityId entity)
        {
            return _lifecycleOrdering != null &&
                   _lifecycleOrdering.TryGetCurrent(
                       entity, out _, out byte ordinal) &&
                   ordinal == 3;
        }

        public void RequireFinalState(EntityId entity)
        {
            if (_lifecycleOrdering != null &&
                !_lifecycleOrdering.TryEmitFinalState(entity, out SimDiagnosticCode code))
                throw OrderingFailure(entity, "final-state", code);
        }

        public void RequireCommittedEffects(EntityId entity)
        {
            if (_lifecycleOrdering != null &&
                !_lifecycleOrdering.TryEmitCommittedEffects(entity, out SimDiagnosticCode code))
                throw OrderingFailure(entity, "committed-effects", code);
        }

        public void RequireDespawn(EntityId entity)
        {
            if (_lifecycleOrdering != null &&
                !_lifecycleOrdering.TryEmitDespawn(entity, out SimDiagnosticCode code))
                throw OrderingFailure(entity, "despawn", code);
        }

        /// <summary>
        /// D-8's ONE refusal site. It REPORTS AND THEN THROWS, and the order is the whole
        /// design: the report runs while the exception object is being built, so it cannot
        /// be skipped by a caller and cannot be reached by a catch.
        ///
        /// <para><b>The throw is unchanged and stays unchanged.</b>
        /// <c>LifecycleOrderingPolicy</c> is fail-closed by construction — it
        /// validates emission order and never silently buffers or reorders — and a
        /// diagnostic that softened it into a counted tolerance would be the
        /// "fix the latched fatal by catching it" move the contract forbids. What was
        /// missing was not leniency; it was a NUMBER. Before this, the only trace of an
        /// ordering violation was a stack trace, so a run could not say how many it took or
        /// on which entity, and <see cref="SimDiagnosticCode.DespawnOrderingViolation"/> —
        /// member 26 since v7 — named a condition nothing ever reported.</para>
        ///
        /// <para><b>Two channels, one id, deliberately.</b> <see cref="ISimDiagnostics"/>
        /// separates <c>Counter</c> (how many) from <c>Trace</c> (which entity, what value),
        /// and both are the same FACT here, so the same
        /// <see cref="SimMetrics.LifecycleOrderingViolations"/> number names it in both.
        /// Opening a second id space for one member would be a registry invented for a
        /// single row — the counter says the session hit ordering violations, the trace says
        /// which identity and which code, and neither is derivable from the other.</para>
        ///
        /// <para>The registered §C13 spelling is NOT retyped here. It is
        /// <c>despawn_ordering_violation</c> in <c>Tools/boundary/a2/reason-codes.tsv</c>,
        /// reached through <see cref="SimDiagnosticCodes.ToRegisteredCode"/> by whatever
        /// writes the trace; this site reports the CODE, which is the D-0 discipline
        /// ("name the diagnostic, derive the spelling").</para>
        /// </summary>
        InvalidOperationException OrderingFailure(
            EntityId entity,
            string stage,
            SimDiagnosticCode code)
        {
            if (_diagnostics != null)
            {
                _diagnostics.Counter(SimMetrics.LifecycleOrderingViolations, 1L);
                _diagnostics.Trace(SimMetrics.LifecycleOrderingViolations, entity, (long)code);
            }

            return new InvalidOperationException(
                $"D-8 lifecycle ordering refused {stage} for entity {entity.Value}: {code}.");
        }

        /// <summary>
        /// Bound Healths in ASCENDING ENTITY ORDER. The death-state system iterates this,
        /// and the order is the §C6 canonical one rather than a dictionary's, because "who
        /// committed first" is observable through the event ordinals.
        /// </summary>
        public IReadOnlyList<ulong> BoundEntitiesAscending => _boundOrder;

        public bool TryGetBound(ulong entity, out Health health) =>
            _bound.TryGetValue(entity, out health);

        public bool TryEmitDamageDealt(EntityId victim, Vector3 hitPoint, float amount, bool lethal)
        {
            if (!_open || _router == null || victim.Value == 0UL) return false;

            // Damage is clamped into the payload's unsigned centi-units. A negative or
            // NaN amount is a caller defect, not a wire value to invent a shape for.
            if (float.IsNaN(amount) || amount < 0f) amount = 0f;
            double centi = Math.Round((double)amount * 100d, MidpointRounding.AwayFromZero);
            if (centi > uint.MaxValue) centi = uint.MaxValue;

            if (!TryAllocate(victim, out SimulationEventKey key)) return false;

            byte[] payload = SimulationEventPayloads.Encode(
                new SimulationEventPayloads.DamageDealtPayload(
                    victim,
                    ProjectileState.ToMillimetres(hitPoint.x),
                    ProjectileState.ToMillimetres(hitPoint.y),
                    ProjectileState.ToMillimetres(hitPoint.z),
                    (uint)centi,
                    lethal));

            return Record(key, SimulationEventType.DamageDealt, payload, ref _damageEvents);
        }

        public bool TryEmitObjectDestroyed(EntityId victim, EntityId attacker, in DamageInfo info)
        {
            if (!_open || _router == null || victim.Value == 0UL) return false;
            if (!TryAllocate(victim, out SimulationEventKey key)) return false;

            byte[] payload = SimulationEventPayloads.Encode(
                new SimulationEventPayloads.ObjectDestroyedPayload(
                    victim,
                    attacker.Value,
                    ProjectileState.ToMillimetres(info.hitPoint.x),
                    ProjectileState.ToMillimetres(info.hitPoint.y),
                    ProjectileState.ToMillimetres(info.hitPoint.z),
                    (byte)info.type,
                    (byte)info.sourceTeam,
                    info.selfInflicted));

            return Record(key, SimulationEventType.ObjectDestroyed, payload, ref _destroyedEvents);
        }

        /// <summary>
        /// THE KEY, and the two choices in it.
        ///
        /// <para><b>Source is the VICTIM</b>, per MIGRATION_PLAN §2.1: <c>GameEvents.ObjectDestroyed</c>
        /// is <c>(victim, killingBlow)</c>, and keying on the killer instead would collide two
        /// simultaneous kills by one shooter on one key.</para>
        ///
        /// <para><b>Stream is ServerAuthoritative with the EXECUTING TICK as its sequence.</b>
        /// Damage resolution has no player command behind it by the time it reaches
        /// <c>Health</c> — the launching command's identity is already spent — and the slot
        /// may not be zero (<c>ActionStreamId</c> refuses it, which is the whole point of the
        /// tag). The tick is nonzero for every tick the host executes, is identical on every
        /// peer resolving the same tick, and combines with the allocator's per-(source,action)
        /// ordinal to give one victim's damage and death distinct keys in one tick.</para>
        /// </summary>
        bool TryAllocate(EntityId victim, out SimulationEventKey key)
        {
            key = default;
            var action = new ActionStreamId(
                SimulationEventStream.ServerAuthoritative, _tick.Value);
            if (_router.TryAllocateKey(victim, action, out key, out _))
                return true;
            _refusedEvents++;
            return false;
        }

        bool Record(SimulationEventKey key, ushort eventType, byte[] payload, ref long counter)
        {
            _router.Emit(new SimulationEvent(
                key, eventType, SimulationEffectLayer.CommittedEffect, payload));

            // The router's outcome is checked rather than assumed: a rejected event is a
            // kill-feed line that will never appear, and "recorded" must not mean "handed
            // to something that dropped it".
            if (!_router.LastOutcome.Accepted)
            {
                _refusedEvents++;
                return false;
            }

            counter++;
            return true;
        }

        void InsertOrdered(ulong entity)
        {
            int index = _boundOrder.BinarySearch(entity);
            _boundOrder.Insert(index < 0 ? ~index : index, entity);
        }
    }
}
