using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Guards the kill-feed's repeat collapsing. Not a layout test (see UiPlumbingTests
    /// on why tree shape is deliberately untested) — this is the arbitration rule that
    /// decides whether an event gets its own line, and it is exactly the kind of
    /// regression that is invisible until a playtest drowns in spam: turrets farming
    /// the training dummies pinned the feed at permanent repeats and pushed every real
    /// event off-screen.
    ///
    /// Drives the real event seam (GameEvents.RaiseObjectDestroyed) rather than poking
    /// privates, so the wiring from combat to feed is covered too.
    /// </summary>
    public sealed class HudFeedTests
    {
        VisualElement _parent;
        HudScreen _hud;
        readonly List<GameObject> _spawned = new List<GameObject>();

        [SetUp]
        public void SetUp()
        {
            _parent = new VisualElement();
            _hud = new HudScreen(_parent);
        }

        [TearDown]
        public void TearDown()
        {
            _hud.Dispose();
            foreach (GameObject go in _spawned)
                if (go != null) Object.DestroyImmediate(go);
            _spawned.Clear();
        }

        VisualElement Feed => _parent.Q<VisualElement>(HudScreen.FeedElementName);

        List<string> FeedText()
        {
            var texts = new List<string>();
            foreach (VisualElement child in Feed.Children())
                if (child is Label l) texts.Add(l.text);
            return texts;
        }

        Health Victim(string displayName)
        {
            var go = new GameObject(displayName);
            _spawned.Add(go);
            var h = go.AddComponent<Health>();
            h.displayName = displayName;
            h.category = HealthCategory.BaseObject;
            return h;
        }

        void Kill(Health victim, GameObject killer)
        {
            GameEvents.RaiseObjectDestroyed(victim, new DamageInfo
            {
                amount = 100f,
                type = DamageType.Energy,
                source = killer,
            });
        }

        // Time.time does not advance inside one EditMode test, so every raise here lands
        // inside the repeat window. That is the case under test; the expiry branch is a
        // plain age comparison against FeedLifetime and is not exercised.

        [Test]
        public void RepeatedKill_CollapsesToOneLineWithCount()
        {
            Health dummy = Victim("Static Dummy 1");
            var turret = new GameObject("Alpha Plasma Turret");
            _spawned.Add(turret);
            turret.AddComponent<Health>().displayName = "Alpha Plasma Turret";

            for (int i = 0; i < 6; i++) Kill(dummy, turret);

            List<string> lines = FeedText();
            Assert.AreEqual(1, lines.Count,
                "six identical kills must occupy one feed line, not six — the turret/dummy "
                + "farm is a permanent repeat and it starved the feed of real events");
            StringAssert.EndsWith("×6", lines[0],
                "the collapsed line must still report how many times it happened");
        }

        [Test]
        public void AlternatingVictims_CollapseIntoTheirOwnLines()
        {
            // The farm alternated two dummies, so matching only the newest line would
            // never collapse anything. Both patterns must fold to one line each.
            Health d1 = Victim("Static Dummy 1");
            Health d2 = Victim("Static Dummy 2");
            var turret = new GameObject("Alpha Plasma Turret");
            _spawned.Add(turret);
            turret.AddComponent<Health>().displayName = "Alpha Plasma Turret";

            for (int i = 0; i < 4; i++) { Kill(d1, turret); Kill(d2, turret); }

            List<string> lines = FeedText();
            Assert.AreEqual(2, lines.Count,
                "an A/B/A/B repeat must collapse to two lines — last-line-only matching "
                + "would have produced eight");
            foreach (string line in lines)
                StringAssert.EndsWith("×4", line);
        }

        [Test]
        public void DistinctEvents_EachKeepTheirOwnLine()
        {
            var turret = new GameObject("Alpha Plasma Turret");
            _spawned.Add(turret);
            turret.AddComponent<Health>().displayName = "Alpha Plasma Turret";

            Kill(Victim("Nomad-1"), turret);
            Kill(Victim("Ember-7"), turret);
            Kill(Victim("Halide-5"), turret);

            Assert.AreEqual(3, FeedText().Count,
                "collapsing must key on the whole line — distinct victims are distinct "
                + "events and must not be folded together");
        }

        [Test]
        public void RepeatedNotification_DoesNotStackToasts()
        {
            // playtest: one supply pickup emitted 3-6 'Resupplied' notifications from
            // multi-collider trigger enters. OnNotification suppresses the stutter
            // outright (one event, not several), so the feed must not grow at all.
            for (int i = 0; i < 5; i++) GameEvents.Notify("Resupplied");

            List<string> lines = FeedText();
            Assert.AreEqual(1, lines.Count,
                "a stuttering notification is one event — it must not produce five lines");
            Assert.AreEqual("Resupplied", lines[0],
                "the stutter must be suppressed at the notification layer, not merely "
                + "collapsed — one pickup did not happen five times, so no '×5'");
        }
    }
}
