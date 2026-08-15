using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// A stable posing environment carved out of the live sandbox: the player
    /// stops moving, the match clock stops (no round timer ending the session
    /// mid-pose), the sun stops, and an optional neutral card sits behind the
    /// weapon so silhouette is readable.
    ///
    /// Deliberately a MODE, not a separate scene. Scenes here are forge output
    /// (see the generator-first rule), and a second scene would need the whole
    /// host/spawn/weapon bootstrap duplicated to show the same seven guns. This
    /// freezes the parts that were in the way and leaves the pipeline alone.
    /// </summary>
    public sealed class PoseLab
    {
#if UNITY_EDITOR
        PlayerInputRelay _relay;
        MatchDirector _match;
        Transform _backdrop;
        Vector3 _anchor;
        Quaternion _anchorRotation;
        bool _relayWasEnabled;
        bool _matchWasEnabled;
        float _restoreSpeed = 1f;

        public bool Active { get; private set; }
        public bool BackdropVisible { get; private set; }
        public bool HudVisible { get; private set; } = true;
        public float TimeOfDay01 { get; private set; } = .638f;

        public void Toggle()
        {
            if (Active) Exit();
            else Enter();
        }

        public void Enter()
        {
            if (Active) return;
            PlayerAvatar avatar = LocalPlayerContext.Avatar;
            if (avatar == null) return;

            _anchor = avatar.transform.position;
            _anchorRotation = avatar.transform.rotation;

            _relay = avatar.GetComponentInChildren<PlayerInputRelay>(true);
            if (_relay != null)
            {
                _relayWasEnabled = _relay.enabled;
                _relay.enabled = false;
            }

            _match = Object.FindFirstObjectByType<MatchDirector>();
            if (_match != null)
            {
                _matchWasEnabled = _match.enabled;
                _match.enabled = false;
            }

            if (SkyDirector.Instance != null)
            {
                _restoreSpeed = 1f;
                SkyDirector.Instance.SetTimeOfDaySpeed(0f);
                SkyDirector.Instance.TimeOfDay01 = TimeOfDay01;
            }

            Active = true;
        }

        public void Exit()
        {
            if (!Active) return;
            if (_relay != null) _relay.enabled = _relayWasEnabled;
            if (_match != null) _match.enabled = _matchWasEnabled;
            if (SkyDirector.Instance != null)
                SkyDirector.Instance.SetTimeOfDaySpeed(_restoreSpeed);
            SetBackdrop(false);
            SetHud(true);
            Active = false;
        }

        /// <summary>Holds the player still; call every frame while active.</summary>
        public void Tick()
        {
            if (!Active) return;
            PlayerAvatar avatar = LocalPlayerContext.Avatar;
            if (avatar == null || avatar.motor == null) return;
            if ((avatar.transform.position - _anchor).sqrMagnitude > 1e-6f ||
                avatar.motor.Velocity.sqrMagnitude > 1e-6f)
                avatar.motor.Teleport(_anchor, Vector3.zero);
            avatar.transform.rotation = _anchorRotation;
            if (_backdrop != null) PlaceBackdrop();
        }

        public void SetTimeOfDay(float value)
        {
            TimeOfDay01 = Mathf.Clamp01(value);
            if (SkyDirector.Instance != null)
                SkyDirector.Instance.TimeOfDay01 = TimeOfDay01;
        }

        public void SetHud(bool visible)
        {
            HudVisible = visible;
            if (UIRouter.Instance != null) UIRouter.Instance.SetHudVisible(visible);
        }

        public void SetBackdrop(bool visible)
        {
            BackdropVisible = visible;
            if (!visible)
            {
                if (_backdrop != null) Object.Destroy(_backdrop.gameObject);
                _backdrop = null;
                return;
            }
            if (_backdrop != null) return;

            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "PoseLabBackdrop";
            quad.hideFlags = HideFlags.HideAndDontSave;
            Object.Destroy(quad.GetComponent<Collider>());
            var renderer = quad.GetComponent<MeshRenderer>();
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ??
                            Shader.Find("Unlit/Color");
            if (shader != null)
            {
                var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                material.color = new Color(.34f, .35f, .38f);
                renderer.sharedMaterial = material;
            }
            renderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            _backdrop = quad.transform;
            PlaceBackdrop();
        }

        void PlaceBackdrop()
        {
            Camera camera = Camera.main;
            if (camera == null || _backdrop == null) return;
            _backdrop.position = camera.transform.position +
                                 camera.transform.forward * 3f;
            _backdrop.rotation = Quaternion.LookRotation(camera.transform.forward);
            _backdrop.localScale = Vector3.one * 8f;
        }
#endif
    }
}
