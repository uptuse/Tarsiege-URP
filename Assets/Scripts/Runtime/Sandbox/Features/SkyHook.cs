namespace Tarsiege
{
    /// <summary>
    /// Contract between the feature runtime (Wave 1) and SkyDirector (Wave 2).
    /// SkyDirector must implement this interface and assign
    /// <c>SkyHook.Director = this</c> in OnEnable / <c>= null</c> in OnDisable.
    /// While no director is registered, TimeOfDaySystem falls back to rotating the
    /// forge-wired sun light itself and MeteorShowerEvent skips sky visuals.
    /// </summary>
    public interface ISkyDirector
    {
        float StormWeight01 { get; set; }

        /// <summary>
        /// Sun sweep speed in degrees per minute (settings "todSpeed", 0..8).
        /// 0 must freeze the clock and preserve the forged/tuned look.
        /// </summary>
        void SetTimeOfDaySpeed(float degreesPerMinute);

        /// <summary>
        /// Play sky-level meteor shower dressing (streak flybys, shooting stars)
        /// for the given duration. Ground impacts/explosions are handled by
        /// MeteorShowerEvent; this is presentation only.
        /// </summary>
        void TriggerMeteorShower(float durationSeconds);
    }

    /// <summary>Registration point for the scene's ISkyDirector (see interface docs).</summary>
    public static class SkyHook
    {
        public static ISkyDirector Director;

        [UnityEngine.RuntimeInitializeOnLoadMethod(
            UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Director = null;
    }
}
