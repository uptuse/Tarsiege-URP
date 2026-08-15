using System;
using System.Collections.Generic;

namespace Tarsiege.Networking.Identity
{
    public static class IdentityApprovalReasons
    {
        public const string ProtocolMismatch = "COMPAT_PROTOCOL_MISMATCH";
        public const string TokenMissing = "IDENTITY_TOKEN_MISSING";
        public const string AccountBanned = "IDENTITY_ACCOUNT_BANNED";
        public const string SlotsExhausted = "IDENTITY_SLOTS_EXHAUSTED";
        public const string SlotTableClosed = "IDENTITY_SLOT_TABLE_CLOSED";

        public const string RejectProtocolMismatch = "REJECT_PROTOCOL_MISMATCH";
        public const string RejectReauthenticate = "REJECT_REAUTHENTICATE";
        public const string RejectUnauthorized = "REJECT_UNAUTHORIZED";
        public const string RejectServerFull = "REJECT_SERVER_FULL";
        public const string RejectUnavailable = "REJECT_UNAVAILABLE";

        public static string ToClient(string auditReason)
        {
            switch (auditReason)
            {
                case ProtocolMismatch:
                    return RejectProtocolMismatch;
                case SlotsExhausted:
                    return RejectServerFull;
                case SlotTableClosed:
                    return RejectUnavailable;
                case "IDENTITY_TOKEN_EXPIRED":
                case "IDENTITY_TOKEN_NOT_YET_VALID":
                case "IDENTITY_TOKEN_LIFETIME_EXCESSIVE":
                    return RejectReauthenticate;
                default:
                    return RejectUnauthorized;
            }
        }
    }

    public readonly struct MatchSlot : IEquatable<MatchSlot>
    {
        public MatchSlot(string matchId, byte index)
        {
            if (string.IsNullOrEmpty(matchId))
                throw new ArgumentException("Match id is required.", nameof(matchId));
            MatchId = matchId;
            Index = index;
        }

        public string MatchId { get; }
        public byte Index { get; }
        public string Wire => "slot." + MatchId + "." + Index;

        public bool Equals(MatchSlot other) =>
            MatchId == other.MatchId && Index == other.Index;

        public override bool Equals(object obj) =>
            obj is MatchSlot other && Equals(other);

        public override int GetHashCode() =>
            (MatchId.GetHashCode() * 397) ^ Index;

        public override string ToString() => Wire;
    }

    /// <summary>
    /// The complete identity payload allowed to cross into simulation. Account, token,
    /// issuer, provider, address, and display name are absent by construction.
    /// </summary>
    public readonly struct SimulationJoinTicket
    {
        public SimulationJoinTicket(MatchSlot slot, long admittedAtMs)
        {
            if (admittedAtMs < 0)
                throw new ArgumentOutOfRangeException(nameof(admittedAtMs));
            Slot = slot.Wire;
            MatchId = slot.MatchId;
            AdmittedAtMs = admittedAtMs;
        }

        public string Slot { get; }
        public string MatchId { get; }
        public long AdmittedAtMs { get; }
    }

    public sealed class MatchSlotTable : IDisposable
    {
        sealed class Reservation
        {
            public byte Index;
            public bool Active;
            public long ReleasedAtMs;
        }

        readonly string _matchId;
        readonly byte _capacity;
        readonly long _reservationGraceMs;
        readonly Func<long> _nowMs;
        readonly Dictionary<string, Reservation> _bySubject =
            new Dictionary<string, Reservation>(StringComparer.Ordinal);
        bool _closed;

        public MatchSlotTable(
            string matchId,
            byte capacity,
            Func<long> nowMs = null,
            long reservationGraceMs = 60000)
        {
            if (string.IsNullOrEmpty(matchId) || matchId.Length > 64)
                throw new ArgumentException("Match id must contain 1..64 characters.", nameof(matchId));
            if (capacity == 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            if (reservationGraceMs < 0)
                throw new ArgumentOutOfRangeException(nameof(reservationGraceMs));
            _matchId = matchId;
            _capacity = capacity;
            _nowMs = nowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            _reservationGraceMs = reservationGraceMs;
        }

        public string MatchId => _matchId;
        public int Count => _bySubject.Count;
        public bool Closed => _closed;

        public bool TryAdmit(string accountSubject, out MatchSlot slot, out string auditReason)
        {
            RequireOpen();
            if (string.IsNullOrEmpty(accountSubject))
                throw new ArgumentException("Account subject is required.", nameof(accountSubject));

            if (_bySubject.TryGetValue(accountSubject, out Reservation existing))
            {
                existing.Active = true;
                existing.ReleasedAtMs = 0;
                slot = new MatchSlot(_matchId, existing.Index);
                auditReason = string.Empty;
                return true;
            }

            for (byte index = 0; index < _capacity; index++)
            {
                bool taken = false;
                foreach (Reservation reservation in _bySubject.Values)
                {
                    if (reservation.Index != index) continue;
                    taken = true;
                    break;
                }
                if (taken) continue;

                _bySubject.Add(accountSubject, new Reservation
                {
                    Index = index,
                    Active = true,
                    ReleasedAtMs = 0,
                });
                slot = new MatchSlot(_matchId, index);
                auditReason = string.Empty;
                return true;
            }

            slot = default;
            auditReason = IdentityApprovalReasons.SlotsExhausted;
            return false;
        }

        public void Release(MatchSlot slot)
        {
            RequireOpen();
            if (slot.MatchId != _matchId)
                throw new InvalidOperationException("Slot belongs to another match.");
            foreach (Reservation reservation in _bySubject.Values)
            {
                if (reservation.Index != slot.Index) continue;
                if (reservation.Active)
                {
                    reservation.Active = false;
                    reservation.ReleasedAtMs = _nowMs();
                }
                return;
            }
            throw new InvalidOperationException("Slot is not allocated by this match.");
        }

        public int ExpireReservations()
        {
            RequireOpen();
            long now = _nowMs();
            var expired = new List<string>();
            foreach (KeyValuePair<string, Reservation> pair in _bySubject)
            {
                Reservation reservation = pair.Value;
                if (!reservation.Active &&
                    now - reservation.ReleasedAtMs >= _reservationGraceMs)
                    expired.Add(pair.Key);
            }
            foreach (string subject in expired)
                _bySubject.Remove(subject);
            return expired.Count;
        }

        public void Close()
        {
            _bySubject.Clear();
            _closed = true;
        }

        public void Dispose() => Close();

        void RequireOpen()
        {
            if (_closed)
                throw new InvalidOperationException(
                    IdentityApprovalReasons.SlotTableClosed);
        }
    }

    public readonly struct IdentityTokenDecision
    {
        IdentityTokenDecision(bool approved, string subject, string auditReason)
        {
            Approved = approved;
            Subject = subject ?? string.Empty;
            AuditReason = auditReason ?? string.Empty;
        }

        public bool Approved { get; }
        public string Subject { get; }
        public string AuditReason { get; }

        public static IdentityTokenDecision Approve(string subject)
        {
            if (string.IsNullOrEmpty(subject))
                throw new ArgumentException("A verified subject is required.", nameof(subject));
            return new IdentityTokenDecision(true, subject, string.Empty);
        }

        public static IdentityTokenDecision Reject(string auditReason)
        {
            if (string.IsNullOrEmpty(auditReason))
                throw new ArgumentException("An audit reason is required.", nameof(auditReason));
            return new IdentityTokenDecision(false, string.Empty, auditReason);
        }
    }

    public interface IIdentityTokenValidator
    {
        IdentityTokenDecision Validate(string token);
    }

    public interface IIdentityStanding
    {
        bool IsBanned(string verifiedSubject);
    }

    public readonly struct IdentityApprovalRequest
    {
        public IdentityApprovalRequest(ushort protocolVersion, string token)
        {
            ProtocolVersion = protocolVersion;
            Token = token ?? string.Empty;
        }

        public ushort ProtocolVersion { get; }
        public string Token { get; }
    }

    public readonly struct IdentityApprovalDecision
    {
        IdentityApprovalDecision(
            bool approved,
            string auditReason,
            string clientReason,
            string authoritySubject,
            SimulationJoinTicket ticket)
        {
            Approved = approved;
            AuditReason = auditReason ?? string.Empty;
            ClientReason = clientReason ?? string.Empty;
            AuthoritySubject = authoritySubject ?? string.Empty;
            Ticket = ticket;
        }

        public bool Approved { get; }
        public string AuditReason { get; }
        public string ClientReason { get; }

        /// <summary>Authority-side audit only. Never serialize or pass to simulation.</summary>
        public string AuthoritySubject { get; }
        public SimulationJoinTicket Ticket { get; }

        public static IdentityApprovalDecision Approve(
            string subject, SimulationJoinTicket ticket) =>
            new IdentityApprovalDecision(true, string.Empty, string.Empty, subject, ticket);

        public static IdentityApprovalDecision Reject(
            string auditReason, string subject = "") =>
            new IdentityApprovalDecision(
                false,
                auditReason,
                IdentityApprovalReasons.ToClient(auditReason),
                subject,
                default);
    }

    /// <summary>
    /// Provider-independent G2 approval core. Compatibility is checked first, token
    /// validation second, standing third, and side-effecting slot admission last.
    ///
    /// This type deliberately is not installed into NGO's connection payload yet. The
    /// live v10 payload is frozen at two version bytes, and POSTURE forbids enabling the
    /// incomplete content hash. Wiring this core requires the next governed protocol row.
    /// </summary>
    public sealed class IdentityApprovalEvaluator
    {
        readonly ushort _protocolVersion;
        readonly IIdentityTokenValidator _validator;
        readonly IIdentityStanding _standing;
        readonly MatchSlotTable _slots;
        readonly Func<long> _nowMs;

        public IdentityApprovalEvaluator(
            ushort protocolVersion,
            IIdentityTokenValidator validator,
            IIdentityStanding standing,
            MatchSlotTable slots,
            Func<long> nowMs = null)
        {
            _protocolVersion = protocolVersion;
            _validator = validator ?? throw new ArgumentNullException(nameof(validator));
            _standing = standing;
            _slots = slots ?? throw new ArgumentNullException(nameof(slots));
            _nowMs = nowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }

        public IdentityApprovalDecision Evaluate(in IdentityApprovalRequest request)
        {
            if (request.ProtocolVersion != _protocolVersion)
                return IdentityApprovalDecision.Reject(
                    IdentityApprovalReasons.ProtocolMismatch);

            if (string.IsNullOrEmpty(request.Token))
                return IdentityApprovalDecision.Reject(
                    IdentityApprovalReasons.TokenMissing);

            IdentityTokenDecision token = _validator.Validate(request.Token);
            if (!token.Approved)
                return IdentityApprovalDecision.Reject(token.AuditReason);

            if (_standing != null && _standing.IsBanned(token.Subject))
                return IdentityApprovalDecision.Reject(
                    IdentityApprovalReasons.AccountBanned, token.Subject);

            if (!_slots.TryAdmit(token.Subject, out MatchSlot slot, out string reason))
                return IdentityApprovalDecision.Reject(reason, token.Subject);

            var ticket = new SimulationJoinTicket(slot, _nowMs());
            return IdentityApprovalDecision.Approve(token.Subject, ticket);
        }
    }
}
