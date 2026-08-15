using System;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Declarative, integer-only input pattern for an E4 scripted command agent.
    ///
    /// <para>The profile describes command LEVELS. It never stores a pressed edge; the driver
    /// derives that observation from consecutive button levels with <see cref="ButtonEdges"/>.
    /// Every movement and look value is already expressed in <see cref="PlayerCommand"/>'s
    /// quantized units, so the load path cannot accidentally become a second float-to-wire
    /// implementation.</para>
    /// </summary>
    public sealed class LoadProfile
    {
        const ulong MovementSalt = 0xA17E5C0192D3B4F6UL;
        const ulong YawSalt = 0x28CB73E54A9610DFUL;
        const ulong FireSalt = 0xF14E03B2896C75ADUL;
        const ulong JetSalt = 0x7E219AC540D3B68FUL;
        const ulong SkiSalt = 0x5B80F24716A9C3DEUL;
        const ulong WeaponSalt = 0xC6934AD80F2571BEUL;

        public uint MovementSegmentTicks { get; }
        public sbyte MoveMagnitude { get; }
        public uint FirePeriodTicks { get; }
        public uint FireHeldTicks { get; }
        public uint JetPeriodTicks { get; }
        public uint JetHeldTicks { get; }
        public uint SkiPeriodTicks { get; }
        public uint SkiHeldTicks { get; }
        public uint RelevanceChurnTicks { get; }
        public ushort YawUnitsPerTick { get; }
        public short PitchUnits { get; }
        public uint WeaponSwitchTicks { get; }
        public byte WeaponSlotCount { get; }

        public LoadProfile(
            uint movementSegmentTicks = 30,
            sbyte moveMagnitude = PlayerCommand.MoveUnit,
            uint firePeriodTicks = 12,
            uint fireHeldTicks = 6,
            uint jetPeriodTicks = 180,
            uint jetHeldTicks = 45,
            uint skiPeriodTicks = 240,
            uint skiHeldTicks = 90,
            uint relevanceChurnTicks = 120,
            ushort yawUnitsPerTick = 311,
            short pitchUnits = 2048,
            uint weaponSwitchTicks = 240,
            byte weaponSlotCount = 3)
        {
            if (movementSegmentTicks == 0)
                throw new ArgumentOutOfRangeException(nameof(movementSegmentTicks));
            if (moveMagnitude < 0 || moveMagnitude > PlayerCommand.MoveUnit)
                throw new ArgumentOutOfRangeException(nameof(moveMagnitude));
            ValidateCadence(firePeriodTicks, fireHeldTicks, nameof(fireHeldTicks));
            ValidateCadence(jetPeriodTicks, jetHeldTicks, nameof(jetHeldTicks));
            ValidateCadence(skiPeriodTicks, skiHeldTicks, nameof(skiHeldTicks));
            if (relevanceChurnTicks == 0)
                throw new ArgumentOutOfRangeException(nameof(relevanceChurnTicks));
            if (pitchUnits < 0 || pitchUnits > PlayerCommand.MaxPitchUnits)
                throw new ArgumentOutOfRangeException(nameof(pitchUnits));
            if (weaponSlotCount > PlayerCommand.MaxWeaponSlot)
                throw new ArgumentOutOfRangeException(nameof(weaponSlotCount));
            if ((weaponSlotCount == 0) != (weaponSwitchTicks == 0))
                throw new ArgumentException(
                    "Weapon slot count and switch cadence must either both be zero or both be non-zero.");

            MovementSegmentTicks = movementSegmentTicks;
            MoveMagnitude = moveMagnitude;
            FirePeriodTicks = firePeriodTicks;
            FireHeldTicks = fireHeldTicks;
            JetPeriodTicks = jetPeriodTicks;
            JetHeldTicks = jetHeldTicks;
            SkiPeriodTicks = skiPeriodTicks;
            SkiHeldTicks = skiHeldTicks;
            RelevanceChurnTicks = relevanceChurnTicks;
            YawUnitsPerTick = yawUnitsPerTick;
            PitchUnits = pitchUnits;
            WeaponSwitchTicks = weaponSwitchTicks;
            WeaponSlotCount = weaponSlotCount;
        }

        public static LoadProfile ForProfile(string profile)
        {
            if (string.Equals(profile, LoadDriverConfig.ScaleProfile, StringComparison.Ordinal))
                return new LoadProfile();
            if (string.Equals(profile, LoadDriverConfig.QuietProfile, StringComparison.Ordinal))
                return new LoadProfile(
                    moveMagnitude: 0,
                    firePeriodTicks: 0, fireHeldTicks: 0,
                    jetPeriodTicks: 0, jetHeldTicks: 0,
                    skiPeriodTicks: 0, skiHeldTicks: 0,
                    yawUnitsPerTick: 0, pitchUnits: 0,
                    weaponSwitchTicks: 0, weaponSlotCount: 0);
            if (string.Equals(profile, LoadDriverConfig.TraversalProfile, StringComparison.Ordinal))
                return new LoadProfile(
                    firePeriodTicks: 0, fireHeldTicks: 0,
                    weaponSwitchTicks: 0, weaponSlotCount: 0);
            throw new ArgumentException("Unknown load profile.", nameof(profile));
        }

        static void ValidateCadence(uint period, uint held, string heldParameter)
        {
            if (period == 0)
            {
                if (held != 0) throw new ArgumentOutOfRangeException(heldParameter);
                return;
            }
            if (held > period) throw new ArgumentOutOfRangeException(heldParameter);
        }

        internal PlayerCommand CreateCommand(
            ulong seed, ulong ordinal, uint tick, ushort sequence)
        {
            uint movementSegment = (uint)(ordinal / MovementSegmentTicks);
            uint direction = (uint)(Mix(seed, MovementSalt, movementSegment) & 7UL);
            QuantizedDirection(direction, MoveMagnitude, out sbyte moveX, out sbyte moveY);

            uint churnSegment = (uint)(ordinal / RelevanceChurnTicks);
            ulong yawOrigin = Mix(seed, YawSalt, 0);
            uint yawTravel = unchecked((uint)ordinal * YawUnitsPerTick);
            bool hasLook = YawUnitsPerTick != 0 || PitchUnits != 0;
            ushort yaw = !hasLook ? (ushort)0 : (churnSegment & 1U) == 0U
                ? unchecked((ushort)((uint)yawOrigin + yawTravel))
                : unchecked((ushort)((uint)yawOrigin - yawTravel));
            short pitch = !hasLook ? (short)0 :
                (churnSegment & 1U) == 0U ? PitchUnits : (short)-PitchUnits;

            CommandButton buttons = CommandButton.None;
            if (IsHeld(seed, FireSalt, ordinal, FirePeriodTicks, FireHeldTicks))
                buttons |= CommandButton.Fire;
            if (IsHeld(seed, JetSalt, ordinal, JetPeriodTicks, JetHeldTicks))
                buttons |= CommandButton.Jet;
            if (IsHeld(seed, SkiSalt, ordinal, SkiPeriodTicks, SkiHeldTicks))
                buttons |= CommandButton.Ski;

            byte weaponSlot = 0;
            if (WeaponSlotCount != 0)
            {
                ulong phase = Mix(seed, WeaponSalt, 0) % WeaponSlotCount;
                ulong segment = ordinal / WeaponSwitchTicks;
                weaponSlot = (byte)(1UL + (phase + segment) % WeaponSlotCount);
            }

            return new PlayerCommand(
                tick, sequence, moveX, moveY, yaw, pitch, buttons, weaponSlot);
        }

        static bool IsHeld(
            ulong seed, ulong salt, ulong ordinal, uint period, uint heldTicks)
        {
            if (period == 0 || heldTicks == 0) return false;
            uint phase = (uint)(Mix(seed, salt, 0) % period);
            return (uint)((ordinal + phase) % period) < heldTicks;
        }

        static ulong Mix(ulong seed, ulong salt, uint segment) =>
            DeterministicRng.Mix(seed ^ salt ^ DeterministicRng.Mix(segment));

        static void QuantizedDirection(
            uint direction, sbyte magnitude, out sbyte x, out sbyte y)
        {
            // 181 / 256 is below sqrt(1/2). That makes both diagonal components fit inside
            // PlayerCommand's exact integer magnitude circle for every legal magnitude.
            sbyte diagonal = (sbyte)(magnitude * 181 / 256);
            switch (direction & 7U)
            {
                case 0: x = 0;          y = magnitude;  return;
                case 1: x = diagonal;   y = diagonal;   return;
                case 2: x = magnitude;  y = 0;          return;
                case 3: x = diagonal;   y = (sbyte)-diagonal; return;
                case 4: x = 0;          y = (sbyte)-magnitude; return;
                case 5: x = (sbyte)-diagonal; y = (sbyte)-diagonal; return;
                case 6: x = (sbyte)-magnitude; y = 0;   return;
                default: x = (sbyte)-diagonal; y = diagonal; return;
            }
        }
    }
}
