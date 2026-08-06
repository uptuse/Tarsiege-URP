namespace Tarsiege.SimulationUnity
{
    public static class SimQueryMetrics
    {
        public const ushort RaycastOutputOverflow = 200;
        public const ushort SphereCastOutputOverflow = 201;
        public const ushort SourceCandidateOverflow = 202;
        public const ushort UnknownColliderHit = 203;
        public const ushort InvalidHitDistance = 204;

        /// <summary>
        /// C5: an overlap query that did not fit. Splash silently truncating its target
        /// set is the failure G7 exists to prevent — a blast that killed a different set
        /// of people on two peers — so the overflow is counted, never absorbed.
        ///
        /// This constant lives in SimulationUnity, OUTSIDE the A2-006 surface root
        /// (Assets/Scripts/Simulation), which is why milestone 2's ledger entry stays
        /// expected-empty. A metric is not data two peers exchange.
        /// </summary>
        public const ushort OverlapSphereOutputOverflow = 205;
    }
}
