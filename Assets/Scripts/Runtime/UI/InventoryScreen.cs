using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Inventory-station loadout screen: armor radio column, armor-filtered weapon
    /// multi-select (click order preserved), pack dropdown + grenade/mine steppers, APPLY.
    /// Plain class hosted on the UIRouter's modal layer.
    /// </summary>
    public class InventoryScreen
    {
        const int GrenadeMax = 6;
        const int MineMax = 3;

        static readonly string[] ExcludedWeaponIds = { "HandGrenade", "Mine" };
        static readonly string[] ArmorOrder = { "Light", "Medium", "Heavy" };

        readonly VisualElement _panel;
        VisualElement _armorList, _weaponList, _packOptions;
        Button _packHeader;
        Label _slotsLabel, _grenadeCount, _mineCount;

        InventoryStation _station;
        PlayerAvatar _avatar;

        readonly List<ArmorDefinition> _armors = new List<ArmorDefinition>();
        readonly List<WeaponDefinition> _weapons = new List<WeaponDefinition>();
        readonly List<PackDefinition> _packs = new List<PackDefinition>();

        ArmorDefinition _selArmor;
        readonly List<string> _selWeapons = new List<string>(); // asset names, click order
        PackDefinition _selPack;
        int _grenades = 4;
        int _mines = 3;
        bool _packOpen;

        public InventoryScreen(VisualElement parent)
        {
            _panel = new VisualElement();
            Styles.Panel(_panel);
            _panel.style.width = 880f;
            _panel.style.maxHeight = Length.Percent(88);
            _panel.style.display = DisplayStyle.None;

            var title = Styles.Label("INVENTORY STATION", 20, Styles.Accent, true);
            title.style.letterSpacing = 3f;
            title.style.marginBottom = 10f;
            _panel.Add(title);

            var cols = Styles.Row();
            cols.style.alignItems = Align.Stretch;

            // Column 1: armor.
            var col1 = Styles.Column();
            col1.style.width = 180f;
            col1.style.marginRight = 16f;
            col1.Add(Styles.Header("ARMOR"));
            _armorList = Styles.Column();
            col1.Add(_armorList);
            cols.Add(col1);

            // Column 2: weapons.
            var col2 = Styles.Column();
            col2.style.flexGrow = 1f;
            col2.style.marginRight = 16f;
            var wHeader = Styles.Row();
            wHeader.style.justifyContent = Justify.SpaceBetween;
            wHeader.Add(Styles.Header("WEAPONS"));
            _slotsLabel = Styles.Label("0/0", 12, Styles.Accent, true);
            wHeader.Add(_slotsLabel);
            col2.Add(wHeader);
            _weaponList = Styles.Column();
            col2.Add(_weaponList);
            cols.Add(col2);

            // Column 3: pack + ordnance + apply.
            var col3 = Styles.Column();
            col3.style.width = 250f;
            col3.Add(Styles.Header("PACK"));
            _packHeader = Styles.Button("None  ▾", TogglePackOptions);
            _packHeader.style.unityTextAlign = TextAnchor.MiddleLeft;
            col3.Add(_packHeader);
            _packOptions = Styles.Column();
            _packOptions.style.display = DisplayStyle.None;
            _packOptions.style.marginLeft = 10f;
            col3.Add(_packOptions);

            var ordnance = Styles.Header("ORDNANCE");
            ordnance.style.marginTop = 14f;
            col3.Add(ordnance);
            col3.Add(MakeStepper("GRENADES", () => _grenades, v => _grenades = v, GrenadeMax, out _grenadeCount));
            col3.Add(MakeStepper("MINES", () => _mines, v => _mines = v, MineMax, out _mineCount));

            var flex = new VisualElement();
            flex.style.flexGrow = 1f;
            flex.style.minHeight = 14f;
            col3.Add(flex);

            var apply = Styles.Button("APPLY", Apply);
            apply.style.height = 44f;
            apply.style.fontSize = 18f;
            apply.style.unityFontStyleAndWeight = FontStyle.Bold;
            apply.style.backgroundColor = new Color(Styles.Accent.r, Styles.Accent.g, Styles.Accent.b, 0.22f);
            apply.style.color = Styles.Accent;
            Styles.Border(apply, 1f, Styles.Accent, 4f);
            col3.Add(apply);
            cols.Add(col3);

            _panel.Add(cols);
            parent.Add(_panel);
        }

        VisualElement MakeStepper(string label, Func<int> get, Action<int> set, int max, out Label countLabel)
        {
            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.marginTop = 4f;

            var name = Styles.Label(label, 12, Styles.TextDim, false);
            name.style.width = 90f;
            row.Add(name);

            Label count = Styles.Label(get().ToString(), 14, Styles.Text, true);

            var minus = Styles.Button("−", () =>
            {
                set(Mathf.Max(0, get() - 1));
                count.text = get().ToString();
            });
            minus.style.width = 30f;
            row.Add(minus);

            count.style.width = 36f;
            count.style.unityTextAlign = TextAnchor.MiddleCenter;
            row.Add(count);

            var plus = Styles.Button("+", () =>
            {
                set(Mathf.Min(max, get() + 1));
                count.text = get().ToString();
            });
            plus.style.width = 30f;
            row.Add(plus);

            countLabel = count;
            return row;
        }

        // ------------------------------------------------------------------ show / hide

        public void Show(InventoryStation station, PlayerAvatar avatar)
        {
            _station = station;
            _avatar = avatar;
            LoadCatalogs();
            Prefill();
            RebuildArmorList();
            RebuildWeaponList();
            RebuildPackWidget();
            _grenadeCount.text = _grenades.ToString();
            _mineCount.text = _mines.ToString();
            _panel.style.display = DisplayStyle.Flex;
        }

        public void Hide()
        {
            _panel.style.display = DisplayStyle.None;
            _packOpen = false;
            _packOptions.style.display = DisplayStyle.None;
        }

        void LoadCatalogs()
        {
            _armors.Clear();
            var armors = Resources.LoadAll<ArmorDefinition>(TarsiegePaths.ArmorDir.TrimEnd('/'));
            // Fixed Light/Medium/Heavy ordering; anything else appended alphabetically.
            foreach (var wanted in ArmorOrder)
                foreach (var a in armors)
                    if (a != null && a.name == wanted) _armors.Add(a);
            foreach (var a in armors)
                if (a != null && !_armors.Contains(a)) _armors.Add(a);

            _weapons.Clear();
            var weapons = Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir.TrimEnd('/'));
            foreach (var w in weapons)
            {
                if (w == null) continue;
                bool excluded = false;
                foreach (var id in ExcludedWeaponIds)
                    if (w.weaponId == id) { excluded = true; break; }
                if (!excluded) _weapons.Add(w);
            }
            _weapons.Sort((a, b) => string.Compare(a.displayName, b.displayName, StringComparison.Ordinal));

            _packs.Clear();
            var packs = Resources.LoadAll<PackDefinition>(TarsiegePaths.PackDir.TrimEnd('/'));
            foreach (var p in packs)
                if (p != null) _packs.Add(p);
            _packs.Sort((a, b) => string.Compare(a.displayName, b.displayName, StringComparison.Ordinal));
        }

        void Prefill()
        {
            Loadout loadout = _avatar != null ? _avatar.CurrentLoadout : LoadoutStore.Load();
            if (loadout == null) loadout = new Loadout();

            _selArmor = null;
            foreach (var a in _armors)
                if (a.name == loadout.armor) { _selArmor = a; break; }
            if (_selArmor == null && _armors.Count > 0) _selArmor = _armors[0];

            _selWeapons.Clear();
            if (loadout.weapons != null)
            {
                foreach (var name in loadout.weapons)
                {
                    if (_selWeapons.Contains(name)) continue;
                    bool exists = false;
                    foreach (var w in _weapons)
                        if (w.name == name) { exists = true; break; }
                    if (!exists) continue;
                    if (_selArmor != null && !_selArmor.AllowsWeapon(name)) continue;
                    _selWeapons.Add(name);
                }
            }
            TrimSelectionToSlots();

            _selPack = null;
            if (!string.IsNullOrEmpty(loadout.pack))
                foreach (var p in _packs)
                    if (p.name == loadout.pack) { _selPack = p; break; }

            _grenades = Mathf.Clamp(loadout.grenades, 0, GrenadeMax);
            _mines = Mathf.Clamp(loadout.mines, 0, MineMax);
        }

        int SlotCount => _selArmor != null ? _selArmor.weaponSlots : 4;

        void TrimSelectionToSlots()
        {
            int slots = SlotCount;
            if (_selWeapons.Count > slots)
                _selWeapons.RemoveRange(slots, _selWeapons.Count - slots);
        }

        // ------------------------------------------------------------------ rebuild

        void RebuildArmorList()
        {
            _armorList.Clear();
            foreach (var armor in _armors)
            {
                var a = armor;
                string text = string.IsNullOrEmpty(a.displayName) ? a.name : a.displayName;
                var b = Styles.Button(text + "   (" + a.weaponSlots + " slots)", () => SelectArmor(a));
                b.style.unityTextAlign = TextAnchor.MiddleLeft;
                Styles.SetSelected(b, a == _selArmor);
                _armorList.Add(b);
            }
        }

        void SelectArmor(ArmorDefinition armor)
        {
            _selArmor = armor;
            // Drop selections this armor forbids, then trim to its slot count.
            for (int i = _selWeapons.Count - 1; i >= 0; i--)
                if (armor != null && !armor.AllowsWeapon(_selWeapons[i]))
                    _selWeapons.RemoveAt(i);
            TrimSelectionToSlots();
            RebuildArmorList();
            RebuildWeaponList();
        }

        void RebuildWeaponList()
        {
            _weaponList.Clear();
            foreach (var weapon in _weapons)
            {
                var w = weapon;
                if (_selArmor != null && !_selArmor.AllowsWeapon(w.name)) continue;
                int order = _selWeapons.IndexOf(w.name);
                string text = order >= 0
                    ? (order + 1) + ".  " + w.displayName
                    : w.displayName;
                var b = Styles.Button(text, () => ToggleWeapon(w.name));
                b.style.unityTextAlign = TextAnchor.MiddleLeft;
                Styles.SetSelected(b, order >= 0);
                _weaponList.Add(b);
            }
            _slotsLabel.text = _selWeapons.Count + "/" + SlotCount;
            _slotsLabel.style.color = _selWeapons.Count >= SlotCount ? Styles.Warn : Styles.Accent;
        }

        void ToggleWeapon(string assetName)
        {
            if (_selWeapons.Contains(assetName)) _selWeapons.Remove(assetName);
            else if (_selWeapons.Count < SlotCount) _selWeapons.Add(assetName);
            RebuildWeaponList();
        }

        void TogglePackOptions()
        {
            _packOpen = !_packOpen;
            _packOptions.style.display = _packOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (_packOpen) RebuildPackOptions();
        }

        void RebuildPackWidget()
        {
            _packHeader.text = (_selPack != null ? _selPack.displayName : "None") + "  ▾";
            _packOpen = false;
            _packOptions.style.display = DisplayStyle.None;
        }

        void RebuildPackOptions()
        {
            _packOptions.Clear();
            var none = Styles.Button("None", () => SelectPack(null));
            none.style.unityTextAlign = TextAnchor.MiddleLeft;
            Styles.SetSelected(none, _selPack == null);
            _packOptions.Add(none);
            foreach (var pack in _packs)
            {
                var p = pack;
                var b = Styles.Button(p.displayName, () => SelectPack(p));
                b.style.unityTextAlign = TextAnchor.MiddleLeft;
                Styles.SetSelected(b, p == _selPack);
                _packOptions.Add(b);
            }
        }

        void SelectPack(PackDefinition pack)
        {
            _selPack = pack;
            RebuildPackWidget();
        }

        // ------------------------------------------------------------------ apply

        void Apply()
        {
            if (_selArmor == null && _armors.Count > 0) _selArmor = _armors[0];

            var loadout = new Loadout
            {
                armor = _selArmor != null ? _selArmor.name : "Medium",
                weapons = new List<string>(_selWeapons),
                pack = _selPack != null ? _selPack.name : "",
                grenades = _grenades,
                mines = _mines
            };

            if (_station != null && _avatar != null) _station.Refit(_avatar, loadout);
            else if (_avatar != null) _avatar.ApplyLoadout(loadout);

            LoadoutStore.Save(loadout);
            if (UIRouter.Instance != null) UIRouter.Instance.CloseAll();
        }
    }
}
