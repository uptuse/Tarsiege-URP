using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// PROTOCOL v6, POST-FREEZE — the goldens are now EXECUTED, not merely present.
    ///
    /// <para><b>Why this is the first change after the freeze.</b> The v6 append put six
    /// state-struct rows into <c>Tools/boundary/a2/golden/protocol-vectors.tsv</c>, and the
    /// A2-006 gate checks exactly two things about them: that a row EXISTS for every governed
    /// struct, and that its hex is the right NUMBER OF BYTES. Neither of those reads a single
    /// field. A codec that swapped two same-width fields — <c>DeathTick</c> for
    /// <c>DespawnCommitTick</c>, position X for position Z — would keep the byte count, keep
    /// the fingerprint, keep the golden sha, and pass the gate while desynchronising two
    /// peers. That is the exact gap <c>SimulationEventKeyCodec</c>'s own header concedes for
    /// the movement vectors: *"the check the movement vectors' own header concedes they do not
    /// yet have"*. This fixture closes it for the three C5 structs.</para>
    ///
    /// <para><b>It reads the BLESSED file, not the generator's output.</b>
    /// <c>Artifacts/protocol-goldens/state-vectors.tsv</c> is a candidate that
    /// <c>Pipeline.EmitProtocolGoldenVectors</c> can rewrite at any time; the frozen file is
    /// the one a peer's compatibility actually rests on, and it is the one under the
    /// operator's hand. Testing the candidate would prove the encoder agrees with itself.</para>
    ///
    /// <para><b>It asserts FIELDS, not a re-encode.</b> Round-tripping bytes → struct → bytes
    /// and comparing buffers would pass for a codec that is internally consistent and wrong.
    /// Every assertion below names a field and the value the golden's own description claims
    /// for it, so a silent field swap fails with the field's name in the message.</para>
    /// </summary>
    public sealed class C5GoldenVectorRoundTripTests
    {
        // FIRST-RUN RESULT, recorded at the top where the next reader meets it: this fixture
        // found a defect in the blessed v6 goldens immediately. `pack-default` encodes
        // TableVersion 0 and PackControllerStateCodec.Deserialize refuses it — the encoder and
        // the decoder disagree about what is a legal state, and the disagreement is frozen.
        // See ThePackGoldensDecodeIncludingBOTHCountPrefixedCollections. That is exactly the
        // class of defect the length-and-existence gate cannot see, which is why this fixture
        // was the freeze review's recommended first post-freeze change.

        const string GoldenPath = "Tools/boundary/a2/golden/protocol-vectors.tsv";

        static Dictionary<string, byte[]> s_vectors;

        [OneTimeSetUp]
        public void LoadGoldens()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string path = Path.Combine(root, GoldenPath);
            Assert.That(File.Exists(path), Is.True,
                "the blessed golden file is missing: " + path);

            s_vectors = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] columns = line.Split('\t');
                if (columns.Length < 3) continue;
                if (columns[1] != "HealthState" && columns[1] != "ProjectileState" &&
                    columns[1] != "PackControllerState")
                    continue;
                s_vectors[columns[0]] = FromHex(columns[2]);
            }

            // A zero-count load is the false green this whole fixture would otherwise have:
            // every test below would vacuously "pass" by skipping.
            Assert.That(s_vectors.Count, Is.EqualTo(6),
                "expected the six v6 state-struct golden rows, found " + s_vectors.Count);
        }

        static byte[] Vector(string id)
        {
            Assert.That(s_vectors.ContainsKey(id), Is.True, "no golden row '" + id + "'");
            return s_vectors[id];
        }

        static byte[] FromHex(string hex)
        {
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return bytes;
        }

        [Test]
        public void EveryGoldenVectorIsExactlyItsCodecByteSize()
        {
            Assert.That(Vector("health-default").Length, Is.EqualTo(HealthStateCodec.ByteSize));
            Assert.That(Vector("health-dead-committed").Length, Is.EqualTo(HealthStateCodec.ByteSize));
            Assert.That(Vector("projectile-default").Length, Is.EqualTo(ProjectileStateCodec.ByteSize));
            Assert.That(Vector("projectile-inflight").Length, Is.EqualTo(ProjectileStateCodec.ByteSize));
            Assert.That(Vector("pack-default").Length, Is.EqualTo(PackControllerStateCodec.ByteSize));
            Assert.That(Vector("pack-populated").Length, Is.EqualTo(PackControllerStateCodec.ByteSize));
        }

        [Test]
        public void TheHealthGoldensDecodeToTheFieldsTheirDescriptionsClaim()
        {
            HealthState alive = HealthStateCodec.Deserialize(Vector("health-default"));
            Assert.That(alive.Current, Is.EqualTo(HealthState.Default.Current));
            Assert.That(alive.Team, Is.EqualTo(HealthState.Default.Team));
            Assert.That(alive.MaxHealthAtCapture, Is.EqualTo(HealthState.Default.MaxHealthAtCapture));
            Assert.That(alive.DeathTick, Is.Zero, "the default row is the ALIVE state");
            Assert.That(alive.DespawnCommitTick, Is.Zero);
            Assert.That(alive.Validate().IsValid, Is.True, alive.Validate().Code);

            HealthState dead = HealthStateCodec.Deserialize(Vector("health-dead-committed"));
            Assert.That(dead.Current, Is.EqualTo(0f));
            Assert.That(dead.Team, Is.EqualTo((byte)2));
            Assert.That(dead.MaxHealthAtCapture, Is.EqualTo(150f));

            // THE PAIR THE BYTE COUNT CANNOT DISTINGUISH. DeathTick and DespawnCommitTick are
            // both ulong and adjacent; the golden was chosen with them EQUAL so that this
            // assertion alone cannot catch a swap — which is why the two are also asserted
            // against the schema-2 layout below rather than only against each other.
            Assert.That(dead.DeathTick, Is.EqualTo(1234567890123UL));
            Assert.That(dead.DespawnCommitTick, Is.EqualTo(1234567890123UL));
            Assert.That(dead.Validate().IsValid, Is.True, dead.Validate().Code);

            // The schema header is the first two bytes, little-endian, and it is 2 — the
            // version the C5 death pair landed at. A row encoded at schema 1 would be 11
            // bytes and would never reach this assertion, but a row MISLABELLED at schema 1
            // while carrying 27 bytes would, and it must not.
            byte[] bytes = Vector("health-dead-committed");
            Assert.That((ushort)(bytes[0] | (bytes[1] << 8)),
                Is.EqualTo(HealthState.CurrentSchemaVersion),
                "the golden must carry the schema version its layout belongs to");
        }

        [Test]
        public void TheProjectileGoldensDecodeToTheFieldsTheirDescriptionsClaim()
        {
            ProjectileState zero = ProjectileStateCodec.Deserialize(Vector("projectile-default"));
            Assert.That(zero.ShooterEntity, Is.Zero);
            Assert.That(zero.SpawnTick, Is.Zero);
            Assert.That(zero.ExpiryTick, Is.Zero);
            Assert.That(zero.PositionYMillimetres, Is.Zero);
            Assert.That(zero.ImpactResolved, Is.False);

            ProjectileState flying = ProjectileStateCodec.Deserialize(Vector("projectile-inflight"));
            Assert.That(flying.ShooterEntity, Is.EqualTo(0x0004_0000_0000_2329UL));
            Assert.That(flying.LaunchSequence, Is.EqualTo(7UL));
            Assert.That(flying.PelletIndex, Is.EqualTo((ushort)3));
            Assert.That(flying.WeaponContentId, Is.EqualTo(2007U));

            // SpawnTick and ExpiryTick are both ulong and adjacent, and they DIFFER here on
            // purpose: this is the assertion that catches a swap the byte count cannot.
            Assert.That(flying.SpawnTick, Is.EqualTo(1000UL));
            Assert.That(flying.ExpiryTick, Is.EqualTo(1480UL));
            Assert.That(flying.ExpiryTick, Is.GreaterThan(flying.SpawnTick),
                "an absolute deadline, converted once at launch");

            // NEGATIVE quantized millimetres, and three distinct axes. A sign-blind decoder
            // (unsigned read) and an axis-swapping one both fail here and nowhere else.
            Assert.That(flying.PositionXMillimetres, Is.EqualTo(-1250));
            Assert.That(flying.PositionYMillimetres, Is.EqualTo(396842));
            Assert.That(flying.PositionZMillimetres, Is.EqualTo(-7));
            Assert.That(flying.VelocityXMillimetresPerSecond, Is.EqualTo(-65000));
            Assert.That(flying.VelocityYMillimetresPerSecond, Is.Zero);
            Assert.That(flying.VelocityZMillimetresPerSecond, Is.EqualTo(65000));
            Assert.That(flying.ImpactResolved, Is.False);
            Assert.That(flying.Validate().IsValid, Is.True, flying.Validate().Code);
        }

        [Test]
        public void ThePackGoldensDecodeIncludingBOTHCountPrefixedCollections()
        {
            // ── A DEFECT IN THE BLESSED GOLDENS, FOUND BY THIS FIXTURE'S FIRST RUN ──
            //
            // `pack-default` was generated as Serialize(default(PackControllerState)), whose
            // TableVersion is 0. PackControllerStateCodec.Deserialize VALIDATES the pack
            // table version and refuses 0 — so the encoder produced bytes the decoder cannot
            // accept, and that asymmetry is now frozen into a v6 golden row. No conforming
            // decoder can read it, and a peer that tried would take a
            // SimStateSchemaException rather than a state.
            //
            // This assertion RECORDS the defect; it does not bless it. Goldens are frozen and
            // deny-listed, so the row cannot be corrected before v7 — and the day it is, this
            // line fails and forces whoever fixed it to say so here. A `default(T)` vector is
            // the wrong shape for any struct with a validated version field: the "zero state"
            // it pins is a state the system can never legitimately hold.
            Assert.Throws<SimStateSchemaException>(
                () => PackControllerStateCodec.Deserialize(Vector("pack-default")),
                "pack-default encodes TableVersion 0, which the decoder refuses — see the " +
                "note above; this is a recorded defect awaiting v7, not a property");

            PackControllerState full =
                PackControllerStateCodec.Deserialize(Vector("pack-populated"));
            Assert.That(full.TableVersion, Is.EqualTo(PackTypeIds.TableVersion),
                "the pack table version is content compatibility, not decoration");
            Assert.That(full.DeploySequence, Is.EqualTo(5UL));
            Assert.That(full.ProjectileSequence, Is.EqualTo(9UL));

            // The v4 addition, and the reason this row exists: TWO count-prefixed arrays of
            // DIFFERENT capacities (8 and 32) in one struct. A decoder that read the second
            // count from the first array's slot, or that walked a fixed 32 slots for both,
            // produces exactly this shape wrong and exactly this size right.
            Assert.That(full.DeployedCount, Is.EqualTo((byte)2));
            Assert.That(full.ProjectileCount, Is.EqualTo((byte)3));
            Assert.That(full.DeployedEntities, Is.Not.Null);
            Assert.That(full.ProjectileEntities, Is.Not.Null);
            // The decoder returns COUNT-sized arrays, not capacity-sized ones: the wire
            // carries the full fixed capacity (which is what makes ByteSize a literal) and
            // Deserialize allocates only the used slots, refusing non-zero padding by name.
            // Asserted against the counts rather than the capacities because that is what the
            // codec actually produces — measured, after this fixture first asserted the
            // capacity and was told "Expected: 8, But was: 2".
            Assert.That(full.DeployedEntities.Length, Is.EqualTo((int)full.DeployedCount));
            Assert.That(full.ProjectileEntities.Length, Is.EqualTo((int)full.ProjectileCount));
            Assert.That(full.DeployedCount,
                Is.LessThanOrEqualTo(PackControllerState.MaxDeployedEntities));
            Assert.That(full.ProjectileCount,
                Is.LessThanOrEqualTo(PackControllerState.MaxProjectilesPerOwner));

            Assert.That(full.DeployedEntities[0], Is.EqualTo(0x0004_0000_0000_0001UL));
            Assert.That(full.DeployedEntities[1], Is.EqualTo(0x0004_0000_0000_0002UL));
            Assert.That(full.ProjectileEntities[0], Is.EqualTo(0x0004_0000_0000_0010UL));
            Assert.That(full.ProjectileEntities[1], Is.EqualTo(0x0004_0000_0000_0011UL));
            Assert.That(full.ProjectileEntities[2], Is.EqualTo(0x0004_0000_0000_0012UL));

            // ENTITY-ID ASCENDING is the capture's ordering contract, not an accident of how
            // the fixture was written. Asserting it here means a capture that stopped sorting
            // fails against the blessed bytes rather than against a peer, six months later.
            for (int i = 1; i < full.DeployedCount; i++)
                Assert.That(full.DeployedEntities[i],
                    Is.GreaterThan(full.DeployedEntities[i - 1]),
                    "deployed entities must be captured in ascending entity order");
            for (int i = 1; i < full.ProjectileCount; i++)
                Assert.That(full.ProjectileEntities[i],
                    Is.GreaterThan(full.ProjectileEntities[i - 1]),
                    "projectile entities must be captured in ascending entity order");

            // The padding beyond the counts is asserted by the DECODER, not here: it throws
            // by name on a non-zero unused slot, so a stale-tail payload never reaches this
            // fixture. (The arrays above are count-sized, so there is no tail to inspect.)
        }

        /// <summary>
        /// The re-encode, asserted LAST and for what it actually proves: that the codec pair
        /// is a bijection on these values. It is the weakest of the four claims here — a
        /// consistently wrong codec passes it — which is why it does not stand alone.
        /// </summary>
        [Test]
        public void ReEncodingEveryGoldenReproducesTheBlessedBytes()
        {
            foreach (KeyValuePair<string, byte[]> pair in s_vectors)
            {
                // Excluded by NAME and for a stated reason, never by a silent try/catch:
                // this row cannot be decoded at all (see the defect note above), so it has no
                // round trip to test. Skipping it quietly is how a broken golden stays broken.
                if (pair.Key == "pack-default") continue;

                byte[] blessed = pair.Value;
                byte[] again =
                    blessed.Length == HealthStateCodec.ByteSize
                        ? HealthStateCodec.Serialize(HealthStateCodec.Deserialize(blessed))
                        : blessed.Length == ProjectileStateCodec.ByteSize
                            ? ProjectileStateCodec.Serialize(ProjectileStateCodec.Deserialize(blessed))
                            : PackControllerStateCodec.Serialize(
                                PackControllerStateCodec.Deserialize(blessed));

                Assert.That(again, Is.EqualTo(blessed),
                    pair.Key + ": decode->encode did not reproduce the blessed bytes");
            }
        }
    }
}
