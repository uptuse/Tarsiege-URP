using System;
using System.Collections.Generic;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// Once-per-authoritative-tick avatar gameplay. This is deliberately separate
    /// from the two movement substeps so trigger edges and cooldowns execute once.
    /// </summary>
    public sealed class AvatarGameplaySystem : ISimSystem
    {
        public const uint SystemId = 20;

        readonly AvatarGameplayActorSet _actors;

        public uint StableSystemId => SystemId;
        public SimStage Stage => SimStage.WeaponsAndActions;
        public short OrderWithinStage => 0;

        public AvatarGameplaySystem(AvatarGameplayActorSet actors)
        {
            _actors = actors ??
                throw new ArgumentNullException(nameof(actors));
        }

        public void Tick(in SimContext context)
        {
            for (int i = 0; i < _actors.Count; i++)
            {
                AvatarGameplayActor actor = _actors[i];
                if (!actor.IsActive) continue;

                actor.Energy.Step(
                    context.Time.Tick,
                    (float)context.Time.TickSeconds);
                actor.Packs.StepPack(context.Time);

                // C5 milestone 6: the session's seeded streams reach the weapon through
                // the stepping system, exactly as the tick does. A WeaponDefinition is a
                // ScriptableObject with no session of its own, so this is the only seam
                // that can hand it one without a global.
                actor.Weapons.StepWeaponsAndActions(context.Time, context.Rng, actor.Entity);
            }
        }
    }

    public sealed class AvatarGameplayActor
    {
        public readonly EntityId Entity;
        public readonly PlayerAvatar Avatar;
        public readonly EnergyPool Energy;
        public readonly PackController Packs;

        public readonly WeaponController Weapons;

        public bool IsActive =>
            Avatar != null && Avatar.isActiveAndEnabled;

        public AvatarGameplayActor(EntityId entity, PlayerAvatar avatar)
        {
            Entity = entity;
            Avatar = avatar != null
                ? avatar
                : throw new ArgumentNullException(nameof(avatar));
            Energy = avatar.GetComponent<EnergyPool>();
            Packs = avatar.GetComponent<PackController>();

            Weapons = avatar.GetComponent<WeaponController>();
            if (Energy == null || Packs == null || Weapons == null)
                throw new InvalidOperationException(
                    $"Avatar '{avatar.name}' lacks EnergyPool, PackController, or WeaponController.");
        }
    }

    public sealed class AvatarGameplayActorSet
    {
        readonly List<AvatarGameplayActor> _actors =
            new List<AvatarGameplayActor>(16);

        public int Count => _actors.Count;
        public AvatarGameplayActor this[int index] => _actors[index];

        public bool Register(EntityId entity, PlayerAvatar avatar)
        {
            for (int i = 0; i < _actors.Count; i++)
            {
                if (_actors[i].Entity.Equals(entity) ||
                    ReferenceEquals(_actors[i].Avatar, avatar))
                    return false;
            }

            var actor = new AvatarGameplayActor(entity, avatar);
            int at = _actors.Count;
            for (int i = 0; i < _actors.Count; i++)
            {
                if (_actors[i].Entity.Value > entity.Value)
                {
                    at = i;
                    break;
                }
            }

            _actors.Insert(at, actor);
            return true;
        }

        public bool Unregister(PlayerAvatar avatar)
        {
            for (int i = 0; i < _actors.Count; i++)
            {
                if (!ReferenceEquals(_actors[i].Avatar, avatar)) continue;
                _actors.RemoveAt(i);
                return true;
            }
            return false;
        }

        public void PruneDestroyed()
        {
            for (int i = _actors.Count - 1; i >= 0; i--)
                if (_actors[i].Avatar == null) _actors.RemoveAt(i);
        }

        public void ReleaseAll() => _actors.Clear();
    }
}
