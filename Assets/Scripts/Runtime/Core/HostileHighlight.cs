using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The contract between <c>HostileHighlighter</c> (Runtime — decides which renderers
    /// are hostile to the local player and tags them) and
    /// <c>TarsiegeHostileHighlightFeature</c> (Presentation — redraws the tagged set with
    /// the additive rim). The two assemblies only meet here: a rendering-layer bit on the
    /// renderer, and a count so the feature can skip enqueueing when nothing is tagged.
    ///
    /// Presentation-only. Nothing here is gameplay state: the bit changes what is drawn
    /// over an enemy, never whether it is hit.
    /// </summary>
    public static class HostileHighlight
    {
        /// <summary>
        /// Rendering-layer bit reserved for "hostile to the local viewer". The project
        /// defines only the Default rendering layer (bit 0); URP lights and decals leave
        /// their masks at Everything, so an extra bit on a renderer changes nothing but
        /// this feature's filter. Bit 15 stays inside the smallest rendering-layer limit
        /// a URP asset can be configured to.
        /// </summary>
        public const int RenderingLayerBit = 15;
        public const uint RenderingLayer = 1u << RenderingLayerBit;

        /// <summary>Renderers tagged this frame; the feature skips its pass at zero.</summary>
        public static int TaggedCount { get; private set; }

        public static void SetTaggedCount(int count) => TaggedCount = count < 0 ? 0 : count;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => TaggedCount = 0;
    }
}
