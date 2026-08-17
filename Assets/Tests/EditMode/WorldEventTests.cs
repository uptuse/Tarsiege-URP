using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege;

namespace Tarsiege.Tests
{
    public class WorldEventTests
    {
        static readonly (string name, int weight)[] Table =
        {
            (WorldEventScheduler.SupplyDropName, 40),
            (WorldEventScheduler.MeteorShowerName, 30),
            (WorldEventScheduler.PatrolWaveName, 30)
        };

        /// <summary>Runs the core for simulated minutes, ending events after eventLength.</summary>
        static List<(float at, string name)> Run(int seed, float minutes,
            float eventLength = 20f, float dt = 0.1f)
        {
            var core = new WorldEventScheduler.SchedulerCore(seed, 90f, 45f, Table);
            var picks = new List<(float, string)>();
            float clock = 0f;
            float eventEndsAt = -1f;

            int steps = (int)(minutes * 60f / dt);
            for (int i = 0; i < steps; i++)
            {
                clock += dt;
                if (eventEndsAt >= 0f && clock >= eventEndsAt)
                {
                    core.NotifyEventEnded();
                    eventEndsAt = -1f;
                }
                string pick = core.Tick(dt);
                if (pick != null)
                {
                    picks.Add((clock, pick));
                    eventEndsAt = clock + eventLength;
                }
            }
            return picks;
        }

        [Test]
        public void SameSeed_ProducesIdenticalSequence()
        {
            var a = Run(42, 30f);
            var b = Run(42, 30f);

            Assert.Greater(a.Count, 3, "30 simulated minutes should schedule several events");
            Assert.AreEqual(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.AreEqual(a[i].name, b[i].name, "event #" + i);
                Assert.AreEqual(a[i].at, b[i].at, 1e-3f, "start time #" + i);
            }
        }

        [Test]
        public void DifferentSeed_ProducesDifferentSequence()
        {
            var a = Run(42, 30f);
            var b = Run(43, 30f);

            bool differs = a.Count != b.Count;
            for (int i = 0; !differs && i < a.Count; i++)
                differs = a[i].name != b[i].name ||
                          UnityEngine.Mathf.Abs(a[i].at - b[i].at) > 1e-3f;
            Assert.IsTrue(differs, "seeds 42 and 43 should not produce identical schedules");
        }

        [Test]
        public void GapsBetweenEvents_AreAtLeastMinInterval()
        {
            const float eventLength = 20f;
            var picks = Run(7, 60f, eventLength);
            Assert.Greater(picks.Count, 5);

            for (int i = 1; i < picks.Count; i++)
            {
                // Idle gap = time between the previous event ending and the next start.
                float idleGap = picks[i].at - (picks[i - 1].at + eventLength);
                Assert.GreaterOrEqual(idleGap, 90f - 0.2f,
                    $"gap before event #{i} ({picks[i].name})");
                Assert.LessOrEqual(idleGap, 135f + 0.2f, "gap must respect jitter ceiling");
            }
        }

        [Test]
        public void NoEventStarts_WhileOneIsRunning()
        {
            var core = new WorldEventScheduler.SchedulerCore(1, 90f, 45f, Table);

            // Reach the first start.
            string started = null;
            float guard = 0f;
            while (started == null && guard < 300f)
            {
                started = core.Tick(0.1f);
                guard += 0.1f;
            }
            Assert.IsNotNull(started);

            // Never ends → never schedules again, even after a long time.
            for (int i = 0; i < 10000; i++)
                Assert.IsNull(core.Tick(0.1f));
            Assert.IsTrue(core.EventRunning);
        }

        [Test]
        public void AllEventTypes_AppearOverALongRun()
        {
            var seen = new HashSet<string>();
            foreach (var (_, name) in Run(11, 120f))
                seen.Add(name);
            Assert.Contains(WorldEventScheduler.SupplyDropName, new List<string>(seen));
            Assert.Contains(WorldEventScheduler.MeteorShowerName, new List<string>(seen));
            Assert.Contains(WorldEventScheduler.PatrolWaveName, new List<string>(seen));
        }

        sealed class FakeNetworkedAuthority : IMatchAuthority
        {
            public bool IsAuthority => true;
            public bool IsNetworked => true;
        }

        /// <summary>
        /// Ambient events are offline-only until they replicate: on a dedicated server
        /// MeteorShowerEvent.Impact would land Explosion.Apply at world origin
        /// (LocalPlayerContext.Avatar is null there) as unattributed damage, and every
        /// client would run its own desynced copy (rehearsal 2026-08-17, R2 umbrella).
        /// EditMode never runs Awake on AddComponent, so it is invoked by reflection.
        /// </summary>
        [Test]
        public void NetworkedSession_IdlesTheSchedulerEntirely()
        {
            var go = new UnityEngine.GameObject("scheduler-under-test");
            try
            {
                var scheduler = go.AddComponent<WorldEventScheduler>();
                scheduler.initialDelay = 0f;
                scheduler.minInterval = 0.1f;
                scheduler.intervalJitter = 0f;
                typeof(WorldEventScheduler)
                    .GetMethod("Awake", System.Reflection.BindingFlags.Instance
                                        | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(scheduler, null);

                MatchAuthority.Set(new FakeNetworkedAuthority());
                for (int i = 0; i < 100; i++) scheduler.Tick(10f);

                var active = typeof(WorldEventScheduler)
                    .GetField("_active", System.Reflection.BindingFlags.Instance
                                         | System.Reflection.BindingFlags.NonPublic)
                    .GetValue(scheduler);
                Assert.IsNull(active, "an ambient event began inside a networked session");
                foreach (var ev in go.GetComponents<IWorldEvent>())
                    Assert.IsFalse(ev.Running, ev.DisplayName + " is running in a networked session");
            }
            finally
            {
                MatchAuthority.Reset();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// The guard must be the FIRST statement of Tick, before core time advances:
        /// a guard placed after _core.Tick would silently burn the schedule down and
        /// fire a backlog of events the moment a session ends.
        /// </summary>
        [Test]
        public void NetworkedGuard_SitsAheadOfAnySchedulingWork()
        {
            string path = UnityEngine.Application.dataPath
                + "/Scripts/Runtime/Sandbox/Features/Events/WorldEventScheduler.cs";
            string source = System.IO.File.ReadAllText(path);
            int guard = source.IndexOf("if (MatchAuthority.IsNetworked) return;",
                System.StringComparison.Ordinal);
            int coreTick = source.IndexOf("_core.Tick(dt)", System.StringComparison.Ordinal);
            Assert.Greater(guard, 0, "the networked guard is gone from WorldEventScheduler.Tick");
            Assert.Less(guard, coreTick, "the guard must run before SchedulerCore advances");
        }
    }
}
