using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Applies the optional SunGraphica skin to UI Toolkit elements.
    ///
    /// Every method is a NO-OP when the skin is absent — it does not throw, and it does not
    /// clear anything the caller already set. That is deliberate: screens are written once,
    /// styled through Styles.cs, and simply look richer when the art is installed. The
    /// alternative (branching at every call site, or throwing) would mean two layout paths
    /// to keep in sync, and the unskinned one would rot.
    ///
    /// The art ships White-only and is TINTED at runtime to Styles.Accent. The pack has no
    /// cyan variant and Tarsiege's accent is #40D9FF, so tinting a neutral source is what
    /// makes the skin match the existing palette exactly — and it means a palette change
    /// reskins the whole UI without touching a texture.
    /// </summary>
    public static class SkinLibrary
    {
        static UiSkinManifest _manifest;
        static bool _probed;

        /// <summary>True when skin art is installed. Screens should not branch on this —
        /// call the Apply* methods unconditionally and let them no-op.</summary>
        public static bool Available => Manifest != null && Manifest.available;

        static UiSkinManifest Manifest
        {
            get
            {
                if (!_probed)
                {
                    _probed = true;
                    _manifest = UiSkinManifest.Load();
                }
                return _manifest;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _manifest = null;
            _probed = false;
        }

        public static bool TryGet(SkinRole role, out Texture2D texture, out Vector4 slice)
        {
            texture = null;
            slice = Vector4.zero;

            var manifest = Manifest;
            if (manifest == null || !manifest.TryGet(role, out SkinEntry entry)) return false;

            texture = Resources.Load<Texture2D>(entry.resourceKey);
            if (texture == null) return false;

            slice = entry.slice;
            return true;
        }

        /// <summary>
        /// Set <paramref name="element"/>'s background to the art for <paramref name="role"/>,
        /// tinted to <paramref name="tint"/> (defaults to Styles.Accent). No-op without art.
        /// </summary>
        public static void ApplyBackground(VisualElement element, SkinRole role, Color? tint = null)
        {
            if (element == null) return;
            if (!TryGet(role, out Texture2D texture, out Vector4 slice)) return;

            element.style.backgroundImage = new StyleBackground(texture);
            element.style.unityBackgroundImageTintColor = tint ?? Styles.Accent;

            if (slice.sqrMagnitude > 0f)
            {
                element.style.unitySliceLeft = Mathf.RoundToInt(slice.x);
                element.style.unitySliceRight = Mathf.RoundToInt(slice.y);
                element.style.unitySliceTop = Mathf.RoundToInt(slice.z);
                element.style.unitySliceBottom = Mathf.RoundToInt(slice.w);
            }
        }

        /// <summary>
        /// Skin a panel: draws the frame art over the Styles.Panel treatment and drops the
        /// solid border, which would otherwise double up with the art's own edge.
        /// </summary>
        public static void PanelChrome(VisualElement element)
        {
            if (element == null) return;

            // Gate on THIS role resolving, not on the manifest merely being available.
            // UiSkinForge publishes per-entry, so a manifest holding only (say) a button
            // still reports Available — and the old check then stripped the procedural
            // border off every panel while painting no frame to replace it, leaving a
            // borderless void rather than the intended fallback.
            if (!TryGet(SkinRole.PanelFrame, out Texture2D texture, out Vector4 slice)) return;

            element.style.backgroundImage = new StyleBackground(texture);
            element.style.unityBackgroundImageTintColor = Styles.Accent;
            element.style.unitySliceLeft = Mathf.RoundToInt(slice.x);
            element.style.unitySliceRight = Mathf.RoundToInt(slice.y);
            element.style.unitySliceTop = Mathf.RoundToInt(slice.z);
            element.style.unitySliceBottom = Mathf.RoundToInt(slice.w);

            element.style.backgroundColor = new Color(0.04f, 0.06f, 0.08f, 0.90f);
            Styles.Border(element, 0f, Color.clear, 0f);
        }
    }
}
