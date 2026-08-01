using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Temporary emissive highlight on a pinged target: a MaterialPropertyBlock
    /// _EmissiveColor sine pulse over every renderer under the root (zero material
    /// instantiation; restores by clearing the MPB). Self-removes when done.
    /// </summary>
    public class TargetHighlighter : MonoBehaviour
    {
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        readonly List<Renderer> _renderers = new List<Renderer>();
        MaterialPropertyBlock _mpb;
        Color _color;
        float _duration;
        float _age;

        /// <summary>Starts (or refreshes) a highlight pulse on the object's renderers.</summary>
        public static void Flash(GameObject root, float seconds, Color color)
        {
            if (root == null) return;
            var hl = root.GetComponent<TargetHighlighter>();
            if (hl == null) hl = root.AddComponent<TargetHighlighter>();
            hl.Begin(seconds, color);
        }

        void Begin(float seconds, Color color)
        {
            _duration = seconds;
            _age = 0f;
            _color = color;
            _mpb ??= new MaterialPropertyBlock();
            _renderers.Clear();
            GetComponentsInChildren(true, _renderers);
        }

        void Update()
        {
            _age += Time.deltaTime;
            if (_age >= _duration)
            {
                Clear();
                Destroy(this);
                return;
            }

            float pulse = 0.5f + 0.5f * Mathf.Sin(_age * 8f);
            Color emissive = _color * (2f + 6f * pulse); // HDR-ish intensity swing
            _mpb.Clear();
            _mpb.SetColor(EmissionColorId, emissive);
            for (int i = 0; i < _renderers.Count; i++)
            {
                var r = _renderers[i];
                if (r == null || r is TrailRenderer || r is LineRenderer) continue;
                r.SetPropertyBlock(_mpb);
            }
        }

        void OnDisable() => Clear();

        void Clear()
        {
            for (int i = 0; i < _renderers.Count; i++)
            {
                var r = _renderers[i];
                if (r == null) continue;
                r.SetPropertyBlock(null);
            }
        }
    }
}
