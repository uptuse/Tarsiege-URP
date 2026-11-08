using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    public class MaterialVariantViewerWindow : EditorWindow
    {
        const string WindowPath = "Let Gravity Wait/Presentation/Material Variant Lighting Viewer";
        const string WeaponRoot = "Assets/Content/MaterialVariants/Weapons/Prefabs";
        const string WingRoot = "Assets/Content/MaterialVariants/Wings/Prefabs";
        const float MouseRotateSpeed = 0.4f;

        [MenuItem(WindowPath)]
        public static void Open()
        {
            var window = GetWindow<MaterialVariantViewerWindow>("Variant Viewer");
            window.minSize = new Vector2(840, 560);
            window.Show();
        }

        readonly List<VariantEntry> _weaponEntries = new();
        readonly List<VariantEntry> _wingEntries = new();

        PreviewRenderUtility _preview;
        GameObject _instance;
        Vector2 _drag;
        bool _dragging;
        bool _autoRotate;
        bool _wingStowed = true;
        float _yaw = 150f;
        float _pitch = 22f;
        float _distance = 1.25f;
        float _zoom = 1f;
        float _autoRotateSpeed = 10f;
        float _ambientIntensity = 0.36f;
        float _keyIntensity = 1.35f;
        float _fillIntensity = 0.45f;
        float _rimIntensity = 0.55f;

        int _tab;
        int _selectionIndex;
        GUIStyle _toolbarButton;
        GameObject _activePrefab;
        VariantEntry _activeEntry;
        float _cachedRadius = 0.45f;
        Texture _previewTexture;

        struct VariantEntry
        {
            public string name;
            public string path;
            public string group;
        }

        void OnEnable()
        {
            LoadEntries();
            EnsurePreview();
            ReloadActive();
        }

        void OnDisable()
        {
            if (_instance != null)
                DestroyImmediate(_instance);
            _instance = null;

            if (_preview != null)
            {
                _preview.Cleanup();
                _preview = null;
            }

            _previewTexture = null;
        }

        void OnGUI()
        {
            if (_toolbarButton == null)
                _toolbarButton = new GUIStyle(EditorStyles.toolbarButton) { alignment = TextAnchor.MiddleCenter };

            using (new EditorGUILayout.VerticalScope())
            {
                DrawHeader();
                DrawCategoryControls();
                DrawLightingControls();
                DrawViewer();
            }
        }

        void OnSelectionChange() => ReloadActive();

        void Update()
        {
            if (_autoRotate)
            {
                _yaw += _autoRotateSpeed * Time.deltaTime;
                Repaint();
            }
            if (_activePrefab == null)
                ReloadActive();
        }

        void DrawHeader()
        {
            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Material Variant Lighting Viewer", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Rescan", GUILayout.Width(90)))
                {
                    LoadEntries();
                    ReloadActive();
                }
                if (GUILayout.Button("Open Scene Lighting Notes", GUILayout.Width(150)))
                {
                    Application.OpenURL("file://" +
                                       Application.dataPath.Replace("Assets", "") +
                                       "Assets/Content/MaterialVariants/README.txt");
                }
            }
        }

        void DrawCategoryControls()
        {
            int nextTab = GUILayout.Toolbar(_tab, new[] { "Weapons", "Wings" },
                EditorStyles.toolbarButton, GUILayout.Height(24));
            if (nextTab != _tab)
            {
                _tab = nextTab;
                _selectionIndex = FindPreferredFieldIndex(CurrentEntries());
                ReloadActive();
            }

            var entries = CurrentEntries();
            if (entries.Count == 0)
            {
                EditorGUILayout.HelpBox("No variants found under MaterialVariants. Rebuild material variants first.", MessageType.Info);
                return;
            }

            if (_selectionIndex < 0 || _selectionIndex >= entries.Count)
            {
                _selectionIndex = 0;
                ReloadActive();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope("box"))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("◀", _toolbarButton, GUILayout.Width(32)))
                            SelectDelta(-1);
                        GUILayout.Label(entries[_selectionIndex].name, _toolbarButton, GUILayout.ExpandWidth(true));
                        if (GUILayout.Button("▶", _toolbarButton, GUILayout.Width(32)))
                            SelectDelta(1);
                    }

                    float sliderValue = GUILayout.HorizontalSlider(
                        _selectionIndex, 0, Mathf.Max(0, entries.Count - 1), GUILayout.Height(20));
                    int rounded = Mathf.RoundToInt(sliderValue);
                    if (rounded != _selectionIndex && rounded >= 0 && rounded < entries.Count)
                    {
                        _selectionIndex = rounded;
                        ReloadActive();
                    }
                }

                using (new EditorGUILayout.VerticalScope())
                {
                    GUILayout.Label("Controls", EditorStyles.boldLabel);
                    _autoRotate = GUILayout.Toggle(_autoRotate, "Auto rotate");
                    if (_tab == 1)
                    {
                        int state = GUILayout.Toolbar(_wingStowed ? 0 : 1,
                            new[] { "Stationary", "Deployed" });
                        bool nextStowed = state == 0;
                        if (nextStowed != _wingStowed)
                        {
                            _wingStowed = nextStowed;
                            EnsureInstance(true);
                            Repaint();
                        }
                    }
                    _autoRotateSpeed = EditorGUILayout.Slider("Rotate speed", _autoRotateSpeed, 2f, 80f);
                    _distance = EditorGUILayout.Slider("Base distance", _distance, 0.4f, 2.6f);
                    _zoom = EditorGUILayout.Slider("Zoom", _zoom, 0.4f, 1.75f);
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                GUILayout.Label(entries[_selectionIndex].group, EditorStyles.centeredGreyMiniLabel, GUILayout.ExpandWidth(false));
                GUILayout.FlexibleSpace();
            }
        }

        void DrawLightingControls()
        {
            using (new EditorGUILayout.VerticalScope("box"))
            {
                GUILayout.Label("Lighting", EditorStyles.boldLabel);
                _ambientIntensity = EditorGUILayout.Slider("Ambient", _ambientIntensity, 0f, 1.2f);
                _keyIntensity = EditorGUILayout.Slider("Key", _keyIntensity, 0f, 3f);
                _fillIntensity = EditorGUILayout.Slider("Fill", _fillIntensity, 0f, 2f);
                _rimIntensity = EditorGUILayout.Slider("Rim", _rimIntensity, 0f, 2f);
            }
        }

        void DrawViewer()
        {
            var current = GUILayoutUtility.GetRect(32, 32, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (_activePrefab == null || _preview == null)
            {
                EditorGUI.HelpBox(current, "Missing active variant. Select a valid item.", MessageType.Warning);
                return;
            }

            HandleInput(current);
            RenderModel(current);

            var preview = _previewTexture;
            if (preview == null)
                return;
            GUI.DrawTexture(current, preview, ScaleMode.ScaleToFit, true);
        }

        void HandleInput(Rect previewRect)
        {
            Event current = Event.current;
            if (!previewRect.Contains(current.mousePosition))
                return;

            if (current.type == EventType.MouseDown && current.button == 0)
            {
                _dragging = true;
                _drag = current.mousePosition;
                current.Use();
            }
            else if (current.type == EventType.MouseUp && current.button == 0)
            {
                _dragging = false;
                current.Use();
            }
            else if (current.type == EventType.MouseDrag && _dragging && current.button == 0)
            {
                Vector2 delta = current.mousePosition - _drag;
                _yaw += delta.x * MouseRotateSpeed;
                _pitch = Mathf.Clamp(_pitch - delta.y * MouseRotateSpeed * 0.4f, 5f, 85f);
                _drag = current.mousePosition;
                Repaint();
                current.Use();
            }
            else if (current.type == EventType.ScrollWheel)
            {
                _zoom = Mathf.Clamp(_zoom + current.delta.y * 0.05f, 0.35f, 2.2f);
                Repaint();
                current.Use();
            }
            else if (current.type == EventType.KeyDown)
            {
                if (current.keyCode == KeyCode.LeftArrow) SelectDelta(-1);
                else if (current.keyCode == KeyCode.RightArrow) SelectDelta(1);
                else if (current.keyCode == KeyCode.Space) _autoRotate = !_autoRotate;
            }
        }

        void RenderModel(Rect target)
        {
            if (_activePrefab == null)
                return;

            EnsureInstance();
            if (_instance == null)
                return;

            ApplyLighting();
            ApplyRimLight();
            PlaceModelAndCamera();

            _preview.BeginPreview(target, GUIStyle.none);
            _preview.camera.Render();
            _previewTexture = _preview.EndPreview();
        }

        void LoadEntries()
        {
            _weaponEntries.Clear();
            _wingEntries.Clear();
            _selectionIndex = 0;
            _tab = 0;

            foreach (var entry in GetPrefabEntries(WeaponRoot))
            {
                _weaponEntries.Add(entry);
            }
            foreach (var entry in GetPrefabEntries(WingRoot))
            {
                _wingEntries.Add(entry);
            }

            if (_selectionIndex >= CurrentEntries().Count)
                _selectionIndex = 0;
        }

        IEnumerable<VariantEntry> GetPrefabEntries(string root)
        {
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { root });
            foreach (string guid in guids.OrderBy(g => AssetDatabase.GUIDToAssetPath(g)))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    continue;

                string file = System.IO.Path.GetFileNameWithoutExtension(path);
                string folder = System.IO.Path.GetDirectoryName(path)?.Replace("\\", "/").Split('/').LastOrDefault();
                folder ??= "MaterialVariants";
                yield return new VariantEntry { name = file, path = path, group = folder };
            }
        }

        List<VariantEntry> CurrentEntries() => _tab == 0 ? _weaponEntries : _wingEntries;


        int FindPreferredFieldIndex(List<VariantEntry> entries)
        {
            int index = entries.FindIndex(entry =>
                entry.name.EndsWith("_Field", StringComparison.Ordinal));
            return index >= 0 ? index : 0;
        }


        void SelectDelta(int offset)
        {
            var entries = CurrentEntries();
            if (entries.Count == 0)
                return;

            _selectionIndex = (_selectionIndex + offset + entries.Count) % entries.Count;
            ReloadActive();
            Repaint();
        }

        void ReloadActive()
        {
            var entries = CurrentEntries();
            if (entries.Count == 0)
            {
                _activePrefab = null;
                _activeEntry = default;
                return;
            }

            _selectionIndex = Mathf.Clamp(_selectionIndex, 0, entries.Count - 1);
            _activeEntry = entries[_selectionIndex];
            _activePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(_activeEntry.path);
            EnsureInstance(true);
            _zoom = 1f;
            Repaint();
        }

        void EnsureInstance(bool recreate = false)
        {
            if (_instance != null && recreate)
            {
                DestroyImmediate(_instance);
                _instance = null;
                ;
            }

            if (_instance == null && _activePrefab != null)
            {
                _instance = (GameObject)PrefabUtility.InstantiatePrefab(_activePrefab);
                _instance.hideFlags = HideFlags.HideAndDontSave;
                _instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                if (_tab == 1 && _wingStowed)
                    ApplyWingStowedPose(_instance);
                _preview?.AddSingleGO(_instance);
                CenterAndMeasure();
            }
        }


        static void ApplyWingStowedPose(GameObject instance)
        {
            Transform[] stages = instance.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.EndsWith(
                                "TelescopingStage", StringComparison.Ordinal) ||
                            t.name.Equals(
                                "HeavyInnerRail", StringComparison.Ordinal))
                .ToArray();

            for (int i = 0; i < stages.Length; i++)
            {
                Transform stage = stages[i];
                Transform deployment = stage.parent;
                while (deployment != null &&
                       !deployment.name.StartsWith(
                           "SkiDeploy_", StringComparison.Ordinal))
                    deployment = deployment.parent;
                if (deployment == null) continue;

                Transform nozzle = deployment
                    .GetComponentsInChildren<Transform>(true)
                    .FirstOrDefault(t => t.parent == deployment &&
                        t.name.StartsWith(
                            "JetEmitter_", StringComparison.Ordinal));
                if (nozzle == null) continue;

                float inward = Mathf.Abs(nozzle.localPosition.y) * 0.5f;
                Vector3 stagePosition = stage.localPosition;
                stagePosition.y += inward;
                stage.localPosition = stagePosition;

                Vector3 nozzlePosition = nozzle.localPosition;
                nozzlePosition.y += inward;
                nozzle.localPosition = nozzlePosition;
            }
        }


        void CenterAndMeasure()
        {
                Renderer[] renderers = _instance.GetComponentsInChildren<Renderer>(true)
                .Where(r => !(r is TrailRenderer) && !(r is LineRenderer) &&
                            !(r is ParticleSystemRenderer)).ToArray();
            if (renderers.Length == 0)
            {
                _cachedRadius = 0.45f;
                return;
            }

            var bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            _instance.transform.position -= bounds.center;
            _cachedRadius = Mathf.Max(0.08f, bounds.extents.magnitude);
        }

        void EnsurePreview()
        {
            if (_preview != null)
                return;
            _preview = new PreviewRenderUtility();
            _preview.cameraFieldOfView = 30f;
            _preview.camera.clearFlags = CameraClearFlags.SolidColor;
            _preview.camera.backgroundColor = new Color(0.04f, 0.05f, 0.08f, 1f);
            _preview.camera.nearClipPlane = 0.01f;
            _preview.camera.farClipPlane = 100f;
            _preview.camera.renderingPath = RenderingPath.Forward;
        }

        void PlaceModelAndCamera()
        {
            if (_instance == null)
                return;

            float radius = _cachedRadius * _distance * _zoom;
            Quaternion orbit = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 offset = orbit * (Vector3.back * radius * 2f);
            _preview.camera.transform.position = offset;
            _preview.camera.transform.rotation = Quaternion.LookRotation(-offset.normalized, Vector3.up);
        }

        void ApplyLighting()
        {
            _preview.ambientColor = new Color(_ambientIntensity, _ambientIntensity, _ambientIntensity, 1f);

            if (_preview.lights[0] != null)
            {
                _preview.lights[0].type = LightType.Directional;
                _preview.lights[0].intensity = _keyIntensity;
                _preview.lights[0].color = Color.white;
                _preview.lights[0].transform.rotation = Quaternion.Euler(38f, 34f, 0f);
            }

            if (_preview.lights[1] != null)
            {
                _preview.lights[1].type = LightType.Directional;
                _preview.lights[1].intensity = _fillIntensity;
                _preview.lights[1].color = new Color(0.72f, 0.77f, 0.95f);
                _preview.lights[1].transform.rotation = Quaternion.Euler(15f, -60f, 0f);
            }
        }

        // Rim light is emulated using a low-contrast point light to make glossy surfaces pop
        void ApplyRimLight()
        {
            if (_preview.lights.Length < 3)
                return;

            _preview.lights[2].type = LightType.Point;
            _preview.lights[2].intensity = _rimIntensity;
            _preview.lights[2].range = 6f;
            _preview.lights[2].transform.position = Vector3.up * 1.1f + Vector3.forward * -1.1f;
        }
    }
}
