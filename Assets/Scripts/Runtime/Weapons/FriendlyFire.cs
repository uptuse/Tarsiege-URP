using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Damage-time friendly-fire gate for AI shooters.
    ///
    /// Friendly fire is deliberate in this game: players splash their own team,
    /// and self-damage powers the disc jump. So this gate is deliberately narrow —
    /// it suppresses damage only when the *source is AI-controlled* (a base or
    /// deployed turret, an autonomous flyer, or a bot avatar including one driving
    /// a vehicle) and the victim is on that same team. Player-sourced damage and
    /// every environmental source (landing damage, world-bounds kills, respawn)
    /// are untouched, because those never route through the weapon damage sites
    /// that call this.
    ///
    /// The AI already carries hold-fire heuristics — <c>TurretBrain.MinSafeRange</c>
    /// and <c>FriendlyFireRisk</c>, <c>TargetFilter.FriendlyInFireLane</c> — but
    /// those predict the impact point *before* pulling the trigger, so they cannot
    /// cover lead error, projectile travel time, a ballistic arc clipping the
    /// shooter's own parapet, or point-blank duels under the 8 m lane floor. Those
    /// gaps are what put "Alpha Plasma Turret killed Alpha bot Nomad-1" and
    /// "Beta Mortar Turret destroyed by Beta Mortar Turret" in the kill feed
    /// (playtest F0020/F0021). This is the backstop that makes "AI never kills its
    /// own team" true rather than likely.
    ///
    /// Only damage is gated; impulse is left alone, so blasts still shove
    /// teammates exactly as they did before.
    /// </summary>
    public static class FriendlyFire
    {
        /// <summary>
        /// True when an AI shooter on <paramref name="victim"/>'s own team fired
        /// this shot, and the victim must therefore take no damage from it.
        /// Single-hit paths call this directly; splash resolves
        /// <see cref="IsAiControlled"/> once and uses the overload below.
        /// </summary>
        public static bool BlocksDamage(GameObject source, Team sourceTeam, Health victim) =>
            BlocksDamage(IsAiControlled(source), sourceTeam, victim);

        /// <summary>
        /// Hot-path overload: <paramref name="aiSource"/> is the already-resolved
        /// result of <see cref="IsAiControlled"/>, so a splash touching twenty
        /// entities walks the shooter's hierarchy once instead of twenty times.
        /// </summary>
        public static bool BlocksDamage(bool aiSource, Team sourceTeam, Health victim)
        {
            if (!aiSource || victim == null) return false;
            // Neutral is hostile to nobody (TeamUtil.IsHostile); it is also owned by
            // nobody, so neutral shots and neutral victims are never team-gated.
            if (sourceTeam == Team.Neutral || victim.team == Team.Neutral) return false;
            return sourceTeam == victim.team;
        }

        /// <summary>
        /// A turret, an autonomous flyer, or anything a bot avatar is driving.
        /// Vehicle fire reports the vehicle root as its owner (see
        /// <c>VehicleSeat</c>), and a seated avatar is disabled underneath that
        /// root, so a bot gunner is found by scanning the shooter's hierarchy —
        /// including inactive children — not just the owner object itself.
        /// </summary>
        public static bool IsAiControlled(GameObject source)
        {
            if (source == null) return false;
            if (source.GetComponentInParent<BaseTurret>() != null) return true;
            if (source.GetComponentInParent<FlyerAI>() != null) return true;
            if (source.GetComponentInParent<AiControlled>() != null) return true;

            Transform root = source.transform.root;
            return root != null && root.GetComponentInChildren<AiControlled>(true) != null;
        }
    }
}
