using UnityEngine;

namespace Tarsiege
{

    /// <summary>
    /// Countermeasure flare: falls with reduced gravity + drag, lives 3 s, then pools.
    /// FlareDispenser rents the "Flare" prefab from the FX dir and sets velocity.
    /// </summary>
    public class Flare : MonoBehaviour
    {
        public Vector3 velocity;
        public float lifetime = 3f;
        public float gravityFactor = 0.3f;
        public float drag = 0.8f;

        float _dieAt;

        void OnEnable()
        {
            RegistryOf<Flare>.Register(this);
            _dieAt = Time.time + lifetime;
        }

        void OnDisable() => RegistryOf<Flare>.Unregister(this);

        void Update()
        {
            float dt = Time.deltaTime;
            velocity.y -= 20f * gravityFactor * dt;
            velocity *= Mathf.Max(0f, 1f - drag * dt);
            transform.position += velocity * dt;
            if (Time.time >= _dieAt)
                ObjectPool.Return(gameObject);
        }
    }
}
