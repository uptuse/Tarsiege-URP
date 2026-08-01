using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Parachuted supply crate (spawned by SupplyDropEvent): drag-heavy fall, then
    /// E-interact restocks ammo, grants a random pack and 25 XP. Carries a Waypoint
    /// so HUD/compass track it for free; despawns after lifetime or on take.
    /// </summary>
    public class SupplyCrate : MonoBehaviour, IInteractable
    {
        public float lifetime = 120f;

        float _age;
        bool _taken;
        GameObject _chute;

        static readonly string[] PackNames =
            { "EnergyPack", "ShieldPack", "RepairPack", "AmmoPack" };

        public string Prompt => "Take supplies (E)";

        public bool CanInteract(GameObject interactor) =>
            !_taken && interactor != null &&
            interactor.GetComponentInParent<PlayerAvatar>() != null;

        public void Interact(GameObject interactor)
        {
            if (_taken) return;
            var avatar = interactor.GetComponentInParent<PlayerAvatar>();
            if (avatar == null) return;
            _taken = true;

            if (avatar.ammo != null)
            {
                avatar.ammo.RestockFull();
                avatar.ammo.AddGrenades(2);
                avatar.ammo.AddMines(1);
            }

            var packName = PackNames[Random.Range(0, PackNames.Length)];
            var pack = Resources.Load<PackDefinition>(TarsiegePaths.PackDir + packName);
            if (pack != null && avatar.packs != null)
            {
                avatar.packs.Equip(pack);
                GameEvents.Notify("Supplies taken — " + pack.displayName + " equipped");
            }
            else
            {
                GameEvents.Notify("Supplies taken");
            }

            ProgressionHooks.Award(25, "Supply crate");
            var drop = GetComponentInParent<SupplyDropEvent>();
            if (drop == null) drop = FindFirstObjectByType<SupplyDropEvent>();
            if (drop != null) drop.NotifyCrateTaken();

            Destroy(gameObject);
        }

        void Update()
        {
            _age += Time.deltaTime;
            if (_age >= lifetime)
            {
                Destroy(gameObject);
                return;
            }

            // Drop the chute once we've settled on the ground.
            if (_chute == null)
            {
                var t = transform.Find("Chute");
                _chute = t != null ? t.gameObject : null;
            }
            if (_chute != null && _chute.activeSelf)
            {
                var rb = GetComponent<Rigidbody>();
                if (rb != null && rb.linearVelocity.sqrMagnitude < 0.2f && _age > 2f)
                    _chute.SetActive(false);
            }
        }
    }
}
