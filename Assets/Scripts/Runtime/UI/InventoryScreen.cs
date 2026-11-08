using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Inventory-station loadout workspace: armor selection, ordered weapon slots,
    /// pack/ordnance configuration and a live loadout summary.
    /// Plain class hosted on the UIRouter's modal layer.
    /// </summary>
    public class InventoryScreen
    {
        const int GrenadeMax = 6;
        const int MineMax = 3;

        static readonly string[] ExcludedWeaponIds =
            { "HandGrenade", "Mine", "Elf", "MissileLauncher", "Shocklance" };
        static readonly string[] ArmorOrder = { "Light", "Medium", "Heavy" };

        static readonly Color Surface = new Color32(0x0D, 0x15, 0x1D, 0xF7);
        static readonly Color SurfaceRaised = new Color32(0x15, 0x22, 0x2D, 0xFF);
        static readonly Color SurfaceSoft = new Color32(0x12, 0x1C, 0x25, 0xFF);
        static readonly Color Hairline = new Color(0.25f, 0.85f, 1f, 0.18f);

        readonly VisualElement _panel;
        VisualElement _armorList;
        VisualElement _weaponList;
        VisualElement _packOptions;
        VisualElement _summaryWeapons;
        Button _packHeader;
        Label _slotsLabel;
        Label _grenadeCount;
        Label _mineCount;
        Label _summaryArmor;
        Label _summaryPack;
        Label _summaryCosmetics;
        Label _stationState;
        Label _spinfusorChassisLabel;
        Label _spinfusorColorwayLabel;

        InventoryStation _station;
        PlayerAvatar _avatar;

        readonly List<ArmorDefinition> _armors = new List<ArmorDefinition>();
        readonly List<WeaponDefinition> _weapons = new List<WeaponDefinition>();
        readonly List<PackDefinition> _packs = new List<PackDefinition>();

        ArmorDefinition _selArmor;
        readonly List<string> _selWeapons = new List<string>();
        PackDefinition _selPack;
        int _grenades = 4;
        int _mines = 3;
        int _spinfusorChassis;
        int _spinfusorColorway;
        bool _packOpen;

        public InventoryScreen(VisualElement parent)
        {
            _panel = new VisualElement();
            _panel.style.width = Length.Percent(94);
            _panel.style.maxWidth = 1180f;
            _panel.style.height = Length.Percent(90);
            _panel.style.maxHeight = 760f;
            _panel.style.minHeight = 560f;
            _panel.style.backgroundColor = Surface;
            _panel.style.paddingLeft = 18f;
            _panel.style.paddingRight = 18f;
            _panel.style.paddingTop = 16f;
            _panel.style.paddingBottom = 14f;
            _panel.style.display = DisplayStyle.None;
            _panel.style.overflow = Overflow.Hidden;
            Styles.Border(_panel, 1f, new Color(Styles.Accent.r, Styles.Accent.g, Styles.Accent.b, 0.45f), 6f);

            BuildHeader();

            var body = Styles.Row();
            body.style.flexGrow = 1f;
            body.style.minHeight = 0f;
            body.style.alignItems = Align.Stretch;
            body.Add(BuildArmorColumn());
            body.Add(BuildWeaponColumn());
            body.Add(BuildConfigurationColumn());
            _panel.Add(body);

            var footer = Styles.Row();
            footer.style.justifyContent = Justify.SpaceBetween;
            footer.style.alignItems = Align.Center;
            footer.style.marginTop = 10f;
            footer.Add(Styles.Label("SELECT WEAPONS IN THE ORDER THEY SHOULD OCCUPY YOUR SLOTS", 10, Styles.TextDim));
            footer.Add(Styles.Label("ESC  CLOSE", 10, Styles.TextDim, true));
            _panel.Add(footer);

            parent.Add(_panel);
        }

        void BuildHeader()
        {
            var header = Styles.Row();
            header.style.alignItems = Align.Center;
            header.style.marginBottom = 14f;
            header.style.paddingBottom = 12f;
            header.style.borderBottomWidth = 1f;
            header.style.borderBottomColor = Hairline;

            var identity = Styles.Column();
            identity.style.flexGrow = 1f;
            var title = Styles.Label("ARMORY", 23, Styles.Accent, true);
            title.style.letterSpacing = 4f;
            identity.Add(title);
            var subtitle = Styles.Label("FIELD LOADOUT CONFIGURATOR  //  REFIT AND RESUPPLY", 10, Styles.TextDim, true);
            subtitle.style.letterSpacing = 1.2f;
            subtitle.style.marginTop = 3f;
            identity.Add(subtitle);
            header.Add(identity);

            _stationState = MakeChip("STATION READY", Styles.Positive);
            _stationState.style.marginRight = 10f;
            header.Add(_stationState);

            var close = Styles.Button("×", () =>
            {
                if (UIRouter.Instance != null) UIRouter.Instance.CloseAll();
            });
            close.tooltip = "Close Armory";
            close.style.width = 36f;
            close.style.height = 34f;
            close.style.fontSize = 20f;
            close.style.marginTop = 0f;
            close.style.paddingTop = 0f;
            close.style.paddingBottom = 2f;
            header.Add(close);

            _panel.Add(header);
        }

        VisualElement BuildArmorColumn()
        {
            var col = MakeSection(214f);
            col.style.marginRight = 14f;
            col.Add(MakeSectionTitle("01", "FRAME", "Sets health, energy and weapon capacity"));
            _armorList = Styles.Column();
            _armorList.style.marginTop = 6f;
            col.Add(_armorList);

            var divider = new VisualElement();
            divider.style.height = 1f;
            divider.style.backgroundColor = Hairline;
            divider.style.marginTop = 14f;
            divider.style.marginBottom = 12f;
            col.Add(divider);

            col.Add(Styles.Label("FRAME FILTER", 10, Styles.TextDim, true));
            var note = Styles.Label("Weapon availability updates with the selected frame.", 11, Styles.TextDim);
            note.style.whiteSpace = WhiteSpace.Normal;
            note.style.marginTop = 6f;
            col.Add(note);

            var flex = new VisualElement();
            flex.style.flexGrow = 1f;
            col.Add(flex);
            col.Add(MakeStatusReadout("SERVICE", "HEALTH + ENERGY + AMMO", Styles.Positive));
            return col;
        }

        VisualElement BuildWeaponColumn()
        {
            var col = MakeSection(0f);
            col.style.flexGrow = 1f;
            col.style.minWidth = 470f;
            col.style.marginRight = 14f;

            var heading = Styles.Row();
            heading.style.alignItems = Align.Center;
            heading.style.justifyContent = Justify.SpaceBetween;
            heading.Add(MakeSectionTitle("02", "WEAPON RACK", "Choose in equip order"));
            _slotsLabel = MakeChip("0 / 0 SLOTS", Styles.Accent);
            heading.Add(_slotsLabel);
            col.Add(heading);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1f;
            scroll.style.minHeight = 0f;
            scroll.style.marginTop = 8f;
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _weaponList = scroll.contentContainer;
            _weaponList.style.flexDirection = FlexDirection.Row;
            _weaponList.style.flexWrap = Wrap.Wrap;
            _weaponList.style.alignContent = Align.FlexStart;
            col.Add(scroll);
            return col;
        }

        VisualElement BuildConfigurationColumn()
        {
            var col = MakeSection(284f);
            col.Add(MakeSectionTitle("03", "FIELD KIT", "Rig and ordnance"));

            var packLabel = Styles.Label("RIG", 10, Styles.TextDim, true);
            packLabel.style.marginTop = 8f;
            col.Add(packLabel);
            _packHeader = Styles.Button("NONE  ▾", TogglePackOptions);
            _packHeader.style.height = 38f;
            _packHeader.style.unityTextAlign = TextAnchor.MiddleLeft;
            col.Add(_packHeader);

            var packScroll = new ScrollView(ScrollViewMode.Vertical);
            packScroll.style.maxHeight = 170f;
            packScroll.style.marginTop = 3f;
            packScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _packOptions = packScroll.contentContainer;
            packScroll.style.display = DisplayStyle.None;
            col.Add(packScroll);

            var cosmetic = Styles.Label("DISC LAUNCHER CUSTOMIZATION", 10, Styles.TextDim, true);
            cosmetic.style.marginTop = 12f;
            col.Add(cosmetic);
            col.Add(MakeCycleSelector("CHASSIS", () => _spinfusorChassis,
                v => _spinfusorChassis = v, SpinfusorCustomizationCatalog.ChassisName,
                SpinfusorCustomizationCatalog.ChassisCount, out _spinfusorChassisLabel));
            col.Add(MakeCycleSelector("COLORWAY", () => _spinfusorColorway,
                v => _spinfusorColorway = v, SpinfusorCustomizationCatalog.ColorwayName,
                SpinfusorCustomizationCatalog.ColorwayCount, out _spinfusorColorwayLabel));

            var ordnance = Styles.Label("ORDNANCE", 10, Styles.TextDim, true);
            ordnance.style.marginTop = 12f;
            col.Add(ordnance);
            col.Add(MakeStepper("GRENADES", "AREA DENIAL", () => _grenades, v => _grenades = v,
                GrenadeMax, out _grenadeCount));
            col.Add(MakeStepper("MINES", "DEFENSIVE", () => _mines, v => _mines = v,
                MineMax, out _mineCount));

            var summaryHeader = Styles.Label("LOADOUT MANIFEST", 10, Styles.TextDim, true);
            summaryHeader.style.marginTop = 16f;
            col.Add(summaryHeader);

            var summary = Styles.Column();
            summary.style.backgroundColor = new Color(0f, 0f, 0f, 0.2f);
            summary.style.paddingLeft = 10f;
            summary.style.paddingRight = 10f;
            summary.style.paddingTop = 8f;
            summary.style.paddingBottom = 8f;
            summary.style.marginTop = 5f;
            Styles.Border(summary, 1f, Hairline, 3f);
            _summaryArmor = MakeSummaryLine("FRAME", "—");
            _summaryPack = MakeSummaryLine("RIG", "—");
            _summaryCosmetics = MakeSummaryLine("DISC", "—");
            _summaryCosmetics.style.whiteSpace = WhiteSpace.Normal;
            summary.Add(_summaryArmor);
            summary.Add(_summaryPack);
            summary.Add(_summaryCosmetics);
            _summaryWeapons = Styles.Column();
            _summaryWeapons.style.marginTop = 5f;
            summary.Add(_summaryWeapons);
            col.Add(summary);

            var flex = new VisualElement();
            flex.style.flexGrow = 1f;
            flex.style.minHeight = 10f;
            col.Add(flex);

            var apply = Styles.Button("APPLY LOADOUT", Apply);
            apply.style.height = 48f;
            apply.style.fontSize = 16f;
            apply.style.letterSpacing = 1.5f;
            apply.style.unityFontStyleAndWeight = FontStyle.Bold;
            apply.style.backgroundColor = new Color(Styles.Accent.r, Styles.Accent.g, Styles.Accent.b, 0.2f);
            apply.style.color = Styles.Accent;
            Styles.Border(apply, 1f, Styles.Accent, 4f);
            col.Add(apply);
            return col;
        }

        VisualElement MakeSection(float width)
        {
            var section = Styles.Column();
            if (width > 0f)
            {
                section.style.width = width;
                section.style.flexShrink = 0f;
            }
            section.style.backgroundColor = SurfaceSoft;
            section.style.paddingLeft = 12f;
            section.style.paddingRight = 12f;
            section.style.paddingTop = 12f;
            section.style.paddingBottom = 12f;
            Styles.Border(section, 1f, Hairline, 4f);
            return section;
        }

        VisualElement MakeSectionTitle(string number, string title, string caption)
        {
            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.flexGrow = 1f;

            var index = Styles.Label(number, 11, Styles.Accent, true);
            index.style.width = 28f;
            index.style.height = 28f;
            index.style.unityTextAlign = TextAnchor.MiddleCenter;
            index.style.backgroundColor = new Color(Styles.Accent.r, Styles.Accent.g, Styles.Accent.b, 0.12f);
            Styles.Border(index, 1f, Hairline, 3f);
            row.Add(index);

            var copy = Styles.Column();
            copy.style.marginLeft = 8f;
            var heading = Styles.Label(title, 12, Styles.Text, true);
            heading.style.letterSpacing = 1.5f;
            copy.Add(heading);
            copy.Add(Styles.Label(caption, 9, Styles.TextDim));
            row.Add(copy);
            return row;
        }

        Label MakeChip(string text, Color color)
        {
            var chip = Styles.Label(text, 10, color, true);
            chip.style.height = 28f;
            chip.style.paddingLeft = 9f;
            chip.style.paddingRight = 9f;
            chip.style.unityTextAlign = TextAnchor.MiddleCenter;
            chip.style.backgroundColor = new Color(color.r, color.g, color.b, 0.1f);
            Styles.Border(chip, 1f, new Color(color.r, color.g, color.b, 0.35f), 3f);
            return chip;
        }

        VisualElement MakeStatusReadout(string heading, string value, Color color)
        {
            var box = Styles.Column();
            box.style.backgroundColor = new Color(color.r, color.g, color.b, 0.06f);
            box.style.paddingLeft = 9f;
            box.style.paddingRight = 9f;
            box.style.paddingTop = 7f;
            box.style.paddingBottom = 7f;
            Styles.Border(box, 1f, new Color(color.r, color.g, color.b, 0.2f), 3f);
            box.Add(Styles.Label(heading, 9, color, true));
            var detail = Styles.Label(value, 10, Styles.TextDim, true);
            detail.style.marginTop = 2f;
            box.Add(detail);
            return box;
        }

        Label MakeSummaryLine(string key, string value)
        {
            var line = Styles.Label(key + "  //  " + value, 10, Styles.TextDim, true);
            line.style.marginBottom = 3f;
            return line;
        }

        VisualElement MakeStepper(string label, string caption, Func<int> get, Action<int> set,
            int max, out Label countLabel)
        {
            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.height = 42f;
            row.style.marginTop = 5f;
            row.style.backgroundColor = SurfaceRaised;
            row.style.paddingLeft = 8f;
            row.style.paddingRight = 5f;
            Styles.Border(row, 1f, Hairline, 3f);

            var identity = Styles.Column();
            identity.style.flexGrow = 1f;
            identity.Add(Styles.Label(label, 11, Styles.Text, true));
            identity.Add(Styles.Label(caption, 8, Styles.TextDim));
            row.Add(identity);

            Label count = Styles.Label(get().ToString(), 14, Styles.Accent, true);
            var minus = Styles.Button("−", () =>
            {
                set(Mathf.Max(0, get() - 1));
                count.text = get().ToString();
                RefreshSummary();
            });
            minus.style.width = 28f;
            minus.style.height = 28f;
            minus.style.marginTop = 0f;
            minus.style.paddingLeft = 0f;
            minus.style.paddingRight = 0f;
            row.Add(minus);

            count.style.width = 28f;
            count.style.unityTextAlign = TextAnchor.MiddleCenter;
            row.Add(count);

            var plus = Styles.Button("+", () =>
            {
                set(Mathf.Min(max, get() + 1));
                count.text = get().ToString();
                RefreshSummary();
            });
            plus.style.width = 28f;
            plus.style.height = 28f;
            plus.style.marginTop = 0f;
            plus.style.paddingLeft = 0f;
            plus.style.paddingRight = 0f;
            row.Add(plus);

            countLabel = count;
            return row;
        }

        VisualElement MakeCycleSelector(string label, Func<int> get, Action<int> set,
            Func<int, string> display, int choiceCount, out Label valueLabel)
        {
            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.height = 38f;
            row.style.marginTop = 4f;
            row.style.backgroundColor = SurfaceRaised;
            row.style.paddingLeft = 7f;
            row.style.paddingRight = 4f;
            Styles.Border(row, 1f, Hairline, 3f);

            var identity = Styles.Label(label, 9, Styles.TextDim, true);
            identity.style.width = 62f;
            row.Add(identity);

            var previous = Styles.Button("‹", () =>
            {
                set((get() + choiceCount - 1) % choiceCount);
                RefreshCosmeticLabels();
                RefreshSummary();
            });
            previous.style.width = 25f;
            previous.style.height = 26f;
            previous.style.marginTop = 0f;
            previous.style.paddingLeft = 0f;
            previous.style.paddingRight = 0f;
            row.Add(previous);

            Label value = Styles.Label(display(get()), 8, Styles.Text, true);
            value.style.flexGrow = 1f;
            value.style.unityTextAlign = TextAnchor.MiddleCenter;
            value.style.whiteSpace = WhiteSpace.Normal;
            row.Add(value);

            var next = Styles.Button("›", () =>
            {
                set((get() + 1) % choiceCount);
                RefreshCosmeticLabels();
                RefreshSummary();
            });
            next.style.width = 25f;
            next.style.height = 26f;
            next.style.marginTop = 0f;
            next.style.paddingLeft = 0f;
            next.style.paddingRight = 0f;
            row.Add(next);

            valueLabel = value;
            return row;
        }

        void RefreshCosmeticLabels()
        {
            if (_spinfusorChassisLabel != null)
                _spinfusorChassisLabel.text = SpinfusorCustomizationCatalog.ChassisName(_spinfusorChassis);
            if (_spinfusorColorwayLabel != null)
                _spinfusorColorwayLabel.text = SpinfusorCustomizationCatalog.ColorwayName(_spinfusorColorway);
        }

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
            RefreshCosmeticLabels();
            _stationState.text = station == null ? "LOADOUT PREVIEW" : "STATION READY";
            _stationState.style.color = station == null ? Styles.Warn : Styles.Positive;
            RefreshSummary();
            _panel.style.display = DisplayStyle.Flex;
        }

        public void Hide()
        {
            _panel.style.display = DisplayStyle.None;
            _packOpen = false;
            SetPackOptionsVisible(false);
        }

        void LoadCatalogs()
        {
            _armors.Clear();
            var armors = Resources.LoadAll<ArmorDefinition>(TarsiegePaths.ArmorDir.TrimEnd('/'));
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
            _spinfusorChassis = SpinfusorCustomizationCatalog.ClampChassis(loadout.spinfusorChassis);
            _spinfusorColorway = SpinfusorCustomizationCatalog.ClampColorway(loadout.spinfusorColorway);
        }

        int SlotCount => _selArmor != null ? _selArmor.weaponSlots : 4;

        void TrimSelectionToSlots()
        {
            int slots = SlotCount;
            if (_selWeapons.Count > slots)
                _selWeapons.RemoveRange(slots, _selWeapons.Count - slots);
        }

        void RebuildArmorList()
        {
            _armorList.Clear();
            foreach (var armor in _armors)
            {
                var a = armor;
                string name = string.IsNullOrEmpty(a.displayName) ? a.name : a.displayName;
                bool selected = a == _selArmor;
                var button = Styles.Button("", () => SelectArmor(a));
                button.style.height = 64f;
                button.style.marginTop = 6f;
                button.style.paddingLeft = 8f;
                button.style.paddingRight = 8f;

                var row = Styles.Row();
                row.pickingMode = PickingMode.Ignore;
                row.style.alignItems = Align.Center;

                var glyph = MakeIconWell(ArmorCode(a.name), "FRAME ICON");
                glyph.style.width = 42f;
                glyph.style.height = 42f;
                row.Add(glyph);

                var copy = Styles.Column();
                copy.style.flexGrow = 1f;
                copy.style.marginLeft = 9f;
                copy.Add(Styles.Label(name.ToUpperInvariant(), 12, selected ? Styles.Accent : Styles.Text, true));
                copy.Add(Styles.Label(a.weaponSlots + " WEAPON SLOTS", 9, Styles.TextDim, true));
                row.Add(copy);

                button.Add(row);
                Styles.SetSelected(button, selected);
                _armorList.Add(button);
            }
        }

        void SelectArmor(ArmorDefinition armor)
        {
            _selArmor = armor;
            for (int i = _selWeapons.Count - 1; i >= 0; i--)
                if (armor != null && !armor.AllowsWeapon(_selWeapons[i]))
                    _selWeapons.RemoveAt(i);
            TrimSelectionToSlots();
            RebuildArmorList();
            RebuildWeaponList();
            RefreshSummary();
        }

        void RebuildWeaponList()
        {
            _weaponList.Clear();
            foreach (var weapon in _weapons)
            {
                var w = weapon;
                if (_selArmor != null && !_selArmor.AllowsWeapon(w.name)) continue;
                _weaponList.Add(MakeWeaponCard(w));
            }

            _slotsLabel.text = _selWeapons.Count + " / " + SlotCount + " SLOTS";
            Color color = _selWeapons.Count >= SlotCount ? Styles.Warn : Styles.Accent;
            _slotsLabel.style.color = color;
            _slotsLabel.style.backgroundColor = new Color(color.r, color.g, color.b, 0.1f);
            _slotsLabel.style.borderLeftColor = new Color(color.r, color.g, color.b, 0.35f);
            _slotsLabel.style.borderRightColor = new Color(color.r, color.g, color.b, 0.35f);
            _slotsLabel.style.borderTopColor = new Color(color.r, color.g, color.b, 0.35f);
            _slotsLabel.style.borderBottomColor = new Color(color.r, color.g, color.b, 0.35f);
        }

        Button MakeWeaponCard(WeaponDefinition weapon)
        {
            int order = _selWeapons.IndexOf(weapon.name);
            bool selected = order >= 0;
            var card = Styles.Button("", () => ToggleWeapon(weapon.name));
            card.style.width = Length.Percent(48.6f);
            card.style.height = 76f;
            card.style.marginRight = 6f;
            card.style.marginBottom = 6f;
            card.style.paddingLeft = 8f;
            card.style.paddingRight = 8f;
            card.style.paddingTop = 7f;
            card.style.paddingBottom = 7f;

            var row = Styles.Row();
            row.pickingMode = PickingMode.Ignore;
            row.style.alignItems = Align.Center;
            row.style.flexGrow = 1f;

            var icon = MakeWeaponIconWell(weapon);
            row.Add(icon);

            var copy = Styles.Column();
            copy.style.flexGrow = 1f;
            copy.style.minWidth = 0f;
            copy.style.marginLeft = 9f;
            var displayName = string.IsNullOrEmpty(weapon.displayName) ? weapon.name : weapon.displayName;
            copy.Add(Styles.Label(displayName.ToUpperInvariant(), 11, selected ? Styles.Accent : Styles.Text, true));
            string resource = weapon.maxAmmo > 0 ? weapon.maxAmmo + " RESERVE" : "ENERGY FEED";
            copy.Add(Styles.Label(resource, 8, Styles.TextDim, true));
            row.Add(copy);

            var slot = Styles.Label(selected ? (order + 1).ToString("00") : "+", selected ? 13 : 16,
                selected ? Styles.Accent : Styles.TextDim, true);
            slot.style.width = 30f;
            slot.style.height = 30f;
            slot.style.unityTextAlign = TextAnchor.MiddleCenter;
            slot.style.backgroundColor = selected
                ? new Color(Styles.Accent.r, Styles.Accent.g, Styles.Accent.b, 0.12f)
                : new Color(1f, 1f, 1f, 0.03f);
            Styles.Border(slot, 1f, selected ? Hairline : new Color(1f, 1f, 1f, 0.08f), 3f);
            row.Add(slot);

            card.Add(row);
            Styles.SetSelected(card, selected);
            return card;
        }

        VisualElement MakeWeaponIconWell(WeaponDefinition weapon)
        {
            string assetName = weapon != null ? weapon.name : string.Empty;
            Texture2D texture = string.IsNullOrEmpty(assetName)
                ? null
                : Resources.Load<Texture2D>("UI/Inventory/Weapons/" + assetName);
            string tooltip = texture == null
                ? "WEAPON ICON"
                : (string.IsNullOrEmpty(weapon.displayName)
                ? assetName
                : weapon.displayName) + " approved weapon art";
            return MakeIconWell(WeaponCode(weapon), tooltip, texture);
        }

        VisualElement MakeIconWell(string code, string tooltip, Texture2D texture = null)
        {
            var well = new VisualElement();
            well.pickingMode = PickingMode.Ignore;
            well.tooltip = tooltip;
            well.style.width = 58f;
            well.style.height = 48f;
            well.style.flexShrink = 0f;
            well.style.justifyContent = Justify.Center;
            well.style.alignItems = Align.Center;
            well.style.backgroundColor = new Color(0f, 0f, 0f, texture != null ? 0.34f : 0.28f);
            Styles.Border(well, 1f, Hairline, 3f);

            if (texture != null)
            {
                var art = new Image
                {
                    image = texture,
                    scaleMode = ScaleMode.ScaleToFit,
                    pickingMode = PickingMode.Ignore
                };
                art.style.width = 54f;
                art.style.height = 44f;
                well.Add(art);
                return well;
            }

            var label = Styles.Label(code, 10, Styles.Accent, true);
            label.style.letterSpacing = 1.2f;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            well.Add(label);
            return well;
        }

        static string ArmorCode(string name)
        {
            if (string.IsNullOrEmpty(name)) return "AR";
            if (name.StartsWith("Light", StringComparison.OrdinalIgnoreCase)) return "LT";
            if (name.StartsWith("Medium", StringComparison.OrdinalIgnoreCase)) return "MD";
            if (name.StartsWith("Heavy", StringComparison.OrdinalIgnoreCase)) return "HV";
            return name.Substring(0, Mathf.Min(2, name.Length)).ToUpperInvariant();
        }

        static string WeaponCode(WeaponDefinition weapon)
        {
            string name = weapon != null && !string.IsNullOrEmpty(weapon.displayName)
                ? weapon.displayName
                : weapon != null ? weapon.name : "WP";
            var words = name.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2) return (words[0][0].ToString() + words[1][0]).ToUpperInvariant();
            return name.Substring(0, Mathf.Min(2, name.Length)).ToUpperInvariant();
        }

        void ToggleWeapon(string assetName)
        {
            if (_selWeapons.Contains(assetName)) _selWeapons.Remove(assetName);
            else if (_selWeapons.Count < SlotCount) _selWeapons.Add(assetName);
            RebuildWeaponList();
            RefreshSummary();
        }

        void TogglePackOptions()
        {
            _packOpen = !_packOpen;
            SetPackOptionsVisible(_packOpen);
            if (_packOpen) RebuildPackOptions();
        }

        void SetPackOptionsVisible(bool visible)
        {
            var scroll = _packOptions != null ? _packOptions.parent as ScrollView : null;
            if (scroll != null) scroll.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void RebuildPackWidget()
        {
            _packHeader.text = (_selPack != null ? _selPack.displayName : "None").ToUpperInvariant() + "  ▾";
            _packOpen = false;
            SetPackOptionsVisible(false);
        }

        void RebuildPackOptions()
        {
            _packOptions.Clear();
            var none = Styles.Button("NONE", () => SelectPack(null));
            none.style.unityTextAlign = TextAnchor.MiddleLeft;
            Styles.SetSelected(none, _selPack == null);
            _packOptions.Add(none);
            foreach (var pack in _packs)
            {
                var p = pack;
                var b = Styles.Button(p.displayName.ToUpperInvariant(), () => SelectPack(p));
                b.style.unityTextAlign = TextAnchor.MiddleLeft;
                Styles.SetSelected(b, p == _selPack);
                _packOptions.Add(b);
            }
        }

        void SelectPack(PackDefinition pack)
        {
            _selPack = pack;
            RebuildPackWidget();
            RefreshSummary();
        }

        void RefreshSummary()
        {
            if (_summaryArmor == null || _summaryPack == null || _summaryCosmetics == null ||
                _summaryWeapons == null) return;
            string armor = _selArmor != null
                ? (string.IsNullOrEmpty(_selArmor.displayName) ? _selArmor.name : _selArmor.displayName)
                : "—";
            string pack = _selPack != null ? _selPack.displayName : "NONE";
            _summaryArmor.text = "FRAME  //  " + armor.ToUpperInvariant();
            _summaryPack.text = "RIG    //  " + pack.ToUpperInvariant();
            _summaryCosmetics.text = "DISC   //  " +
                SpinfusorCustomizationCatalog.ChassisName(_spinfusorChassis) + "\n" +
                "COLOR  //  " + SpinfusorCustomizationCatalog.ColorwayName(_spinfusorColorway);

            _summaryWeapons.Clear();
            if (_selWeapons.Count == 0)
            {
                _summaryWeapons.Add(Styles.Label("WEAPONS  //  EMPTY", 9, Styles.Warn, true));
            }
            else
            {
                for (int i = 0; i < _selWeapons.Count; i++)
                {
                    string display = _selWeapons[i];
                    foreach (var weapon in _weapons)
                        if (weapon.name == _selWeapons[i])
                        {
                            display = string.IsNullOrEmpty(weapon.displayName) ? weapon.name : weapon.displayName;
                            break;
                        }
                    _summaryWeapons.Add(Styles.Label((i + 1).ToString("00") + "  " + display.ToUpperInvariant(),
                        9, Styles.TextDim, true));
                }
            }

            _summaryWeapons.Add(Styles.Label("ORDNANCE  //  " + _grenades + "G  " + _mines + "M",
                9, Styles.TextDim, true));
        }

        void Apply()
        {
            if (_selArmor == null && _armors.Count > 0) _selArmor = _armors[0];

            var loadout = new Loadout
            {
                armor = _selArmor != null ? _selArmor.name : "Medium",
                weapons = new List<string>(_selWeapons),
                pack = _selPack != null ? _selPack.name : "",
                grenades = _grenades,
                mines = _mines,
                spinfusorChassis = _spinfusorChassis,
                spinfusorColorway = _spinfusorColorway
            };

            if (_station != null && _avatar != null) _station.Refit(_avatar, loadout);
            else if (_avatar != null) _avatar.ApplyLoadout(loadout);

            LoadoutStore.Save(loadout);
            if (UIRouter.Instance != null) UIRouter.Instance.CloseAll();
        }
    }
}
