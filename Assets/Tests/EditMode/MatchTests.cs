using NUnit.Framework;
using Tarsiege;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Guards the raid rules. MatchCore is deliberately free of scene and networking
    /// dependencies, so every rule the mode advertises is provable here without
    /// entering play mode — which is the point of the split, and the gate the rest of
    /// the feature is built on.
    /// </summary>
    public class MatchTests
    {
        static MatchRules Timed(float seconds, int caps = 0) =>
            new MatchRules { capTarget = caps, timeLimitSeconds = seconds };

        /// <summary>Runs the shared clock forward in fixed steps.</summary>
        static void Advance(MatchCore core, float seconds, float dt = 0.5f)
        {
            for (float t = 0f; t < seconds; t += dt) core.Tick(dt);
        }

        /// <summary>Breach, lift and capture the enemy flag once.</summary>
        static void Capture(MatchCore core, Team scorer)
        {
            Team enemy = MatchCore.Opponent(scorer);
            core.NotifyPower(enemy, false);
            core.NotifyFlagState(enemy, FlagCarryState.Carried);
            core.NotifyCaptured(scorer);
        }

        // ------------------------------------------------------------------ lifecycle

        [Test]
        public void ClockDoesNotRunUntilBegin()
        {
            var core = new MatchCore();
            Advance(core, 10f);

            Assert.That(core.State, Is.EqualTo(MatchState.Briefing));
            Assert.That(core.Elapsed, Is.Zero, "Briefing must not burn match time.");
        }

        [Test]
        public void BeginStartsTheClock()
        {
            var core = new MatchCore();
            core.Begin();
            Advance(core, 10f);

            Assert.That(core.State, Is.EqualTo(MatchState.Active));
            Assert.That(core.Elapsed, Is.EqualTo(10f).Within(0.51f));
        }

        [Test]
        public void EndlessRulesNeverEndOnTheirOwn()
        {
            var core = new MatchCore(new MatchRules { capTarget = 0, timeLimitSeconds = 0f });
            core.Begin();
            Advance(core, 3600f, 5f);

            Assert.That(core.IsOver, Is.False,
                        "Both limits unlimited is a legal Endless match.");
            Assert.That(core.Remaining, Is.EqualTo(float.PositiveInfinity),
                        "Untimed matches have no remaining time to display.");
        }

        [Test]
        public void RestartClearsEverything()
        {
            var core = new MatchCore(Timed(600f, 3));
            core.Begin();
            Advance(core, 60f);
            core.NotifyDeath(Team.Alpha);
            core.NotifyGeneratorDestroyed(Team.Alpha);
            Capture(core, Team.Alpha);

            core.Restart();

            Assert.That(core.State, Is.EqualTo(MatchState.Briefing));
            Assert.That(core.Elapsed, Is.Zero);
            Assert.That(core.Outcome, Is.EqualTo(MatchOutcome.None));
            Assert.That(core.Stats(Team.Alpha).captures, Is.Zero);
            Assert.That(core.Stats(Team.Alpha).deaths, Is.Zero);
            Assert.That(core.IsPowered(Team.Beta), Is.True,
                        "A restarted match starts with both bases intact.");
        }

        // ------------------------------------------------------------------ the power gate

        [Test]
        public void FlagIsLockedWhileItsOwnersHavePower()
        {
            var core = new MatchCore();
            core.Begin();

            Assert.That(core.CanTakeFlagOf(Team.Beta), Is.False,
                        "Power, not geometry, is the gate — players can fly over walls.");

            core.NotifyPower(Team.Beta, false);
            Assert.That(core.CanTakeFlagOf(Team.Beta), Is.True);
        }

        [Test]
        public void ADroppedFlagStaysLiftableWhenPowerComesBack()
        {
            var core = new MatchCore();
            core.Begin();
            core.NotifyPower(Team.Beta, false);
            core.NotifyFlagState(Team.Beta, FlagCarryState.Dropped);
            core.NotifyPower(Team.Beta, true); // repaired while the flag lies in the field

            Assert.That(core.CanTakeFlagOf(Team.Beta), Is.True,
                        "A flag already out of the base cannot be put back under guard.");
        }

        [Test]
        public void ACarriedFlagCannotBeTakenAgain()
        {
            var core = new MatchCore();
            core.Begin();
            core.NotifyPower(Team.Beta, false);
            core.NotifyFlagState(Team.Beta, FlagCarryState.Carried);

            Assert.That(core.CanTakeFlagOf(Team.Beta), Is.False);
        }

        [Test]
        public void RepairingThePowerRelocksTheFlag()
        {
            var core = new MatchCore();
            core.Begin();
            core.NotifyPower(Team.Beta, false);
            core.NotifyPower(Team.Beta, true); // an actor repaired a generator

            Assert.That(core.CanTakeFlagOf(Team.Beta), Is.False);
            Assert.That(core.StageFor(Team.Alpha), Is.EqualTo(RaidStage.BreachPower),
                        "A repaired base walks the objective back on its own.");
        }

        // ------------------------------------------------------------------ objective derivation

        [Test]
        public void StageFollowsWorldState()
        {
            var core = new MatchCore();
            core.Begin();

            Assert.That(core.StageFor(Team.Alpha), Is.EqualTo(RaidStage.BreachPower));

            core.NotifyPower(Team.Beta, false);
            Assert.That(core.StageFor(Team.Alpha), Is.EqualTo(RaidStage.TakeFlag));

            core.NotifyFlagState(Team.Beta, FlagCarryState.Carried);
            Assert.That(core.StageFor(Team.Alpha), Is.EqualTo(RaidStage.ReturnFlag));

            core.NotifyFlagState(Team.Beta, FlagCarryState.Dropped);
            Assert.That(core.StageFor(Team.Alpha), Is.EqualTo(RaidStage.TakeFlag),
                        "A dropped flag sends the team after it, not back to the generators.");
        }

        [Test]
        public void CarriedFlagOutranksRestoredPower()
        {
            var core = new MatchCore();
            core.Begin();
            core.NotifyPower(Team.Beta, false);
            core.NotifyFlagState(Team.Beta, FlagCarryState.Carried);
            core.NotifyPower(Team.Beta, true);

            Assert.That(core.StageFor(Team.Alpha), Is.EqualTo(RaidStage.ReturnFlag),
                        "Once the flag is off the stand the force field is irrelevant.");
        }

        [Test]
        public void NoObjectiveExistsBeforeTheMatchStarts()
        {
            var core = new MatchCore();

            Assert.That(core.StageFor(Team.Alpha), Is.EqualTo(RaidStage.Done),
                        "Briefing must not advertise an objective.");
            Assert.That(MatchCore.ObjectiveText(core.StageFor(Team.Alpha), Team.Beta),
                        Is.Empty);
            Assert.That(MatchCore.StageLabel(core.StageFor(Team.Alpha)), Is.Empty);
            Assert.That(MatchCore.StageBeatText(core.StageFor(Team.Alpha), Team.Beta),
                        Is.Empty);
        }

        /// <summary>
        /// The stage beat must not be a re-run of the objective sentence. Alerting the
        /// identical words on top of the objective strip is what made stage changes
        /// invisible in the 2026-08-02 playtest, so this is the regression guard on the
        /// wording actually being different.
        /// </summary>
        [Test]
        public void EveryLiveStageHasADistinctBeatLabelAndObjective()
        {
            var stages = new[]
            {
                RaidStage.BreachPower, RaidStage.TakeFlag, RaidStage.ReturnFlag
            };

            foreach (RaidStage stage in stages)
            {
                string objective = MatchCore.ObjectiveText(stage, Team.Beta);
                string beat = MatchCore.StageBeatText(stage, Team.Beta);
                string label = MatchCore.StageLabel(stage);

                Assert.That(objective, Is.Not.Empty, stage + " needs an objective line.");
                Assert.That(beat, Is.Not.Empty, stage + " needs a transition beat.");
                Assert.That(label, Is.Not.Empty, stage + " needs a short stage label.");
                Assert.That(beat, Is.Not.EqualTo(objective),
                            stage + " beat must not restate the objective verbatim.");
            }

            Assert.That(MatchCore.StageLabel(RaidStage.BreachPower),
                        Is.Not.EqualTo(MatchCore.StageLabel(RaidStage.TakeFlag)),
                        "the stage chip must actually change between stages.");
        }

        [Test]
        public void StageIsDoneOnceTheMatchEnds()
        {
            var core = new MatchCore(Timed(10f));
            core.Begin();
            Advance(core, 11f);

            Assert.That(core.StageFor(Team.Alpha), Is.EqualTo(RaidStage.Done));
        }

        // ------------------------------------------------------------------ capturing

        [Test]
        public void CaptureRequiresTheFlagToBeCarried()
        {
            var core = new MatchCore();
            core.Begin();
            core.NotifyPower(Team.Beta, false);
            core.NotifyCaptured(Team.Alpha); // flag still on its stand

            Assert.That(core.Stats(Team.Alpha).captures, Is.Zero,
                        "A stand trigger may fire freely; the core enforces the rule.");
        }

        [Test]
        public void CapturedFlagGoesHomeAndTheBaseStaysBroken()
        {
            var core = new MatchCore();
            core.Begin();
            Capture(core, Team.Alpha);

            Assert.That(core.Stats(Team.Alpha).captures, Is.EqualTo(1));
            Assert.That(core.FlagOf(Team.Beta), Is.EqualTo(FlagCarryState.AtStand));
            Assert.That(core.IsPowered(Team.Beta), Is.False,
                        "Nothing auto-repairs. Only an actor with a repair tool restores power.");
        }

        [Test]
        public void ReachingTheCapTargetWinsTheMatch()
        {
            var core = new MatchCore(new MatchRules { capTarget = 3, timeLimitSeconds = 0f });
            core.Begin();

            Capture(core, Team.Alpha);
            Capture(core, Team.Alpha);
            Assert.That(core.IsOver, Is.False, "Two of three should not end it.");

            Capture(core, Team.Alpha);
            Assert.That(core.State, Is.EqualTo(MatchState.Ended));
            Assert.That(core.Outcome, Is.EqualTo(MatchOutcome.AlphaWin));
        }

        [Test]
        public void CapturesAfterTheMatchEndsAreIgnored()
        {
            var core = new MatchCore(new MatchRules { capTarget = 1, timeLimitSeconds = 0f });
            core.Begin();
            Capture(core, Team.Alpha);
            Capture(core, Team.Alpha);

            Assert.That(core.Stats(Team.Alpha).captures, Is.EqualTo(1));
        }

        // ------------------------------------------------------------------ ending on the clock

        [Test]
        public void ClockExpiryAwardsTheMostCaptures()
        {
            var core = new MatchCore(Timed(60f, 5));
            core.Begin();
            Capture(core, Team.Alpha);
            Advance(core, 61f);

            Assert.That(core.State, Is.EqualTo(MatchState.Ended));
            Assert.That(core.Outcome, Is.EqualTo(MatchOutcome.AlphaWin),
                        "Cap target unmet, but Alpha still led on captures.");
        }

        [Test]
        public void ScoreAttackWithNoCapturesIsADraw()
        {
            var core = new MatchCore(Timed(60f));
            core.Begin();
            Advance(core, 61f);

            Assert.That(core.Outcome, Is.EqualTo(MatchOutcome.Draw));
        }

        [Test]
        public void EqualCapturesAtTimeIsADraw()
        {
            var core = new MatchCore(Timed(60f, 5));
            core.Begin();
            Capture(core, Team.Alpha);
            Capture(core, Team.Beta);
            Advance(core, 61f);

            Assert.That(core.Outcome, Is.EqualTo(MatchOutcome.Draw));
        }

        [Test]
        public void EndNowResolvesAnEndlessMatch()
        {
            var core = new MatchCore(new MatchRules());
            core.Begin();
            Capture(core, Team.Beta);
            core.EndNow();

            Assert.That(core.State, Is.EqualTo(MatchState.Ended));
            Assert.That(core.Outcome, Is.EqualTo(MatchOutcome.BetaWin));
        }

        // ------------------------------------------------------------------ deaths

        [Test]
        public void DeathChargesTheTeamButNotTheSharedClock()
        {
            var core = new MatchCore(Timed(600f));
            core.Begin();
            Advance(core, 30f);
            float remainingBefore = core.Remaining;

            core.NotifyDeath(Team.Alpha);

            Assert.That(core.Remaining, Is.EqualTo(remainingBefore).Within(0.001f),
                        "One side's deaths must not shorten a clock two teams share.");
            Assert.That(core.EffectiveTime(Team.Alpha) - core.Elapsed,
                        Is.EqualTo(MatchCore.DeathTimePenalty).Within(0.001f));
            Assert.That(core.EffectiveTime(Team.Beta), Is.EqualTo(core.Elapsed).Within(0.001f),
                        "Beta did not die, so Beta's effective time is untouched.");
        }

        [Test]
        public void DeathsNeverEndTheMatch()
        {
            var core = new MatchCore(Timed(60f));
            core.Begin();
            for (int i = 0; i < 20; i++) core.NotifyDeath(Team.Alpha);

            Assert.That(core.IsOver, Is.False,
                        "Time pressure, not a life counter — dying must not force a restart screen.");
        }

        // ------------------------------------------------------------------ scoring and grade

        [Test]
        public void ScoreCountsObjectivesEvenInALoss()
        {
            var core = new MatchCore(new MatchRules { capTarget = 3, timeLimitSeconds = 0f });
            core.Begin();
            core.NotifyGeneratorDestroyed(Team.Alpha);
            core.NotifyGeneratorDestroyed(Team.Alpha);
            core.NotifyTurretDestroyed(Team.Alpha);

            // 2 generators (500) + 1 turret (100), no time term in an untimed match.
            Assert.That(core.Score(Team.Alpha), Is.EqualTo(600));
        }

        [Test]
        public void ScoreIsClampedAtZero()
        {
            var core = new MatchCore(new MatchRules { capTarget = 3, timeLimitSeconds = 0f });
            core.Begin();
            for (int i = 0; i < 10; i++) core.NotifyDeath(Team.Alpha);

            Assert.That(core.Score(Team.Alpha), Is.Zero, "Deaths reduce, never invert.");
        }

        [Test]
        public void GradeMeasuresPacePerCapture()
        {
            var fast = new MatchCore(new MatchRules { capTarget = 2, timeLimitSeconds = 0f });
            fast.Begin();
            Advance(fast, 400f, 10f); // 200 s per capture

            Assert.That(fast.TryGrade(Team.Alpha, out RaidGrade gold), Is.True);
            Assert.That(gold, Is.EqualTo(RaidGrade.Gold));

            var slow = new MatchCore(new MatchRules { capTarget = 2, timeLimitSeconds = 0f });
            slow.Begin();
            Advance(slow, 1100f, 10f); // 550 s per capture

            slow.TryGrade(Team.Alpha, out RaidGrade bronze);
            Assert.That(bronze, Is.EqualTo(RaidGrade.Bronze));
        }

        [Test]
        public void DeathPenaltiesCostTheGrade()
        {
            var core = new MatchCore(new MatchRules { capTarget = 1, timeLimitSeconds = 0f });
            core.Begin();
            Advance(core, 290f, 10f); // inside Gold on wall time alone

            core.TryGrade(Team.Alpha, out RaidGrade clean);
            Assert.That(clean, Is.EqualTo(RaidGrade.Gold));

            core.NotifyDeath(Team.Alpha); // +45 s effective, pushing past 300 s
            core.TryGrade(Team.Alpha, out RaidGrade afterDeath);
            Assert.That(afterDeath, Is.EqualTo(RaidGrade.Silver),
                        "Dying must still cost the player something real.");
        }

        [Test]
        public void UntargetedMatchesHaveNoPaceToGrade()
        {
            var core = new MatchCore(Timed(600f));
            core.Begin();

            Assert.That(core.TryGrade(Team.Alpha, out _), Is.False);
        }

        // ------------------------------------------------------------------ rules

        [Test]
        public void RulesSummarySpellsOutTheCombination()
        {
            Assert.That(new MatchRules { capTarget = 3 }.Summary(), Is.EqualTo("First to 3"));
            Assert.That(new MatchRules { timeLimitSeconds = 600f }.Summary(),
                        Is.EqualTo("10 minutes"));
            Assert.That(new MatchRules { capTarget = 3, timeLimitSeconds = 600f }.Summary(),
                        Is.EqualTo("First to 3 or 10 minutes"));
            Assert.That(new MatchRules().Summary(), Is.EqualTo("Endless"));
        }

        [Test]
        public void RulesAreClampedOnConstruction()
        {
            var core = new MatchCore(new MatchRules
            {
                capTarget = 99,
                timeLimitSeconds = 99999f
            });

            Assert.That(core.Rules.capTarget, Is.EqualTo(MatchRules.MaxCapTarget));
            Assert.That(core.Rules.timeLimitSeconds, Is.EqualTo(MatchRules.MaxTimeLimitSeconds));
        }

        [Test]
        public void DefaultRulesAreFirstToThreeUntimed()
        {
            MatchRules d = MatchRules.Default;

            Assert.That(d.capTarget, Is.EqualTo(3));
            Assert.That(d.HasTimeLimit, Is.False);
            Assert.That(d.IsEndless, Is.False);
        }

        // ------------------------------------------------------------------ raid timeout

        [Test]
        public void RaidTimeout_DefenderHoldsTheWhistle()
        {
            var core = new MatchCore(new MatchRules
                { capTarget = 3, timeLimitSeconds = 60f, timeoutFavorsDefender = true });
            core.Begin();
            Capture(core, Team.Alpha);   // partial progress does not save the raid

            Advance(core, 61f);

            Assert.That(core.State, Is.EqualTo(MatchState.Ended));
            Assert.That(core.Outcome, Is.EqualTo(MatchOutcome.BetaWin),
                "With the raid rule, surviving to the whistle IS the defence's win.");
        }

        [Test]
        public void RaidTimeout_CaptureOutStillBeatsTheClock()
        {
            var core = new MatchCore(new MatchRules
                { capTarget = 1, timeLimitSeconds = 60f, timeoutFavorsDefender = true });
            core.Begin();

            Capture(core, Team.Alpha);   // reaches the cap before expiry

            Assert.That(core.State, Is.EqualTo(MatchState.Ended));
            Assert.That(core.Outcome, Is.EqualTo(MatchOutcome.AlphaWin));
        }

        [Test]
        public void SymmetricTimeout_MostCapturesStillWins()
        {
            var core = new MatchCore(Timed(60f, caps: 3));
            core.Begin();
            Capture(core, Team.Alpha);

            Advance(core, 61f);

            Assert.That(core.Outcome, Is.EqualTo(MatchOutcome.AlphaWin),
                "Without the raid rule the old most-captures resolution must hold.");
        }

        // ------------------------------------------------------------------ authority seam

        [Test]
        public void AuthorityDefaultsToOfflineOwnership()
        {
            MatchAuthority.Reset();

            Assert.That(MatchAuthority.IsAuthority, Is.True);
            Assert.That(MatchAuthority.IsNetworked, Is.False,
                        "Offline must never look like a session — pausing depends on it.");
        }

        [Test]
        public void ClearingAuthorityRestoresTheOfflineDefault()
        {
            MatchAuthority.Set(null);

            Assert.That(MatchAuthority.Current, Is.Not.Null);
            Assert.That(MatchAuthority.IsAuthority, Is.True);
        }
    }
}
