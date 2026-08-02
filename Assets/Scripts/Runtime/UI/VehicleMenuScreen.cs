using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Vehicle-station spawn menu: one row per VehicleDefinition with a SPAWN button.
    /// Plain class hosted on the UIRouter's modal layer.
    /// </summary>
    public class VehicleMenuScreen
    {
        readonly VisualElement _panel;
        readonly VisualElement _list;
        VehicleStation _station;

        public VehicleMenuScreen(VisualElement parent)
        {
            _panel = new VisualElement();
            Styles.Panel(_panel);
            _panel.style.width = 440f;
            _panel.style.display = DisplayStyle.None;

            var title = Styles.Label("VEHICLE STATION", 20, Styles.Accent, true);
            title.style.letterSpacing = 3f;
            title.style.marginBottom = 10f;
            _panel.Add(title);

            _list = Styles.Column();
            _panel.Add(_list);
            parent.Add(_panel);
        }

        public void Show(VehicleStation station, PlayerAvatar avatar)
        {
            _station = station;
            _list.Clear();

            var defs = Resources.LoadAll<VehicleDefinition>(TarsiegePaths.VehicleDir.TrimEnd('/'));
            Array.Sort(defs, (a, b) => string.Compare(a.displayName, b.displayName, StringComparison.Ordinal));

            if (defs.Length == 0)
            {
                _list.Add(Styles.Label("No vehicles available.", 13, Styles.TextDim, false));
            }
            else
            {
                foreach (var vdef in defs)
                {
                    var def = vdef;
                    if (def == null) continue;

                    var row = Styles.Row();
                    row.style.alignItems = Align.Center;
                    row.style.justifyContent = Justify.SpaceBetween;
                    row.style.marginTop = 4f;

                    string name = string.IsNullOrEmpty(def.displayName) ? def.name : def.displayName;
                    row.Add(Styles.Label(name, 15, Styles.Text, true));

                    var spawn = Styles.Button("SPAWN", () => Spawn(def));
                    spawn.style.width = 110f;
                    spawn.style.color = Styles.Accent;
                    Styles.Border(spawn, 1f, Styles.Accent, 3f);
                    row.Add(spawn);
                    _list.Add(row);
                }
            }
            _panel.style.display = DisplayStyle.Flex;
        }

        public void Hide() => _panel.style.display = DisplayStyle.None;

        void Spawn(VehicleDefinition def)
        {
            // Pass the definition itself — the string round-trip through vehicleId broke
            // for defs whose vehicleId casing did not match their asset name (R35, Sparrow).
            if (_station != null && def != null) _station.SpawnVehicle(def);
            if (UIRouter.Instance != null) UIRouter.Instance.CloseAll();
        }
    }
}
