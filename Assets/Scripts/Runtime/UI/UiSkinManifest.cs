using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// What a skin texture is FOR. Call sites ask for a role, never a filename, so a
    /// renamed or re-picked source file changes exactly one row in UiSkinForge's table.
    /// </summary>
    public enum SkinRole
    {
        None = 0,
        PanelFrame,
        ButtonNormal,
        ButtonActive,
        BarTrack,
        Divider,
    }

    [Serializable]
    public sealed class SkinEntry
    {
        public SkinRole role = SkinRole.None;

        /// <summary>Resources load key, relative to Resources/ (no extension).</summary>
        public string resourceKey = "";

        /// <summary>9-slice borders in pixels: x=left, y=right, z=top, w=bottom. Zero = no slicing.</summary>
        public Vector4 slice;

        public int width;
        public int height;

        public bool Sliced => slice.sqrMagnitude > 0f;
    }

    /// <summary>
    /// Index of the optional SunGraphica UI skin.
    ///
    /// The art is a manual, name-your-own-price download with no scriptable URL, so unlike
    /// every other third-party asset in this project it cannot be re-fetched by a script.
    /// That is why the DERIVED PNGs are committed under Assets/Resources/UI/Skin/ — see
    /// THIRD_PARTY.md. The manifest is always generated from what is actually present in
    /// that committed folder, never from the staging area, so running the forge without the
    /// source archive can never wipe a good manifest.
    ///
    /// Absent skin is a supported look, not an error: SkinLibrary degrades to no-ops and
    /// screens render through the procedural Styles palette, exactly as TerrainForge falls
    /// back to solid colours when a Poly Haven download fails.
    /// </summary>
    public sealed class UiSkinManifest : ScriptableObject
    {
        public string generatedBy = "Tarsiege.EditorBuild.UiSkinForge";

        /// <summary>False when no art was found. Screens must still render correctly.</summary>
        public bool available;

        public SkinEntry[] entries = Array.Empty<SkinEntry>();

        public bool TryGet(SkinRole role, out SkinEntry entry)
        {
            entry = null;
            if (!available || entries == null || role == SkinRole.None) return false;
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i] != null && entries[i].role == role)
                {
                    entry = entries[i];
                    return true;
                }
            }
            return false;
        }

        public static UiSkinManifest Load() =>
            Resources.Load<UiSkinManifest>(TarsiegePaths.UiSkinManifest);
    }
}
