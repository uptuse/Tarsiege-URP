using System;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege
{
    /// <summary>
    /// The launch-track base-defense wave's one bound projectile spawn for shooters that
    /// are NOT avatars — today the turrets, base-authored and deployed alike.
    ///
    /// <para><b>Why a second call site exists at all.</b>
    /// <c>PackController.TrySpawnBoundProjectile</c> is the avatar's version and does two
    /// things: it mints identity through <see cref="ProjectileEventIdentity"/>, and it
    /// ENROLS the resulting projectile in <c>PackControllerState</c> so the shooter's live
    /// set is captured and restored. A turret must do the first and must never do the
    /// second — <c>PackControllerState</c> is a governed, codec'd, protocol-frozen struct
    /// (A2-006, <c>config.tsv</c> state_struct row) whose per-owner projectile array is
    /// sized for players, and putting a turret's shots in it would be a protocol-surface
    /// change wearing a bug fix's costume. So this type is the SHARED HALF, extracted
    /// rather than copied, and the half it deliberately omits is the capture.</para>
    ///
    /// <para><b>The identity is the same identity.</b> Both callers derive through
    /// <see cref="ProjectileEventIdentity.DeriveProjectile"/> (salt 4) and
    /// <see cref="ProjectileEventIdentity.DeriveRequestSequence"/> (salt 5), so a turret's
    /// shot and an avatar's shot cannot collide and cannot disagree about how one is
    /// derived. The separation that makes that safe is in the INPUT SPACE, not in hash
    /// luck: a turret's shooter id carries bit 49 (scene-authored) or bit 50
    /// (simulation-spawned deployable) and an avatar's allocates upward from bit 48, so no
    /// (shooter, sequence) pair is reachable from both sides. That is the same argument
    /// <c>SimulationHostBootstrap.RegisterRuntimeSpawnedEntity</c> makes for vehicles.
    /// <c>L2TurretProjectileIdentityTests</c> pins the agreement.</para>
    ///
    /// <para><b>Placement before the spawn, not after.</b> The position is declared through
    /// <see cref="IAuthoritativeSpawnPlacement"/> BEFORE <c>Apply</c>, because
    /// <c>NetworkObject.Spawn()</c> serialises the transform it finds at the call and a
    /// move made one statement later arrives on a remote client as an interpolated
    /// teleport from the world origin. The <c>finally</c> is not defensive tidiness: a
    /// refused or duplicate-swallowed request must not leave a stale muzzle for whatever
    /// spawns next.</para>
    ///
    /// <para>Refuses BY NAME and never throws on a reachable state. A refusal is a lost
    /// shot the caller can log; only a broken composition (a spawn the service accepted
    /// whose instance nothing can resolve) is an exception.</para>
    /// </summary>
    public static class BoundProjectileSpawn
    {
        /// <summary>
        /// Refusal code for the one reachable non-failure: the lifecycle service swallowed
        /// the request as a duplicate and the entity it named is already gone. Reachable
        /// after a rollback across the shot followed by a replay of the same tick.
        /// </summary>
        public const string RequestAlreadySpent = "projectile.request_already_spent";

        /// <summary>
        /// Mints identity for one shot, declares where it lands, asks the lifecycle
        /// service, and hands back the resolved instance.
        /// </summary>
        /// <param name="lifecycle">The session's lifecycle service. Required.</param>
        /// <param name="resolver">The session's instance resolver. Required.</param>
        /// <param name="shooter">
        /// The SHOOTER's durable entity id — a turret's, not a player's. Must be non-zero;
        /// an unbound composition has nothing to derive from and must not reach here.
        /// </param>
        /// <param name="launchSequence">
        /// The next number in THIS shooter's own launch sequence. Must be non-zero and
        /// must have been consumed by the caller before the call, so a refused shot still
        /// spends its number — a sequence that rewinds on refusal is a sequence two shots
        /// can share.
        /// </param>
        /// <param name="pelletIndex">Sub-munition index; 0 for one body per shot.</param>
        /// <param name="tick">The authoritative tick the request is stamped with.</param>
        /// <param name="contentValue">
        /// The firing weapon's PROTOCOL id (<see cref="WeaponTypeIds"/>), which is what
        /// <c>ProjectileCatalog</c> keys the backend catalog by.
        /// </param>
        public static bool TrySpawn(
            IEntityLifecycle lifecycle,
            IEntityInstanceResolver resolver,
            EntityId shooter,
            ulong launchSequence,
            ushort pelletIndex,
            ulong tick,
            uint contentValue,
            Vector3 position,
            Quaternion rotation,
            out GameObject instance,
            out EntityId entity,
            out string refusal)
        {
            instance = null;
            entity = default;
            refusal = string.Empty;

            if (lifecycle == null) throw new ArgumentNullException(nameof(lifecycle));
            if (resolver == null) throw new ArgumentNullException(nameof(resolver));
            if (shooter.Value == 0UL)
                throw new ArgumentOutOfRangeException(nameof(shooter));
            if (launchSequence == 0UL)
                throw new ArgumentOutOfRangeException(nameof(launchSequence));
            if (contentValue == 0U)
                throw new ArgumentOutOfRangeException(nameof(contentValue));

            EntityId derived = ProjectileEventIdentity.DeriveProjectile(
                shooter, launchSequence, pelletIndex);

            var placement = resolver as IAuthoritativeSpawnPlacement;
            EntityLifecycleResult applied;
            if (placement != null) placement.SetNextSpawnPlacement(position, rotation);
            try
            {
                applied = lifecycle.Apply(
                    new EntityLifecycleRequest(
                        EntityLifecycleKind.Spawn,
                        derived,
                        null,
                        new StableContentId(contentValue),
                        new SimTick(tick),
                        ProjectileEventIdentity.DeriveRequestSequence(
                            shooter, launchSequence, pelletIndex, tick)));
            }
            finally
            {
                if (placement != null) placement.ClearNextSpawnPlacement();
            }

            if (!applied.Applied && !applied.WasDuplicate)
            {
                refusal = applied.RejectionCode;
                return false;
            }

            if (!resolver.TryResolve(derived, out IEntityLifecycleInstance resolved) ||
                !(resolved is Component component))
            {
                // A duplicate request whose entity is gone is a real, reachable state and
                // not a broken composition — the same case PackController names. Refuse by
                // name; a lost shot that says so is recoverable where a thrown composition
                // error is a latched fatal.
                if (applied.WasDuplicate)
                {
                    refusal = RequestAlreadySpent;
                    return false;
                }

                throw new InvalidOperationException(
                    "A spawned projectile has no resolvable lifecycle instance; " +
                    "the session composition is broken.");
            }

            GameObject go = component.gameObject;
            go.transform.SetPositionAndRotation(position, rotation);
            instance = go;
            entity = derived;
            return true;
        }
    }
}
