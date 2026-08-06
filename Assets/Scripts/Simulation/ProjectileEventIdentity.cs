// C5 milestone 1c. Deterministic identity for projectiles and the events they cause.
//
// SMALLER THAN THE PLAN EXPECTED, because C4 landed first and already ships three of the
// four things the design asked for: SimulationEventStream (the discriminant that stops a
// server sequence 7 and a player sequence 7 colliding on one key), EventOrdinalAllocator
// (one counter per (source, tick, stream, sequence), reset by BeginTick "on replayed ticks
// too" — which is finding F15's answer), and SimulationSpawnedEntityIds (bit-50 spawned
// namespace, replay-stable derivation, owner-salted request sequences; its own comment
// already reserves this discipline for projectiles).
//
// So this file adds only the two derivations C5 needs that C4 had no reason to write, and
// states the one CALLER RULE that makes the landed allocator correct for splash.
//
// EVERYTHING HERE IS DERIVED. Nothing is allocated, counted or stored. A monotonic counter
// is the obvious implementation and it is wrong in one specific, expensive way: replaying
// tick N would allocate different numbers than the first execution, the dedup key would
// change, and a committed event would fire twice — a duplicated kill-feed line no test
// written against a single execution can see.

using System;

namespace Tarsiege.Simulation
{
    public static class ProjectileEventIdentity
    {
        /// <summary>
        /// A projectile's entity id, derived from its shooter and the firing command's
        /// sequence. Same shape and same namespace bit as
        /// <see cref="SimulationSpawnedEntityIds.DeriveDeployable"/> — deliberately, so a
        /// projectile and a deployable cannot be told apart by their id RANGE and nothing
        /// downstream is tempted to infer a type from an id.
        ///
        /// <para><paramref name="pelletIndex"/> is the sub-munition index: a shotgun's
        /// eight pellets are eight entities from one command, and without it they would
        /// all derive the same id.</para>
        /// </summary>
        public static EntityId DeriveProjectile(
            EntityId shooter, ulong commandSequence, ushort pelletIndex)
        {
            ulong hashed = Hash(ProjectileSalt, shooter, commandSequence, pelletIndex, 0UL) & LowMask;
            if (hashed == 0UL) hashed = 1UL;
            return new EntityId(SimulationSpawnedEntityIds.SpawnedNamespace | hashed);
        }

        /// <summary>
        /// The <see cref="PredictionId"/> a client and the server both compute for a
        /// predicted projectile spawn, with no round trip. This is what makes C4's
        /// <c>PredictedArtifactRegistry</c> merge work at all: the two peers arrive at the
        /// same value independently, or the merge is a guess.
        /// </summary>
        public static PredictionId DerivePrediction(
            EntityId shooter, ulong commandSequence, ushort pelletIndex) =>
            new PredictionId(DeriveProjectile(shooter, commandSequence, pelletIndex).Value);

        /// <summary>
        /// A projectile's REQUEST sequence for the lifecycle service.
        ///
        /// <para>It needs its own salt and its own function. Reusing
        /// <see cref="SimulationSpawnedEntityIds.DeriveRequestSequence"/> (salt 1) would
        /// COLLIDE: that function hashes (owner, sequence, tick), so a shooter whose
        /// deploy sequence happens to equal their command sequence on the same tick derives
        /// the identical request sequence for a mine and for a rocket. The lifecycle
        /// service keys idempotence on the sequence ALONE, so the second request would be
        /// swallowed as a duplicate and the rocket would never spawn.</para>
        ///
        /// <para>The tick participates for the reason the deployable version gives: the
        /// same logical request replayed at the same tick dedups, while a new request made
        /// after a rollback restored a counter backwards can never collide with history.</para>
        /// </summary>
        public static ulong DeriveRequestSequence(
            EntityId shooter, ulong commandSequence, ushort pelletIndex, ulong tick)
        {
            ulong hashed = Hash(RequestSalt, shooter, commandSequence, pelletIndex, tick);
            return hashed == 0UL ? 1UL : hashed;
        }

        /// <summary>
        /// The action stream for every event a projectile causes AFTER it leaves the
        /// muzzle — impact, splash, and the deaths they cause.
        ///
        /// <para>The source entity is the PROJECTILE, not the shooter, and the sequence is
        /// the launch command's, tagged <see cref="SimulationEventStream.Projectile"/> —
        /// the member C4 declared for exactly this case ("owned by a projectile after
        /// launch; the launching command's identity is already spent"). Two consequences,
        /// both easy to get backwards:</para>
        /// <list type="bullet">
        /// <item>the shooter's own player-stream sequence stays free for the events the
        /// COMMAND caused, so a shot and its impact cannot collide;</item>
        /// <item>a kill is attributed by the event's PAYLOAD, never by its key — the key's
        /// source for a death is the VICTIM, and confusing the two makes two simultaneous
        /// kills by one shooter collapse onto one key.</item>
        /// </list>
        /// </summary>
        public static ActionStreamId ImpactStream(ulong launchSequence)
        {
            if (launchSequence == 0UL)
                throw new ArgumentOutOfRangeException(
                    nameof(launchSequence),
                    "a zero sequence is the 'every server event is one key' defect " +
                    "SimulationEventStream exists to make unrepresentable");
            return new ActionStreamId(SimulationEventStream.Projectile, launchSequence);
        }

        static ulong Hash(
            byte salt, EntityId shooter, ulong commandSequence, ushort pelletIndex, ulong tick)
        {
            if (shooter.Value == 0UL) throw new ArgumentOutOfRangeException(nameof(shooter));
            if (commandSequence == 0UL) throw new ArgumentOutOfRangeException(nameof(commandSequence));

            var builder = new StateHashBuilder();
            builder.AppendByte(salt);
            builder.AppendUInt64(shooter.Value);
            builder.AppendUInt64(commandSequence);
            builder.AppendUInt16(pelletIndex);
            builder.AppendUInt64(tick);
            return builder.Value;
        }

        const ulong LowMask = SimulationSpawnedEntityIds.SpawnedNamespace - 1UL;

        // THE SALT REGISTRY. Append-only, never renumbered, never reused — a salt is what
        // keeps two derivations over the same (owner, sequence) inputs from landing on one
        // value, so a duplicate here is an identity collision wearing the costume of
        // idempotence.
        //
        //   1  SimulationSpawnedEntityIds.SequenceSalt   deployable request sequence
        //   2  SimulationSpawnedEntityIds.EntitySalt     deployable entity id
        //   3  SceneAuthoredEntityIds.EntitySalt         scene-authored entity id
        //   4  ProjectileEventIdentity.ProjectileSalt    projectile entity id
        //   5  ProjectileEventIdentity.RequestSalt       projectile request sequence
        //
        // An earlier draft of the proposal claimed 3 was free and used it. It is not:
        // SceneAuthoredEntityIds has held it since C2. The claim was checkable and was not
        // checked, which is the only interesting thing about the mistake.

        /// <summary>4 — see the salt registry above.</summary>
        const byte ProjectileSalt = 4;

        /// <summary>5 — see the salt registry above.</summary>
        const byte RequestSalt = 5;
    }
}

// ---------------------------------------------------------------------------------
// THE CALLER RULE — not code, and it matters more than the code
//
// THE ALLOCATOR IS THE ONLY SOURCE OF ORDINALS. The landed EventOrdinalAllocator hands out
// ordinals sequentially per (source, action), and its FIRST ordinal for a new pair is 0 —
// a new slot writes Next = 1 and returns 0. So the emission contract for one impact is:
//
//   1. the IMPACT event is emitted FIRST, from (projectile, ImpactStream(launchSequence)),
//      consuming ordinal 0;
//   2. THEN the canonical target walk emits one damage event per target, each calling
//      TryNext on the SAME (source, action) and receiving 1, 2, ... N in order.
//
// That yields impact 0, targets 1..N with ONE mechanism. An earlier draft said the ordinal
// "IS index + 1", as if the walk computed it — two sources for one number, which agree in
// every test and disagree the first time anything else emits into the same action, and the
// disagreement surfaces as a duplicate or missing kill-feed line after a rollback.
//
//   >>> SplashTargetSet.Enumerator.ExpectedOrdinal is an ASSERTION, never a source of
//   >>> truth: Debug/test level only, asserting allocator-ordinal == index + 1. The value
//   >>> written into a key is always the allocator's.
//
// The canonical-order rule still holds and is still structural — splash damage MUST be
// emitted in canonical §C6 order, one pass, no interleaving with any other event from the
// same (source, action) — because that is what makes the allocator's sequence MEAN the
// canonical order.
//
// PRE-DECLARED FINGERPRINT ATOMS (ledger entry 4):
//   + const ProjectileEventIdentity.LowMask=SimulationSpawnedEntityIds.SpawnedNamespace - 1UL
//   + const ProjectileEventIdentity.ProjectileSalt=4
//   + const ProjectileEventIdentity.RequestSalt=5
// Three lines. No new enum member (SimulationEventStream.Projectile is already surface),
// no codec, no serialized layout — this type is not a state struct and gets no
// state_struct row.
// ---------------------------------------------------------------------------------
