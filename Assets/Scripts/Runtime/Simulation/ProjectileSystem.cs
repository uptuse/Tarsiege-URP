using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// C5 milestone 5. Advances every bound projectile once per authoritative tick at
    /// <see cref="SimStage.ProjectilesAndCollisions"/> — the stage that has carried this
    /// name since the pipeline was sealed and has had nothing in it until now.
    ///
    /// <para><b>THE ITERATION ORDER, and why it is the order it is.</b> Two projectiles
    /// that damage the same target in one tick must resolve in an order both peers agree
    /// on — the same argument <c>DamageResolution</c> makes one level up. The order here
    /// is <b>shooter EntityId ascending, then projectile EntityId ascending</b>:
    /// <c>AvatarGameplayActorSet</c> is already maintained entity-ascending, and each
    /// shooter's projectile list is maintained EntityId-ascending by its
    /// <c>PackController</c>. Neither depends on spawn order, which is exactly what a
    /// rollback perturbs.</para>
    ///
    /// <para>PROJECTILE_COLLECTION_CAPTURE.md §3 states the rule as one flat
    /// EntityId-ascending walk. This is that walk, grouped by owner, and the grouping is
    /// deliberate: the per-shooter array is the ONE list of a projectile, so capture
    /// order, hash order and tick order are the same array read three times and cannot
    /// drift. A second, flat, system-level list would be a second source of truth for the
    /// same set — and the failure it produces (a projectile in one structure and not the
    /// other) is precisely what §1 rejected the system-level home to avoid.</para>
    ///
    /// <para><b>The tick that flows into state and events is
    /// <c>context.Time.Tick</c></b>, the EXECUTING tick.
    /// <c>SimulationHost.Advance</c> commits its own <c>_tick</c> only after the whole
    /// pipeline succeeds, so a system that read the host's <c>CurrentTick</c> would be
    /// one tick behind for the entire pipeline. Nothing here reads
    /// <c>SimTickScope</c> either — it is a diagnostic, and deriving state from it would
    /// make it something else.</para>
    /// </summary>
    public sealed class ProjectileSystem : ISimSystem
    {
        public const uint SystemId = 21;

        readonly AvatarGameplayActorSet _actors;

        public uint StableSystemId => SystemId;
        public SimStage Stage => SimStage.ProjectilesAndCollisions;
        public short OrderWithinStage => 0;

        /// <summary>Bound projectiles stepped since bind. Diagnostic; the lists are the authority.</summary>
        public long SteppedProjectileCount { get; private set; }

        public ProjectileSystem(AvatarGameplayActorSet actors) =>
            _actors = actors ?? throw new ArgumentNullException(nameof(actors));

        public void Tick(in SimContext context)
        {
            if (context.Stage != SimStage.ProjectilesAndCollisions)
                throw new InvalidOperationException(
                    "The projectile system received the wrong pipeline stage.");

            for (int i = 0; i < _actors.Count; i++)
            {
                AvatarGameplayActor actor = _actors[i];
                PackController packs = actor.Packs;
                if (packs == null) continue;
                SteppedProjectileCount += packs.StepProjectiles(context.Time);
            }
        }
    }
}
