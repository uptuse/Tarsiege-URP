using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Returns a pooled FX object to the pool after a fixed lifetime.
    /// PrefabForge puts this on every FX prefab so renters never need ReturnAfter.
    /// </summary>
    public class FxAutoReturn : MonoBehaviour
    {
        public float lifetime = 3f;
        float _dieAt;

        void OnEnable() => _dieAt = Time.time + lifetime;

        void Update()
        {
            if (Time.time >= _dieAt) ObjectPool.Return(gameObject);
        }
    }
}
