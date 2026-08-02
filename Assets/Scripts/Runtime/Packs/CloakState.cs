using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>
    /// Presentation-only cloak fade. PackController owns authoritative targetability on the
    /// simulation tick; this component only follows TargetableEntity.IsCloaked and never writes it.
    ///
    /// F0046: fading _BaseColor.a alone did NOTHING on the character's opaque URP/Lit
    /// materials — an opaque surface ignores alpha, so the wearer rendered fully solid
    /// and could not tell cloak state. While the fade is active each (already
    /// per-instance) material is switched to transparent alpha blending, and restored
    /// to its cached original render state once the fade returns to opaque.
    /// </summary>
    public class CloakState : MonoBehaviour
    {
        public float cloakedAlpha = 0.12f;
        public float fadeSpeed = 5f;

        /// <summary>Above this alpha the material is returned to its native (opaque) state.</summary>
        const float OpaqueRestoreAlpha = 0.995f;

        static readonly int SurfaceId = Shader.PropertyToID("_Surface");
        static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
        static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
        static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");

        struct Entry
        {
            public Material mat;
            public string colorProp;
            public Color baseColor;
            // Cached native render state so restore is exact, even for materials
            // that were ALREADY transparent (visors, glass) before the cloak.
            public float surface;
            public float srcBlend;
            public float dstBlend;
            public float zWrite;
            public int renderQueue;
            public string renderType;
            public bool wasTransparentKeyword;
        }

        TargetableEntity _targetable;
        readonly List<Entry> _entries = new List<Entry>();
        bool _cached;
        bool _blendApplied;
        float _alpha = 1f;

        void Awake()
        {
            _targetable = GetComponentInParent<TargetableEntity>();
        }

        void CacheMaterials()
        {
            if (_cached) return;
            _cached = true;
            foreach (var renderer in GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null) continue;
                foreach (var mat in renderer.materials) // instantiates — intended
                {
                    if (mat == null) continue;
                    string prop = null;
                    if (mat.HasProperty("_BaseColor")) prop = "_BaseColor";
                    else if (mat.HasProperty("_Color")) prop = "_Color";
                    if (prop == null) continue;
                    _entries.Add(new Entry
                    {
                        mat = mat,
                        colorProp = prop,
                        baseColor = mat.GetColor(prop),
                        surface = mat.HasProperty(SurfaceId) ? mat.GetFloat(SurfaceId) : 0f,
                        srcBlend = mat.HasProperty(SrcBlendId) ? mat.GetFloat(SrcBlendId) : 1f,
                        dstBlend = mat.HasProperty(DstBlendId) ? mat.GetFloat(DstBlendId) : 0f,
                        zWrite = mat.HasProperty(ZWriteId) ? mat.GetFloat(ZWriteId) : 1f,
                        renderQueue = mat.renderQueue,
                        renderType = mat.GetTag("RenderType", false, "Opaque"),
                        wasTransparentKeyword = mat.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"),
                    });
                }
            }
        }

        void OnEnable()
        {
            CacheMaterials();
        }

        void Update()
        {
            bool cloaked = _targetable != null && _targetable.IsCloaked;
            float target = cloaked ? cloakedAlpha : 1f;
            _alpha = Mathf.Lerp(_alpha, target, MathsUtil.ExpDamp(fadeSpeed, Time.deltaTime));
            ApplyAlpha(_alpha);
        }

        void OnDisable()
        {
            _alpha = 1f;
            ApplyAlpha(1f);
        }

        void ApplyAlpha(float alpha)
        {
            bool wantBlend = alpha < OpaqueRestoreAlpha;
            if (wantBlend != _blendApplied)
            {
                _blendApplied = wantBlend;
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].mat == null) continue;
                    if (wantBlend) MakeTransparent(_entries[i].mat);
                    else RestoreNative(_entries[i]);
                }
            }

            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                if (e.mat == null) continue;
                Color c = e.baseColor;
                c.a = c.a * alpha;
                e.mat.SetColor(e.colorProp, c);
            }
        }

        static void MakeTransparent(Material mat)
        {
            if (mat.HasProperty(SurfaceId)) mat.SetFloat(SurfaceId, 1f);
            if (mat.HasProperty(SrcBlendId))
                mat.SetFloat(SrcBlendId, (float)BlendMode.SrcAlpha);
            if (mat.HasProperty(DstBlendId))
                mat.SetFloat(DstBlendId, (float)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty(ZWriteId)) mat.SetFloat(ZWriteId, 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
        }

        static void RestoreNative(in Entry e)
        {
            Material mat = e.mat;
            if (mat.HasProperty(SurfaceId)) mat.SetFloat(SurfaceId, e.surface);
            if (mat.HasProperty(SrcBlendId)) mat.SetFloat(SrcBlendId, e.srcBlend);
            if (mat.HasProperty(DstBlendId)) mat.SetFloat(DstBlendId, e.dstBlend);
            if (mat.HasProperty(ZWriteId)) mat.SetFloat(ZWriteId, e.zWrite);
            mat.SetOverrideTag("RenderType", e.renderType);
            if (!e.wasTransparentKeyword) mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = e.renderQueue;
        }
    }
}
