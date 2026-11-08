using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tarsiege
{
    /// <summary>
    /// Agent playtest bridge: a localhost line-protocol server that lets an external
    /// client (an AI playtester) drive the offline sandbox avatar through the same
    /// external-input seam bots and the networking adapter use, and read structured
    /// observations back. Self-installs on sandbox scene load — code only, no scene
    /// or forge edits — and ONLY when explicitly armed via the TARSIEGE_PLAY_BRIDGE=1
    /// environment variable or a Tools/playtest/ENABLE marker file, so normal play,
    /// soaks and tests never see it. Same disposability contract as
    /// OfflineBotDirector: a bound simulation session replaces the input seam; this
    /// bridge rides on top of whatever carries input today.
    ///
    /// Wire protocol: one request per line ("verb key=value key=value…"), one JSON
    /// object per response line. No gameplay state is mutated off the main thread —
    /// socket threads only queue requests and wait for Update to answer them.
    /// </summary>
    [DefaultExecutionOrder(500)] // after VehicleSeat relay writes, so piloted-vehicle intents win the frame
    public sealed class PlayBridge : MonoBehaviour
    {
        public const int DefaultPort = 47015;
        public const string Version = "1";

        public static PlayBridge Instance { get; private set; }

        sealed class PendingRequest
        {
            public string Line;
            public string Response;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
        }

        readonly ConcurrentQueue<PendingRequest> _requests = new ConcurrentQueue<PendingRequest>();
        TcpListener _listener;
        Thread _acceptThread;
        volatile bool _shutdown;
        int _port = DefaultPort;

        PlayObserver _observer;

        // ---- persistent on-foot intent (applied every frame until changed) ----
        Vector2 _move;
        float _yaw;
        float _pitch;
        bool _jet, _ski, _fire;
        bool _yawInitialized;

        // Arming the bridge makes observation and screenshots available; it must not by
        // itself seize the local player. Only an explicit continuous-control command grants
        // this lease. Without the guard, the ENABLE marker made ApplyIntent write neutral
        // external input every frame and silently replaced keyboard movement with zeroes.
        bool _controlsAvatar;

        // Sticky aim: track a TargetableEntity's AimPoint every frame.
        int _aimTargetId;
        TargetableEntity _aimTarget;

        // Straight-line auto-steer toward an XZ point (no pathfinding).
        bool _moveToActive;
        Vector2 _moveToXZ;
        float _moveToRadius = 4f;

        // ---- persistent vehicle intent ----
        Vector2 _vMove;
        float _vLift;
        bool _vBoost;
        Vector2 _vLookOnce;      // one-shot mouse-delta nudge
        bool _vAimActive;
        float _vAimYaw, _vAimPitch;
        VehicleSeat _seat;       // cache of avatar.CurrentSeat
        FlyerMotor _flyer;

        static readonly MethodInfo SeatFirePressed =
            typeof(VehicleSeat).GetMethod("OnFirePressed", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly MethodInfo SeatFireReleased =
            typeof(VehicleSeat).GetMethod("OnFireReleased", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly MethodInfo SeatBomb =
            typeof(VehicleSeat).GetMethod("OnBombRequested", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly MethodInfo SeatFlare =
            typeof(VehicleSeat).GetMethod("OnFlare", BindingFlags.Instance | BindingFlags.NonPublic);

        // ------------------------------------------------------------ install

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Instance = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!scene.name.Contains("TarsiegeSandbox")) return;

            // Offline OR a connected client. The bridge injects intent through
            // PlayerAvatar.SetExternalInput — the same seam the netcode adapter uses —
            // so on a client it drives the local avatar exactly as a human would, and
            // the server still decides everything. A dedicated server is excluded: there
            // is no local avatar there to drive.
            //
            // Arming is unchanged and is the real guard: the env var or the ENABLE marker
            // is still required, so normal play, soaks, smokes and tests never see it.
            Networking.LaunchRole role = Networking.LaunchConfigProvider.Current.Role;
            if (role == Networking.LaunchRole.Server) return;
            if (Instance != null) return;
            if (!Armed()) return;

            var go = new GameObject("PlayBridge");
            go.AddComponent<PlayBridge>();
        }

        static bool Armed()
        {
            if (Environment.GetEnvironmentVariable("TARSIEGE_PLAY_BRIDGE") == "1") return true;
            try
            {
                string marker = Path.Combine(
                    Application.dataPath, "..", "Tools", "playtest", "ENABLE");
                return File.Exists(marker);
            }
            catch (Exception)
            {
                return false;
            }
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            string portVar = Environment.GetEnvironmentVariable("TARSIEGE_PLAY_PORT");
            if (!string.IsNullOrEmpty(portVar) &&
                int.TryParse(portVar, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) &&
                p > 0 && p < 65536)
            {
                _port = p;
            }

            _observer = new PlayObserver();

            try
            {
                _listener = new TcpListener(IPAddress.Loopback, _port);
                _listener.Start();
                _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "PlayBridgeAccept" };
                _acceptThread.Start();
                Debug.Log($"[PlayBridge] Listening on 127.0.0.1:{_port}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[PlayBridge] Failed to listen on {_port}: {e.Message}");
            }
        }

        void OnDestroy()
        {
            ReleaseAvatarControl(LocalPlayerContext.Avatar);
            _shutdown = true;
            try { _listener?.Stop(); } catch (Exception) { }
            _observer?.Dispose();
            if (Instance == this) Instance = null;
        }

        // ------------------------------------------------------------ sockets

        void AcceptLoop()
        {
            while (!_shutdown)
            {
                TcpClient client;
                try { client = _listener.AcceptTcpClient(); }
                catch (Exception) { break; }
                var t = new Thread(() => ClientLoop(client))
                {
                    IsBackground = true,
                    Name = "PlayBridgeClient"
                };
                t.Start();
            }
        }

        void ClientLoop(TcpClient client)
        {
            try
            {
                client.NoDelay = true;
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                while (!_shutdown)
                {
                    string line = reader.ReadLine();
                    if (line == null) break;
                    line = line.Trim();
                    if (line.Length == 0) continue;

                    var req = new PendingRequest { Line = line };
                    _requests.Enqueue(req);
                    // The editor can be paused or hitching; a long wait beats a spurious error.
                    if (!req.Done.Wait(10000))
                        req.Response = "{\"ok\":false,\"error\":\"timeout: main thread did not answer in 10s\"}";
                    writer.WriteLine(req.Response);
                }
            }
            catch (Exception) { /* client went away */ }
            finally { try { client.Close(); } catch (Exception) { } }
        }

        // ------------------------------------------------------------ frame

        void Update()
        {
            _observer.Pump();

            int budget = 64;
            while (budget-- > 0 && _requests.TryDequeue(out PendingRequest req))
            {
                try { req.Response = Execute(req.Line); }
                catch (Exception e)
                {
                    req.Response = "{\"ok\":false,\"error\":" +
                        PlayJson.Str($"{e.GetType().Name}: {e.Message}") + "}";
                }
                req.Done.Set();
            }

            ApplyIntent();
        }

        void ApplyIntent()
        {
            if (!_controlsAvatar) return;

            PlayerAvatar avatar = LocalPlayerContext.Avatar;
            if (avatar == null) return;

            if (!_yawInitialized)
            {
                _yaw = avatar.transform.eulerAngles.y;
                _yawInitialized = true;
            }

            if (avatar.InVehicle)
            {
                ApplyVehicleIntent(avatar);
                return;
            }
            _seat = null;
            _flyer = null;

            if (avatar.health != null && !avatar.health.IsAlive) return;

            // Sticky aim overrides stored yaw/pitch while a live target is tracked.
            if (_aimTargetId != 0)
            {
                if (_aimTarget == null || PlayJson.Id(_aimTarget.gameObject) != _aimTargetId)
                    _aimTarget = FindTargetable(_aimTargetId);
                if (_aimTarget == null || !_aimTarget.IsAlive)
                {
                    _observer.Note($"aimat: target {_aimTargetId} gone, aim released");
                    _aimTargetId = 0;
                    _aimTarget = null;
                }
                else
                {
                    Vector3 eye = avatar.cameraRig != null
                        ? avatar.cameraRig.position
                        : avatar.transform.position + Vector3.up * 1.7f;
                    Vector3 look = _aimTarget.AimPoint - eye;
                    if (look.sqrMagnitude > 1e-6f)
                    {
                        _yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
                        _pitch = Mathf.Clamp(
                            -Mathf.Atan2(look.y, MathsUtil.Horizontal(look).magnitude) * Mathf.Rad2Deg,
                            -89f, 89f);
                    }
                }
            }

            Vector2 move = _move;
            if (_moveToActive)
            {
                Vector3 pos = avatar.transform.position;
                var delta = new Vector2(_moveToXZ.x - pos.x, _moveToXZ.y - pos.z);
                if (delta.magnitude <= _moveToRadius)
                {
                    _moveToActive = false;
                    move = _move = Vector2.zero;
                    _observer.Note($"moveto: arrived at ({_moveToXZ.x:F0}, {_moveToXZ.y:F0})");
                }
                else
                {
                    // World-space wish rotated into the yaw frame, as DirectAvatarActuator does.
                    Vector3 local = Quaternion.Euler(0f, -_yaw, 0f) *
                                    new Vector3(delta.x, 0f, delta.y).normalized;
                    move = new Vector2(local.x, local.z);
                }
            }

            // Airborne ski suppresses the jet in the motor; never hold both.
            bool ski = _ski && !_jet;

            // On a CONNECTED CLIENT the local avatar is not simulated locally — the
            // server is. Injecting into SetExternalInput there would move nothing the
            // server ever hears. NetworkPlayerOwnership already exposes the harness
            // command source the scenario coordinator uses, so route through it: the
            // intent then rides the ordinary command RPC and the server applies it like
            // any player's.
            if (TryDriveNetworkedOwner(avatar, move, ski)) return;

            avatar.SetExternalInput(move, _jet, ski, _fire, _yaw, _pitch);
        }

        void ReleaseAvatarControl(PlayerAvatar avatar)
        {
            if (!_controlsAvatar) return;
            _controlsAvatar = false;
            if (avatar == null) return;

            // A network owner needs one neutral command on the ordinary RPC path before the
            // bridge stops producing commands. Offline control can release the external-input
            // seam immediately so PlayerInputRelay resumes on the next frame.
            if (TryDriveNetworkedOwner(avatar, Vector2.zero, false)) return;
            avatar.ClearExternalInput();
        }

        /// <summary>
        /// True when this process is a connected client and the intent was handed to the
        /// networked command source instead of the local motor.
        /// </summary>
        Component _ownerComponent;
        System.Reflection.MethodInfo _syntheticCommandMethod;
        readonly object[] _syntheticArgs = new object[8];

        bool TryDriveNetworkedOwner(PlayerAvatar avatar, Vector2 move, bool ski)
        {
            if (Networking.LaunchConfigProvider.Current.Role !=
                Networking.LaunchRole.Client)
                return false;

            // REFLECTION, deliberately. The asmdef ladder is
            // Simulation → Simulation.Unity → Runtime → Networking, and this file is in
            // Runtime: a compile-time reference to NetworkPlayerOwnership would invert
            // the ladder. The harness is the one caller that legitimately needs to reach
            // up, it only ever runs when explicitly armed, and the alternative — moving
            // the whole bridge into Networking — would drag a playtest tool into the
            // session layer. The missing seam is a Runtime-side interface for "the thing
            // that carries my intent to the authority"; that is worth having, and worth
            // more design than this stretch owns.
            if (_ownerComponent == null)
            {
                Component[] components = avatar.GetComponents<Component>();
                for (int i = 0; i < components.Length; i++)
                {
                    if (components[i] == null) continue;
                    if (components[i].GetType().Name != "NetworkPlayerOwnership") continue;
                    _ownerComponent = components[i];
                    _syntheticCommandMethod = _ownerComponent.GetType().GetMethod(
                        "SetSyntheticCommand");
                    break;
                }
            }
            if (_ownerComponent == null || _syntheticCommandMethod == null) return false;

            _syntheticArgs[0] = move;
            _syntheticArgs[1] = _jet;
            _syntheticArgs[2] = ski;
            _syntheticArgs[3] = _fire;
            _syntheticArgs[4] = _yaw;
            _syntheticArgs[5] = _pitch;
            _syntheticArgs[6] = (byte)0;
            _syntheticArgs[7] = (byte)0;
            _syntheticCommandMethod.Invoke(_ownerComponent, _syntheticArgs);
            return true;
        }

        void ApplyVehicleIntent(PlayerAvatar avatar)
        {
            var seat = avatar.CurrentSeat as VehicleSeat;
            if (seat == null) return;
            if (_seat != seat)
            {
                _seat = seat;
                _flyer = seat.GetComponentInParent<FlyerMotor>();
            }
            if (_flyer == null || seat.role != SeatRole.Pilot) return;

            _flyer.moveInput = _vMove;
            _flyer.liftInput = _vLift;
            _flyer.boostHeld = _vBoost;

            Vector2 look = _vLookOnce;
            _vLookOnce = Vector2.zero;
            if (_vAimActive)
            {
                // P-control toward an absolute heading, fed as mouse deltas.
                // Convention per FlyerMotor: _aimYaw += look.x; _aimPitch -= look.y
                // (negative pitch = nose up). Hull orientation is the readable proxy
                // for current aim; gains are deliberately soft — calibrate in play.
                Vector3 e = _flyer.transform.eulerAngles;
                float yawErr = Mathf.DeltaAngle(e.y, _vAimYaw);
                float pitchErr = Mathf.DeltaAngle(Mathf.DeltaAngle(0f, e.x), _vAimPitch);
                look.x += Mathf.Clamp(yawErr * 0.15f, -4f, 4f);
                look.y -= Mathf.Clamp(pitchErr * 0.15f, -4f, 4f);
            }
            if (look != Vector2.zero) _flyer.lookInput += look;
        }

        static TargetableEntity FindTargetable(int instanceId)
        {
            var items = RegistryOf<TargetableEntity>.Items;
            for (int i = 0; i < items.Count; i++)
            {
                TargetableEntity t = items[i];
                if (t != null && PlayJson.Id(t.gameObject) == instanceId) return t;
            }
            return null;
        }

        // ------------------------------------------------------------ commands

        string Execute(string line)
        {
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string verb = parts[0].ToLowerInvariant();
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                if (eq > 0) args[parts[i].Substring(0, eq)] = parts[i].Substring(eq + 1);
                else args[parts[i]] = "1";
            }

            PlayerAvatar avatar = LocalPlayerContext.Avatar;

            switch (verb)
            {
                case "ping":
                    return Ok($"\"version\":\"{Version}\",\"scene\":" +
                              PlayJson.Str(SceneManager.GetActiveScene().name) +
                              $",\"avatar\":{(avatar != null ? "true" : "false")},\"port\":{_port}");

                case "observe":
                    return _observer.BuildSnapshot(this, avatar, GetF(args, "radius", 300f));

                case "events":
                    return _observer.DrainEvents(GetI(args, "max", 100));

                case "intent":
                {
                    bool controls = args.ContainsKey("move") || args.ContainsKey("yaw") ||
                                    args.ContainsKey("pitch") || args.ContainsKey("jet") ||
                                    args.ContainsKey("ski") || args.ContainsKey("fire");
                    if (controls) _controlsAvatar = true;
                    if (args.ContainsKey("move")) { _move = GetV2(args, "move", Vector2.zero); _moveToActive = false; }
                    if (args.ContainsKey("yaw")) { _yaw = GetF(args, "yaw", _yaw); _yawInitialized = true; ClearAim(); }
                    if (args.ContainsKey("pitch")) { _pitch = Mathf.Clamp(GetF(args, "pitch", _pitch), -89f, 89f); ClearAim(); }
                    if (args.ContainsKey("jet")) _jet = GetB(args, "jet");
                    if (args.ContainsKey("ski")) _ski = GetB(args, "ski");
                    if (args.ContainsKey("fire")) _fire = GetB(args, "fire");
                    return Ok();
                }

                case "aimat":
                {
                    if (args.ContainsKey("off")) { ClearAim(); return Ok(); }
                    _aimTargetId = GetI(args, "id", 0);
                    _aimTarget = null;
                    if (_aimTargetId == 0) return Err("aimat: need id=<instanceId> or off");
                    if (FindTargetable(_aimTargetId) == null)
                        return Err($"aimat: no targetable entity with id {_aimTargetId}");
                    _controlsAvatar = true;
                    return Ok();
                }

                case "moveto":
                {
                    _controlsAvatar = true;
                    _moveToXZ = new Vector2(GetF(args, "x", 0f), GetF(args, "z", 0f));
                    _moveToRadius = Mathf.Max(1f, GetF(args, "r", 4f));
                    _moveToActive = true;
                    if (args.ContainsKey("ski")) _ski = GetB(args, "ski");
                    if (args.ContainsKey("jet")) _jet = GetB(args, "jet");
                    return Ok();
                }

                case "stop":
                    _move = Vector2.zero;
                    _jet = _ski = _fire = false;
                    _moveToActive = false;
                    ClearAim();
                    _vMove = Vector2.zero;
                    _vLift = 0f;
                    _vBoost = false;
                    _vAimActive = false;
                    ReleaseAvatarControl(avatar);
                    return Ok();

                case "jump":
                    if (avatar == null || avatar.motor == null) return Err("no avatar");
                    avatar.motor.TryJump();
                    return Ok();

                case "interact":
                    if (avatar == null || avatar.interaction == null) return Err("no avatar");
                    return avatar.interaction.TryInteract()
                        ? Ok()
                        : Err("nothing interactable in range");

                case "grenade":
                    if (avatar == null || avatar.weapons == null) return Err("no avatar");
                    avatar.weapons.ThrowGrenade();
                    return Ok();

                case "mine":
                    if (avatar == null || avatar.weapons == null) return Err("no avatar");
                    avatar.weapons.DropMine();
                    return Ok();

                case "pack":
                    if (avatar == null || avatar.packs == null) return Err("no avatar");
                    avatar.packs.ToggleActive();
                    return Ok($"\"active\":{(avatar.packs.IsActive ? "true" : "false")}");

                case "slot":
                    if (avatar == null || avatar.weapons == null) return Err("no avatar");
                    avatar.weapons.SelectSlot(GetI(args, "i", 0));
                    return Ok();

                case "cycle":
                    if (avatar == null || avatar.weapons == null) return Err("no avatar");
                    avatar.weapons.Cycle(GetI(args, "dir", 1));
                    return Ok();

                case "loadout":
                {
                    if (avatar == null) return Err("no avatar");
                    var lo = avatar.CurrentLoadout.Clone();
                    if (args.TryGetValue("armor", out string armor)) lo.armor = armor;
                    if (args.TryGetValue("weapons", out string weapons))
                        lo.weapons = new List<string>(weapons.Split(','));
                    if (args.TryGetValue("pack", out string pack)) lo.pack = pack;
                    if (args.ContainsKey("grenades")) lo.grenades = GetI(args, "grenades", lo.grenades);
                    if (args.ContainsKey("mines")) lo.mines = GetI(args, "mines", lo.mines);
                    avatar.ApplyLoadout(lo, refill: true);
                    LoadoutStore.Save(lo);
                    return Ok();
                }

                case "respawn":
                {
                    if (avatar == null || avatar.health == null) return Err("no avatar");
                    if (!avatar.health.IsAlive) return Err("already dead; respawn is pending");
                    avatar.health.ApplyDamage(new DamageInfo
                    {
                        amount = 999999f,
                        type = DamageType.Kinetic,
                        hitPoint = avatar.transform.position,
                        source = avatar.gameObject,
                        sourceTeam = avatar.team,
                        selfInflicted = true,
                    });
                    return Ok();
                }

                case "teleport":
                {
                    if (avatar == null || avatar.motor == null) return Err("no avatar");
                    if (avatar.InVehicle) return Err("seated; vexit first");
                    var pos = new Vector3(GetF(args, "x", 0f), GetF(args, "y", 0f), GetF(args, "z", 0f));
                    var vel = new Vector3(GetF(args, "vx", 0f), GetF(args, "vy", 0f), GetF(args, "vz", 0f));
                    avatar.motor.Teleport(pos, vel);
                    return Ok();
                }

                // ---- vehicle ----
                case "vmove": _controlsAvatar = true; _vMove = GetV2(args, "v", _vMove); return Ok();
                case "vlift": _controlsAvatar = true; _vLift = Mathf.Clamp(GetF(args, "v", 0f), -1f, 1f); return Ok();
                case "vboost": _controlsAvatar = true; _vBoost = GetB(args, "v"); return Ok();
                case "vlook": _controlsAvatar = true; _vLookOnce += GetV2(args, "v", Vector2.zero); return Ok();
                case "vaim":
                    _controlsAvatar = true;
                    _vAimActive = !args.ContainsKey("off");
                    if (_vAimActive)
                    {
                        _vAimYaw = GetF(args, "yaw", _vAimYaw);
                        _vAimPitch = GetF(args, "pitch", _vAimPitch);
                    }
                    return Ok();
                case "vfire":
                {
                    var seat = avatar != null ? avatar.CurrentSeat as VehicleSeat : null;
                    if (seat == null) return Err("not seated");
                    MethodInfo m = GetB(args, "v") ? SeatFirePressed : SeatFireReleased;
                    if (m == null) return Err("seat fire handlers not found (reflection)");
                    m.Invoke(seat, null);
                    return Ok();
                }
                case "bomb":
                {
                    var seat = avatar != null ? avatar.CurrentSeat as VehicleSeat : null;
                    if (seat == null) return Err("not seated");
                    if (SeatBomb == null) return Err("bomb handler not found (reflection)");
                    SeatBomb.Invoke(seat, null);
                    return Ok();
                }
                case "flare":
                {
                    var seat = avatar != null ? avatar.CurrentSeat as VehicleSeat : null;
                    if (seat == null) return Err("not seated");
                    if (SeatFlare == null) return Err("flare handler not found (reflection)");
                    SeatFlare.Invoke(seat, null);
                    return Ok();
                }
                case "vexit":
                {
                    var seat = avatar != null ? avatar.CurrentSeat as VehicleSeat : null;
                    if (seat == null) return Err("not seated");
                    seat.ExitSeat();
                    _seat = null;
                    _flyer = null;
                    return Ok();
                }

                // ---- director-level ----
                case "bots":
                {
                    var director = OfflineBotDirector.Instance;
                    if (director == null) return Err("no OfflineBotDirector (batch mode, or scene not sandbox)");
                    if (args.ContainsKey("alpha")) director.alphaBots = GetI(args, "alpha", director.alphaBots);
                    if (args.ContainsKey("beta")) director.betaBots = GetI(args, "beta", director.betaBots);
                    if (args.TryGetValue("difficulty", out string diff) &&
                        Enum.TryParse(diff, true, out OfflineBotDirector.Difficulty d))
                        director.difficulty = d;
                    return Ok($"\"alpha\":{director.alphaBots},\"beta\":{director.betaBots}," +
                              $"\"difficulty\":\"{director.difficulty}\"");
                }

                case "match":
                {
                    var md = MatchDirector.Instance;
                    if (md == null) return Err("no MatchDirector");
                    if (args.ContainsKey("restart")) { md.RestartMatch(); return Ok(); }
                    if (args.ContainsKey("end")) { md.EndMatch(); return Ok(); }
                    return Err("match: need restart or end");
                }

                case "timescale":
                    Time.timeScale = Mathf.Clamp(GetF(args, "t", 1f), 0.05f, 10f);
                    return Ok($"\"timescale\":{Time.timeScale.ToString("F2", CultureInfo.InvariantCulture)}");

                case "screenshot":
                {
                    string path;
                    if (!args.TryGetValue("path", out path))
                    {
                        string dir = Path.Combine(Application.dataPath, "..", "Tools", "playtest", "shots");
                        Directory.CreateDirectory(dir);
                        path = Path.GetFullPath(Path.Combine(
                            dir, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".png"));
                    }
                    ScreenCapture.CaptureScreenshot(path);
                    return Ok($"\"path\":{PlayJson.Str(path)},\"note\":\"written asynchronously, ~1 frame\"");
                }

                default:
                    return Err($"unknown verb '{verb}'");
            }
        }

        void ClearAim()
        {
            _aimTargetId = 0;
            _aimTarget = null;
        }

        // Snapshot needs the bridge's own steering state for context.
        internal void DescribeIntent(StringBuilder sb)
        {
            sb.Append("\"intent\":{");
            sb.Append("\"move\":").Append(PlayJson.V2(_move));
            sb.Append(",\"yaw\":").Append(PlayJson.F(_yaw));
            sb.Append(",\"pitch\":").Append(PlayJson.F(_pitch));
            sb.Append(",\"jet\":").Append(_jet ? "true" : "false");
            sb.Append(",\"ski\":").Append(_ski ? "true" : "false");
            sb.Append(",\"fire\":").Append(_fire ? "true" : "false");
            if (_aimTargetId != 0) sb.Append(",\"aimat\":").Append(_aimTargetId);
            if (_moveToActive)
                sb.Append(",\"moveto\":[").Append(PlayJson.F(_moveToXZ.x)).Append(',')
                  .Append(PlayJson.F(_moveToXZ.y)).Append(']');
            sb.Append('}');
        }

        // ------------------------------------------------------------ helpers

        static string Ok(string extra = null) =>
            extra == null ? "{\"ok\":true}" : "{\"ok\":true," + extra + "}";

        static string Err(string message) =>
            "{\"ok\":false,\"error\":" + PlayJson.Str(message) + "}";

        static float GetF(Dictionary<string, string> args, string key, float fallback) =>
            args.TryGetValue(key, out string v) &&
            float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
                ? f : fallback;

        static int GetI(Dictionary<string, string> args, string key, int fallback) =>
            args.TryGetValue(key, out string v) &&
            int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)
                ? i : fallback;

        static bool GetB(Dictionary<string, string> args, string key) =>
            args.TryGetValue(key, out string v) && v != "0" && !v.Equals("false", StringComparison.OrdinalIgnoreCase);

        static Vector2 GetV2(Dictionary<string, string> args, string key, Vector2 fallback)
        {
            if (!args.TryGetValue(key, out string v)) return fallback;
            string[] c = v.Split(',');
            if (c.Length != 2) return fallback;
            if (float.TryParse(c[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
                float.TryParse(c[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
                return new Vector2(x, y);
            return fallback;
        }
    }
}
