using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// The flag lock has to be VISIBLE, not merely enforced (playtest F0029). The gate
    /// itself was already correct and already covered — destroying the enemy generators
    /// really does unlock their flag — but the 2026-08-02 session found a player
    /// standing on a shielded flag with no shield rendered, no LOCKED readout and no
    /// response to touching it. Every assertion here is about the telling, not the rule.
    ///
    /// Deliberately hermetic: a MatchDirector plus the handful of objects under test,
    /// no scene load. MatchCore's power state is driven through NotifyPower, which is
    /// the same door MatchDirector uses when it reads the world back.
    /// </summary>
    public class FlagLockPresentationPlayModeTests
    {
        GameObject _director;
        GameObject _flag;
        GameObject _marker;
        GameObject _shield;
        GameObject _player;
        string _tmp;
        IMatchAuthority _previousAuthority;
        RespawnManager _parkedRespawn;
        readonly System.Collections.Generic.List<CarryableFlag> _parkedFlags =
            new System.Collections.Generic.List<CarryableFlag>();

        [SetUp]
        public void SetUp()
        {
            // MatchDirector.Awake seeds its rules from SettingsStore. Isolate the store
            // so the suite never reads or writes the real profile on this machine.
            _tmp = Path.Combine(Path.GetTempPath(),
                "tarsiege-flag-lock-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tmp);
            SettingsStore.OverridePath = Path.Combine(_tmp, "settings.json");
            SettingsStore.ResetCache();

            // The whole PlayMode suite shares one play session, and the networking
            // fixtures install a non-authoritative MatchAuthority. Every flag decision
            // — including the refusal this fixture asserts on — is gated on
            // IsAuthority, so inheriting a client authority makes CarryableFlag.Update
            // return before it ever scans and the denial never fires.
            //
            // Swap it back in TearDown. MatchAuthority.Reset() fires Changed, and a
            // RespawnManager left alive by an earlier scene-loading fixture treats
            // that as "you may spawn locally again" — it then spawns avatars whose
            // GroundProbes have no ISimWorldQuery binding, and the resulting ambient
            // exception fails every later test in the run. Borrow authority, do not
            // annex it.
            // Park the RespawnManager an earlier scene-loading fixture left behind
            // BEFORE touching authority. It subscribes to MatchAuthority.Changed in
            // OnEnable, and reads the swap below as "you may spawn locally again" —
            // the avatar it then places has a GroundProbe with no ISimWorldQuery
            // binding, which throws every frame for the rest of the run and fails
            // every fixture after this one. Disabling unsubscribes it; TearDown puts
            // it back exactly as found.
            _parkedRespawn = Object.FindFirstObjectByType<RespawnManager>();
            if (_parkedRespawn != null && _parkedRespawn.enabled)
                _parkedRespawn.enabled = false;
            else
                _parkedRespawn = null;

            // Same story for flags. A scene-loading fixture leaves the sandbox's own
            // Alpha and Beta flags registered, and CarryableFlag.For(team) answers
            // with the FIRST registration — so FlagLockStatus would bind to the
            // base's flag while this fixture pokes at its own, and the refusal would
            // be raised on an object nothing is listening to. Disabling unregisters
            // them (RegistryOf unregisters in OnDisable); TearDown restores them.
            foreach (var live in Object.FindObjectsByType<CarryableFlag>(
                         FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!live.enabled) continue;
                live.enabled = false;
                _parkedFlags.Add(live);
            }

            _previousAuthority = MatchAuthority.Current;
            MatchAuthority.Reset();

            _director = new GameObject("MatchDirector");
            _director.AddComponent<MatchDirector>();
        }

        [TearDown]
        public void TearDown()
        {
            LocalPlayerContext.Clear(
                _player != null ? _player.GetComponent<PlayerAvatar>() : null);
            foreach (var go in new[] { _player, _shield, _marker, _flag, _director })
                if (go != null) Object.DestroyImmediate(go);
            _player = _shield = _marker = _flag = _director = null;

            // Any avatar a woken RespawnManager managed to place is carrying an
            // unbound GroundProbe. Left alive it throws into whichever fixture runs
            // next, so it dies here — same contract as DemoLoopTests.
            var strays = new System.Collections.Generic.List<PlayerAvatar>(
                RegistryOf<PlayerAvatar>.Items);
            foreach (var stray in strays)
                if (stray != null) Object.DestroyImmediate(stray.gameObject);

            MatchAuthority.Set(_previousAuthority);
            _previousAuthority = null;

            if (_parkedRespawn != null) _parkedRespawn.enabled = true;
            _parkedRespawn = null;

            foreach (var parked in _parkedFlags)
                if (parked != null) parked.enabled = true;
            _parkedFlags.Clear();

            SettingsStore.OverridePath = null;
            SettingsStore.ResetCache();
            try { Directory.Delete(_tmp, true); } catch { /* best effort */ }
        }

        MatchCore ActiveCore(Team poweredTeam, bool powered)
        {
            MatchCore core = MatchDirector.Instance.Core;
            core.Begin();
            core.NotifyPower(poweredTeam, powered);
            return core;
        }

        /// <summary>Flag stand marker: the Waypoint whose label carries the lock state.</summary>
        FlagLockStatus MakeMarker(Team team)
        {
            _marker = new GameObject("Flag Marker");
            _marker.AddComponent<Waypoint>().label = TeamUtil.DisplayName(team) + " Key";
            var status = _marker.AddComponent<FlagLockStatus>();
            status.team = team;
            return status;
        }

        CarryableFlag MakeFlag(Team team, Vector3 at)
        {
            _flag = new GameObject(team + " Flag");
            _flag.transform.position = at;
            var flag = _flag.AddComponent<CarryableFlag>();
            flag.team = team;
            return flag;
        }

        // ------------------------------------------------------------------ the shield

        /// <summary>
        /// The shield collapses with the owner's power and comes back with it — and it
        /// drives EVERY renderer under it. The dome, the ground ring and the beam are
        /// three separate meshes precisely because a lone dome was invisible from
        /// inside; if only one of them toggled, the shield would lie about the rule.
        /// </summary>
        [UnityTest]
        public IEnumerator ShieldRaisesAndCollapsesWithPowerAcrossEveryPart()
        {
            _shield = new GameObject("Flag Shield");
            var parts = new Renderer[3];
            for (int i = 0; i < parts.Length; i++)
            {
                var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
                part.name = "Shield Part " + i;
                part.transform.SetParent(_shield.transform, false);
                parts[i] = part.GetComponent<Renderer>();
            }
            var visual = _shield.AddComponent<FlagShieldVisual>();
            visual.team = Team.Beta;

            GameEvents.RaisePowerChanged(Team.Beta, true);
            yield return null;

            Assert.IsTrue(visual.IsRaised, "shield should stand while Beta holds power");
            foreach (var r in parts)
                Assert.IsTrue(r.enabled, r.name + " should render while Beta holds power");

            // Last generator dies.
            GameEvents.RaisePowerChanged(Team.Beta, false);
            yield return null;

            Assert.IsFalse(visual.IsRaised, "shield should fall when Beta loses power");
            foreach (var r in parts)
                Assert.IsFalse(r.enabled, r.name + " should stop rendering with the shield");
        }

        /// <summary>
        /// A part whose material asks for a heavier alpha keeps it. The ring and beam
        /// are thin slivers on screen and are authored far more opaque than the broad
        /// dome; a single shared tint would flatten them back into invisibility, which
        /// is the exact failure being fixed.
        /// </summary>
        [UnityTest]
        public IEnumerator ShieldPreservesPerPartAlphaFromTheMaterial()
        {
            _shield = new GameObject("Flag Shield");
            var faint = MakePart("Dome", 0.20f);
            var solid = MakePart("Ring", 0.70f);
            var visual = _shield.AddComponent<FlagShieldVisual>();
            visual.team = Team.Alpha;

            GameEvents.RaisePowerChanged(Team.Alpha, true);
            yield return null;
            yield return null; // Update() writes the property block

            var mpb = new MaterialPropertyBlock();
            faint.GetPropertyBlock(mpb);
            float faintAlpha = mpb.GetColor("_BaseColor").a;
            solid.GetPropertyBlock(mpb);
            float solidAlpha = mpb.GetColor("_BaseColor").a;

            Assert.Greater(solidAlpha, faintAlpha,
                "the part authored opaque must stay more opaque than the dome");
            Assert.Greater(faintAlpha, 0f, "the dome must still be tinted, not erased");
        }

        Renderer MakePart(string name, float alpha)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            part.transform.SetParent(_shield.transform, false);
            var r = part.GetComponent<Renderer>();
            // Instance material: the test must not edit a shared project asset.
            var mat = new Material(r.sharedMaterial);
            mat.SetColor("_BaseColor", new Color(1f, 1f, 1f, alpha));
            r.sharedMaterial = mat;
            return r;
        }

        // -------------------------------------------------------------- the HUD marker

        /// <summary>
        /// The waypoint label states the lock and drops it the moment power does. This
        /// is the readout a raider approaching the stand sees.
        /// </summary>
        [UnityTest]
        public IEnumerator WaypointLabelCarriesLockedUntilPowerDrops()
        {
            MatchCore core = ActiveCore(Team.Beta, true);
            FlagLockStatus status = MakeMarker(Team.Beta);
            var waypoint = _marker.GetComponent<Waypoint>();

            yield return null;

            Assert.IsTrue(status.IsLocked, "Beta flag is shielded while Beta has power");
            StringAssert.Contains("SEALED", waypoint.label,
                "a sealed Key must say so on its marker");

            core.NotifyPower(Team.Beta, false);
            yield return null;

            Assert.IsFalse(status.IsLocked, "the lock must lift with the generators");
            StringAssert.DoesNotContain("SEALED", waypoint.label,
                "an available Key must stop advertising the seal");
            Assert.AreEqual("Forge Key", waypoint.label,
                "the label must return to its original text, not keep a suffix");
        }

        // ------------------------------------------------------- touching a locked flag

        /// <summary>
        /// The headline symptom: standing ON a locked flag produced nothing at all.
        /// Walking into it must now explain the lock — once per touch-window, and only
        /// while the lock is the actual reason the pickup failed.
        /// </summary>
        [UnityTest]
        public IEnumerator TouchingALockedFlagTellsTheLocalPlayerWhy()
        {
            MatchCore core = ActiveCore(Team.Beta, true);
            CarryableFlag flag = MakeFlag(Team.Beta, Vector3.zero);
            FlagLockStatus status = MakeMarker(Team.Beta);

            // A local player standing in the flag's pickup radius.
            _player = new GameObject("Local Player");
            _player.transform.position = Vector3.zero;
            var target = _player.AddComponent<TargetableEntity>();
            target.team = Team.Alpha;
            target.kind = TargetKind.Infantry;
            var avatar = _player.AddComponent<PlayerAvatar>();
            yield return null; // PlayerAvatar.Awake binds its targetable
            LocalPlayerContext.Set(avatar);

            yield return null;
            yield return null;

            Assert.AreEqual(FlagCarryState.AtStand, flag.State,
                "a shielded flag must not be liftable");
            Assert.GreaterOrEqual(status.DeniedFeedbackCount, 1,
                "touching a locked flag must explain the lock");

            // The explanation is rate-limited: standing there is one message, not a
            // per-frame siren.
            int afterFirst = status.DeniedFeedbackCount;
            yield return null;
            yield return null;
            Assert.AreEqual(afterFirst, status.DeniedFeedbackCount,
                "the denial must not re-fire every frame while the player stands there");

            // Generators die: the same touch now takes the flag, and says nothing.
            core.NotifyPower(Team.Beta, false);
            yield return null;
            yield return null;

            Assert.AreEqual(FlagCarryState.Carried, flag.State,
                "dropping the shield must let the same standing player lift the flag");
            Assert.AreEqual(afterFirst, status.DeniedFeedbackCount,
                "a successful pickup must not report a denial");
        }

        /// <summary>
        /// A bot bouncing off the enemy shield must not narrate itself to the human.
        /// </summary>
        [UnityTest]
        public IEnumerator ARefusalForSomeoneElseIsSilent()
        {
            ActiveCore(Team.Beta, true);
            MakeFlag(Team.Beta, Vector3.zero);
            FlagLockStatus status = MakeMarker(Team.Beta);

            _player = new GameObject("Some Bot");
            _player.transform.position = Vector3.zero;
            var target = _player.AddComponent<TargetableEntity>();
            target.team = Team.Alpha;
            target.kind = TargetKind.Infantry;
            // No LocalPlayerContext.Set — this actor is not the local player.

            yield return null;
            yield return null;

            Assert.AreEqual(0, status.DeniedFeedbackCount,
                "only the local player gets told why a pickup failed");
        }
    }
}
