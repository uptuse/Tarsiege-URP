using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// THE Q2 MANDATE. <see cref="SimPlayerCommand"/> is deliberately NOT in config.tsv's
    /// state_struct table — the layout clause requires a codec, and giving the in-process input
    /// shape a codec would create a second serialization of the same data with its own golden
    /// vector and its own drift. The coverage that governance would have bought is bought here
    /// instead, and it is bought in BOTH directions:
    ///
    /// <list type="bullet">
    /// <item><b>Every wire field of <see cref="PlayerCommand"/> is CONSUMED</b> by the ingress
    /// conversion.</item>
    /// <item><b>Every field of <see cref="SimPlayerCommand"/> is SOURCED</b> by it.</item>
    /// </list>
    ///
    /// <para>Adding a field to either struct and failing to wire it FAILS here — which is the
    /// exact property "adding a field to it moves no atom" would otherwise have cost.</para>
    ///
    /// <para>TWO MAPPINGS ARE DELIBERATELY NOT 1:1 AND ARE NAMED, so an exemption is a line a
    /// reviewer reads rather than a silent gap:</para>
    /// <list type="bullet">
    /// <item><c>PlayerCommand.Buttons</c> FANS OUT to seven bools (SpaceHeld / SkiHeld /
    /// FireHeld and, since v13, PackHeld / GrenadeHeld / MineHeld / InteractHeld) — one wire
    /// field, seven sim fields.</item>
    /// <item><c>SimPlayerCommand.Entity</c> is supplied by the ingress facade, not by the wire,
    /// because the sender's identity is the server's to decide (§C15.7). A client that could
    /// name its own entity could name someone else's.</item>
    /// </list>
    /// </summary>
    public sealed class PlayerCommandTotalityTests
    {
        static readonly EntityId Owner = new EntityId(0x0004_0000_0000_0007UL);

        /// <summary>A command with every field at a distinct, non-default, recoverable value.</summary>
        static PlayerCommand DistinctWireCommand() =>
            new PlayerCommand(
                tick: 987_654u,
                sequence: 4321,
                moveX: 100,
                moveY: -50,
                yaw: 30000,
                pitch: -4096,
                buttons: CommandButton.Jet | CommandButton.Fire | CommandButton.Pack |
                         CommandButton.Mine,
                weaponSlot: 3);

        static SimPlayerCommand Convert(in PlayerCommand command, uint simTick)
        {
            MethodInfo mapper = typeof(PlayerCommandIngress).GetMethod(
                "ToSimCommand", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(mapper, Is.Not.Null,
                "PlayerCommandIngress.ToSimCommand is the single conversion site this test governs");
            return (SimPlayerCommand)mapper.Invoke(
                null, new object[] { Owner, command, simTick });
        }

        [Test]
        public void EveryWireFieldOfPlayerCommandIsConsumedByTheConversion()
        {
            PlayerCommand baseline = DistinctWireCommand();
            SimPlayerCommand converted = Convert(baseline, 555u);

            var consumed = new Dictionary<string, Action>(StringComparer.Ordinal)
            {
                // Tick is NOT consumed from the wire value: it is REBASED into simulation-tick
                // space by the caller and handed in. The mapping is still total — the sim field
                // is sourced — and the rebase is the D-1 tick bridge.
                { "Tick", () => Assert.That(converted.Tick, Is.EqualTo(555u)) },
                { "Sequence", () => Assert.That(converted.Sequence, Is.EqualTo(baseline.Sequence)) },
                { "MoveX", () => Assert.That(converted.MoveX, Is.EqualTo(baseline.MoveXUnit)) },
                { "MoveY", () => Assert.That(converted.MoveY, Is.EqualTo(baseline.MoveYUnit)) },
                { "Yaw", () => Assert.That(converted.YawDegrees, Is.EqualTo(baseline.YawDegrees)) },
                { "Pitch", () => Assert.That(converted.PitchDegrees, Is.EqualTo(baseline.PitchDegrees)) },
                { "Buttons", () =>
                    {
                        // THE FAN-OUT, asserted rather than assumed.
                        Assert.That(converted.SpaceHeld, Is.True);
                        Assert.That(converted.SkiHeld, Is.False);
                        Assert.That(converted.FireHeld, Is.True);
                        // v13: the fan-out is now SEVEN bools, and the vector deliberately
                        // sets two of the four new bits and clears two, so a mapping that
                        // wired Pack to Grenade cannot pass.
                        Assert.That(converted.PackHeld, Is.True);
                        Assert.That(converted.GrenadeHeld, Is.False);
                        Assert.That(converted.MineHeld, Is.True);
                        Assert.That(converted.InteractHeld, Is.False);
                        Assert.That(converted.Buttons, Is.EqualTo(baseline.Buttons),
                            "re-assembling the levels must be the inverse of the fan-out");
                    }
                },
                { "WeaponSlot", () => Assert.That(converted.WeaponSlot, Is.EqualTo(baseline.WeaponSlot)) }
            };

            foreach (FieldInfo field in typeof(PlayerCommand).GetFields(
                         BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.That(consumed.ContainsKey(field.Name), Is.True,
                    "PlayerCommand." + field.Name + " is a WIRE FIELD with no consumer in " +
                    "PlayerCommandIngress.ToSimCommand — add the mapping, or add a named " +
                    "exemption here. A wire field nothing reads is a field the peer paid for " +
                    "and the server ignored.");
                consumed[field.Name]();
            }

            Assert.That(consumed.Count,
                Is.EqualTo(typeof(PlayerCommand).GetFields(
                    BindingFlags.Public | BindingFlags.Instance).Length),
                "this test declares a consumer for a field PlayerCommand does not have — a " +
                "stale expectation is as bad as a missing one");
        }

        [Test]
        public void EveryFieldOfSimPlayerCommandIsSourcedByTheConversion()
        {
            PlayerCommand wire = DistinctWireCommand();
            SimPlayerCommand converted = Convert(wire, 555u);

            // Every sim field, and where its value comes from. `Entity` is the ONE field the
            // wire does not supply and the reason is stated, not implied.
            var sourced = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "Entity", Owner },              // §C15.7: supplied by the server, never by the peer
                { "Tick", 555u },                 // rebased wire tick
                { "Sequence", wire.Sequence },
                { "MoveX", wire.MoveXUnit },
                { "MoveY", wire.MoveYUnit },
                { "YawDegrees", wire.YawDegrees },
                { "PitchDegrees", wire.PitchDegrees },
                { "SpaceHeld", true },
                { "SkiHeld", false },
                { "FireHeld", true },
                { "PackHeld", true },
                { "GrenadeHeld", false },
                { "MineHeld", true },
                { "InteractHeld", false },
                { "WeaponSlot", wire.WeaponSlot }
            };

            FieldInfo[] simFields = typeof(SimPlayerCommand).GetFields(
                BindingFlags.Public | BindingFlags.Instance);

            foreach (FieldInfo field in simFields)
            {
                Assert.That(sourced.ContainsKey(field.Name), Is.True,
                    "SimPlayerCommand." + field.Name + " has no declared source in " +
                    "PlayerCommandIngress.ToSimCommand — a sim field nothing sources is a " +
                    "field that silently carries default() into the simulation.");
                Assert.That(field.GetValue(converted), Is.EqualTo(sourced[field.Name]),
                    "SimPlayerCommand." + field.Name + " did not carry its declared source value");
            }

            Assert.That(sourced.Count, Is.EqualTo(simFields.Length),
                "this test declares a source for a field SimPlayerCommand does not have");
        }

        /// <summary>
        /// Every field on both structs carries a §C6 classification. SimPlayerCommand's fields
        /// are readonly and therefore EXEMPT from A2-002 by the rule's own text, so this is the
        /// only place the classification is required rather than merely present.
        /// </summary>
        [Test]
        public void BothCommandStructsAreFullyClassified()
        {
            foreach (Type type in new[] { typeof(PlayerCommand), typeof(SimPlayerCommand),
                                          typeof(PlayerCommandPacket) })
                foreach (FieldInfo field in type.GetFields(
                             BindingFlags.Public | BindingFlags.Instance))
                    Assert.That(field.GetCustomAttribute<SimFieldAttribute>(), Is.Not.Null,
                        type.Name + "." + field.Name + " is unclassified (§C6)");
        }
    }
}
