using Unity.Cinemachine;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The front end's establishing shot: a slow orbital drone around Alpha base at
    /// dawn while the main menu is open and no avatar exists. Transitions are pure
    /// Cinemachine priority arithmetic — this vcam holds 5 only while the menu is up,
    /// the fps rig registers at 20 the moment an avatar spawns, so PLAY blends from
    /// vista into first person with no state machine at all.
    /// </summary>
    public class MenuCinematicController : MonoBehaviour
    {
        public Vector3 orbitCenter = new Vector3(900f, 0f, 1000f);
        public float orbitRadius = 240f;
        public float orbitHeight = 90f;
        public float orbitDegPerSec = 2.2f;
        public float lookAtLift = 8f;
        [Range(0f, 1f)] public float dawnTimeOfDay01 = 0.315f;

        CinemachineCamera _cam;
        SkyDirector _sky;
        float _angle;
        float _savedTod = -1f;
        bool _todOverridden;

        void Awake()
        {
            _cam = GetComponent<CinemachineCamera>();
            if (_cam == null) _cam = gameObject.AddComponent<CinemachineCamera>();
            _cam.Priority = 0;
        }

void Start()
        {
            _sky = FindAnyObjectByType<SkyDirector>();
            var terrain = Terrain.activeTerrain;
            if (terrain != null && Mathf.Abs(orbitCenter.y) < 0.01f)
                orbitCenter.y = terrain.SampleHeight(orbitCenter) +
                                terrain.transform.position.y;
        }

        void Update()
        {
            bool vistaUp = MenuScreen.Instance != null && MenuScreen.Instance.IsOpen &&
                           LocalPlayerContext.Avatar == null;
            _cam.Priority = vistaUp ? 5 : 0;

            if (vistaUp)
            {
                _angle += orbitDegPerSec * Time.unscaledDeltaTime;
                float rad = _angle * Mathf.Deg2Rad;
                Vector3 pos = orbitCenter +
                    new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad)) * orbitRadius +
                    Vector3.up * orbitHeight;
                transform.position = pos;
                transform.rotation = Quaternion.LookRotation(
                    (orbitCenter + Vector3.up * lookAtLift - pos).normalized);

                if (!_todOverridden && _sky != null)
                {
                    // Hold the vista at dawn; hand the clock back on dismiss.
                    _savedTod = _sky.TimeOfDay01;
                    _sky.TimeOfDay01 = dawnTimeOfDay01;
                    _todOverridden = true;
                }
            }
            else if (_todOverridden)
            {
                if (_sky != null && _savedTod >= 0f) _sky.TimeOfDay01 = _savedTod;
                _todOverridden = false;
            }
        }
    }
}
