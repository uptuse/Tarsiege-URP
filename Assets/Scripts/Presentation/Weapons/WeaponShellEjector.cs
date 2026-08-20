using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Presentation-only pooled casing ejection. The visible mesh is extracted from the
    /// authored chaingun donor; this component only supplies flight, tumble and lifetime.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WeaponShellEjector : MonoBehaviour
    {
        [SerializeField] Transform ejectionPort;
        [SerializeField] Mesh casingMesh;
        [SerializeField] Material casingMaterial;
        [SerializeField, Min(.005f)] float casingLength = .042f;
        [SerializeField, Min(.1f)] float lifetime = 2.8f;
        [SerializeField, Range(4, 48)] int capacity = 24;
        [SerializeField] Vector3 localVelocity = new Vector3(2.4f, 1.25f, -.35f);
        [SerializeField, Min(0f)] float inheritedVelocity = .12f;

        sealed class Slot
        {
            public GameObject gameObject;
            public Rigidbody body;
            public float disableAt;
        }

        readonly List<Slot> _slots = new List<Slot>(24);
        Transform _poolRoot;
        PlayerMotor _motor;

        public int EjectedCount { get; private set; }
        public int ActiveCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _slots.Count; i++)
                    if (_slots[i].gameObject != null && _slots[i].gameObject.activeSelf)
                        count++;
                return count;
            }
        }
        public Transform EjectionPort => ejectionPort;
        public Mesh CasingMesh => casingMesh;
        public Transform LastEjectedCasing { get; private set; }

        public void Configure(Transform port, Mesh mesh, Material material,
                              float visibleLength = .042f)
        {
            ejectionPort = port;
            casingMesh = mesh;
            casingMaterial = material;
            casingLength = Mathf.Max(.005f, visibleLength);
        }

        public bool Eject()
        {
            if (ejectionPort == null || casingMesh == null || casingMaterial == null)
                return false;

            Slot slot = Acquire();
            if (slot == null) return false;

            Transform shell = slot.gameObject.transform;
            shell.SetPositionAndRotation(ejectionPort.position,
                ejectionPort.rotation * Quaternion.Euler(90f, 0f,
                    Random.Range(0f, 360f)));
            shell.gameObject.SetActive(true);
            LastEjectedCasing = shell;

            if (_motor == null) _motor = GetComponentInParent<PlayerMotor>();
            Vector3 velocity = ejectionPort.TransformDirection(localVelocity) +
                Random.insideUnitSphere * .32f;
            if (_motor != null) velocity += _motor.Velocity * inheritedVelocity;

            slot.body.linearVelocity = velocity;
            slot.body.angularVelocity = Random.onUnitSphere * Random.Range(18f, 32f);
            slot.body.WakeUp();
            slot.disableAt = Time.unscaledTime + lifetime;
            EjectedCount++;
            return true;
        }

        void Update()
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < _slots.Count; i++)
            {
                Slot slot = _slots[i];
                if (slot.gameObject != null && slot.gameObject.activeSelf &&
                    now >= slot.disableAt)
                    slot.gameObject.SetActive(false);
            }
        }

        void OnDestroy()
        {
            if (_poolRoot != null) Destroy(_poolRoot.gameObject);
        }

        Slot Acquire()
        {
            for (int i = 0; i < _slots.Count; i++)
                if (_slots[i].gameObject != null && !_slots[i].gameObject.activeSelf)
                    return _slots[i];

            if (_slots.Count < capacity) return CreateSlot();

            Slot oldest = _slots[0];
            for (int i = 1; i < _slots.Count; i++)
                if (_slots[i].disableAt < oldest.disableAt) oldest = _slots[i];
            oldest.gameObject.SetActive(false);
            return oldest;
        }

        Slot CreateSlot()
        {
            if (_poolRoot == null)
            {
                var root = new GameObject(name + "_CasingPool")
                {
                    hideFlags = HideFlags.DontSave
                };
                _poolRoot = root.transform;
            }

            var go = new GameObject("ChaingunEmptyCasing")
            {
                hideFlags = HideFlags.DontSave,
                layer = GameLayers.Player,
            };
            go.transform.SetParent(_poolRoot, false);

            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = casingMesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = casingMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            Bounds bounds = casingMesh.bounds;
            float sourceLength = Mathf.Max(bounds.size.x,
                Mathf.Max(bounds.size.y, bounds.size.z));
            float scale = casingLength / Mathf.Max(.0001f, sourceLength);
            go.transform.localScale = Vector3.one * scale;

            var collider = go.AddComponent<CapsuleCollider>();
            Vector3 size = bounds.size;
            collider.direction = size.x > size.y && size.x > size.z ? 0 :
                (size.y > size.z ? 1 : 2);
            collider.center = bounds.center;
            collider.height = sourceLength;
            collider.radius = Mathf.Max(.001f,
                collider.direction == 0 ? Mathf.Max(size.y, size.z) * .5f :
                collider.direction == 1 ? Mathf.Max(size.x, size.z) * .5f :
                                          Mathf.Max(size.x, size.y) * .5f);

            var body = go.AddComponent<Rigidbody>();
            body.mass = .012f;
            body.useGravity = true;
            body.linearDamping = .06f;
            body.angularDamping = .04f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            go.SetActive(false);
            var slot = new Slot { gameObject = go, body = body };
            _slots.Add(slot);
            return slot;
        }
    }
}
