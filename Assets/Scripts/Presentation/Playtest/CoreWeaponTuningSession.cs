using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>Keeps every production viewmodel available during editor hand tuning.</summary>
    public sealed class CoreWeaponTuningSession : MonoBehaviour
    {
#if UNITY_EDITOR
        static readonly string[] WeaponNames =
        {
            "Spinfusor", "GrenadeLauncher", "Plasma", "LaserRifle",
            "Mortar", "Chaingun", "Blaster",
        };

        float _nextRefresh;
        bool _announced;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (FindFirstObjectByType<CoreWeaponTuningSession>() != null) return;
            var go = new GameObject("CoreWeaponTuningSession");
            go.hideFlags = HideFlags.HideInHierarchy;
            DontDestroyOnLoad(go);
            go.AddComponent<CoreWeaponTuningSession>();
        }

        void Update()
        {
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + .5f;

            foreach (GunFeelTestDirector feelTest in
                     FindObjectsByType<GunFeelTestDirector>(FindObjectsSortMode.None))
                Destroy(feelTest.gameObject);

            PlayerAvatar avatar = LocalPlayerContext.Avatar;
            if (avatar == null)
                avatar = FindObjectsByType<PlayerAvatar>(FindObjectsSortMode.None)
                    .FirstOrDefault(candidate =>
                        candidate.GetComponent<PlayerInputRelay>() != null);
            if (avatar == null || avatar.weapons == null) return;

            List<WeaponDefinition> definitions = WeaponNames
                .Select(name => Resources.Load<WeaponDefinition>(
                    TarsiegePaths.WeaponDir + name))
                .Where(definition => definition != null)
                .ToList();
            if (definitions.Count == 0 || Matches(avatar.weapons, definitions)) return;

            string currentName = avatar.weapons.Current != null
                ? avatar.weapons.Current.name : null;
            avatar.weapons.SetLoadout(definitions);
            int selected = definitions.FindIndex(definition =>
                definition.name.Equals(currentName, StringComparison.Ordinal));
            if (selected > 0) avatar.weapons.SelectSlot(selected);

            if (!_announced)
            {
                _announced = true;
                Debug.Log("[CoreWeaponTuning] Seven production guns are available; " +
                          "cycle with scroll or the tuning-panel buttons.");
            }
        }

        static bool Matches(WeaponController controller,
                            IReadOnlyList<WeaponDefinition> definitions)
        {
            if (controller.Slots.Count != definitions.Count) return false;
            for (int i = 0; i < definitions.Count; i++)
                if (controller.Slots[i] != definitions[i]) return false;
            return true;
        }
#endif
    }
}
