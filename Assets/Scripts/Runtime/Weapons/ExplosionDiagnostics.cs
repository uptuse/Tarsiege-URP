using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// C5 milestone 5, part A: the instrument the deferred impact evidence was missing.
    ///
    /// <para>Two attempts at "the projectile's blast damages a registered victim" both
    /// measured 0 damage, and neither could distinguish the two candidate causes — the
    /// sweep never reached the victim, or it detonated and the blast selected nobody.
    /// <c>Explosion.Apply</c> builds its <see cref="ExplosionSplashSelection"/> as a local
    /// and drops it, so the count that separates those two worlds existed for one stack
    /// frame and was never observable. This publishes it.</para>
    ///
    /// <para><b>DIAGNOSTIC ONLY, and structurally so.</b> Nothing in the tick reads these
    /// fields; they are written at the end of a blast and only ever read by a test or a
    /// live probe. They are <see cref="SimFieldClass.Presentation"/> for that reason — a
    /// counter a branch depended on would be state, and would have to be captured.</para>
    ///
    /// <para>Statics reset on subsystem registration, because domain reload is disabled in
    /// this project and an un-reset static is a channel from one play session into the
    /// next (<c>StaticResetTests</c> names exactly this).</para>
    /// </summary>
    public static class ExplosionDiagnostics
    {
        /// <summary>True when the last blast took the deterministic (session-bound) path.</summary>
        [SimField(SimFieldClass.Presentation)] public static bool LastBlastWasDeterministic;

        /// <summary>
        /// Victims the last blast SELECTED — canonically ordered, deduped, before falloff,
        /// LOS or friendly fire had a say. Zero here with a detonation means the query
        /// resolved nobody; non-zero with no damage means the arithmetic rejected them.
        /// That is the whole distinction the deferral needed.
        /// </summary>
        [SimField(SimFieldClass.Presentation)] public static int LastSelectedTargetCount;

        /// <summary>Victims the last blast actually called <c>ApplyDamage</c> on.</summary>
        [SimField(SimFieldClass.Presentation)] public static int LastDamagedTargetCount;

        /// <summary>Targets the last blast dropped at the capacity bound. Non-zero means clipped.</summary>
        [SimField(SimFieldClass.Presentation)] public static int LastOverflowCount;

        /// <summary>Blasts resolved since load, by path. A live run reads these as a census.</summary>
        [SimField(SimFieldClass.Presentation)] public static long DeterministicBlastCount;
        [SimField(SimFieldClass.Presentation)] public static long LegacyBlastCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ResetStatics()
        {
            LastBlastWasDeterministic = false;
            LastSelectedTargetCount = 0;
            LastDamagedTargetCount = 0;
            LastOverflowCount = 0;
            DeterministicBlastCount = 0L;
            LegacyBlastCount = 0L;
        }

        internal static void RecordBlast(
            bool deterministic, int selected, int damaged, int overflow)
        {
            LastBlastWasDeterministic = deterministic;
            LastSelectedTargetCount = selected;
            LastDamagedTargetCount = damaged;
            LastOverflowCount = overflow;
            if (deterministic) DeterministicBlastCount++;
            else LegacyBlastCount++;
        }
    }
}
