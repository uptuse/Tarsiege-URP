using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Observation side of the playtest bridge: subscribes to GameEvents and the
    /// console, keeps a bounded event ring the client drains, and renders the
    /// full world snapshot as JSON. Read-only over gameplay state — the one
    /// mutation it owns is its own ring buffer.
    /// </summary>
    sealed class PlayObserver : IDisposable
    {
        const int RingCap = 1024;

        struct EventEntry
        {
            public long Seq;
            public float GameTime;   // -1 when captured off the main thread
            public string Kind;
            public string Message;
        }

        readonly List<EventEntry> _ring = new List<EventEntry>(RingCap);
        readonly List<(string kind, string msg)> _pendingThreaded = new List<(string, string)>();
        readonly object _threadLock = new object();
        long _seq;

        public PlayObserver()
        {
            GameEvents.ObjectDestroyed += OnObjectDestroyed;
            GameEvents.PowerChanged += OnPowerChanged;
            GameEvents.PlayerSpawned += OnPlayerSpawned;
            GameEvents.Notification += OnNotification;
            GameEvents.MatchStageChanged += OnMatchStageChanged;
            GameEvents.FlagStateChanged += OnFlagStateChanged;
            GameEvents.MatchEnded += OnMatchEnded;
            Application.logMessageReceivedThreaded += OnLogMessage;
        }

        public void Dispose()
        {
            GameEvents.ObjectDestroyed -= OnObjectDestroyed;
            GameEvents.PowerChanged -= OnPowerChanged;
            GameEvents.PlayerSpawned -= OnPlayerSpawned;
            GameEvents.Notification -= OnNotification;
            GameEvents.MatchStageChanged -= OnMatchStageChanged;
            GameEvents.FlagStateChanged -= OnFlagStateChanged;
            GameEvents.MatchEnded -= OnMatchEnded;
            Application.logMessageReceivedThreaded -= OnLogMessage;
        }

        // ------------------------------------------------------------ events in

        void OnObjectDestroyed(Health victim, DamageInfo info)
        {
            string victimName = victim != null
                ? (string.IsNullOrEmpty(victim.displayName) ? victim.name : victim.displayName)
                : "?";
            // Not every self-kill sets the flag: FlyerMotor's crash damage names the
            // craft itself as the source with selfInflicted = false, and the victim
            // prints by displayName while the killer prints by object name, so one
            // Shrike read as two and a solo crash looked like a team kill. Compare
            // the roots as well, so the feed's own-team lines mean friendly fire and
            // nothing else. Display only — the damage itself is untouched.
            bool self = info.selfInflicted ||
                        (info.source != null && victim != null &&
                         info.source.transform.root == victim.transform.root);
            string killer = self
                ? "self"
                : info.source != null ? info.source.name : "?";
            Add("kill", $"{victimName} ({(victim != null ? victim.team.ToString() : "?")}) " +
                        $"destroyed by {killer} ({info.sourceTeam}) [{info.type}]");
        }

        void OnPowerChanged(Team team, bool powered) =>
            Add("power", $"{team} base power {(powered ? "ONLINE" : "OFFLINE")}");

        void OnPlayerSpawned(GameObject player) =>
            Add("spawn", $"spawned: {(player != null ? player.name : "?")}");

        void OnNotification(string message) => Add("notify", message);

        void OnMatchStageChanged(Team team, RaidStage stage) =>
            Add("stage", $"{team} raid stage -> {stage}");

        void OnFlagStateChanged(Team flagTeam, FlagCarryState state) =>
            Add("flag", $"{flagTeam} flag -> {state}");

        void OnMatchEnded(MatchOutcome outcome) => Add("matchend", outcome.ToString());

        void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Log) return; // errors/warnings only; info is noise
            string msg = condition;
            if ((type == LogType.Exception || type == LogType.Error) &&
                !string.IsNullOrEmpty(stackTrace))
            {
                int nl = stackTrace.IndexOf('\n');
                msg += " @ " + (nl > 0 ? stackTrace.Substring(0, nl) : stackTrace).Trim();
            }
            lock (_threadLock) _pendingThreaded.Add((type.ToString().ToLowerInvariant(), msg));
        }

        /// <summary>Bridge-authored breadcrumbs (moveto arrival, aim release…).</summary>
        public void Note(string message) => Add("bridge", message);

        /// <summary>Main-thread pump: moves threaded console entries into the ring.</summary>
        public void Pump()
        {
            lock (_threadLock)
            {
                for (int i = 0; i < _pendingThreaded.Count; i++)
                    Add(_pendingThreaded[i].kind, _pendingThreaded[i].msg);
                _pendingThreaded.Clear();
            }
        }

        void Add(string kind, string message)
        {
            if (_ring.Count >= RingCap) _ring.RemoveAt(0);
            _ring.Add(new EventEntry
            {
                Seq = ++_seq,
                GameTime = SafeGameTime(),
                Kind = kind,
                Message = message,
            });
        }

        static float SafeGameTime()
        {
            try { return Time.time; } catch (Exception) { return -1f; }
        }

        // ------------------------------------------------------------ events out

        public string DrainEvents(int max)
        {
            max = Mathf.Clamp(max, 1, RingCap);
            var sb = new StringBuilder(1024);
            sb.Append("{\"ok\":true,\"events\":[");
            int n = Mathf.Min(max, _ring.Count);
            for (int i = 0; i < n; i++)
            {
                EventEntry e = _ring[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"seq\":").Append(e.Seq)
                  .Append(",\"t\":").Append(PlayJson.F(e.GameTime))
                  .Append(",\"kind\":").Append(PlayJson.Str(e.Kind))
                  .Append(",\"msg\":").Append(PlayJson.Str(e.Message))
                  .Append('}');
            }
            _ring.RemoveRange(0, n);
            sb.Append("],\"remaining\":").Append(_ring.Count).Append('}');
            return sb.ToString();
        }

        // ------------------------------------------------------------ snapshot

        public string BuildSnapshot(PlayBridge bridge, PlayerAvatar avatar, float radius)
        {
            var sb = new StringBuilder(4096);
            sb.Append("{\"ok\":true");

            sb.Append(",\"time\":{\"t\":").Append(PlayJson.F(Time.time))
              .Append(",\"scale\":").Append(PlayJson.F(Time.timeScale))
              .Append(",\"frame\":").Append(Time.frameCount).Append('}');

            AppendMatch(sb);
            AppendFlags(sb);
            AppendSelf(sb, avatar);
            AppendEntities(sb, avatar, radius);
            AppendObjectives(sb);

            sb.Append(',');
            bridge.DescribeIntent(sb);

            sb.Append(",\"pendingEvents\":").Append(_ring.Count);
            sb.Append('}');
            return sb.ToString();
        }

        static void AppendMatch(StringBuilder sb)
        {
            var md = MatchDirector.Instance;
            if (md == null)
            {
                sb.Append(",\"match\":null");
                return;
            }
            MatchCore core = md.Core;
            sb.Append(",\"match\":{");
            sb.Append("\"state\":").Append(PlayJson.Str(core.State.ToString()));
            sb.Append(",\"outcome\":").Append(PlayJson.Str(core.Outcome.ToString()));
            sb.Append(",\"elapsed\":").Append(PlayJson.F(core.Elapsed));
            sb.Append(",\"remaining\":").Append(PlayJson.F(core.Remaining));
            sb.Append(",\"seed\":\"").Append(md.MatchSeed.ToString(CultureInfo.InvariantCulture)).Append('"');
            AppendTeamMatch(sb, core, Team.Alpha);
            AppendTeamMatch(sb, core, Team.Beta);
            sb.Append('}');
        }

        static void AppendTeamMatch(StringBuilder sb, MatchCore core, Team team)
        {
            TeamStats stats = core.Stats(team);
            sb.Append(",\"").Append(team.ToString().ToLowerInvariant()).Append("\":{");
            sb.Append("\"stage\":").Append(PlayJson.Str(core.StageFor(team).ToString()));
            sb.Append(",\"captures\":").Append(stats.captures);
            sb.Append(",\"generatorsDestroyed\":").Append(stats.generatorsDestroyed);
            sb.Append(",\"turretsDestroyed\":").Append(stats.turretsDestroyed);
            sb.Append(",\"deaths\":").Append(stats.deaths);
            sb.Append(",\"powered\":").Append(core.IsPowered(team) ? "true" : "false");
            sb.Append('}');
        }

        static void AppendFlags(StringBuilder sb)
        {
            sb.Append(",\"flags\":[");
            bool first = true;
            foreach (Team team in new[] { Team.Alpha, Team.Beta })
            {
                CarryableFlag flag = CarryableFlag.For(team);
                if (flag == null) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"team\":").Append(PlayJson.Str(team.ToString()));
                sb.Append(",\"state\":").Append(PlayJson.Str(flag.State.ToString()));
                sb.Append(",\"pos\":").Append(PlayJson.V3(flag.transform.position));
                sb.Append(",\"home\":").Append(PlayJson.V3(flag.HomePosition));
                if (flag.Carrier != null)
                {
                    sb.Append(",\"carrier\":").Append(PlayJson.Str(flag.Carrier.name));
                    sb.Append(",\"carrierId\":").Append(PlayJson.Id(flag.Carrier.gameObject));
                }
                if (flag.State == FlagCarryState.Dropped)
                    sb.Append(",\"returnIn\":").Append(PlayJson.F(flag.ReturnCountdown));
                sb.Append('}');
            }
            sb.Append(']');
        }

        static void AppendSelf(StringBuilder sb, PlayerAvatar avatar)
        {
            if (avatar == null)
            {
                sb.Append(",\"self\":null");
                return;
            }
            sb.Append(",\"self\":{");
            sb.Append("\"team\":").Append(PlayJson.Str(avatar.team.ToString()));
            sb.Append(",\"alive\":").Append(
                avatar.health != null && avatar.health.IsAlive ? "true" : "false");
            sb.Append(",\"pos\":").Append(PlayJson.V3(avatar.transform.position));
            Vector3 eye = avatar.cameraRig != null
                ? avatar.cameraRig.position
                : avatar.transform.position + Vector3.up * 1.7f;
            sb.Append(",\"eye\":").Append(PlayJson.V3(eye));
            sb.Append(",\"yaw\":").Append(PlayJson.F(avatar.YawDegrees));
            sb.Append(",\"pitch\":").Append(PlayJson.F(avatar.PitchDegrees));

            if (avatar.motor != null)
            {
                sb.Append(",\"vel\":").Append(PlayJson.V3(avatar.motor.Velocity));
                sb.Append(",\"speed\":").Append(PlayJson.F(avatar.motor.Speed));
                sb.Append(",\"grounded\":").Append(avatar.motor.Grounded ? "true" : "false");
                sb.Append(",\"skiing\":").Append(avatar.motor.Skiing ? "true" : "false");
                sb.Append(",\"jetting\":").Append(avatar.motor.Jetting ? "true" : "false");
                sb.Append(",\"diving\":").Append(avatar.motor.Diving ? "true" : "false");
                // Glue latch + its surface normal. Without these the feel harness
                // can only guess from speed/fall proxies — and a player standing
                // on a flat deck satisfies every proxy while glue never engages,
                // which is exactly how a six-piece "pass" got reported for a run
                // that never touched the geometry.
                sb.Append(",\"glued\":").Append(avatar.motor.GlueActive ? "true" : "false");
                sb.Append(",\"glueNormal\":").Append(PlayJson.V3(avatar.motor.GlueVisualUp));
            }
            if (avatar.health != null)
            {
                sb.Append(",\"health\":").Append(PlayJson.F(avatar.health.Current));
                sb.Append(",\"maxHealth\":").Append(PlayJson.F(avatar.health.maxHealth));
            }
            if (avatar.energy != null)
            {
                sb.Append(",\"energy\":").Append(PlayJson.F(avatar.energy.Value));
                sb.Append(",\"maxEnergy\":").Append(PlayJson.F(avatar.energy.capacity));
            }
            sb.Append(",\"armor\":").Append(PlayJson.Str(
                avatar.Armor != null ? avatar.Armor.name : "?"));

            if (avatar.weapons != null)
            {
                sb.Append(",\"slot\":").Append(avatar.weapons.CurrentSlot);
                sb.Append(",\"weapons\":[");
                IReadOnlyList<WeaponDefinition> slots = avatar.weapons.Slots;
                for (int i = 0; i < slots.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WeaponDefinition def = slots[i];
                    sb.Append("{\"name\":").Append(PlayJson.Str(def != null ? def.name : "?"));
                    if (def != null && avatar.ammo != null && !string.IsNullOrEmpty(def.ammoType))
                    {
                        sb.Append(",\"ammo\":").Append(avatar.ammo.GetAmmo(def.ammoType));
                        sb.Append(",\"cap\":").Append(avatar.ammo.GetCap(def.ammoType));
                    }
                    sb.Append('}');
                }
                sb.Append(']');
            }
            if (avatar.ammo != null)
            {
                sb.Append(",\"grenades\":").Append(avatar.ammo.Grenades);
                sb.Append(",\"mines\":").Append(avatar.ammo.Mines);
            }
            if (avatar.packs != null)
            {
                sb.Append(",\"pack\":").Append(PlayJson.Str(
                    avatar.packs.Current != null ? avatar.packs.Current.name : ""));
                sb.Append(",\"packActive\":").Append(avatar.packs.IsActive ? "true" : "false");
            }
            if (avatar.interaction != null && avatar.interaction.Current != null)
                sb.Append(",\"prompt\":").Append(PlayJson.Str(avatar.interaction.CurrentPrompt));

            sb.Append(",\"inVehicle\":").Append(avatar.InVehicle ? "true" : "false");
            if (avatar.InVehicle && avatar.CurrentSeat is VehicleSeat seat)
            {
                sb.Append(",\"seat\":{\"role\":").Append(PlayJson.Str(seat.role.ToString()));
                var flyer = seat.GetComponentInParent<FlyerMotor>();
                if (flyer != null)
                {
                    sb.Append(",\"vehicle\":").Append(PlayJson.Str(
                        flyer.def != null ? flyer.def.name : flyer.name));
                    sb.Append(",\"pos\":").Append(PlayJson.V3(flyer.transform.position));
                    sb.Append(",\"vel\":").Append(PlayJson.V3(flyer.Velocity));
                    sb.Append(",\"speed\":").Append(PlayJson.F(flyer.Speed));
                    sb.Append(",\"altitude\":").Append(PlayJson.F(flyer.Altitude));
                    sb.Append(",\"boosting\":").Append(flyer.Boosting ? "true" : "false");
                    if (flyer.Energy != null)
                        sb.Append(",\"energy\":").Append(PlayJson.F(flyer.Energy.Value));
                    var vh = flyer.GetComponent<Health>();
                    if (vh != null)
                        sb.Append(",\"health\":").Append(PlayJson.F(vh.Current));
                }
                sb.Append('}');
            }
            sb.Append('}');
        }

        static void AppendEntities(StringBuilder sb, PlayerAvatar avatar, float radius)
        {
            Vector3 origin = avatar != null ? avatar.transform.position : Vector3.zero;
            var items = RegistryOf<TargetableEntity>.Items;

            // Infantry beyond the radius is culled; anything else (turrets, vehicles,
            // structures) is always reported — objectives don't hide with distance.
            var picked = new List<(float dist, TargetableEntity t)>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                TargetableEntity t = items[i];
                if (t == null) continue;
                if (avatar != null && t.gameObject == avatar.gameObject) continue;
                float dist = Vector3.Distance(origin, t.transform.position);
                if (t.kind == TargetKind.Infantry && dist > radius) continue;
                picked.Add((dist, t));
            }
            picked.Sort((a, b) => a.dist.CompareTo(b.dist));
            int n = Mathf.Min(picked.Count, 64);

            sb.Append(",\"entities\":[");
            for (int i = 0; i < n; i++)
            {
                (float dist, TargetableEntity t) = picked[i];
                if (i > 0) sb.Append(',');
                var health = t.GetComponent<Health>();
                string name = health != null && !string.IsNullOrEmpty(health.displayName)
                    ? health.displayName : t.name;
                sb.Append("{\"id\":").Append(PlayJson.Id(t.gameObject));
                sb.Append(",\"name\":").Append(PlayJson.Str(name));
                sb.Append(",\"kind\":").Append(PlayJson.Str(t.kind.ToString()));
                sb.Append(",\"team\":").Append(PlayJson.Str(t.team.ToString()));
                sb.Append(",\"pos\":").Append(PlayJson.V3(t.transform.position));
                sb.Append(",\"dist\":").Append(PlayJson.F(dist));
                sb.Append(",\"alive\":").Append(t.IsAlive ? "true" : "false");
                if (t.IsCloaked) sb.Append(",\"cloaked\":true");
                if (health != null)
                    sb.Append(",\"health\":").Append(PlayJson.F(health.Current));
                sb.Append('}');
            }
            if (picked.Count > n)
                sb.Append("],\"entitiesTruncated\":").Append(picked.Count - n);
            else
                sb.Append(']');
        }

        static void AppendObjectives(StringBuilder sb)
        {
            sb.Append(",\"generators\":[");
            Generator[] generators = UnityEngine.Object.FindObjectsByType<Generator>();
            for (int i = 0; i < generators.Length; i++)
            {
                if (i > 0) sb.Append(',');
                Generator g = generators[i];
                sb.Append("{\"id\":").Append(PlayJson.Id(g.gameObject));
                sb.Append(",\"name\":").Append(PlayJson.Str(g.name));
                sb.Append(",\"team\":").Append(PlayJson.Str(g.Team.ToString()));
                sb.Append(",\"online\":").Append(g.IsOnline ? "true" : "false");
                sb.Append(",\"pos\":").Append(PlayJson.V3(g.transform.position));
                sb.Append('}');
            }
            sb.Append(']');

            sb.Append(",\"flagStands\":[");
            bool first = true;
            foreach (Team team in new[] { Team.Alpha, Team.Beta })
            {
                FlagStand stand = FlagStand.For(team);
                if (stand == null) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"team\":").Append(PlayJson.Str(team.ToString()));
                sb.Append(",\"pos\":").Append(PlayJson.V3(stand.RestPosition));
                sb.Append('}');
            }
            sb.Append(']');
        }
    }

    /// <summary>Minimal JSON emit helpers (invariant culture, escaped strings).</summary>
    static class PlayJson
    {
        /// <summary>Stable-for-the-session int id for wire use (EntityId truncated
        /// the same way OfflineWorldQuery mints synthetic collider ids).</summary>
        public static int Id(GameObject go) =>
            unchecked((int)UnityEngine.EntityId.ToULong(go.GetEntityId()));

        public static string F(float v) =>
            float.IsNaN(v) || float.IsInfinity(v)
                ? "null"
                : v.ToString("F2", CultureInfo.InvariantCulture);

        public static string V2(Vector2 v) => "[" + F(v.x) + "," + F(v.y) + "]";

        public static string V3(Vector3 v) => "[" + F(v.x) + "," + F(v.y) + "," + F(v.z) + "]";

        public static string Str(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
