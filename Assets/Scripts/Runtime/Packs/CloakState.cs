using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Cloak visual + sensor state while the Cloak pack is active (component enabled by
    /// PackController). Sets TargetableEntity.IsCloaked and fades cached material colors
    /// to a low-alpha shimmer. Cloak breaks for 2 s after the avatar fires
    /// (TargetableEntity.FiredRecently drives it).
    /// </summary>
    public class CloakState : MonoBehaviour
    {
        public float cloakedAlpha = 0.12f;
        public float fadeSpeed = 5f;

        TargetableEntity _targetable;
        readonly List<Material> _materials = new List<Material>();
        readonly List<Color> _baseColors = new List<Color>();
        readonly List<string> _colorProps = new List<string>();
        bool _cached;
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
                    _materials.Add(mat);
                    _baseColors.Add(mat.GetColor(prop));
                    _colorProps.Add(prop);
                }
            }
        }

        void OnEnable()
        {
            CacheMaterials();
        }

        void Update()
        {
            bool broken = _targetable != null && _targetable.FiredRecently;
            if (_targetable != null) _targetable.IsCloaked = !broken;

            float target = broken ? 1f : cloakedAlpha;
            _alpha = Mathf.Lerp(_alpha, target, MathsUtil.ExpDamp(fadeSpeed, Time.deltaTime));
            ApplyAlpha(_alpha);
        }

        void OnDisable()
        {
            if (_targetable != null) _targetable.IsCloaked = false;
            _alpha = 1f;
            ApplyAlpha(1f);
        }

        void ApplyAlpha(float alpha)
        {
            for (int i = 0; i < _materials.Count; i++)
            {
                Material mat = _materials[i];
                if (mat == null) continue;
                Color c = _baseColors[i];
                c.a = c.a * alpha;
                mat.SetColor(_colorProps[i], c);
            }
        }
    }
}
