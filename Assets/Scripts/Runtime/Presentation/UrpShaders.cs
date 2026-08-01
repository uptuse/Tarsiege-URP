using UnityEngine;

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
    }
}
