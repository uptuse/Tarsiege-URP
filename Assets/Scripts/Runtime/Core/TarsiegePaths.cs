namespace Tarsiege
{
    /// <summary>
    /// Resources-relative load paths shared by runtime code and the editor forges.
    /// Editor forges create assets at "Assets/Resources/" + path + ".asset"/".prefab".
    /// </summary>
    public static class TarsiegePaths
    {
        // ScriptableObject data
        public const string ArmorDir = "Data/Armors/";        // Light, Medium, Heavy
        public const string WeaponDir = "Data/Weapons/";      // Spinfusor, Chaingun, ...
        public const string PackDir = "Data/Packs/";          // EnergyPack, ShieldPack, ...
        public const string VehicleDir = "Data/Vehicles/";    // Shrike, Havoc
        public const string TurretDir = "Data/Turrets/";      // AABarrel, PlasmaBarrel, MortarBarrel, MissileBarrel

        // Prefabs
        public const string PlayerPrefabDir = "Prefabs/Player/";        // Player_Light etc.
        public const string ProjectilePrefabDir = "Prefabs/Projectiles/";
        public const string DeployablePrefabDir = "Prefabs/Deployables/";
        public const string BasePrefabDir = "Prefabs/BaseObjects/";
        public const string VehiclePrefabDir = "Prefabs/Vehicles/";
        public const string FxPrefabDir = "Prefabs/FX/";
        public const string SandboxPrefabDir = "Prefabs/Sandbox/";

        // UI
        public const string PanelSettings = "UI/TarsiegePanelSettings";

        // Optional SunGraphica skin. Absent art is a supported look, not an error —
        // SkinLibrary degrades to the procedural Styles palette. See THIRD_PARTY.md.
        public const string UiSkinDir = "UI/Skin/";
        public const string UiSkinManifest = "UI/Skin/SkinManifest";

        // Third-party attribution shipped into the build. Required: the working-tree
        // licence files live under gitignored directories and vanish on a clean clone.
        public const string CreditsManifest = "Data/Credits/Credits";
    }
}
