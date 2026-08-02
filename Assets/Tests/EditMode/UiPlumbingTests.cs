using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Guards the plumbing behind the front end — Esc precedence, the session seam, and
    /// the sortingOrder ladder.
    ///
    /// Deliberately NOT tested here: VisualElement tree shape, resolved pixel layout, or
    /// "clicking the button calls the method". Those change with every layout nudge, encode
    /// no design intent, and mostly test UI Toolkit rather than Tarsiege. What is tested is
    /// the arbitration logic that four screens used to duplicate by hand, because that is
    /// where a regression is both likely and invisible.
    /// </summary>
    public sealed class UiPlumbingTests
    {
        [SetUp]
        public void ResetLayers() => MenuLayer.Reset();

        [TearDown]
        public void ClearLayers()
        {
            MenuLayer.Reset();
            SessionControl.Reset();
        }

        // ------------------------------------------------------------ sorting orders

        [Test]
        public void UiDocumentSortingOrders_AcrossEveryScreen_AreDistinct()
        {
            // Two UIDocuments sharing a sortingOrder draw in nondeterministic order. With
            // seven documents in the scene that is a live hazard, and it shows up as an
            // intermittently invisible menu rather than as an error.
            float[] orders =
            {
                MenuScreen.SortingOrder,
                MultiplayerScreen.SortingOrder,
                CreditsScreen.SortingOrder,
            };

            CollectionAssert.AllItemsAreUnique(orders,
                "each front-end screen must own a distinct UIDocument.sortingOrder — "
                + "duplicates draw in nondeterministic order");

            foreach (float order in orders)
                Assert.Greater(order, 60f,
                    "front-end screens must sort above every in-game overlay (TuningScreen "
                    + "is the highest at 60) — the menu covers the world, it does not float in it");
        }

        // --------------------------------------------------------------- Esc ladder

        [Test]
        public void EscPrecedence_WithNothingOpen_LeavesTopAtNone()
        {
            Assert.AreEqual(MenuLayerId.None, MenuLayer.Top,
                "with no surface registered the world owns the input");
            Assert.IsFalse(MenuLayer.AnyOpen, "AnyOpen must agree with Top");
        }

        [Test]
        public void EscPrecedence_WhenMenuScreenOpen_SuppressesPauseAndSettings()
        {
            MenuLayer.Set(MenuLayerId.Menu, true);

            Assert.IsTrue(MenuLayer.Above(MenuLayerId.Pause),
                "PauseScreen must not open on Esc while the main menu is up — it is the "
                + "only screen that OPENS on Esc, so it has to lose to everything");
            Assert.IsTrue(MenuLayer.Above(MenuLayerId.Settings),
                "SettingsScreen must not claim Esc underneath the main menu");
            Assert.IsFalse(MenuLayer.Above(MenuLayerId.Menu),
                "the menu itself is not blocked by its own registration");
        }

        [Test]
        public void EscPrecedence_WhenMenuSuspendsForSettings_SettingsOwnsTheKey()
        {
            // The real MenuScreen.Suspend() path: the menu releases its layer precisely so
            // a screen that draws BELOW it can take the key.
            MenuLayer.Set(MenuLayerId.Menu, true);
            MenuLayer.Set(MenuLayerId.Settings, true);
            MenuLayer.Set(MenuLayerId.Menu, false);   // Suspend()

            Assert.AreEqual(MenuLayerId.Settings, MenuLayer.Top,
                "with the menu suspended, Settings must be the top surface or Esc cannot close it");
            Assert.IsFalse(MenuLayer.Above(MenuLayerId.Settings),
                "Settings must not consider itself blocked while it is the top surface");
        }

        [Test]
        public void EscPrecedence_TuningIsTheCeiling_AndPauseIsTheFloor()
        {
            MenuLayer.Set(MenuLayerId.Tuning, true);
            MenuLayer.Set(MenuLayerId.Menu, true);
            MenuLayer.Set(MenuLayerId.Pause, true);

            Assert.AreEqual(MenuLayerId.Tuning, MenuLayer.Top,
                "the dev overlay always wins the key, regardless of what else is up");
            Assert.IsFalse(MenuLayer.Above(MenuLayerId.Tuning),
                "nothing outranks Tuning, so it is never blocked");
            Assert.IsTrue(MenuLayer.Above(MenuLayerId.Pause),
                "Pause is the floor and loses to every other surface");
        }

        [Test]
        public void MenuLayer_ReleasingOneOfTwoSurfaces_KeepsTheOtherTop()
        {
            MenuLayer.Set(MenuLayerId.Menu, true);
            MenuLayer.Set(MenuLayerId.Credits, true);
            MenuLayer.Set(MenuLayerId.Credits, false);

            Assert.AreEqual(MenuLayerId.Menu, MenuLayer.Top,
                "closing the top surface must fall back to what is still open, not to None — "
                + "this is what stops ApplyCapture re-locking the cursor under the menu");
        }

        // ------------------------------------------------------------ session seam

        [Test]
        public void SessionControl_DefaultProcessState_IsOfflineAndRefusesToStart()
        {
            SessionControl.Reset();

            Assert.AreEqual(SessionStatus.Offline, SessionControl.Status,
                "with no networking implementation installed the seam reports Offline");
            Assert.IsFalse(SessionControl.IsSupported,
                "IsSupported must be false so MultiplayerScreen says 'unavailable' rather "
                + "than showing a fake Offline the user could act on");
            Assert.IsFalse(SessionControl.StartHost(7979),
                "the null implementation must refuse rather than silently no-op");
            Assert.IsFalse(SessionControl.StartClient("127.0.0.1", 7979),
                "the null implementation must refuse rather than silently no-op");
        }

        [Test]
        public void SessionControl_SetNull_RestoresTheNullDefaultRatherThanLeavingAHole()
        {
            SessionControl.Set(null);

            Assert.IsNotNull(SessionControl.Current,
                "Current must never be null — every call site is written without a null check, "
                + "matching the invariant MatchAuthority.Set chose");
            Assert.IsInstanceOf<NullSessionControl>(SessionControl.Current,
                "null restores the offline default");
        }

        [Test]
        public void SessionControl_Clear_FromAStaleOwner_DoesNotBlankTheLiveOne()
        {
            var live = new NullSessionControl();
            var stale = new NullSessionControl();
            SessionControl.Set(live);

            SessionControl.Clear(stale);

            Assert.AreSame(live, SessionControl.Current,
                "a teardown from a session object that is no longer installed must be ignored, "
                + "or destroy-order between two session objects blanks the live one");
        }

        [Test]
        public void SessionControl_Set_ImmediatelyResyncsSubscribers()
        {
            int calls = 0;
            SessionControl.Reset();
            SessionControl.StatusChanged += (s, r) => calls++;

            SessionControl.Set(new NullSessionControl());

            Assert.AreEqual(1, calls,
                "installing an implementation must re-broadcast its current status, or a "
                + "screen bound before the swap sits on stale state until the next transition");
        }

        // --------------------------------------------------------- match authority

        [Test]
        public void MatchAuthority_Reset_RaisesChangedSoRespawnManagerLearnsTheSessionEnded()
        {
            int calls = 0;
            System.Action<IMatchAuthority> handler = _ => calls++;
            MatchAuthority.Changed += handler;
            try
            {
                MatchAuthority.Reset();
                Assert.AreEqual(1, calls,
                    "a session shutdown must be observable — RespawnManager only learns it may "
                    + "spawn locally again by watching this event");
            }
            finally
            {
                MatchAuthority.Changed -= handler;
                MatchAuthority.Reset();
            }
        }

        [Test]
        public void MatchAuthority_SetSameInstanceTwice_DoesNotDoubleFire()
        {
            var authority = new LocalMatchAuthority();
            MatchAuthority.Set(authority);

            int calls = 0;
            System.Action<IMatchAuthority> handler = _ => calls++;
            MatchAuthority.Changed += handler;
            try
            {
                MatchAuthority.Set(authority);
                Assert.AreEqual(0, calls,
                    "re-installing the identical authority is a no-op; without the guard every "
                    + "redundant Set would retire and respawn the local avatar");
            }
            finally
            {
                MatchAuthority.Changed -= handler;
                MatchAuthority.Reset();
            }
        }
    }
}
