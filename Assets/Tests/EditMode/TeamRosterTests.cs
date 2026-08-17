using System;
using NUnit.Framework;
using Tarsiege;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Guards BOT_PLAN.md T1.4 — "authority-owned roster and team assignment, applied before
    /// activation. Requires a single declared source of truth for team."
    ///
    /// <para>Every case here runs headlessly with no scene, no avatar and no session, because
    /// the roster is deliberately a decision rather than a scene scan. That is the property
    /// that makes an unattended match replayable: the same admission order produces the same
    /// roster on any machine.</para>
    /// </summary>
    public class TeamRosterTests
    {
        [SetUp]
        public void SetUp() => TeamRoster.Reset();

        [TearDown]
        public void TearDown() => TeamRoster.Reset();

        // ------------------------------------------------------------------ the balance rule

        /// <summary>
        /// The rule as a pure function, asserted without a roster at all. Stated as a table
        /// rather than as behaviour so a future change to it has to be deliberate.
        /// </summary>
        [Test]
        public void BalanceRuleFillsTheSmallerSideAndBreaksTiesToAlpha()
        {
            Assert.That(TeamRoster.BalancedTeamFor(0, 0), Is.EqualTo(Team.Alpha));
            Assert.That(TeamRoster.BalancedTeamFor(1, 0), Is.EqualTo(Team.Beta));
            Assert.That(TeamRoster.BalancedTeamFor(1, 1), Is.EqualTo(Team.Alpha));
            Assert.That(TeamRoster.BalancedTeamFor(8, 8), Is.EqualTo(Team.Alpha));
            Assert.That(TeamRoster.BalancedTeamFor(8, 7), Is.EqualTo(Team.Beta));
            Assert.That(TeamRoster.BalancedTeamFor(3, 9), Is.EqualTo(Team.Alpha));
        }

        [Test]
        public void SequentialJoinsAlternateAndStayEven()
        {
            for (ulong id = 0; id < 16; id++)
                TeamRoster.Admit(id, ParticipantKind.Human);

            Assert.That(TeamRoster.CountOf(Team.Alpha), Is.EqualTo(8));
            Assert.That(TeamRoster.CountOf(Team.Beta), Is.EqualTo(8));
            Assert.That(TeamRoster.Count, Is.EqualTo(16));
        }

        /// <summary>
        /// The defect the <c>OwnerClientId &amp; 1</c> stopgap could not fix, and the reason
        /// this type exists at all. Parity is a property of the id; balance is a property of
        /// the roster. Drop two Alphas and the next two joins must be Alpha, whatever their
        /// ids happen to be.
        /// </summary>
        [Test]
        public void ADisconnectRebalancesTheNextJoin()
        {
            for (ulong id = 0; id < 6; id++) TeamRoster.Admit(id, ParticipantKind.Human);
            Assert.That(TeamRoster.CountOf(Team.Alpha), Is.EqualTo(3));
            Assert.That(TeamRoster.CountOf(Team.Beta), Is.EqualTo(3));

            // Ids 0, 2 and 4 took Alpha under the alternating fill.
            Assert.That(TeamRoster.Release(0UL), Is.True);
            Assert.That(TeamRoster.Release(2UL), Is.True);

            // Alpha 1, Beta 3 — the two joins that follow both go to the short side, which
            // parity could never do: under `id & 1`, 100 and 101 would have split.
            Assert.That(TeamRoster.Admit(100UL, ParticipantKind.Human), Is.EqualTo(Team.Alpha));
            Assert.That(TeamRoster.Admit(101UL, ParticipantKind.Human), Is.EqualTo(Team.Alpha));

            // Level at 3–3, so the tie-break takes over and the next pair alternates again.
            Assert.That(TeamRoster.Admit(102UL, ParticipantKind.Human), Is.EqualTo(Team.Alpha));
            Assert.That(TeamRoster.Admit(103UL, ParticipantKind.Human), Is.EqualTo(Team.Beta));
            Assert.That(TeamRoster.CountOf(Team.Alpha), Is.EqualTo(4));
            Assert.That(TeamRoster.CountOf(Team.Beta), Is.EqualTo(4));
        }

        // ------------------------------------------------------------------ identity

        /// <summary>
        /// A network spawn can run more than once for one client, and a respawn must not move
        /// a player to the other side of the map mid-match.
        /// </summary>
        [Test]
        public void AdmittingTheSameParticipantTwiceIsIdempotent()
        {
            Team first = TeamRoster.Admit(7UL, ParticipantKind.Human);
            Team second = TeamRoster.Admit(7UL, ParticipantKind.Human);

            Assert.That(second, Is.EqualTo(first));
            Assert.That(TeamRoster.Count, Is.EqualTo(1));
        }

        [Test]
        public void ReAdmittingWithADifferentTeamDoesNotMoveTheParticipant()
        {
            TeamRoster.AdmitAs(7UL, ParticipantKind.Human, Team.Beta);

            Assert.That(TeamRoster.AdmitAs(7UL, ParticipantKind.Human, Team.Alpha),
                Is.EqualTo(Team.Beta));
            Assert.That(TeamRoster.TeamOf(7UL), Is.EqualTo(Team.Beta));
        }

        [Test]
        public void BotAndClientIdSpacesCannotCollide()
        {
            // NGO client ids are small and monotonic; bot ids live above the top bit.
            TeamRoster.Admit(0UL, ParticipantKind.Human);
            TeamRoster.AdmitAs(TeamRoster.BotParticipantId + 0UL, ParticipantKind.Bot, Team.Beta);

            Assert.That(TeamRoster.Count, Is.EqualTo(2),
                "A bot with ordinal 0 must not overwrite client 0's seat.");
            Assert.That(TeamRoster.TeamOf(0UL), Is.EqualTo(Team.Alpha));
            Assert.That(TeamRoster.TeamOf(TeamRoster.BotParticipantId), Is.EqualTo(Team.Beta));
        }

        [Test]
        public void AnUnknownParticipantHoldsNoSeat()
        {
            TeamRoster.Admit(1UL, ParticipantKind.Human);

            Assert.That(TeamRoster.TeamOf(999UL), Is.EqualTo(Team.Neutral));
            Assert.That(TeamRoster.TryGet(999UL, out RosterSeat _), Is.False);
            Assert.That(TeamRoster.Release(999UL), Is.False);
        }

        /// <summary>
        /// Ordinals are identity, not an index. Reusing one would make two different
        /// participants in one match indistinguishable in a trace.
        /// </summary>
        [Test]
        public void JoinOrdinalsAreNeverReused()
        {
            TeamRoster.Admit(1UL, ParticipantKind.Human);
            TeamRoster.Admit(2UL, ParticipantKind.Human);
            TeamRoster.Release(1UL);
            TeamRoster.Admit(3UL, ParticipantKind.Human);

            Assert.That(TeamRoster.TryGet(2UL, out RosterSeat second), Is.True);
            Assert.That(TeamRoster.TryGet(3UL, out RosterSeat third), Is.True);
            Assert.That(second.JoinOrdinal, Is.EqualTo(1));
            Assert.That(third.JoinOrdinal, Is.EqualTo(2));
        }

        [Test]
        public void NeutralIsRefusedBecauseItIsTheEmptySeatAnswer()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => TeamRoster.AdmitAs(1UL, ParticipantKind.Human, Team.Neutral));
            Assert.That(TeamRoster.Count, Is.Zero);
        }

        // ------------------------------------------------------------------ zero-human policy

        /// <summary>
        /// The T1.6/T1.7 discriminator: a full roster of bots is a real match, and is still
        /// not a human's session. <c>MatchDirector</c> hangs the progression refusal off the
        /// local binding and this off the roster; both must be able to say "no human".
        /// </summary>
        [Test]
        public void ARosterOfBotsReportsNoHuman()
        {
            for (uint i = 0; i < 16; i++)
                TeamRoster.Admit(TeamRoster.BotParticipantId + i, ParticipantKind.Bot);

            Assert.That(TeamRoster.Count, Is.EqualTo(16));
            Assert.That(TeamRoster.CountOf(Team.Alpha), Is.EqualTo(8));
            Assert.That(TeamRoster.CountOf(Team.Beta), Is.EqualTo(8));
            Assert.That(TeamRoster.HasHuman, Is.False);
            Assert.That(TeamRoster.CountOf(ParticipantKind.Bot), Is.EqualTo(16));
        }

        [Test]
        public void OneHumanAmongBotsIsStillAHuman()
        {
            TeamRoster.Admit(TeamRoster.BotParticipantId, ParticipantKind.Bot);
            TeamRoster.Admit(TeamRoster.LocalHumanParticipantId, ParticipantKind.Human);
            TeamRoster.Admit(TeamRoster.BotParticipantId + 1UL, ParticipantKind.Bot);

            Assert.That(TeamRoster.HasHuman, Is.True);
            Assert.That(TeamRoster.CountOf(ParticipantKind.Human), Is.EqualTo(1));

            TeamRoster.Release(TeamRoster.LocalHumanParticipantId);
            Assert.That(TeamRoster.HasHuman, Is.False,
                "The last human leaving must be observable — that is the unattended case.");
        }

        // ------------------------------------------------------------------ determinism

        /// <summary>
        /// The property an unattended replay rests on: the roster is a function of the
        /// admission sequence and nothing else — no clock, no scene, no randomness.
        /// </summary>
        [Test]
        public void TheSameAdmissionSequenceProducesTheSameRoster()
        {
            Team[] Run()
            {
                TeamRoster.Reset();
                var teams = new Team[10];
                for (ulong id = 0; id < 6; id++)
                    teams[id] = TeamRoster.Admit(id, ParticipantKind.Human);
                TeamRoster.Release(1UL);
                TeamRoster.Release(4UL);
                for (ulong id = 6; id < 10; id++)
                    teams[id] = TeamRoster.Admit(id, ParticipantKind.Human);
                return teams;
            }

            Assert.That(Run(), Is.EqualTo(Run()));
        }

        [Test]
        public void ResetEmptiesTheRosterAndRestartsOrdinals()
        {
            TeamRoster.Admit(1UL, ParticipantKind.Human);
            TeamRoster.Admit(2UL, ParticipantKind.Human);

            TeamRoster.Reset();

            Assert.That(TeamRoster.Count, Is.Zero);
            Assert.That(TeamRoster.HasHuman, Is.False);
            Assert.That(TeamRoster.NextBalancedTeam(), Is.EqualTo(Team.Alpha));

            TeamRoster.Admit(9UL, ParticipantKind.Human);
            Assert.That(TeamRoster.TryGet(9UL, out RosterSeat seat), Is.True);
            Assert.That(seat.JoinOrdinal, Is.Zero);
        }

        [Test]
        public void NextBalancedTeamPredictsTheNextAdmissionWithoutTakingASeat()
        {
            TeamRoster.Admit(1UL, ParticipantKind.Human);

            Team predicted = TeamRoster.NextBalancedTeam();
            Assert.That(TeamRoster.Count, Is.EqualTo(1), "A prediction must not admit anyone.");
            Assert.That(TeamRoster.Admit(2UL, ParticipantKind.Human), Is.EqualTo(predicted));
        }
    }
}
