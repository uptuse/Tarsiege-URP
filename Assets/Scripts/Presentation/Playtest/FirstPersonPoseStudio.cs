using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Tarsiege
{
    /// <summary>
    /// The single in-game authoring panel for first-person weapon presentation:
    /// framing, contacts, per-joint manipulation with a Blender-style modal
    /// gizmo, pins, fingers, and a frozen Pose Lab to work in.
    ///
    /// Authoring model (docs/proposed/VIEWMODEL_HAND_POSE_PRINCIPLES.md): contacts
    /// are picked on the gun surface, wrist orientations start from canonical
    /// camera-space constants, elbows point down-and-forward, and every nudge is a
    /// fixed real-world step in CAMERA axes — never model-local, never scaled.
    /// </summary>
    public sealed class FirstPersonPoseStudio : MonoBehaviour
    {
#if UNITY_EDITOR
        enum PickMode { None, Trigger, Support }

        enum Tab { Pose, Joints, Frame, Fingers, Lab }

        struct SurfaceHit
        {
            public Vector3 point;
            public Vector3 normal;
            public Vector3 tangent;
        }

        struct Candidate
        {
            public string name;
            public Vector3 rightEuler;
            public Vector3 rightElbow;
            public Vector3 leftEuler;
            public Vector3 leftElbow;
            public float score;
        }

        /// <summary>Everything Save writes, captured for undo and clipboard.</summary>
        struct PoseSnapshot
        {
            public Vector3 anchorPosition;
            public Quaternion anchorRotation;
            public Vector3 rightPosition, rightEuler, rightElbow;
            public Vector3 leftPosition, leftEuler, leftElbow, leftGripLocal;
            public bool fingerGrip;
            public float leftCurl, rightCurl, indexRatio, thumbRatio;
            public List<FirstPersonJointOverride> joints;
        }

        [Flags]
        enum Lock
        {
            None = 0,
            RightPos = 1 << 0,
            RightRot = 1 << 1,
            RightElbow = 1 << 2,
            LeftPos = 1 << 3,
            LeftRot = 1 << 4,
            LeftElbow = 1 << 5,
            Fingers = 1 << 6,
        }

        // Canonical camera-space wrist rotations, extracted from accepted poses.
        static readonly Vector3 CanonicalLeftUnderhandCamEuler =
            new Vector3(298.1f, 262.3f, 233.0f);
        static readonly Vector3 CanonicalRightCamEuler =
            new Vector3(0.9f, 359.7f, 354.8f);
        static readonly Vector3 CanonicalLeftElbowHint = new Vector3(-.05f, -.25f, .10f);
        static readonly Vector3 CanonicalRightElbowHint = new Vector3(.10f, -.20f, .05f);

        static readonly (string name, float pos, float rot)[] Steps =
        {
            ("Fine", .001f, .2f),
            ("Normal", .005f, 1f),
            ("Coarse", .02f, 5f),
        };

        // Arm joints, shoulder-out. Only the two IK targets accept translation;
        // every other bone is rotate-only, which is what a skeleton actually is.
        static readonly (string label, HumanBodyBones left, HumanBodyBones right,
            bool movable)[] ArmJoints =
        {
            ("Clavicle", HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder, false),
            ("Shoulder", HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, false),
            ("Elbow", HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, true),
            ("Wrist", HumanBodyBones.LeftHand, HumanBodyBones.RightHand, true),
        };

        static readonly (string label, HumanBodyBones left, HumanBodyBones right)[]
            FingerRoots =
        {
            ("Thumb", HumanBodyBones.LeftThumbProximal, HumanBodyBones.RightThumbProximal),
            ("Index", HumanBodyBones.LeftIndexProximal, HumanBodyBones.RightIndexProximal),
            ("Middle", HumanBodyBones.LeftMiddleProximal, HumanBodyBones.RightMiddleProximal),
            ("Ring", HumanBodyBones.LeftRingProximal, HumanBodyBones.RightRingProximal),
            ("Little", HumanBodyBones.LeftLittleProximal, HumanBodyBones.RightLittleProximal),
        };

        static FirstPersonPoseStudio _instance;

        readonly List<Candidate> _candidates = new List<Candidate>();
        readonly Dictionary<WeaponPresentation, Lock> _locks =
            new Dictionary<WeaponPresentation, Lock>();
        readonly Stack<PoseSnapshot> _undo = new Stack<PoseSnapshot>();
        readonly Stack<PoseSnapshot> _redo = new Stack<PoseSnapshot>();
        readonly PoseGizmo _gizmo = new PoseGizmo();
        readonly PoseLab _lab = new PoseLab();

        Rect _window = new Rect(930f, 50f, 388f, 610f);
        Vector2 _scroll;
        PickMode _pickMode;
        Tab _tab = Tab.Pose;
        int _stepIndex = 1;
        bool _visible = true;
        bool _handsPreviewVisible = true;
        bool _dirty;
        bool _liveCheck = true;
        bool _capturing;
        string _status = "Pick the two contact points, then solve.";
        string _checkReport = "";
        SurfaceHit _supportSurface;
        SurfaceHit _triggerSurface;
        bool _hasSupportSurface;
        bool _hasTriggerSurface;
        int _lastRepeatFrame = -1;

        // Joint selection
        bool _jointLeft = true;
        int _jointIndex = 3;                    // wrist by default
        HumanBodyBones _selectedBone = HumanBodyBones.LeftHand;
        bool _selectedMovable = true;
        int _fingerSegment;                     // 0 = arm joints, 1..15 fingers
        PoseSnapshot _gizmoStart;
        bool _gizmoStartValid;
        PoseSnapshot? _clipboard;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (_instance != null) return;
            var go = new GameObject("FirstPersonPoseStudio");
            go.hideFlags = HideFlags.HideInHierarchy;
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<FirstPersonPoseStudio>();
        }

        // ------------------------------------------------------------------ input

        void Update()
        {
            _lab.Tick();
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            if (keyboard == null || mouse == null) return;

            if (keyboard.f8Key.wasPressedThisFrame) _visible = !_visible;
            if (!_visible) return;

            Vector2 mousePosition = mouse.position.ReadValue();
            bool overWindow = _window.Contains(
                new Vector2(mousePosition.x, Screen.height - mousePosition.y));

            if (_pickMode != PickMode.None)
            {
                if (mouse.leftButton.wasPressedThisFrame && !overWindow)
                    Pick(mousePosition);
                return;
            }

            bool control = keyboard.leftCtrlKey.isPressed ||
                           keyboard.rightCtrlKey.isPressed ||
                           keyboard.leftCommandKey.isPressed ||
                           keyboard.rightCommandKey.isPressed;
            if (control && keyboard.zKey.wasPressedThisFrame)
            {
                if (keyboard.leftShiftKey.isPressed ||
                    keyboard.rightShiftKey.isPressed) Redo();
                else Undo();
                return;
            }
            if (control && keyboard.cKey.wasPressedThisFrame) { CopyPose(); return; }
            if (control && keyboard.vKey.wasPressedThisFrame) { PastePose(); return; }
            if (control && keyboard.sKey.wasPressedThisFrame) { Save(); return; }

            if (keyboard.commaKey.wasPressedThisFrame) Cycle(-1);
            if (keyboard.periodKey.wasPressedThisFrame) Cycle(1);
            if (keyboard.pKey.wasPressedThisFrame) TogglePinSelected();
            if (keyboard.tabKey.wasPressedThisFrame) CycleGizmoSpace();

            TickGizmo(keyboard, mouse, mousePosition, overWindow);
#endif
        }

#if ENABLE_INPUT_SYSTEM
        void TickGizmo(Keyboard keyboard, Mouse mouse, Vector2 mousePosition,
            bool overWindow)
        {
            Resolve(out WeaponPresentation p, out FirstPersonArmPresentation driver,
                out Animator animator);
            if (p == null || animator == null) return;
            Camera camera = Camera.main;
            if (camera == null) return;

            if (_gizmo.Active == PoseGizmo.Mode.None)
            {
                if (keyboard.gKey.wasPressedThisFrame && _selectedMovable)
                    BeginGizmo(PoseGizmo.Mode.Move, mousePosition, p);
                else if (keyboard.rKey.wasPressedThisFrame)
                    BeginGizmo(PoseGizmo.Mode.Rotate, mousePosition, p);
                return;
            }

            if (keyboard.xKey.wasPressedThisFrame) _gizmo.SetAxis(0);
            if (keyboard.yKey.wasPressedThisFrame) _gizmo.SetAxis(1);
            if (keyboard.zKey.wasPressedThisFrame) _gizmo.SetAxis(2);

            if (keyboard.escapeKey.wasPressedThisFrame ||
                mouse.rightButton.wasPressedThisFrame)
            {
                CancelGizmo(p, driver);
                return;
            }
            if (keyboard.enterKey.wasPressedThisFrame ||
                (mouse.leftButton.wasPressedThisFrame && !overWindow))
            {
                _gizmo.Stop();
                _status = "Applied.";
                return;
            }

            Transform bone = animator.GetBoneTransform(_selectedBone);
            if (bone == null) { _gizmo.Stop(); return; }
            bool precision = keyboard.leftShiftKey.isPressed ||
                             keyboard.rightShiftKey.isPressed;
            Quaternion frame = _gizmo.Frame(camera, p.transform);
            if (!_gizmo.Poll(camera, bone.position, frame, mousePosition, precision,
                    out Vector3 worldDelta, out Vector3 eulerDelta))
                return;

            if (_gizmo.Active == PoseGizmo.Mode.Move)
                ApplyJointTranslation(p, driver, animator, worldDelta);
            else
                ApplyJointRotation(p, driver, bone, frame, eulerDelta);
        }

        void BeginGizmo(PoseGizmo.Mode mode, Vector2 mousePosition,
            WeaponPresentation p)
        {
            _gizmoStart = Capture(p);
            _gizmoStartValid = true;
            PushUndo(p);
            _gizmo.Begin(mode, mousePosition);
            _status = mode + " — X/Y/Z to constrain, click to apply, Esc to cancel.";
        }

        void CancelGizmo(WeaponPresentation p, FirstPersonArmPresentation driver)
        {
            if (_gizmoStartValid) Restore(p, _gizmoStart);
            _gizmoStartValid = false;
            _gizmo.Stop();
            if (_undo.Count > 0) _undo.Pop();
            ApplyNow(driver);
            _status = "Cancelled.";
        }
#endif

        // ------------------------------------------------------- joint mutations

        /// <summary>
        /// Translation only means something for the two IK targets. Dragging an
        /// elbow implicitly PINS it — "put it there and leave it there" is the
        /// whole point of grabbing an elbow.
        /// </summary>
        void ApplyJointTranslation(WeaponPresentation p,
            FirstPersonArmPresentation driver, Animator animator, Vector3 worldDelta)
        {
            Transform cameraSpace = Camera.main != null
                ? Camera.main.transform : null;
            bool isElbow = _selectedBone == HumanBodyBones.LeftLowerArm ||
                           _selectedBone == HumanBodyBones.RightLowerArm;
            if (isElbow)
            {
                Transform bone = animator.GetBoneTransform(_selectedBone);
                if (bone == null || cameraSpace == null) return;
                Vector3 world = bone.position + worldDelta;
                SetPin(p, _selectedBone, true,
                    cameraSpace.InverseTransformPoint(world));
                Touched(driver);
                return;
            }

            bool left = _selectedBone == HumanBodyBones.LeftHand;
            if (left)
            {
                if (p.gripL == null) return;
                p.gripL.position += worldDelta;
                p.authoredGripLPosition = p.gripL.localPosition;
            }
            else
            {
                Transform socket = p.transform.parent;
                p.firstPersonRightHandPositionOffset +=
                    Quaternion.Inverse(socket.rotation) * worldDelta;
            }
            Touched(driver);
        }

        void ApplyJointRotation(WeaponPresentation p,
            FirstPersonArmPresentation driver, Transform bone, Quaternion frame,
            Vector3 frameEulerDelta)
        {
            // World delta → local delta on this bone, so the accumulated override
            // composes correctly no matter what the solver wrote this frame.
            Quaternion worldDelta = frame * Quaternion.Euler(frameEulerDelta) *
                                    Quaternion.Inverse(frame);
            Quaternion localDelta = Quaternion.Inverse(bone.rotation) * worldDelta *
                                    bone.rotation;
            Vector3 current = GetOverrideEuler(p, _selectedBone);
            Quaternion composed = Quaternion.Euler(current) * localDelta;
            SetOverrideEuler(p, _selectedBone, composed.eulerAngles);
            Touched(driver);
        }

        static Vector3 GetOverrideEuler(WeaponPresentation p, HumanBodyBones bone)
        {
            List<FirstPersonJointOverride> list = EnsureOverrides(p);
            for (int i = 0; i < list.Count; i++)
                if (list[i].bone == bone) return list[i].localEuler;
            return Vector3.zero;
        }

        static void SetOverrideEuler(WeaponPresentation p, HumanBodyBones bone,
            Vector3 euler)
        {
            List<FirstPersonJointOverride> list = EnsureOverrides(p);
            for (int i = 0; i < list.Count; i++)
                if (list[i].bone == bone)
                {
                    FirstPersonJointOverride entry = list[i];
                    entry.localEuler = euler;
                    list[i] = entry;
                    return;
                }
            list.Add(new FirstPersonJointOverride { bone = bone, localEuler = euler });
        }

        static void SetPin(WeaponPresentation p, HumanBodyBones bone, bool pinned,
            Vector3 cameraPosition)
        {
            List<FirstPersonJointOverride> list = EnsureOverrides(p);
            for (int i = 0; i < list.Count; i++)
                if (list[i].bone == bone)
                {
                    FirstPersonJointOverride entry = list[i];
                    entry.pinned = pinned;
                    entry.pinCameraPosition = cameraPosition;
                    list[i] = entry;
                    return;
                }
            list.Add(new FirstPersonJointOverride
            {
                bone = bone,
                pinned = pinned,
                pinCameraPosition = cameraPosition,
            });
        }

        static bool IsPinned(WeaponPresentation p, HumanBodyBones bone)
        {
            List<FirstPersonJointOverride> list = EnsureOverrides(p);
            for (int i = 0; i < list.Count; i++)
                if (list[i].bone == bone) return list[i].pinned;
            return false;
        }

        static List<FirstPersonJointOverride> EnsureOverrides(WeaponPresentation p)
        {
            if (p.firstPersonJointOverrides == null)
                p.firstPersonJointOverrides = new List<FirstPersonJointOverride>();
            return p.firstPersonJointOverrides;
        }

        void TogglePinSelected()
        {
            Resolve(out WeaponPresentation p, out FirstPersonArmPresentation driver,
                out Animator animator);
            if (p == null || animator == null) return;
            Transform bone = animator.GetBoneTransform(_selectedBone);
            if (bone == null) return;
            Camera camera = Camera.main;
            bool pinned = IsPinned(p, _selectedBone);
            PushUndo(p);
            SetPin(p, _selectedBone, !pinned,
                camera != null
                    ? camera.transform.InverseTransformPoint(bone.position)
                    : bone.position);
            Touched(driver);
            _status = (pinned ? "Unpinned " : "Pinned ") + _selectedBone;
        }

        void CycleGizmoSpace()
        {
            _gizmo.GizmoSpace = _gizmo.GizmoSpace == PoseGizmo.Space.Camera
                ? PoseGizmo.Space.World
                : _gizmo.GizmoSpace == PoseGizmo.Space.World
                    ? PoseGizmo.Space.Gun
                    : PoseGizmo.Space.Camera;
            _status = "Gizmo space: " + _gizmo.GizmoSpace;
        }

        // ------------------------------------------------------------------- GUI

        void OnGUI()
        {
            if (!_visible) return;
            Resolve(out WeaponPresentation p, out FirstPersonArmPresentation driver,
                out Animator animator);

            DrawContact(_hasTriggerSurface, _triggerSurface.point, "R");
            DrawContact(_hasSupportSurface, _supportSurface.point, "L");
            DrawJointOverlay(p, animator);
            if (_liveCheck) DrawLiveCheck(p, animator);

            _window.height = Mathf.Min(610f, Screen.height - 60f);
            _window.x = Mathf.Min(_window.x, Screen.width - _window.width);
            _window = GUI.Window(771030, _window, DrawWindow, "POSE STUDIO · F8");
        }

        void DrawJointOverlay(WeaponPresentation p, Animator animator)
        {
            if (p == null || animator == null) return;
            Camera camera = Camera.main;
            if (camera == null) return;

            // Every arm joint gets a marker so the skeleton is legible at a glance.
            for (int i = 0; i < ArmJoints.Length; i++)
            {
                for (int side = 0; side < 2; side++)
                {
                    bool left = side == 0;
                    HumanBodyBones bone = left ? ArmJoints[i].left : ArmJoints[i].right;
                    Transform joint = animator.GetBoneTransform(bone);
                    if (joint == null) continue;
                    Vector3 screen = camera.WorldToScreenPoint(joint.position);
                    if (screen.z <= 0f) continue;
                    bool selected = bone == _selectedBone;
                    if (selected) continue;   // drawn by the gizmo below
                    bool pinned = IsPinned(p, bone);
                    PoseGizmo.DrawDot(
                        new Vector2(screen.x, Screen.height - screen.y),
                        pinned ? 6f : 4f,
                        pinned ? new Color(1f, .78f, .2f, .95f)
                               : new Color(.55f, .75f, 1f, .65f));
                }
            }

            Transform selectedJoint = animator.GetBoneTransform(_selectedBone);
            if (selectedJoint == null) return;
            _gizmo.Draw(camera, selectedJoint.position,
                _gizmo.Frame(camera, p.transform),
                IsPinned(p, _selectedBone), _selectedBone.ToString());

            string modal = _gizmo.StatusLine();
            if (!string.IsNullOrEmpty(modal))
            {
                var style = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 13,
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(10, 10, 4, 4),
                };
                GUI.color = new Color(1f, .95f, .5f);
                float width = Mathf.Min(700f, Screen.width - 40f);
                GUI.Box(new Rect((Screen.width - width) * .5f, 40f, width, 26f),
                    modal, style);
                GUI.color = Color.white;
            }
        }

        void DrawLiveCheck(WeaponPresentation p, Animator animator)
        {
            if (p == null || animator == null) return;
            string report = CheckPose(p, animator);
            if (string.IsNullOrEmpty(report)) return;
            string[] lines = report.Split('\n');
            float y = 96f;
            foreach (string line in lines)
            {
                GUI.color = line.StartsWith("x")
                    ? new Color(1f, .45f, .4f) : new Color(.5f, 1f, .55f);
                GUI.Label(new Rect(18f, y, 420f, 20f), line);
                y += 18f;
            }
            GUI.color = Color.white;
        }

        void DrawWindow(int id)
        {
            Resolve(out WeaponPresentation p,
                out FirstPersonArmPresentation driver, out Animator animator);

            if (p == null)
            {
                GUILayout.Label("No active first-person weapon.");
                GUI.DragWindow();
                return;
            }

            Lock locks = LocksFor(p);

            GUILayout.BeginHorizontal();
            GUILayout.Label(p.name + (_dirty ? "  *unsaved" : ""),
                GUILayout.ExpandWidth(true));
            GUILayout.Label(p.firstPersonRecipe != null
                ? p.firstPersonRecipe.name : "NO RECIPE");
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("◀ ,")) Cycle(-1);
            if (GUILayout.Button(". ▶")) Cycle(1);
            if (GUILayout.Button(p.firstPersonHandsEnabled
                    ? "Hands ON" : "Hands OFF"))
            {
                p.firstPersonHandsEnabled = !p.firstPersonHandsEnabled;
                _handsPreviewVisible = p.firstPersonHandsEnabled;
                ApplyNow(driver);
            }
            if (GUILayout.Button("Step: " + Steps[_stepIndex].name))
                _stepIndex = (_stepIndex + 1) % Steps.Length;
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            foreach (Tab tab in Enum.GetValues(typeof(Tab)))
                if (GUILayout.Toggle(_tab == tab, tab.ToString(), "Button") &&
                    _tab != tab)
                    _tab = tab;
            GUILayout.EndHorizontal();

            _scroll = GUILayout.BeginScrollView(_scroll,
                GUILayout.Height(Mathf.Max(140f, _window.height - 238f)));
            switch (_tab)
            {
                case Tab.Pose: DrawPoseTab(p, driver, animator, locks); break;
                case Tab.Joints: DrawJointsTab(p, driver, animator); break;
                case Tab.Frame: DrawFrameTab(p, driver); break;
                case Tab.Fingers: DrawFingersTab(p, driver, locks); break;
                case Tab.Lab: DrawLabTab(p, driver); break;
            }
            GUILayout.EndScrollView();

            GUILayout.Label(_status, GUILayout.Height(32f));
            if (!string.IsNullOrEmpty(_checkReport)) GUILayout.Label(_checkReport);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Undo ⌘Z")) Undo();
            if (GUILayout.Button("Redo")) Redo();
            if (GUILayout.Button("Copy ⌘C")) CopyPose();
            GUI.enabled = _clipboard.HasValue;
            if (GUILayout.Button("Paste ⌘V")) PastePose();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Check")) _checkReport = CheckPose(p, animator);
            if (GUILayout.Button("Revert")) Revert(p, driver);
            if (GUILayout.Button("Save ⌘S", GUILayout.Height(26f))) Save();
            if (GUILayout.Button("Save ALL", GUILayout.Height(26f))) SaveAll(p);
            GUILayout.EndHorizontal();
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 24f));
        }

        // ------------------------------------------------------------ joints tab

        void DrawJointsTab(WeaponPresentation p, FirstPersonArmPresentation driver,
            Animator animator)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(_jointLeft, "LEFT arm", "Button") && !_jointLeft)
                SelectJoint(true, _jointIndex, _fingerSegment);
            if (GUILayout.Toggle(!_jointLeft, "RIGHT arm", "Button") && _jointLeft)
                SelectJoint(false, _jointIndex, _fingerSegment);
            GUILayout.EndHorizontal();

            GUILayout.Label("Arm joints");
            GUILayout.BeginHorizontal();
            for (int i = 0; i < ArmJoints.Length; i++)
            {
                bool selected = _fingerSegment == 0 && _jointIndex == i;
                if (GUILayout.Toggle(selected, ArmJoints[i].label, "Button") &&
                    !selected)
                    SelectJoint(_jointLeft, i, 0);
            }
            GUILayout.EndHorizontal();

            GUILayout.Label("Fingers");
            for (int f = 0; f < FingerRoots.Length; f++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(FingerRoots[f].label, GUILayout.Width(56f));
                for (int segment = 0; segment < 3; segment++)
                {
                    int code = 1 + f * 3 + segment;
                    bool selected = _fingerSegment == code;
                    string label = segment == 0 ? "base"
                        : segment == 1 ? "mid" : "tip";
                    if (GUILayout.Toggle(selected, label, "Button") && !selected)
                        SelectJoint(_jointLeft, _jointIndex, code);
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(6f);
            bool pinned = IsPinned(p, _selectedBone);
            GUILayout.BeginHorizontal();
            GUILayout.Label(_selectedBone.ToString(), GUILayout.ExpandWidth(true));
            GUI.color = pinned ? new Color(1f, .8f, .3f) : Color.white;
            if (GUILayout.Button(pinned ? "● PINNED (P)" : "○ Pin (P)",
                    GUILayout.Width(110f)))
                TogglePinSelected();
            GUI.color = Color.white;
            GUILayout.EndHorizontal();

            GUILayout.Label("Override " + Format(GetOverrideEuler(p, _selectedBone)) +
                            "°   space: " + _gizmo.GizmoSpace + " (Tab)");
            GUILayout.BeginHorizontal();
            GUI.enabled = _selectedMovable;
            if (GUILayout.Button("Grab  (G)"))
                BeginGizmoFromButton(PoseGizmo.Mode.Move, p);
            GUI.enabled = true;
            if (GUILayout.Button("Rotate  (R)"))
                BeginGizmoFromButton(PoseGizmo.Mode.Rotate, p);
            if (GUILayout.Button("Clear")) ClearSelectedJoint(p, driver);
            GUILayout.EndHorizontal();

            if (!_selectedMovable)
                GUILayout.Label("Bones rotate; only Elbow and Wrist translate.");
            GUILayout.Label("Dragging an elbow pins it automatically — the solver " +
                            "then routes the arm through your point.");

            var step = Steps[_stepIndex];
            GUILayout.Space(4f);
            GUILayout.Label("Nudge rotation (screen axes)");
            RotateRows((axis, degrees) =>
            {
                Transform bone = animator != null
                    ? animator.GetBoneTransform(_selectedBone) : null;
                Camera camera = Camera.main;
                if (bone == null || camera == null) return;
                PushUndo(p);
                ApplyJointRotation(p, driver, bone,
                    _gizmo.Frame(camera, p.transform), axis * degrees);
            }, step.rot);

            GUILayout.Space(4f);
            if (GUILayout.Button("Clear ALL joint overrides"))
            {
                PushUndo(p);
                EnsureOverrides(p).Clear();
                Touched(driver);
                _status = "All joint overrides cleared.";
            }
        }

        void BeginGizmoFromButton(PoseGizmo.Mode mode, WeaponPresentation p)
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null) return;
            BeginGizmo(mode, Mouse.current.position.ReadValue(), p);
#endif
        }

        void SelectJoint(bool left, int index, int fingerSegment)
        {
            _jointLeft = left;
            _jointIndex = Mathf.Clamp(index, 0, ArmJoints.Length - 1);
            _fingerSegment = fingerSegment;
            if (fingerSegment == 0)
            {
                var entry = ArmJoints[_jointIndex];
                _selectedBone = left ? entry.left : entry.right;
                _selectedMovable = entry.movable;
                return;
            }
            int finger = (fingerSegment - 1) / 3;
            int segment = (fingerSegment - 1) % 3;
            var root = FingerRoots[finger];
            _selectedBone = (HumanBodyBones)
                ((int)(left ? root.left : root.right) + segment);
            _selectedMovable = false;
        }

        void ClearSelectedJoint(WeaponPresentation p,
            FirstPersonArmPresentation driver)
        {
            PushUndo(p);
            List<FirstPersonJointOverride> list = EnsureOverrides(p);
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].bone == _selectedBone) list.RemoveAt(i);
            Touched(driver);
            _status = "Cleared " + _selectedBone;
        }

        // -------------------------------------------------------------- lab tab

        void DrawLabTab(WeaponPresentation p, FirstPersonArmPresentation driver)
        {
            GUILayout.Label("Pose Lab freezes movement, the match clock and the sun " +
                            "so nothing drifts while you work.");
            if (GUILayout.Button(_lab.Active ? "● LAB ON — exit" : "○ Enter Pose Lab",
                    GUILayout.Height(30f)))
                _lab.Toggle();

            GUI.enabled = _lab.Active;
            bool backdrop = GUILayout.Toggle(_lab.BackdropVisible,
                " neutral backdrop (read the silhouette)");
            if (backdrop != _lab.BackdropVisible) _lab.SetBackdrop(backdrop);
            bool hud = GUILayout.Toggle(_lab.HudVisible, " game HUD");
            if (hud != _lab.HudVisible) _lab.SetHud(hud);

            GUILayout.Label("Time of day  " + _lab.TimeOfDay01.ToString("0.00"));
            float time = GUILayout.HorizontalSlider(_lab.TimeOfDay01, 0f, 1f);
            if (!Mathf.Approximately(time, _lab.TimeOfDay01)) _lab.SetTimeOfDay(time);
            GUI.enabled = true;

            GUILayout.Space(8f);
            GUILayout.Label("Bob scrubber — sweep the sway envelope while frozen");
            bool scrub = GUILayout.Toggle(driver != null && driver.overrideMotionPhase,
                " freeze + scrub bob");
            if (driver != null && scrub != driver.overrideMotionPhase)
            {
                driver.overrideMotionPhase = scrub;
                ApplyNow(driver);
            }
            if (driver != null && driver.overrideMotionPhase)
            {
                GUILayout.Label("phase " + driver.motionPhase01.ToString("0.00"));
                float phase = GUILayout.HorizontalSlider(driver.motionPhase01, 0f, 1f);
                if (!Mathf.Approximately(phase, driver.motionPhase01))
                {
                    driver.motionPhase01 = phase;
                    ApplyNow(driver);
                }
                GUILayout.Label("speed " + driver.motionSpeed01.ToString("0.00") +
                                "  (0 = idle, 1 = sprint)");
                float speed = GUILayout.HorizontalSlider(driver.motionSpeed01, 0f, 1f);
                if (!Mathf.Approximately(speed, driver.motionSpeed01))
                {
                    driver.motionSpeed01 = speed;
                    ApplyNow(driver);
                }
            }

            GUILayout.Space(8f);
            _liveCheck = GUILayout.Toggle(_liveCheck, " live check overlay");
            GUI.enabled = !_capturing;
            if (GUILayout.Button("Capture contact sheet (all guns × 3 phases)",
                    GUILayout.Height(28f)))
                StartCoroutine(CaptureContactSheet());
            GUI.enabled = true;
        }

        IEnumerator CaptureContactSheet()
        {
            _capturing = true;
            string root = Application.dataPath + "/../Artifacts/pose-sheets/" +
                          DateTime.Now.ToString("yyyyMMdd-HHmmss");
            System.IO.Directory.CreateDirectory(root);
            float[] phases = { 0f, .25f, .75f };
            int shots = 0;
            for (int gun = 0; gun < 7; gun++)
            {
                Resolve(out WeaponPresentation p,
                    out FirstPersonArmPresentation driver, out Animator animator);
                if (p == null) break;
                p.firstPersonHandsEnabled = true;
                bool previousOverride = driver != null && driver.overrideMotionPhase;
                if (driver != null) driver.overrideMotionPhase = true;
                foreach (float phase in phases)
                {
                    if (driver != null)
                    {
                        driver.motionPhase01 = phase;
                        driver.motionSpeed01 = phase > 0f ? 1f : 0f;
                        driver.ApplyNow(true);
                    }
                    yield return null;
                    yield return null;
                    ScreenCapture.CaptureScreenshot(string.Format(
                        "{0}/{1}_{2:0.00}.png", root, p.name, phase));
                    shots++;
                    for (int i = 0; i < 12; i++) yield return null;
                }
                if (driver != null) driver.overrideMotionPhase = previousOverride;
                Cycle(1);
                for (int i = 0; i < 20; i++) yield return null;
            }
            _capturing = false;
            _status = "Captured " + shots + " frames → Artifacts/pose-sheets/";
            Debug.Log("[PoseStudio] contact sheet → " + root);
        }

        // ---------------------------------------------------------------- pose tab

        void DrawPoseTab(WeaponPresentation p, FirstPersonArmPresentation driver,
            Animator animator, Lock locks)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_pickMode == PickMode.Trigger
                    ? "Click trigger…" : "1· Pick Trigger"))
                BeginPick(PickMode.Trigger);
            if (GUILayout.Button(_pickMode == PickMode.Support
                    ? "Click support…" : "2· Pick Support"))
                BeginPick(PickMode.Support);
            GUILayout.EndHorizontal();
            if (GUILayout.Button("3· Solve Pose", GUILayout.Height(30f))) Solve();
            if (_candidates.Count > 0)
            {
                GUILayout.BeginHorizontal();
                foreach (Candidate candidate in _candidates)
                    if (GUILayout.Button(candidate.name)) ApplyCandidate(candidate);
                GUILayout.EndHorizontal();
            }

            GUILayout.Label("Presets");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Canonical wrists"))
                ApplyCanonicalWrists(p, driver, overhandLeft: false);
            if (GUILayout.Button("Overhand L (handle)"))
                ApplyCanonicalWrists(p, driver, overhandLeft: true);
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Elbows down + forward"))
            {
                PushUndo(p);
                if (!Locked(locks, Lock.LeftElbow))
                    p.firstPersonLeftElbowHintOffset = CanonicalLeftElbowHint;
                if (!Locked(locks, Lock.RightElbow))
                    p.firstPersonRightElbowHintOffset = CanonicalRightElbowHint;
                Touched(driver);
            }

            DrawReach(p, animator);
            DrawHandSection(p, driver, animator, right: true, locks);
            DrawHandSection(p, driver, animator, right: false, locks);
        }

        void DrawReach(WeaponPresentation p, Animator animator)
        {
            if (animator == null || p.gripL == null) return;
            float lReach = ArmReach(animator, left: true);
            float rReach = ArmReach(animator, left: false);
            Transform lUpper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform rUpper = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform socket = p.transform.parent;
            Vector3 rTarget = socket.position +
                              socket.rotation * p.firstPersonRightHandPositionOffset;
            float lDistance = lUpper != null
                ? Vector3.Distance(lUpper.position, p.gripL.position) : 0f;
            float rDistance = rUpper != null
                ? Vector3.Distance(rUpper.position, rTarget) : 0f;
            Color previous = GUI.color;
            GUI.color = lDistance > lReach * .9f
                ? new Color(1f, .45f, .35f) : new Color(.6f, 1f, .6f);
            GUILayout.Label(string.Format("L reach {0:0.00}/{1:0.00} m{2}",
                lDistance, lReach,
                lDistance > lReach * .9f ? "  — pull the contact closer!" : ""));
            GUI.color = rDistance > rReach * .9f
                ? new Color(1f, .45f, .35f) : new Color(.6f, 1f, .6f);
            GUILayout.Label(string.Format("R reach {0:0.00}/{1:0.00} m{2}",
                rDistance, rReach,
                rDistance > rReach * .9f ? "  — pull the contact closer!" : ""));
            GUI.color = previous;
        }

        void DrawHandSection(WeaponPresentation p,
            FirstPersonArmPresentation driver, Animator animator, bool right,
            Lock locks)
        {
            Lock posLock = right ? Lock.RightPos : Lock.LeftPos;
            Lock rotLock = right ? Lock.RightRot : Lock.LeftRot;
            Lock elbowLock = right ? Lock.RightElbow : Lock.LeftElbow;

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            GUILayout.Label(right ? "RIGHT (trigger) hand" : "LEFT (support) hand",
                GUILayout.ExpandWidth(true));
            DrawLockToggle(p, posLock, "pos");
            DrawLockToggle(p, rotLock, "rot");
            DrawLockToggle(p, elbowLock, "elbow");
            GUILayout.EndHorizontal();

            var step = Steps[_stepIndex];
            Camera camera = Camera.main;
            if (camera == null) return;

            GUI.enabled = !Locked(locks, posLock);
            GUILayout.Label("Move hand (screen axes)");
            NudgeRows(delta => MoveHand(p, driver, right, camera, delta), step.pos);
            GUI.enabled = !Locked(locks, rotLock);
            GUILayout.Label("Rotate hand (screen axes)");
            RotateRows((axis, degrees) =>
                RotateHand(p, driver, right, camera, axis, degrees), step.rot);
            GUI.enabled = !Locked(locks, elbowLock);
            GUILayout.Label("Elbow hint");
            NudgeRows(delta => MoveElbow(p, driver, right, delta), step.pos * 4f);
            GUI.enabled = true;
        }

        // --------------------------------------------------------------- frame tab

        void DrawFrameTab(WeaponPresentation p, FirstPersonArmPresentation driver)
        {
            var step = Steps[_stepIndex];
            GUILayout.Label("Anchor position (camera space) " +
                            Format(p.firstPersonAnchorPosition));
            NudgeRows(delta =>
            {
                p.firstPersonAnchorPosition += delta;
                Touched(driver);
            }, step.pos);
            GUILayout.Label("Anchor rotation");
            RotateRows((axis, degrees) =>
            {
                p.firstPersonAnchorRotation =
                    Quaternion.AngleAxis(degrees, axis) * p.firstPersonAnchorRotation;
                Touched(driver);
            }, step.rot);
            GUILayout.Label("Uniform scale  " +
                            p.transform.localScale.x.ToString("0.000"));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("− Scale")) ScaleGun(p, driver, 1f - step.pos * 4f);
            if (GUILayout.Button("Scale +")) ScaleGun(p, driver, 1f + step.pos * 4f);
            GUILayout.EndHorizontal();
            GUILayout.Label("Scale is play-session only; bake it via the forge.");
            if (GUILayout.Button("Save framing to recipe")) SaveFraming(p);
        }

        void ScaleGun(WeaponPresentation p, FirstPersonArmPresentation driver,
            float factor)
        {
            float value = Mathf.Clamp(p.transform.localScale.x * factor, .05f, 5f);
            p.transform.localScale = Vector3.one * value;
            Touched(driver);
        }

        // ------------------------------------------------------------- fingers tab

        void DrawFingersTab(WeaponPresentation p,
            FirstPersonArmPresentation driver, Lock locks)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Finger grip", GUILayout.ExpandWidth(true));
            DrawLockToggle(p, Lock.Fingers, "lock");
            GUILayout.EndHorizontal();
            GUI.enabled = !Locked(locks, Lock.Fingers);
            bool enabledNow = GUILayout.Toggle(
                p.firstPersonFingerGripEnabled, " enabled");
            if (enabledNow != p.firstPersonFingerGripEnabled)
            {
                p.firstPersonFingerGripEnabled = enabledNow;
                Touched(driver);
            }
            p.firstPersonLeftFingerCurl = CurlSlider(
                "L curl", p.firstPersonLeftFingerCurl, 0f, 100f, driver);
            p.firstPersonRightFingerCurl = CurlSlider(
                "R curl", p.firstPersonRightFingerCurl, 0f, 100f, driver);
            p.firstPersonRightIndexCurlRatio = CurlSlider(
                "R index ratio", p.firstPersonRightIndexCurlRatio, 0f, 1f, driver);
            p.firstPersonThumbCurlRatio = CurlSlider(
                "Thumb ratio", p.firstPersonThumbCurlRatio, 0f, 1f, driver);
            GUI.enabled = true;
            GUILayout.Space(6f);
            GUILayout.Label("Per-finger fixes live in the Joints tab — pick a " +
                            "finger segment and rotate it.");
        }

        float CurlSlider(string label, float value, float min, float max,
            FirstPersonArmPresentation driver)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(90f));
            float next = GUILayout.HorizontalSlider(value, min, max,
                GUILayout.ExpandWidth(true));
            GUILayout.Label(max > 1f ? next.ToString("0") : next.ToString("0.00"),
                GUILayout.Width(38f));
            GUILayout.EndHorizontal();
            if (!Mathf.Approximately(next, value)) Touched(driver);
            return next;
        }

        // -------------------------------------------------------------- mutations

        void MoveHand(WeaponPresentation p, FirstPersonArmPresentation driver,
            bool right, Camera camera, Vector3 screenDelta)
        {
            Vector3 world = camera.transform.TransformVector(screenDelta);
            if (right)
            {
                Transform socket = p.transform.parent;
                p.firstPersonRightHandPositionOffset +=
                    Quaternion.Inverse(socket.rotation) * world;
            }
            else if (p.gripL != null)
            {
                p.gripL.position += world;
                p.authoredGripLPosition = p.gripL.localPosition;
            }
            Touched(driver);
        }

        void RotateHand(WeaponPresentation p, FirstPersonArmPresentation driver,
            bool right, Camera camera, Vector3 screenAxis, float degrees)
        {
            Vector3 axis = camera.transform.TransformDirection(screenAxis);
            if (right)
            {
                Transform socket = p.transform.parent;
                Quaternion authored = driver != null
                    ? driver.SocketAuthoredLocalRotation : Quaternion.identity;
                Quaternion world = socket.rotation *
                    Quaternion.Euler(p.firstPersonRightHandEulerOffset) *
                    Quaternion.Inverse(authored);
                world = Quaternion.AngleAxis(degrees, axis) * world;
                p.firstPersonRightHandEulerOffset = SignedEuler(
                    (Quaternion.Inverse(socket.rotation) * world * authored)
                    .eulerAngles);
            }
            else if (p.gripL != null)
            {
                Quaternion world = p.gripL.rotation *
                    Quaternion.Euler(p.firstPersonLeftHandEulerOffset);
                world = Quaternion.AngleAxis(degrees, axis) * world;
                p.firstPersonLeftHandEulerOffset = SignedEuler(
                    (Quaternion.Inverse(p.gripL.rotation) * world).eulerAngles);
            }
            Touched(driver);
        }

        void MoveElbow(WeaponPresentation p, FirstPersonArmPresentation driver,
            bool right, Vector3 delta)
        {
            if (right)
                p.firstPersonRightElbowHintOffset =
                    FirstPersonWeaponRecipe.ClampElbowHint(
                        p.firstPersonRightElbowHintOffset + delta);
            else
                p.firstPersonLeftElbowHintOffset =
                    FirstPersonWeaponRecipe.ClampElbowHint(
                        p.firstPersonLeftElbowHintOffset + delta);
            Touched(driver);
        }

        void ApplyCanonicalWrists(WeaponPresentation p,
            FirstPersonArmPresentation driver, bool overhandLeft)
        {
            Camera camera = Camera.main;
            if (camera == null || p.gripL == null) return;
            PushUndo(p);
            Lock locks = LocksFor(p);
            if (!Locked(locks, Lock.LeftRot))
            {
                Quaternion world = overhandLeft
                    ? Quaternion.LookRotation(
                        p.transform.forward.normalized, Vector3.up)
                    : camera.transform.rotation *
                      Quaternion.Euler(CanonicalLeftUnderhandCamEuler);
                p.firstPersonLeftHandEulerOffset = SignedEuler(
                    (Quaternion.Inverse(p.gripL.rotation) * world).eulerAngles);
            }
            if (!Locked(locks, Lock.RightRot))
            {
                Transform socket = p.transform.parent;
                Quaternion authored = driver != null
                    ? driver.SocketAuthoredLocalRotation : Quaternion.identity;
                Quaternion world = camera.transform.rotation *
                                   Quaternion.Euler(CanonicalRightCamEuler);
                p.firstPersonRightHandEulerOffset = SignedEuler(
                    (Quaternion.Inverse(socket.rotation) * world * authored)
                    .eulerAngles);
            }
            _status = overhandLeft
                ? "Canonical wrists applied (overhand support)."
                : "Canonical wrists applied.";
            Touched(driver);
        }

        // -------------------------------------------------------------- picking

        void BeginPick(PickMode mode)
        {
            SetHandsPreview(false);
            _pickMode = mode;
            _status = mode == PickMode.Trigger
                ? "Click the trigger-hand contact on the gun."
                : "Click the support handle, rail, or underside.";
        }

        void Cycle(int direction)
        {
            PlayerAvatar avatar = LocalPlayerContext.Avatar;
            if (avatar != null && avatar.weapons != null)
                avatar.weapons.Cycle(direction);
            _hasTriggerSurface = false;
            _hasSupportSurface = false;
            _candidates.Clear();
            _checkReport = "";
            _dirty = false;
            _undo.Clear();
            _redo.Clear();
            _status = "Pick the two contacts, then solve.";
        }

        void Pick(Vector2 mouse)
        {
            Resolve(out WeaponPresentation p, out FirstPersonArmPresentation driver,
                out Animator animator);
            Camera camera = Camera.main;
            if (p == null || camera == null)
            {
                _status = "No active first-person weapon.";
                _pickMode = PickMode.None;
                return;
            }

            Ray ray = camera.ScreenPointToRay(mouse);
            if (!TrySurface(p.transform, ray, out SurfaceHit hit))
            {
                _status = "No weapon surface found. Click directly on the gun.";
                return;
            }

            PushUndo(p);
            Lock locks = LocksFor(p);
            if (_pickMode == PickMode.Trigger)
            {
                if (!Locked(locks, Lock.RightPos))
                {
                    Transform socket = p.transform.parent;
                    p.firstPersonRightHandPositionOffset =
                        Quaternion.Inverse(socket.rotation) *
                        (hit.point - socket.position);
                }
                _triggerSurface = hit;
                _hasTriggerSurface = true;
                _status = "Trigger contact set. Pick the support contact.";
            }
            else
            {
                if (!Locked(locks, Lock.LeftPos) && p.gripL != null)
                {
                    p.gripL.localPosition =
                        p.transform.InverseTransformPoint(hit.point);
                    // Without this the next weapon switch reverts the contact
                    // (ViewmodelController.BindLeftHandTarget re-resolves from it).
                    p.authoredGripLPosition = p.gripL.localPosition;
                    p.firstPersonLeftHandPositionOffset = Vector3.zero;
                }
                _supportSurface = hit;
                _hasSupportSurface = true;
                _status = "Support contact set. Press Solve Pose.";
            }
            _pickMode = PickMode.None;
            Touched(driver);
        }

        // -------------------------------------------------------------- solving

        void Solve()
        {
            Resolve(out WeaponPresentation p, out FirstPersonArmPresentation driver,
                out Animator animator);
            Camera camera = Camera.main;
            if (p == null || driver == null || animator == null || camera == null)
                return;

            Transform upper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform lower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform hand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rightUpper = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform rightLower = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (upper == null || lower == null || hand == null ||
                rightUpper == null || rightLower == null || rightHand == null)
                return;

            Vector3 target = p.gripL.position;
            float reach = ArmReach(animator, left: true);
            if (Vector3.Distance(upper.position, target) > reach + .06f)
            {
                _status = "Support contact is outside reach. Pick a nearer point.";
                return;
            }

            Transform socket = p.transform.parent;
            Vector3 rightTarget = socket.position + socket.rotation *
                                  p.firstPersonRightHandPositionOffset;
            float rightReach = ArmReach(animator, left: false);
            if (Vector3.Distance(rightUpper.position, rightTarget) > rightReach + .06f)
            {
                _status = "Trigger contact is outside reach. Pick a nearer point.";
                return;
            }

            Vector3 tangent = _hasSupportSurface
                ? _supportSurface.tangent : p.gripL.forward;
            Vector3 normal = _hasSupportSurface
                ? _supportSurface.normal : p.gripL.up;
            Vector3 rightTangent = _hasTriggerSurface
                ? _triggerSurface.tangent : p.gripR.forward;
            Vector3 rightNormal = _hasTriggerSurface
                ? _triggerSurface.normal : p.gripR.up;
            Vector3 handAxisLocal = Quaternion.Inverse(hand.rotation) *
                                    (hand.position - lower.position).normalized;
            Vector3 rightHandAxisLocal = Quaternion.Inverse(rightHand.rotation) *
                (rightHand.position - rightLower.position).normalized;

            // Elbow styles all point DOWN and slightly FORWARD per the principles
            // doc — a pole pulled toward the lens folds the arm around the camera.
            Vector3[] elbows =
            {
                new Vector3(-.02f, -.20f, .08f),
                new Vector3(-.05f, -.25f, .10f),
                new Vector3(-.10f, -.32f, .12f),
            };
            Vector3[] rightElbows =
            {
                new Vector3(.06f, -.16f, .04f),
                new Vector3(.10f, -.20f, .05f),
                new Vector3(.16f, -.26f, .06f),
            };
            string[] names = { "Compact", "Natural", "Wide" };

            _candidates.Clear();
            for (int style = 0; style < elbows.Length; style++)
            {
                Candidate best = default;
                best.name = names[style];
                best.score = float.PositiveInfinity;
                for (int rightFlip = 0; rightFlip < 2; rightFlip++)
                for (int rightRoll = 0; rightRoll < 4; rightRoll++)
                for (int leftFlip = 0; leftFlip < 2; leftFlip++)
                for (int leftRoll = 0; leftRoll < 4; leftRoll++)
                {
                    Vector3 rightForward = rightFlip == 0
                        ? rightTangent : -rightTangent;
                    Quaternion rightWorld = Quaternion.LookRotation(
                        rightForward, rightNormal) *
                        Quaternion.AngleAxis(rightRoll * 90f, Vector3.forward);
                    Quaternion rightLocal = Quaternion.Inverse(socket.rotation) *
                        rightWorld * driver.SocketAuthoredLocalRotation;
                    float rightScore = ScoreCandidate(camera, rightUpper,
                        rightLower, rightHand, rightTarget, rightWorld,
                        rightHandAxisLocal, rightElbows[style], rightReach, .12f);

                    Vector3 forward = leftFlip == 0 ? tangent : -tangent;
                    Quaternion world = Quaternion.LookRotation(forward, normal) *
                        Quaternion.AngleAxis(leftRoll * 90f, Vector3.forward);
                    Vector3 localEuler = SignedEuler(
                        (Quaternion.Inverse(p.gripL.rotation) * world).eulerAngles);
                    float score = rightScore + ScoreCandidate(camera, upper, lower,
                        hand, target, world, handAxisLocal, elbows[style], reach,
                        -.15f);
                    if (score >= best.score) continue;
                    best.rightEuler = SignedEuler(rightLocal.eulerAngles);
                    best.rightElbow = rightElbows[style];
                    best.leftEuler = localEuler;
                    best.leftElbow = elbows[style];
                    best.score = score;
                }
                _candidates.Add(best);
            }

            Candidate winner = _candidates.OrderBy(candidate => candidate.score).First();
            ApplyCandidate(winner);
            _status = "Solved " + winner.name + " pose. Inspect, then save.";
        }

        static float ScoreCandidate(Camera camera, Transform upper, Transform lower,
            Transform hand, Vector3 target, Quaternion wrist, Vector3 handAxisLocal,
            Vector3 elbowHint, float reach, float elbowOut)
        {
            Transform cameraSpace = camera.transform;
            Vector3 shoulder = upper.position;
            Vector3 cameraHint = cameraSpace.TransformVector(
                new Vector3(elbowOut, -.35f, 0f) + elbowHint);
            Vector3 pole = Vector3.Lerp(shoulder, target, .45f) + cameraHint;
            Vector3 elbow = SolveElbow(shoulder, target, pole,
                Vector3.Distance(upper.position, lower.position),
                Vector3.Distance(lower.position, hand.position));

            float score = Mathf.Max(0f,
                Vector3.Distance(shoulder, target) - reach * .94f) * 400f;
            Vector3 predictedForearm = wrist * handAxisLocal;
            score += Vector3.Angle(predictedForearm, target - elbow) * .04f;
            score += ScreenPenalty(camera, shoulder, elbow) * 4f;
            score += ScreenPenalty(camera, elbow, target) * 7f;
            Vector3 cameraTarget = cameraSpace.InverseTransformPoint(target);
            Vector3 cameraElbow = cameraSpace.InverseTransformPoint(elbow);
            if (cameraTarget.z < camera.nearClipPlane + .035f) score += 1000f;
            if (cameraElbow.z < camera.nearClipPlane + .025f) score += 1000f;
            // The principles arm-cone: elbows must project BELOW the frame.
            Vector3 elbowViewport = camera.WorldToViewportPoint(elbow);
            if (elbowViewport.z > 0f && elbowViewport.y > -.05f) score += 300f;
            return score;
        }

        static float ScreenPenalty(Camera camera, Vector3 a, Vector3 b)
        {
            float penalty = 0f;
            for (int i = 0; i <= 8; i++)
            {
                Vector3 viewport = camera.WorldToViewportPoint(Vector3.Lerp(a, b, i / 8f));
                if (viewport.z <= 0f) { penalty += 25f; continue; }
                float dx = Mathf.Abs(viewport.x - .5f) / .16f;
                float dy = Mathf.Abs(viewport.y - .5f) / .13f;
                penalty += Mathf.Max(0f, 1f - dx * dx - dy * dy);
            }
            return penalty;
        }

        static Vector3 SolveElbow(Vector3 shoulder, Vector3 target, Vector3 pole,
            float upperLength, float lowerLength)
        {
            Vector3 delta = target - shoulder;
            float raw = Mathf.Max(.0001f, delta.magnitude);
            Vector3 axis = delta / raw;
            float distance = Mathf.Clamp(raw,
                Mathf.Abs(upperLength - lowerLength) + .0001f,
                upperLength + lowerLength - .0001f);
            Vector3 bend = Vector3.ProjectOnPlane(pole - shoulder, axis).normalized;
            if (bend.sqrMagnitude < .001f)
                bend = Vector3.Cross(axis, Vector3.up).normalized;
            float along = (upperLength * upperLength - lowerLength * lowerLength +
                           distance * distance) / (2f * distance);
            float height = Mathf.Sqrt(Mathf.Max(0f,
                upperLength * upperLength - along * along));
            return shoulder + axis * along + bend * height;
        }

        void ApplyCandidate(Candidate candidate)
        {
            Resolve(out WeaponPresentation p, out FirstPersonArmPresentation driver,
                out Animator animator);
            if (p == null) return;
            PushUndo(p);
            Lock locks = LocksFor(p);
            p.firstPersonHandsEnabled = true;
            _handsPreviewVisible = true;
            if (!Locked(locks, Lock.RightRot))
                p.firstPersonRightHandEulerOffset = candidate.rightEuler;
            if (!Locked(locks, Lock.RightElbow))
                p.firstPersonRightElbowHintOffset = candidate.rightElbow;
            if (!Locked(locks, Lock.LeftPos))
                p.firstPersonLeftHandPositionOffset = Vector3.zero;
            if (!Locked(locks, Lock.LeftRot))
                p.firstPersonLeftHandEulerOffset = candidate.leftEuler;
            if (!Locked(locks, Lock.LeftElbow))
                p.firstPersonLeftElbowHintOffset = candidate.leftElbow;
            Touched(driver);
            _status = candidate.name + " candidate applied.";
        }

        // -------------------------------------------------------------- checking

        static string CheckPose(WeaponPresentation p, Animator animator)
        {
            Camera camera = Camera.main;
            if (camera == null || animator == null || p == null) return "";
            var lines = new List<string>();
            Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform lLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform rLower = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            if (lHand == null || lLower == null || rLower == null) return "";

            Vector3 handViewport = camera.WorldToViewportPoint(lHand.position);
            bool handOnScreen = handViewport.z > 0f &&
                handViewport.x > 0f && handViewport.x < 1f &&
                handViewport.y > 0f && handViewport.y < 1f;
            lines.Add((handOnScreen ? "ok" : "x ") + " L hand on screen (" +
                      handViewport.x.ToString("0.00") + ", " +
                      handViewport.y.ToString("0.00") + ")");

            Vector3 elbowViewport = camera.WorldToViewportPoint(lLower.position);
            bool elbowBelow = elbowViewport.z <= 0f || elbowViewport.y < .02f;
            lines.Add((elbowBelow ? "ok" : "x ") + " L elbow below frame");
            Vector3 rightElbowViewport = camera.WorldToViewportPoint(rLower.position);
            bool rightBelow = rightElbowViewport.z <= 0f ||
                              rightElbowViewport.y < .02f ||
                              rightElbowViewport.x > 1f;
            lines.Add((rightBelow ? "ok" : "x ") + " R elbow out of frame");

            if (handViewport.z > 0f && elbowViewport.z > 0f)
            {
                Vector2 direction = ((Vector2)elbowViewport -
                                     (Vector2)handViewport).normalized;
                float angle = Mathf.Abs(Mathf.Atan2(-direction.y,
                    Mathf.Abs(direction.x)) * Mathf.Rad2Deg);
                lines.Add((angle > 30f ? "ok" : "x ") + " L forearm drops " +
                          angle.ToString("0") + "°");
            }

            float contactDistance = p.gripL != null
                ? Vector3.Distance(camera.transform.position, p.gripL.position) : 0f;
            lines.Add((contactDistance < .45f ? "ok" : "x ") + " support contact " +
                      contactDistance.ToString("0.00") + " m");
            return string.Join("\n", lines);
        }

        // ------------------------------------------- snapshots / undo / clipboard

        static PoseSnapshot Capture(WeaponPresentation p) => new PoseSnapshot
        {
            anchorPosition = p.firstPersonAnchorPosition,
            anchorRotation = p.firstPersonAnchorRotation,
            rightPosition = p.firstPersonRightHandPositionOffset,
            rightEuler = p.firstPersonRightHandEulerOffset,
            rightElbow = p.firstPersonRightElbowHintOffset,
            leftPosition = p.firstPersonLeftHandPositionOffset,
            leftEuler = p.firstPersonLeftHandEulerOffset,
            leftElbow = p.firstPersonLeftElbowHintOffset,
            leftGripLocal = p.gripL != null ? p.gripL.localPosition : Vector3.zero,
            fingerGrip = p.firstPersonFingerGripEnabled,
            leftCurl = p.firstPersonLeftFingerCurl,
            rightCurl = p.firstPersonRightFingerCurl,
            indexRatio = p.firstPersonRightIndexCurlRatio,
            thumbRatio = p.firstPersonThumbCurlRatio,
            joints = new List<FirstPersonJointOverride>(EnsureOverrides(p)),
        };

        static void Restore(WeaponPresentation p, PoseSnapshot snapshot)
        {
            p.firstPersonAnchorPosition = snapshot.anchorPosition;
            p.firstPersonAnchorRotation = snapshot.anchorRotation;
            p.firstPersonRightHandPositionOffset = snapshot.rightPosition;
            p.firstPersonRightHandEulerOffset = snapshot.rightEuler;
            p.firstPersonRightElbowHintOffset = snapshot.rightElbow;
            p.firstPersonLeftHandPositionOffset = snapshot.leftPosition;
            p.firstPersonLeftHandEulerOffset = snapshot.leftEuler;
            p.firstPersonLeftElbowHintOffset = snapshot.leftElbow;
            if (p.gripL != null)
            {
                p.gripL.localPosition = snapshot.leftGripLocal;
                p.authoredGripLPosition = snapshot.leftGripLocal;
            }
            p.firstPersonFingerGripEnabled = snapshot.fingerGrip;
            p.firstPersonLeftFingerCurl = snapshot.leftCurl;
            p.firstPersonRightFingerCurl = snapshot.rightCurl;
            p.firstPersonRightIndexCurlRatio = snapshot.indexRatio;
            p.firstPersonThumbCurlRatio = snapshot.thumbRatio;
            p.firstPersonJointOverrides = snapshot.joints != null
                ? new List<FirstPersonJointOverride>(snapshot.joints)
                : new List<FirstPersonJointOverride>();
        }

        void PushUndo(WeaponPresentation p)
        {
            if (p == null) return;
            _undo.Push(Capture(p));
            if (_undo.Count > 64)
            {
                var kept = _undo.ToArray();
                _undo.Clear();
                for (int i = Mathf.Min(kept.Length, 48) - 1; i >= 0; i--)
                    _undo.Push(kept[i]);
            }
            _redo.Clear();
        }

        void Undo()
        {
            Resolve(out WeaponPresentation p, out FirstPersonArmPresentation driver,
                out Animator animator);
            if (p == null || _undo.Count == 0) { _status = "Nothing to undo."; return; }
            _redo.Push(Capture(p));
            Restore(p, _undo.Pop());
            Touched(driver);
            _status = "Undo (" + _undo.Count + " left).";
        }

        void Redo()
        {
            Resolve(out WeaponPresentation p, out FirstPersonArmPresentation driver,
                out Animator animator);
            if (p == null || _redo.Count == 0) { _status = "Nothing to redo."; return; }
            _undo.Push(Capture(p));
            Restore(p, _redo.Pop());
            Touched(driver);
            _status = "Redo.";
        }

        void CopyPose()
        {
            Resolve(out WeaponPresentation p, out FirstPersonArmPresentation driver,
                out Animator animator);
            if (p == null) return;
            _clipboard = Capture(p);
            CopyValues(p);
            _status = "Pose copied — switch guns and paste.";
        }

        void PastePose()
        {
            Resolve(out WeaponPresentation p, out FirstPersonArmPresentation driver,
                out Animator animator);
            if (p == null || !_clipboard.HasValue) return;
            PushUndo(p);
            PoseSnapshot snapshot = _clipboard.Value;
            // Framing stays with the gun it was authored for; only the hand pose
            // travels, which is the part worth reusing across weapons.
            snapshot.anchorPosition = p.firstPersonAnchorPosition;
            snapshot.anchorRotation = p.firstPersonAnchorRotation;
            Restore(p, snapshot);
            Touched(driver);
            _status = "Pose pasted (framing kept).";
        }

        // ------------------------------------------------------- persist / revert

        void Save()
        {
            Resolve(out WeaponPresentation p, out FirstPersonArmPresentation driver,
                out Animator animator);
            if (p == null || p.firstPersonRecipe == null) return;
            bool previewVisible = _handsPreviewVisible;
            p.firstPersonHandsEnabled = true;
            p.firstPersonRecipe.CaptureHandsFrom(p);
            UnityEditor.EditorUtility.SetDirty(p.firstPersonRecipe);
            UnityEditor.AssetDatabase.SaveAssets();
            if (!previewVisible)
            {
                p.firstPersonHandsEnabled = false;
                ApplyNow(driver);
            }
            _dirty = false;
            _status = "Saved complete pose to " + p.firstPersonRecipe.name + ".";
        }

        void SaveAll(WeaponPresentation active)
        {
            Transform socket = active != null ? active.transform.parent : null;
            if (socket == null) return;
            int saved = 0;
            for (int i = 0; i < socket.childCount; i++)
            {
                WeaponPresentation p =
                    socket.GetChild(i).GetComponent<WeaponPresentation>();
                if (p == null || p.firstPersonRecipe == null) continue;
                p.firstPersonRecipe.CaptureHandsFrom(p);
                UnityEditor.EditorUtility.SetDirty(p.firstPersonRecipe);
                saved++;
            }
            UnityEditor.AssetDatabase.SaveAssets();
            _dirty = false;
            _status = "Saved " + saved + " gun recipes.";
        }

        void SaveFraming(WeaponPresentation p)
        {
            FirstPersonWeaponRecipe recipe = p.firstPersonRecipe;
            if (recipe == null) return;
            UnityEditor.Undo.RecordObject(recipe, "Save first-person framing");
            recipe.CaptureFramingFrom(p);
            UnityEditor.EditorUtility.SetDirty(recipe);
            UnityEditor.AssetDatabase.SaveAssets();
            foreach (WeaponPresentation other in
                     Resources.FindObjectsOfTypeAll<WeaponPresentation>())
                if (other != null && other.gameObject.scene.IsValid() &&
                    other.firstPersonRecipe == recipe)
                    recipe.ApplyFramingTo(other);
            _status = "Saved framing to " + recipe.name + " (all tiers synced).";
        }

        void Revert(WeaponPresentation p, FirstPersonArmPresentation driver)
        {
            if (p == null || p.firstPersonRecipe == null) return;
            PushUndo(p);
            p.firstPersonRecipe.ApplyTo(p);
            if (p.gripL != null) p.authoredGripLPosition = p.gripL.localPosition;
            _dirty = false;
            _checkReport = "";
            ApplyNow(driver);
            _status = "Reverted to " + p.firstPersonRecipe.name + ".";
        }

        void CopyValues(WeaponPresentation p)
        {
            string value = p.name +
                "  anchor=" + Format(p.firstPersonAnchorPosition) +
                "  R pos=" + Format(p.firstPersonRightHandPositionOffset) +
                " euler=" + Format(p.firstPersonRightHandEulerOffset) +
                " elbow=" + Format(p.firstPersonRightElbowHintOffset) +
                "  L grip=" + (p.gripL != null
                    ? Format(p.gripL.localPosition) : "n/a") +
                " euler=" + Format(p.firstPersonLeftHandEulerOffset) +
                " elbow=" + Format(p.firstPersonLeftElbowHintOffset) +
                "  joints=" + EnsureOverrides(p).Count;
            GUIUtility.systemCopyBuffer = value;
            Debug.Log("[PoseStudio] " + value);
        }

        // ------------------------------------------------------------------ locks

        Lock LocksFor(WeaponPresentation p) =>
            _locks.TryGetValue(p, out Lock value) ? value : Lock.None;

        static bool Locked(Lock locks, Lock flag) => (locks & flag) != 0;

        void DrawLockToggle(WeaponPresentation p, Lock flag, string label)
        {
            Lock locks = LocksFor(p);
            bool locked = Locked(locks, flag);
            bool next = GUILayout.Toggle(locked,
                (locked ? "● " : "○ ") + label, "Button", GUILayout.Width(64f));
            if (next != locked)
                _locks[p] = next ? locks | flag : locks & ~flag;
        }

        // ------------------------------------------------------------------ shared

        void SetHandsPreview(bool visible)
        {
            _handsPreviewVisible = visible;
            Resolve(out WeaponPresentation p, out FirstPersonArmPresentation driver,
                out Animator animator);
            if (p == null) return;
            p.firstPersonHandsEnabled = visible;
            ApplyNow(driver);
        }

        void Touched(FirstPersonArmPresentation driver)
        {
            _dirty = true;
            ApplyNow(driver);
        }

        static void ApplyNow(FirstPersonArmPresentation driver)
        {
            if (driver != null) driver.ApplyNow(true);
        }

        void NudgeRows(Action<Vector3> apply, float step)
        {
            step *= StepMultiplier();
            GUILayout.BeginHorizontal();
            if (Repeat("← Left")) apply(Vector3.left * step);
            if (Repeat("Right →")) apply(Vector3.right * step);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (Repeat("↑ Up")) apply(Vector3.up * step);
            if (Repeat("Down ↓")) apply(Vector3.down * step);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (Repeat("Closer")) apply(Vector3.back * step);
            if (Repeat("Farther")) apply(Vector3.forward * step);
            GUILayout.EndHorizontal();
        }

        void RotateRows(Action<Vector3, float> apply, float step)
        {
            step *= StepMultiplier();
            RotateRow("Pitch", Vector3.right, apply, step);
            RotateRow("Yaw", Vector3.up, apply, step);
            RotateRow("Roll", Vector3.forward, apply, step);
        }

        void RotateRow(string label, Vector3 axis, Action<Vector3, float> apply,
            float step)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(46f));
            if (Repeat("−")) apply(axis, -step);
            if (Repeat("+")) apply(axis, step);
            GUILayout.EndHorizontal();
        }

        bool Repeat(string label)
        {
            if (!GUILayout.RepeatButton(label)) return false;
            if (_lastRepeatFrame == Time.frameCount) return false;
            _lastRepeatFrame = Time.frameCount;
            return true;
        }

        static float StepMultiplier()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            return keyboard != null && (keyboard.leftShiftKey.isPressed ||
                                        keyboard.rightShiftKey.isPressed)
                ? 2.5f : 1f;
#else
            return 1f;
#endif
        }

        static float ArmReach(Animator animator, bool left)
        {
            Transform upper = animator.GetBoneTransform(left
                ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            Transform lower = animator.GetBoneTransform(left
                ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            Transform hand = animator.GetBoneTransform(left
                ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            if (upper == null || lower == null || hand == null) return 0f;
            return Vector3.Distance(upper.position, lower.position) +
                   Vector3.Distance(lower.position, hand.position);
        }

        static void Resolve(out WeaponPresentation p,
            out FirstPersonArmPresentation driver, out Animator animator)
        {
            p = null; driver = null; animator = null;
            foreach (ViewmodelController vm in
                     FindObjectsByType<ViewmodelController>(FindObjectsSortMode.None))
            {
                if (!vm.isActiveAndEnabled || vm.viewmodelSocket == null) continue;
                Transform node = vm.viewmodelSocket.Find("VM_" + vm.CurrentViewmodelId);
                if (node == null || !node.gameObject.activeInHierarchy) continue;
                p = node.GetComponent<WeaponPresentation>();
                animator = vm.viewmodelSocket.GetComponentInParent<Animator>();
                driver = animator != null
                    ? animator.GetComponent<FirstPersonArmPresentation>() : null;
                if (p != null) return;
            }
        }

        static void DrawContact(bool visible, Vector3 world, string label)
        {
            Camera camera = Camera.main;
            if (!visible || camera == null) return;
            Vector3 screen = camera.WorldToScreenPoint(world);
            if (screen.z <= 0f) return;
            Rect marker = new Rect(screen.x - 11f, Screen.height - screen.y - 11f,
                22f, 22f);
            Color previous = GUI.color;
            GUI.color = label == "R" ? new Color(1f, .55f, .3f)
                                     : new Color(.25f, .95f, .75f);
            GUI.Box(marker, label);
            GUI.color = previous;
        }

        static bool TrySurface(Transform weapon, Ray worldRay, out SurfaceHit hit)
        {
            hit = default;
            float nearest = float.PositiveInfinity;
            foreach (MeshFilter filter in weapon.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                ScanMesh(mesh.vertices, mesh.triangles, filter.transform, worldRay,
                    ref nearest, ref hit);
            }
            foreach (SkinnedMeshRenderer renderer in
                     weapon.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Mesh baked = new Mesh();
                renderer.BakeMesh(baked);
                ScanMesh(baked.vertices, baked.triangles, renderer.transform,
                    worldRay, ref nearest, ref hit);
                Destroy(baked);
            }
            return nearest < float.PositiveInfinity;
        }

        static void ScanMesh(Vector3[] vertices, int[] triangles, Transform space,
            Ray worldRay, ref float nearest, ref SurfaceHit hit)
        {
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                Vector3 a = space.TransformPoint(vertices[triangles[i]]);
                Vector3 b = space.TransformPoint(vertices[triangles[i + 1]]);
                Vector3 c = space.TransformPoint(vertices[triangles[i + 2]]);
                if (!RayTriangle(worldRay, a, b, c, out float distance) ||
                    distance >= nearest) continue;
                nearest = distance;
                hit.point = worldRay.GetPoint(distance);
                hit.normal = Vector3.Cross(b - a, c - a).normalized;
                Vector3 ab = b - a, bc = c - b, ca = a - c;
                hit.tangent = ab.sqrMagnitude >= bc.sqrMagnitude &&
                              ab.sqrMagnitude >= ca.sqrMagnitude ? ab.normalized
                    : bc.sqrMagnitude >= ca.sqrMagnitude ? bc.normalized
                    : ca.normalized;
            }
        }

        static bool RayTriangle(Ray ray, Vector3 a, Vector3 b, Vector3 c,
                                out float distance)
        {
            distance = 0f;
            Vector3 edge1 = b - a, edge2 = c - a;
            Vector3 p = Vector3.Cross(ray.direction, edge2);
            float determinant = Vector3.Dot(edge1, p);
            if (Mathf.Abs(determinant) < 1e-7f) return false;
            float inverse = 1f / determinant;
            Vector3 t = ray.origin - a;
            float u = Vector3.Dot(t, p) * inverse;
            if (u < 0f || u > 1f) return false;
            Vector3 q = Vector3.Cross(t, edge1);
            float v = Vector3.Dot(ray.direction, q) * inverse;
            if (v < 0f || u + v > 1f) return false;
            distance = Vector3.Dot(edge2, q) * inverse;
            return distance > 0f;
        }

        static Vector3 SignedEuler(Vector3 value) => new Vector3(
            value.x > 180f ? value.x - 360f : value.x,
            value.y > 180f ? value.y - 360f : value.y,
            value.z > 180f ? value.z - 360f : value.z);

        static string Format(Vector3 value) =>
            "(" + value.x.ToString("0.000") + ", " + value.y.ToString("0.000") +
            ", " + value.z.ToString("0.000") + ")";
#endif
    }
}
