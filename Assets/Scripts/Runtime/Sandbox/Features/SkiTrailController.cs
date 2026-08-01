using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Progression cosmetic: a ski trail behind the player above 30 m/s, unlocked at
    /// L2 (cyan) with a gold variant at L5 (profile trailColorIndex picks when both
    /// are unlocked). Uses the forge-wired "SkiTrail" TrailRenderer child if the
    /// player prefab has one, otherwise builds a runtime TrailRenderer.
    /// </summary>
    public class SkiTrailController : MonoBehaviour
    {
        public float minSpeed = 30f;

        static readonly Color Cyan = new Color(0.25f, 0.85f, 1f, 0.6f);
        static readonly Color Gold = new Color(1f, 0.84f, 0.35f, 0.6f);

        PlayerAvatar _avatar;
        TrailRenderer _trail;

        void Update()
        {
            var avatar = RegistryOf<PlayerAvatar>.Items.Count > 0
                ? RegistryOf<PlayerAvatar>.Items[0] : null;
            if (!ReferenceEquals(avatar, _avatar))
            {
                _avatar = avatar;
                _trail = null;
            }
            if (_avatar == null) return;

            int level = Progression.Level(ProfileStore.Current.xp);
            if (!Progression.IsUnlocked(UnlockId.SkiTrailCyan, level))
            {
                if (_trail != null) _trail.emitting = false;
                return;
            }

            if (_trail == null) _trail = ResolveTrail(_avatar);
            if (_trail == null) return;

            bool gold = Progression.IsUnlocked(UnlockId.SkiTrailGold, level) &&
                        ProfileStore.Current.trailColorIndex >= 1;
            Color color = gold ? Gold : Cyan;
            _trail.startColor = color;
            _trail.endColor = new Color(color.r, color.g, color.b, 0f);

            bool show = !_avatar.InVehicle && _avatar.motor != null &&
                        _avatar.motor.Speed > minSpeed;
            _trail.emitting = show;
        }

        static TrailRenderer ResolveTrail(PlayerAvatar avatar)
        {
            var existing = avatar.transform.Find("SkiTrail");
            if (existing != null)
            {
                var tr = existing.GetComponent<TrailRenderer>();
                if (tr != null) return tr;
            }

            var go = new GameObject("SkiTrail");
            go.transform.SetParent(avatar.transform, false);
            go.transform.localPosition = new Vector3(0f, 0.15f, -0.4f);
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 0.7f;
            trail.startWidth = 0.5f;
            trail.endWidth = 0.05f;
            trail.emitting = false;

            Shader shader = UrpShaders.Find(UrpShaders.Unlit);
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader != null) trail.material = new Material(shader);
            return trail;
        }
    }
}
