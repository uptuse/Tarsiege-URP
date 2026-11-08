using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Shipping identity: a procedural 1024² app icon (dark rounded square, cyan
    /// hollow delta — the Styles palette, same as everything else in the game), the
    /// application identifier, and the Unity splash turned off. One forge owns all
    /// three so ConfigureProject stays untouched and re-running either is idempotent.
    /// </summary>
    internal static class IconForge
    {
        const string IconPath = "Assets/Icons/AppIcon.png";

        static readonly Color32 Bg = new Color32(0x16, 0x20, 0x2A, 0xFF);
        static readonly Color32 Rim = new Color32(0x22, 0x31, 0x42, 0xFF);
        static readonly Color32 Accent = new Color32(0x40, 0xD9, 0xFF, 0xFF);

        internal static void Run()
        {
            const int size = 1024;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color32[size * size];

            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float rect = RoundedRectSdf(x, y, size, 150f);
                if (rect > 0f)
                {
                    px[y * size + x] = new Color32(0, 0, 0, 0);
                    continue;
                }

                Color32 c = Bg;
                // Rim stroke just inside the silhouette.
                if (rect > -26f) c = Rim;

                // Hollow delta: outer triangle minus inner triangle. Y grows upward
                // in texture space; the apex sits high.
                bool outer = InTriangle(x, y, 512f, 812f, 218f, 268f, 806f, 268f);
                bool inner = InTriangle(x, y, 512f, 618f, 352f, 268f, 672f, 268f);
                if (outer && !inner)
                {
                    // Slight vertical shading keeps the mark from reading flat.
                    float shade = Mathf.Lerp(0.82f, 1.08f, y / (float)size);
                    c = new Color32(
                        (byte)Mathf.Min(255f, Accent.r * shade),
                        (byte)Mathf.Min(255f, Accent.g * shade),
                        (byte)Mathf.Min(255f, Accent.b * shade), 0xFF);
                }

                // Thruster dot under the delta — the jetpack in one pixel cluster.
                float dx = x - 512f, dy = y - 180f;
                if (dx * dx + dy * dy < 34f * 34f) c = Accent;

                px[y * size + x] = c;
            }

            tex.SetPixels32(px);
            tex.Apply(false);
            Forge.WritePngAndImport(IconPath, tex);
            Object.DestroyImmediate(tex);

            var importer = AssetImporter.GetAtPath(IconPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.isReadable = true;   // SetIconsForTargetGroup reads pixels
                importer.SaveAndReimport();
            }

            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
            if (icon != null)
                PlayerSettings.SetIcons(NamedBuildTarget.Unknown,
                    new[] { icon }, IconKind.Any);

            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone,
                "com.uptuse.letgravitywait");
            PlayerSettings.SplashScreen.show = false;

            AssetDatabase.SaveAssets();
            Debug.Log("[Forge] IconForge: icon, application identifier and splash set.");
        }

        /// <summary>&lt;0 inside. Centered square with the given corner radius.</summary>
        static float RoundedRectSdf(int x, int y, int size, float radius)
        {
            float half = size * 0.5f - 8f;
            float qx = Mathf.Abs(x - size * 0.5f) - (half - radius);
            float qy = Mathf.Abs(y - size * 0.5f) - (half - radius);
            float ox = Mathf.Max(qx, 0f), oy = Mathf.Max(qy, 0f);
            return Mathf.Sqrt(ox * ox + oy * oy) +
                   Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        static bool InTriangle(float px, float py, float ax, float ay,
            float bx, float by, float cx, float cy)
        {
            float d1 = Sign(px, py, ax, ay, bx, by);
            float d2 = Sign(px, py, bx, by, cx, cy);
            float d3 = Sign(px, py, cx, cy, ax, ay);
            bool hasNeg = d1 < 0 || d2 < 0 || d3 < 0;
            bool hasPos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(hasNeg && hasPos);
        }

        static float Sign(float px, float py, float ax, float ay, float bx, float by)
            => (px - bx) * (ay - by) - (ax - bx) * (py - by);
    }
}
