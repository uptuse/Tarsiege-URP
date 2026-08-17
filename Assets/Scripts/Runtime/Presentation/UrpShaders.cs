using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>
    /// Canonical URP shader names, replacing the HDRP/* strings the project was written against.
    ///
    /// These are looked up with <see cref="Shader.Find"/> at runtime and in the forges, so a wrong
    /// name is not a compile error — it surfaces as a null shader and magenta geometry, or a thrown
    /// forge step. Keeping them in one place means a pipeline change is one edit, and
    /// <see cref="Find"/> logs loudly instead of returning null silently.
    /// </summary>
    public static class UrpShaders
    {
        public const string Lit = "Universal Render Pipeline/Lit";
        public const string Unlit = "Universal Render Pipeline/Unlit";
        public const string TerrainLit = "Universal Render Pipeline/Terrain/Lit";
        public const string ParticlesUnlit = "Universal Render Pipeline/Particles/Unlit";

        /// <summary>
        /// URP decals are a Renderer Feature backed by a shadergraph, not a first-class shader
        /// like HDRP/Decal. Requires the Decal renderer feature on the active renderer.
        /// </summary>
        public const string Decal = "Shader Graphs/Decal";

        /// <summary>
        /// Last-resort built-in shader for procedural line/trail/streak materials. Always
        /// present in a graphical build even when URP's Unlit was not pulled in by any
        /// material reference; absent, like every other shader, on a dedicated server.
        /// </summary>
        public const string SpritesFallback = "Sprites/Default";

        /// <summary>Shader.Find with a loud failure — a null shader otherwise means magenta.</summary>
        public static Shader Find(string name)
        {
            Shader shader = Shader.Find(name);
            if (shader == null)
                Debug.LogError($"[UrpShaders] shader '{name}' not found — is URP the active " +
                               "render pipeline, and is the shader included in Always Included " +
                               "Shaders or referenced by a material in a build?");
            return shader;
        }

        /// <summary>
        /// True when this process has no renderer to feed, so a shader lookup can only fail.
        ///
        /// <para>A dedicated-server subtarget build strips the shader payload outright, so
        /// <see cref="Shader.Find"/> returns null for EVERY name — including the built-in
        /// <see cref="SpritesFallback"/> — and <c>new Material(null)</c> throws
        /// <c>ArgumentNullException: Parameter name: shader</c>. That is exactly the
        /// two-VM rehearsal's R3 finding on <c>MeteorShowerEvent</c>. The same holds for a
        /// client binary launched with <c>-nographics</c>, which is why the non-server
        /// branch asks the device rather than the build flavour.</para>
        ///
        /// <para>Deliberately a runtime property on an unconditionally-compiled type rather
        /// than a whole-file <c>#if</c>: the callers are components serialized into
        /// <c>TarsiegeSandbox.unity</c> and into forge-baked prefabs, and a type missing from
        /// the server build leaves a missing-script reference — a player fatal, not a saving
        /// (see <c>ReplicatedImpactCue</c>'s remarks for the same trade decided the same way).</para>
        /// </summary>
        public static bool PresentationUnavailable
        {
            get
            {
#if UNITY_SERVER
                return true;
#else
                return SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null;
#endif
            }
        }

        /// <summary>
        /// The canonical "I need an unlit shader for a procedural material" lookup:
        /// URP Unlit, then <see cref="SpritesFallback"/>, then null.
        ///
        /// <para>Returns null QUIETLY when <see cref="PresentationUnavailable"/> — a headless
        /// process is not a misconfigured one, and <see cref="Find"/>'s LogError would spam a
        /// server log once per ambient event and count against the A2-008 console baseline.
        /// Returns null LOUDLY (via <see cref="Find"/>) when a graphical build genuinely
        /// cannot resolve URP Unlit, because there that IS a misconfiguration.</para>
        ///
        /// <para><b>Callers must null-check the result.</b> <c>new Material(null)</c> throws;
        /// a null <c>Renderer.sharedMaterial</c> / <c>LineRenderer.material</c> does not.</para>
        /// </summary>
        public static Shader FindUnlitOrNull()
        {
            if (PresentationUnavailable) return null;
            Shader shader = Find(Unlit);
            if (shader == null) shader = Shader.Find(SpritesFallback);
            return shader;
        }
    }
}
