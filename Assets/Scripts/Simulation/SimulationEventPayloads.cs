using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Versioned, fixed-layout payload contracts for the five committed event types
    /// (§C5 layer 3). C4 declares these alongside the type set so the commit adapter's
    /// translators are concrete from day one; C5's migration changes who ENCODES, not
    /// what the bytes mean. Layouts are little-endian via <see cref="SimStateBytes"/>,
    /// carry the standard two-byte schema header, and quantize every world value —
    /// positions in millimetres, damage and score in integer centi-units — so a payload
    /// digest never differs across peers for the same event.
    ///
    /// <para>Decoding is Try-based with a §C13 reason code rather than throwing: the
    /// bytes ultimately arrive from a peer, and the commit adapter decides how loud a
    /// refused payload is. Encoding throws — an emitter that cannot state its own event
    /// is a programming error at the call site.</para>
    /// </summary>
    public static class SimulationEventPayloads
    {
        public const ushort SchemaVersion = 1;

        public const int DamageDealtLength = 27;
        public const int ObjectDestroyedLength = 33;
        public const int EntityDespawnedLength = 15;
        public const int ScoreAwardedLength = 16;
        public const int ObjectiveStateChangedLength = 13;

        // ------------------------------------------------------------- DamageDealt (1)

        public readonly struct DamageDealtPayload
        {
            public readonly EntityId Victim;
            public readonly int HitXMillimetres;
            public readonly int HitYMillimetres;
            public readonly int HitZMillimetres;
            public readonly uint AmountCenti;
            public readonly bool Lethal;

            public DamageDealtPayload(
                EntityId victim,
                int hitXMillimetres,
                int hitYMillimetres,
                int hitZMillimetres,
                uint amountCenti,
                bool lethal)
            {
                if (victim.Value == 0UL)
                    throw new ArgumentOutOfRangeException(nameof(victim));
                Victim = victim;
                HitXMillimetres = hitXMillimetres;
                HitYMillimetres = hitYMillimetres;
                HitZMillimetres = hitZMillimetres;
                AmountCenti = amountCenti;
                Lethal = lethal;
            }
        }

        public static byte[] Encode(in DamageDealtPayload payload)
        {
            var bytes = new byte[DamageDealtLength];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, SchemaVersion);
            SimStateBytes.WriteUInt64(bytes, ref offset, payload.Victim.Value);
            SimStateBytes.WriteInt32(bytes, ref offset, payload.HitXMillimetres);
            SimStateBytes.WriteInt32(bytes, ref offset, payload.HitYMillimetres);
            SimStateBytes.WriteInt32(bytes, ref offset, payload.HitZMillimetres);
            SimStateBytes.WriteUInt32(bytes, ref offset, payload.AmountCenti);
            SimStateBytes.WriteByte(bytes, ref offset, payload.Lethal ? (byte)1 : (byte)0);
            SimStateBytes.RequireWritten(offset, DamageDealtLength, "DamageDealtPayload");
            return bytes;
        }

        public static bool TryDecodeDamageDealt(
            ReadOnlySpan<byte> bytes, out DamageDealtPayload payload, out string code)
        {
            payload = default;
            if (!ValidateEnvelope(bytes, DamageDealtLength, out code)) return false;
            int offset = SimStateBytes.HeaderSize;
            ulong victim = SimStateBytes.ReadUInt64(bytes, ref offset);
            int x = SimStateBytes.ReadInt32(bytes, ref offset);
            int y = SimStateBytes.ReadInt32(bytes, ref offset);
            int z = SimStateBytes.ReadInt32(bytes, ref offset);
            uint amount = SimStateBytes.ReadUInt32(bytes, ref offset);
            byte flags = SimStateBytes.ReadByte(bytes, ref offset);
            if (victim == 0UL) return Fail("payload.zero_victim", out code);
            if (flags > 1) return Fail("payload.flags_invalid", out code);
            payload = new DamageDealtPayload(
                new EntityId(victim), x, y, z, amount, flags == 1);
            return true;
        }

        // --------------------------------------------------------- ObjectDestroyed (2)

        public readonly struct ObjectDestroyedPayload
        {
            public readonly EntityId Victim;
            /// <summary>Zero when the destruction has no attributable attacker.</summary>
            public readonly ulong AttackerValue;
            public readonly int HitXMillimetres;
            public readonly int HitYMillimetres;
            public readonly int HitZMillimetres;
            /// <summary>Raw damage-type ordinal; presentation validates against its enum.</summary>
            public readonly byte DamageTypeRaw;
            /// <summary>Raw team ordinal of the attacker; presentation validates.</summary>
            public readonly byte AttackerTeamRaw;
            public readonly bool SelfInflicted;

            public ObjectDestroyedPayload(
                EntityId victim,
                ulong attackerValue,
                int hitXMillimetres,
                int hitYMillimetres,
                int hitZMillimetres,
                byte damageTypeRaw,
                byte attackerTeamRaw,
                bool selfInflicted)
            {
                if (victim.Value == 0UL)
                    throw new ArgumentOutOfRangeException(nameof(victim));
                Victim = victim;
                AttackerValue = attackerValue;
                HitXMillimetres = hitXMillimetres;
                HitYMillimetres = hitYMillimetres;
                HitZMillimetres = hitZMillimetres;
                DamageTypeRaw = damageTypeRaw;
                AttackerTeamRaw = attackerTeamRaw;
                SelfInflicted = selfInflicted;
            }
        }

        public static byte[] Encode(in ObjectDestroyedPayload payload)
        {
            var bytes = new byte[ObjectDestroyedLength];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, SchemaVersion);
            SimStateBytes.WriteUInt64(bytes, ref offset, payload.Victim.Value);
            SimStateBytes.WriteUInt64(bytes, ref offset, payload.AttackerValue);
            SimStateBytes.WriteInt32(bytes, ref offset, payload.HitXMillimetres);
            SimStateBytes.WriteInt32(bytes, ref offset, payload.HitYMillimetres);
            SimStateBytes.WriteInt32(bytes, ref offset, payload.HitZMillimetres);
            SimStateBytes.WriteByte(bytes, ref offset, payload.DamageTypeRaw);
            SimStateBytes.WriteByte(bytes, ref offset, payload.AttackerTeamRaw);
            SimStateBytes.WriteByte(bytes, ref offset, payload.SelfInflicted ? (byte)1 : (byte)0);
            SimStateBytes.RequireWritten(offset, ObjectDestroyedLength, "ObjectDestroyedPayload");
            return bytes;
        }

        public static bool TryDecodeObjectDestroyed(
            ReadOnlySpan<byte> bytes, out ObjectDestroyedPayload payload, out string code)
        {
            payload = default;
            if (!ValidateEnvelope(bytes, ObjectDestroyedLength, out code)) return false;
            int offset = SimStateBytes.HeaderSize;
            ulong victim = SimStateBytes.ReadUInt64(bytes, ref offset);
            ulong attacker = SimStateBytes.ReadUInt64(bytes, ref offset);
            int x = SimStateBytes.ReadInt32(bytes, ref offset);
            int y = SimStateBytes.ReadInt32(bytes, ref offset);
            int z = SimStateBytes.ReadInt32(bytes, ref offset);
            byte damageType = SimStateBytes.ReadByte(bytes, ref offset);
            byte team = SimStateBytes.ReadByte(bytes, ref offset);
            byte flags = SimStateBytes.ReadByte(bytes, ref offset);
            if (victim == 0UL) return Fail("payload.zero_victim", out code);
            if (flags > 1) return Fail("payload.flags_invalid", out code);
            payload = new ObjectDestroyedPayload(
                new EntityId(victim), attacker, x, y, z, damageType, team, flags == 1);
            return true;
        }

        // --------------------------------------------------------- EntityDespawned (3)

        public readonly struct EntityDespawnedPayload
        {
            public readonly EntityId Entity;
            public readonly StableContentId Content;
            /// <summary>Raw despawn-reason ordinal; declared per emitter, validated downstream.</summary>
            public readonly byte ReasonRaw;

            public EntityDespawnedPayload(EntityId entity, StableContentId content, byte reasonRaw)
            {
                if (entity.Value == 0UL)
                    throw new ArgumentOutOfRangeException(nameof(entity));
                if (content.Value == 0U)
                    throw new ArgumentOutOfRangeException(nameof(content));
                Entity = entity;
                Content = content;
                ReasonRaw = reasonRaw;
            }
        }

        public static byte[] Encode(in EntityDespawnedPayload payload)
        {
            var bytes = new byte[EntityDespawnedLength];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, SchemaVersion);
            SimStateBytes.WriteUInt64(bytes, ref offset, payload.Entity.Value);
            SimStateBytes.WriteUInt32(bytes, ref offset, payload.Content.Value);
            SimStateBytes.WriteByte(bytes, ref offset, payload.ReasonRaw);
            SimStateBytes.RequireWritten(offset, EntityDespawnedLength, "EntityDespawnedPayload");
            return bytes;
        }

        public static bool TryDecodeEntityDespawned(
            ReadOnlySpan<byte> bytes, out EntityDespawnedPayload payload, out string code)
        {
            payload = default;
            if (!ValidateEnvelope(bytes, EntityDespawnedLength, out code)) return false;
            int offset = SimStateBytes.HeaderSize;
            ulong entity = SimStateBytes.ReadUInt64(bytes, ref offset);
            uint content = SimStateBytes.ReadUInt32(bytes, ref offset);
            byte reason = SimStateBytes.ReadByte(bytes, ref offset);
            if (entity == 0UL) return Fail("payload.zero_entity", out code);
            if (content == 0U) return Fail("payload.zero_content", out code);
            payload = new EntityDespawnedPayload(
                new EntityId(entity), new StableContentId(content), reason);
            return true;
        }

        // ------------------------------------------------------------ ScoreAwarded (4)

        public readonly struct ScoreAwardedPayload
        {
            public readonly EntityId Recipient;
            public readonly int AmountCenti;
            /// <summary>Raw score-reason ordinal; presentation maps known values to text.</summary>
            public readonly ushort ReasonRaw;

            public ScoreAwardedPayload(EntityId recipient, int amountCenti, ushort reasonRaw)
            {
                if (recipient.Value == 0UL)
                    throw new ArgumentOutOfRangeException(nameof(recipient));
                Recipient = recipient;
                AmountCenti = amountCenti;
                ReasonRaw = reasonRaw;
            }
        }

        public static byte[] Encode(in ScoreAwardedPayload payload)
        {
            var bytes = new byte[ScoreAwardedLength];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, SchemaVersion);
            SimStateBytes.WriteUInt64(bytes, ref offset, payload.Recipient.Value);
            SimStateBytes.WriteInt32(bytes, ref offset, payload.AmountCenti);
            SimStateBytes.WriteUInt16(bytes, ref offset, payload.ReasonRaw);
            SimStateBytes.RequireWritten(offset, ScoreAwardedLength, "ScoreAwardedPayload");
            return bytes;
        }

        public static bool TryDecodeScoreAwarded(
            ReadOnlySpan<byte> bytes, out ScoreAwardedPayload payload, out string code)
        {
            payload = default;
            if (!ValidateEnvelope(bytes, ScoreAwardedLength, out code)) return false;
            int offset = SimStateBytes.HeaderSize;
            ulong recipient = SimStateBytes.ReadUInt64(bytes, ref offset);
            int amount = SimStateBytes.ReadInt32(bytes, ref offset);
            ushort reason = SimStateBytes.ReadUInt16(bytes, ref offset);
            if (recipient == 0UL) return Fail("payload.zero_recipient", out code);
            payload = new ScoreAwardedPayload(new EntityId(recipient), amount, reason);
            return true;
        }

        // -------------------------------------------------- ObjectiveStateChanged (5)

        /// <summary>Which legacy objective surface a state change addresses. Append-only.</summary>
        public enum ObjectiveKind : byte
        {
            FlagCarryState = 1,
            MatchStage = 2
        }

        public readonly struct ObjectiveStateChangedPayload
        {
            public readonly EntityId Objective;
            public readonly ObjectiveKind Kind;
            /// <summary>Raw team ordinal; presentation validates.</summary>
            public readonly byte TeamRaw;
            /// <summary>Raw state ordinal within <see cref="Kind"/>; presentation validates.</summary>
            public readonly byte StateRaw;

            public ObjectiveStateChangedPayload(
                EntityId objective, ObjectiveKind kind, byte teamRaw, byte stateRaw)
            {
                if (objective.Value == 0UL)
                    throw new ArgumentOutOfRangeException(nameof(objective));
                if (kind != ObjectiveKind.FlagCarryState && kind != ObjectiveKind.MatchStage)
                    throw new ArgumentOutOfRangeException(nameof(kind));
                Objective = objective;
                Kind = kind;
                TeamRaw = teamRaw;
                StateRaw = stateRaw;
            }
        }

        public static byte[] Encode(in ObjectiveStateChangedPayload payload)
        {
            var bytes = new byte[ObjectiveStateChangedLength];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, SchemaVersion);
            SimStateBytes.WriteUInt64(bytes, ref offset, payload.Objective.Value);
            SimStateBytes.WriteByte(bytes, ref offset, (byte)payload.Kind);
            SimStateBytes.WriteByte(bytes, ref offset, payload.TeamRaw);
            SimStateBytes.WriteByte(bytes, ref offset, payload.StateRaw);
            SimStateBytes.RequireWritten(
                offset, ObjectiveStateChangedLength, "ObjectiveStateChangedPayload");
            return bytes;
        }

        public static bool TryDecodeObjectiveStateChanged(
            ReadOnlySpan<byte> bytes, out ObjectiveStateChangedPayload payload, out string code)
        {
            payload = default;
            if (!ValidateEnvelope(bytes, ObjectiveStateChangedLength, out code)) return false;
            int offset = SimStateBytes.HeaderSize;
            ulong objective = SimStateBytes.ReadUInt64(bytes, ref offset);
            byte kind = SimStateBytes.ReadByte(bytes, ref offset);
            byte team = SimStateBytes.ReadByte(bytes, ref offset);
            byte state = SimStateBytes.ReadByte(bytes, ref offset);
            if (objective == 0UL) return Fail("payload.zero_objective", out code);
            if (kind != (byte)ObjectiveKind.FlagCarryState &&
                kind != (byte)ObjectiveKind.MatchStage)
                return Fail("payload.objective_kind_invalid", out code);
            payload = new ObjectiveStateChangedPayload(
                new EntityId(objective), (ObjectiveKind)kind, team, state);
            return true;
        }

        // ----------------------------------------------------------------- internals

        static bool ValidateEnvelope(ReadOnlySpan<byte> bytes, int expectedLength, out string code)
        {
            if (bytes.Length != expectedLength)
                return Fail("payload.length_invalid", out code);
            int offset = 0;
            ushort version = SimStateBytes.ReadUInt16(bytes, ref offset);
            if (version != SchemaVersion)
                return Fail("payload.schema_unsupported", out code);
            code = string.Empty;
            return true;
        }

        static bool Fail(string value, out string code)
        {
            code = value;
            return false;
        }
    }
}
