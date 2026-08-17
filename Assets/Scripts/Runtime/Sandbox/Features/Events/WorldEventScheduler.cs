using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>A schedulable dynamic world event (supply drop / meteors / patrol).</summary>
    public interface IWorldEvent
    {
        string DisplayName { get; }
        bool Running { get; }
        /// <summary>True once the player meaningfully interacted with the event.</summary>
        bool PlayerParticipated { get; }
        void Begin(System.Random rng);
    }

    /// <summary>
    /// Seeded scheduler for dynamic world events. All timing/choice logic lives in
    /// the pure, deterministic SchedulerCore (EditMode-testable); the MonoBehaviour
    /// forwards Time.deltaTime, maps picks onto sibling event components (auto-added
    /// if the forge didn't), announces starts, and awards participation XP on end.
    /// Weights: SupplyDrop 40 / MeteorShower 30 / PatrolWave 30; gaps >= 90 s + jitter.
    /// </summary>
    public class WorldEventScheduler : MonoBehaviour
    {
        [Tooltip("Deterministic seed (forge-set; default 12345).")]
        public int seed = 12345;
        public float minInterval = 90f;
        public float intervalJitter = 45f;
        [Tooltip("Grace before the first event of a session.")]
        public float initialDelay = 60f;

        public const string SupplyDropName = "SupplyDrop";
        public const string MeteorShowerName = "MeteorShower";
        public const string PatrolWaveName = "PatrolWave";

        SchedulerCore _core;
        System.Random _rng;
        readonly Dictionary<string, IWorldEvent> _events = new Dictionary<string, IWorldEvent>();
        IWorldEvent _active;

        /// <summary>
        /// Pure seeded event-choice core. Tick(dt) returns an event name exactly when
        /// one should start (caller then owns Running until NotifyEventEnded). Gaps
        /// between an event ending (or core creation) and the next start are always
        /// >= minInterval, plus 0..jitter seconds drawn from the seeded rng. Picks
        /// are weighted draws from the same rng, so a fixed seed yields a fixed
        /// sequence of (gap, name) pairs.
        /// </summary>
        public sealed class SchedulerCore
        {
            readonly System.Random _rng;
            readonly float _minInterval;
            readonly float _jitter;
            readonly (string name, int weight)[] _table;
            readonly int _totalWeight;

            float _idleTime;
            float _nextDelay;
            bool _running;

            public SchedulerCore(int seed, float minInterval, float jitter,
                (string name, int weight)[] table, float initialDelay = 0f)
            {
                _rng = new System.Random(seed);
                _minInterval = minInterval;
                _jitter = jitter;
                _table = table;
                foreach (var e in table) _totalWeight += e.weight;
                _idleTime = -Mathf.Max(0f, initialDelay);
                RollNextDelay();
            }

            public bool EventRunning => _running;

            /// <summary>Advance idle time; returns the event to start, else null.</summary>
            public string Tick(float dt)
            {
                if (_running) return null;
                _idleTime += dt;
                if (_idleTime < _nextDelay) return null;

                _running = true;
                return WeightedPick();
            }

            /// <summary>Caller reports the started event has finished.</summary>
            public void NotifyEventEnded()
            {
                _running = false;
                _idleTime = 0f;
                RollNextDelay();
            }

            void RollNextDelay() =>
                _nextDelay = _minInterval + (float)_rng.NextDouble() * _jitter;

            string WeightedPick()
            {
                int roll = _rng.Next(_totalWeight);
                foreach (var (name, weight) in _table)
                {
                    if (roll < weight) return name;
                    roll -= weight;
                }
                return _table[_table.Length - 1].name;
            }
        }

        void Awake()
        {
            _rng = new System.Random(seed ^ 0x5f37);
            _core = new SchedulerCore(seed, minInterval, intervalJitter,
                new[]
                {
                    (SupplyDropName, 40),
                    (MeteorShowerName, 30),
                    (PatrolWaveName, 30)
                }, initialDelay);

            _events[SupplyDropName] = Require<SupplyDropEvent>();
            _events[MeteorShowerName] = Require<MeteorShowerEvent>();
            _events[PatrolWaveName] = Require<PatrolWaveEvent>();
        }

        T Require<T>() where T : Component, IWorldEvent
        {
            var c = GetComponent<T>();
            if (c == null) c = gameObject.AddComponent<T>();
            return c;
        }

        void Update() => Tick(Time.deltaTime);

        /// <summary>Runtime tick (also drivable by tests with a scene).</summary>
        public void Tick(float dt)
        {
            // Ambient events are offline-only until they replicate. In a networked
            // session the server would run them headless — a meteor Impact calls
            // Explosion.Apply centred on LocalPlayerContext.Avatar, which is null
            // there, so the strike lands at world origin as unattributed damage
            // (rehearsal 2026-08-17, R2 umbrella). Clients would each run their
            // own desynced copy whose damage the authority gate refuses anyway.
            // Idling BOTH sides keeps offline sandbox flavour untouched and makes
            // "replicated world events" a deliberate future feature, not a drift.
            if (MatchAuthority.IsNetworked) return;

            if (_active != null)
            {
                if (_active.Running) return;
                // Event finished since last frame.
                if (_active.PlayerParticipated)
                    ProgressionHooks.Award(25, _active.DisplayName + " participation");
                _active = null;
                _core.NotifyEventEnded();
                return;
            }

            string pick = _core.Tick(dt);
            if (pick == null) return;
            if (!_events.TryGetValue(pick, out var ev) || ev == null)
            {
                _core.NotifyEventEnded();
                return;
            }

            _active = ev;
            _active.Begin(_rng);
            GameEvents.Notify("EVENT — " + _active.DisplayName);
            UIRouter.Instance?.Hud?.ShowAlert(_active.DisplayName.ToUpperInvariant(), 3f);
        }
    }
}
