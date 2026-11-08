using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Parachuted supply crate (spawned by SupplyDropEvent): drag-heavy fall, then
    /// E-interact restocks ammo, grants a random pack, equips one field-drop weapon,
    /// and awards 25 XP. Carries a Waypoint so HUD/compass track it for free;
    /// despawns after lifetime or on take.
    /// </summary>
    public class SupplyCrate : MonoBehaviour, IInteractable
    {
        public float lifetime = 120f;

        float _age;
        bool _taken;
        GameObject _chute;

        static readonly string[] PackNames =
            { "EnergyPack", "ShieldPack", "RepairPack", "AmmoPack" };

        static readonly string[] FieldWeaponNames =
            { "Elf", "MissileLauncher", "Shocklance" };

        public string Prompt => "Take field supplies (E)";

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

            string weaponMessage = GrantFieldWeapon(avatar);

            var packName = PackNames[Random.Range(0, PackNames.Length)];
            var pack = Resources.Load<PackDefinition>(TarsiegePaths.PackDir + packName);
            if (pack != null && avatar.packs != null)
            {
                avatar.packs.Equip(pack);
                GameEvents.Notify("Field resupply — " + pack.displayName + " equipped" +
                                  weaponMessage);
            }
            else
            {
                GameEvents.Notify("Field resupply received" + weaponMessage);
            }

            ProgressionHooks.Award(25, "Field resupply");
            var drop = GetComponentInParent<SupplyDropEvent>();
            if (drop == null) drop = FindAnyObjectByType<SupplyDropEvent>();
            if (drop != null) drop.NotifyCrateTaken();

            Destroy(gameObject);
        }

        static string GrantFieldWeapon(PlayerAvatar avatar)
        {
            int start = Random.Range(0, FieldWeaponNames.Length);
            for (int i = 0; i < FieldWeaponNames.Length; i++)
            {
                string weaponName = FieldWeaponNames[(start + i) % FieldWeaponNames.Length];
                if (!avatar.TryEquipDroppedWeapon(weaponName, out string equipped,
                        out string replaced))
                    continue;

                return string.IsNullOrEmpty(replaced)
                    ? "; " + equipped + " acquired"
                    : "; " + equipped + " replaced " + replaced;
            }
            return string.Empty;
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
