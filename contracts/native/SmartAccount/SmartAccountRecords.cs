// Copyright (C) 2015-2026 The Neo Project.
//
// SmartAccountRecords.cs file belongs to the neo project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the repository or
// http://www.opensource.org/licenses/mit-license.php for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.VM.Types;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;
using Array = Neo.VM.Types.Array;

namespace Neo.SmartContract.Native
{
    /// <summary>
    /// Canonical Record Schema 1 compact binary codecs for <c>0x51</c> (<see cref="AccountControlRecord"/>),
    /// <c>0x57</c> (<see cref="ThresholdRosterRecord"/>), <c>0x58</c> (<see cref="PendingThresholdRecord"/>),
    /// <c>0x59</c> (<see cref="SessionKeyRecord"/>), <c>0x5A</c> (guardian roster),
    /// and <c>0x5B</c> (<see cref="PendingRecoveryRecord"/>). Eliminates per-read NeoVM BinarySerializer allocations.
    /// </summary>
    internal static class SmartAccountRecordCodec
    {
        private const int ControlSize = 67;        // U8(1) + U8(scheme) + kh(32) + U8(mode) + BE64(epoch) + BE64(gen) + BE64(sessionEpoch) + BE64(guardianGen)
        private const int RosterHeader = 3;        // U8(1) + U8(M) + U8(N)
        private const int ProposalHeader = 61;     // U8(1) + rid(32) + BE32(ready) + BE32(end) + BE64(ep) + BE64(gen) + U8(M) + U8(N) + U16(0)
        private const int SessionSize = 58;        // U8(1) + U8(scopeMode) + BE32(validUntil) + contract(20) + BE64(maxFee) + BE64(ep) + BE64(gen) + BE64(sessEp)
        private const int RevokedSessionSize = 25; // U8(0) + BE64(ep) + BE64(gen) + BE64(sessEp)
        private const int PendingRecoverySize = 90; // U8(1) + rid(32) + U8(scheme) + kh(32) + BE32(ready) + BE32(end) + BE64(ep) + BE64(guardianGen)

        internal static byte[] ReadFixedBytes(StackItem item, int length)
        {
            if (item is null || item.Type is not (StackItemType.ByteString or StackItemType.Buffer))
                throw new FormatException("Unexpected fixed-length ByteArray field.");
            ReadOnlySpan<byte> span = item.GetSpan();
            if (span.Length != length)
                throw new FormatException("Unexpected fixed-length ByteArray size.");
            return span.ToArray();
        }

        internal static byte[][] ReadMemberArray(StackItem item, int expectedMin, int expectedMax)
        {
            if (item.Type != StackItemType.Array || item is not Array arr)
                throw new FormatException("Expected Array of member key hashes.");
            if (arr.Count < expectedMin || arr.Count > expectedMax)
                throw new FormatException("Member list count out of bounds.");
            var members = new byte[arr.Count][];
            byte[]? prev = null;
            for (int i = 0; i < arr.Count; i++)
            {
                byte[] hash = ReadFixedBytes(arr[i], SmartAccountProtocol.KeyHashSize);
                if (prev is not null && prev.AsSpan().SequenceCompareTo(hash) >= 0)
                    throw new FormatException("Members must be strictly ascending and unique.");
                prev = hash;
                members[i] = hash;
            }
            return members;
        }

        // Callers have checked the exact payload length. RID-only reads still validate every pair.
        private static void CheckMemberOrder(ReadOnlySpan<byte> span)
        {
            const int size = SmartAccountProtocol.KeyHashSize;
            for (int i = size; i < span.Length; i += size)
                if (span.Slice(i - size, size).SequenceCompareTo(span.Slice(i, size)) >= 0)
                    throw new FormatException("Stored members must be strictly ascending and unique.");
        }

        private static byte[][] CopyMembers(ReadOnlySpan<byte> span, int count)
        {
            var members = new byte[count][];
            for (int i = 0; i < count; i++)
                members[i] = span.Slice(i * SmartAccountProtocol.KeyHashSize, SmartAccountProtocol.KeyHashSize).ToArray();
            return members;
        }

        internal static byte[] EncodeControl(AccountControlRecord control)
        {
            byte[] buf = new byte[ControlSize];
            buf[0] = SmartAccountProtocol.RecordSchemaVersion;
            buf[1] = control.CustodySchemeId;
            control.CustodyKeyHash.CopyTo(buf, 2);
            buf[34] = control.Mode;
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(35, 8), control.AuthorityEpoch);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(43, 8), control.RosterGen);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(51, 8), control.SessionEpoch);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(59, 8), control.GuardianGen);
            return buf;
        }

        internal static AccountControlRecord DecodeControl(ReadOnlyMemory<byte> bytes)
        {
            var fields = ReadControlFields(bytes.Span);
            return new AccountControlRecord(fields.CustodySchemeId, bytes.Span.Slice(2, SmartAccountProtocol.KeyHashSize).ToArray(),
                fields.Mode, fields.AuthorityEpoch, fields.RosterGen, fields.SessionEpoch, fields.GuardianGen);
        }

        // Session checks need the validated counters, without a mutable account or a copy of its custody hash.
        internal static (byte CustodySchemeId, byte Mode, ulong AuthorityEpoch, ulong RosterGen, ulong SessionEpoch, ulong GuardianGen)
            ReadControlFields(ReadOnlySpan<byte> s)
        {
            if (s.Length != ControlSize || s[0] != SmartAccountProtocol.RecordSchemaVersion)
                throw new FormatException("Malformed SmartAccount control record.");
            byte scheme = s[1];
            if (scheme == 0) throw new FormatException("Invalid custody scheme id.");
            byte mode = s[34];
            if (mode > SmartAccountProtocol.ModeThreshold)
                throw new FormatException("Invalid account mode.");
            ulong epoch = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(35, 8));
            ulong rosterGen = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(43, 8));
            ulong sessionEpoch = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(51, 8));
            ulong guardianGen = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(59, 8));
            if (epoch < 1) throw new FormatException("Invalid authority epoch.");
            return (scheme, mode, epoch, rosterGen, sessionEpoch, guardianGen);
        }

        internal static byte[] EncodeRoster(ThresholdRosterRecord roster)
        {
            int n = roster.Members.Length;
            byte[] buf = new byte[RosterHeader + n * SmartAccountProtocol.KeyHashSize];
            buf[0] = SmartAccountProtocol.RecordSchemaVersion;
            buf[1] = roster.ThresholdM;
            buf[2] = (byte)n;
            for (int i = 0; i < n; i++)
                roster.Members[i].CopyTo(buf, RosterHeader + i * SmartAccountProtocol.KeyHashSize);
            return buf;
        }

        internal static ThresholdRosterRecord DecodeRoster(ReadOnlyMemory<byte> bytes)
        {
            ReadOnlySpan<byte> s = bytes.Span;
            if (s.Length < RosterHeader || s[0] != SmartAccountProtocol.RecordSchemaVersion)
                throw new FormatException("Malformed threshold roster record.");
            byte m = s[1];
            byte n = s[2];
            if (n < 1 || n > SmartAccountProtocol.ThresholdRosterMax || m < 1 || m > n
                || s.Length != RosterHeader + n * SmartAccountProtocol.KeyHashSize)
                throw new FormatException("Invalid threshold M for roster.");
            CheckMemberOrder(s[RosterHeader..]);
            byte[][] members = CopyMembers(s[RosterHeader..], n);
            return new ThresholdRosterRecord(m, members);
        }

        internal static byte[] EncodeProposal(PendingThresholdRecord proposal)
        {
            int n = proposal.Members.Length;
            byte[] buf = new byte[ProposalHeader + n * SmartAccountProtocol.KeyHashSize];
            buf[0] = SmartAccountProtocol.RecordSchemaVersion;
            proposal.Rid.CopyTo(buf, 1);
            BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(33, 4), proposal.ReadyHeight);
            BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(37, 4), proposal.EndHeight);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(41, 8), proposal.Epoch);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(49, 8), proposal.RosterGen);
            buf[57] = proposal.ThresholdM;
            buf[58] = (byte)n;
            // Reserved bytes [59..61) stay zero (or explicit padding for 61-byte aligned header)
            for (int i = 0; i < n; i++)
                proposal.Members[i].CopyTo(buf, ProposalHeader + i * SmartAccountProtocol.KeyHashSize);
            return buf;
        }

        internal static ReadOnlySpan<byte> ReadProposalRid(ReadOnlySpan<byte> s)
        {
            if (s.Length < ProposalHeader || s[0] != SmartAccountProtocol.RecordSchemaVersion || s[59] != 0 || s[60] != 0)
                throw new FormatException("Malformed threshold proposal record.");
            byte m = s[57];
            byte n = s[58];
            if (n > SmartAccountProtocol.ThresholdRosterMax || (m == 0 ? n != 1 : m > n)
                || s.Length != ProposalHeader + n * SmartAccountProtocol.KeyHashSize)
                throw new FormatException("Invalid threshold proposal parameters.");
            CheckMemberOrder(s[ProposalHeader..]);
            return s.Slice(1, 32);
        }

        internal static PendingThresholdRecord DecodeProposal(ReadOnlyMemory<byte> bytes)
        {
            ReadOnlySpan<byte> s = bytes.Span;
            byte[] rid = ReadProposalRid(s).ToArray();
            uint ready = BinaryPrimitives.ReadUInt32BigEndian(s.Slice(33, 4));
            uint end = BinaryPrimitives.ReadUInt32BigEndian(s.Slice(37, 4));
            ulong epoch = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(41, 8));
            ulong rosterGen = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(49, 8));
            return new PendingThresholdRecord(rid, ready, end, epoch, rosterGen, s[57], CopyMembers(s[ProposalHeader..], s[58]));
        }

        internal static byte[] EncodeSession(SessionKeyRecord session)
        {
            byte[] buf = new byte[SessionSize + session.CallConstraint.Length];
            buf[0] = SmartAccountProtocol.RecordSchemaVersion;
            buf[1] = session.ScopeMode;
            BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(2, 4), session.ValidUntilBlock);
            session.AllowedContract.GetSpan().CopyTo(buf.AsSpan(6, UInt160.Length));
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(26, 8), session.MaxFeePerTx);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(34, 8), session.Epoch);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(42, 8), session.RosterGen);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(50, 8), session.SessionEpoch);
            session.CallConstraint.Span.CopyTo(buf.AsSpan(SessionSize));
            return buf;
        }

        // Modes 1 and 2 are a fixed 58 B. Mode 3 appends its call constraint.
        internal static SessionKeyRecord DecodeSession(ReadOnlyMemory<byte> bytes)
        {
            ReadOnlySpan<byte> s = bytes.Span;
            var (maxFee, epoch, rosterGen, sessionEpoch) = ReadSessionFields(bytes);
            ReadOnlyMemory<byte> constraint = s.Length > SessionSize ? bytes[SessionSize..] : default;
            return new SessionKeyRecord(s[1], BinaryPrimitives.ReadUInt32BigEndian(s.Slice(2, 4)),
                new UInt160(s.Slice(6, UInt160.Length)), maxFee, epoch, rosterGen, sessionEpoch, constraint);
        }

        private static (ulong MaxFee, ulong Epoch, ulong RosterGen, ulong SessionEpoch) ReadSessionFields(ReadOnlyMemory<byte> bytes)
        {
            ReadOnlySpan<byte> s = bytes.Span;
            if (s.Length < SessionSize || s[0] != SmartAccountProtocol.RecordSchemaVersion)
                throw new FormatException("Malformed session key record.");
            byte scopeMode = s[1];
            ulong maxFee = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(26, 8));
            ulong epoch = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(34, 8));
            ulong rosterGen = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(42, 8));
            ulong sessionEpoch = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(50, 8));
            bool bound = scopeMode == SmartAccountProtocol.SessionScopeBoundCall;
            if ((scopeMode != SmartAccountProtocol.SessionScopeDirectContract
                    && scopeMode != SmartAccountProtocol.SessionScopeCalledByGuard && !bound)
                || !s.Slice(6, UInt160.Length).ContainsAnyExcept((byte)0) || maxFee == 0 || epoch < 1
                || (bound ? !SmartAccount.TryParseCallConstraint(bytes, SessionSize, out _) : s.Length != SessionSize))
                throw new FormatException("Invalid session key constraints.");
            return (maxFee, epoch, rosterGen, sessionEpoch);
        }

        // Expiry does not free a slot. Both record forms reserve it for the current generation.
        internal static bool IsCurrentSessionSlot(ReadOnlyMemory<byte> bytes, AccountControlRecord control, out bool revoked)
        {
            revoked = IsRevokedSessionTombstone(bytes, out ulong epoch, out ulong rosterGen, out ulong sessionEpoch);
            if (!revoked) (_, epoch, rosterGen, sessionEpoch) = ReadSessionFields(bytes);
            return epoch == control.AuthorityEpoch && rosterGen == control.RosterGen && sessionEpoch == control.SessionEpoch;
        }

        internal static byte[] EncodeRevokedSessionTombstone(ulong epoch, ulong rosterGen, ulong sessionEpoch)
        {
            byte[] buf = new byte[RevokedSessionSize];
            buf[0] = 0;
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(1, 8), epoch);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(9, 8), rosterGen);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(17, 8), sessionEpoch);
            return buf;
        }

        internal static bool IsRevokedSessionTombstone(ReadOnlyMemory<byte> bytes,
            out ulong epoch, out ulong rosterGen, out ulong sessionEpoch)
        {
            epoch = 0;
            rosterGen = 0;
            sessionEpoch = 0;
            ReadOnlySpan<byte> s = bytes.Span;
            if (s.Length != RevokedSessionSize || s[0] != 0)
                return false;
            epoch = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(1, 8));
            rosterGen = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(9, 8));
            sessionEpoch = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(17, 8));
            return true;
        }

        internal static byte[] EncodePendingRecovery(PendingRecoveryRecord recovery)
        {
            byte[] buf = new byte[PendingRecoverySize];
            buf[0] = SmartAccountProtocol.RecordSchemaVersion;
            recovery.Rid.CopyTo(buf, 1);
            buf[33] = recovery.TargetSchemeId;
            recovery.TargetKeyHash.CopyTo(buf, 34);
            BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(66, 4), recovery.ReadyHeight);
            BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(70, 4), recovery.EndHeight);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(74, 8), recovery.Epoch);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(82, 8), recovery.GuardianGen);
            return buf;
        }

        private static (uint Ready, uint End, ulong Epoch, ulong GuardianGen) ReadRecoveryFields(ReadOnlySpan<byte> s)
        {
            if (s.Length != PendingRecoverySize || s[0] != SmartAccountProtocol.RecordSchemaVersion)
                throw new FormatException("Malformed pending recovery record.");
            byte scheme = s[33];
            uint ready = BinaryPrimitives.ReadUInt32BigEndian(s.Slice(66, 4));
            uint end = BinaryPrimitives.ReadUInt32BigEndian(s.Slice(70, 4));
            ulong epoch = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(74, 8));
            ulong guardianGen = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(82, 8));
            if (scheme == 0 || epoch < 1 || guardianGen < 1 || end < ready)
                throw new FormatException("Invalid pending recovery parameters.");
            return (ready, end, epoch, guardianGen);
        }

        internal static ReadOnlySpan<byte> ReadRecoveryRid(ReadOnlySpan<byte> s)
        {
            ReadRecoveryFields(s);
            return s.Slice(1, 32);
        }

        internal static PendingRecoveryRecord DecodePendingRecovery(ReadOnlyMemory<byte> bytes)
        {
            ReadOnlySpan<byte> s = bytes.Span;
            var (ready, end, epoch, guardianGen) = ReadRecoveryFields(s);
            return new PendingRecoveryRecord(s.Slice(1, 32).ToArray(), s[33], s.Slice(34, SmartAccountProtocol.KeyHashSize).ToArray(),
                ready, end, epoch, guardianGen);
        }
    }

    /// <summary>Record Schema 1 control record (<c>0x51 || accountId</c>).</summary>
    internal sealed class AccountControlRecord(byte custodySchemeId, byte[] custodyKeyHash, byte mode,
            ulong epoch, ulong rosterGen, ulong sessionEpoch, ulong guardianGen)
    {
        internal byte CustodySchemeId { get; set; } = custodySchemeId;
        internal byte[] CustodyKeyHash { get; set; } = custodyKeyHash;
        internal byte Mode { get; set; } = mode;
        internal ulong AuthorityEpoch { get; set; } = epoch;
        internal ulong RosterGen { get; set; } = rosterGen;
        internal ulong SessionEpoch { get; set; } = sessionEpoch;
        internal ulong GuardianGen { get; set; } = guardianGen;
    }

    /// <summary>Committed threshold roster (<c>0x57 || accountId</c>).</summary>
    internal sealed class ThresholdRosterRecord(byte thresholdM, byte[][] members)
    {
        internal byte ThresholdM { get; } = thresholdM;
        internal byte[][] Members { get; } = members;
    }

    /// <summary>Sole pending threshold change proposal (<c>0x58 || accountId</c>).</summary>
    internal sealed class PendingThresholdRecord(byte[] rid, uint readyHeight, uint endHeight, ulong epoch, ulong rosterGen,
            byte thresholdM, byte[][] members)
    {
        internal byte[] Rid { get; } = rid;
        internal uint ReadyHeight { get; } = readyHeight;
        internal uint EndHeight { get; } = endHeight;
        internal ulong Epoch { get; } = epoch;
        internal ulong RosterGen { get; } = rosterGen;
        internal byte ThresholdM { get; } = thresholdM;
        internal byte[][] Members { get; } = members;
    }

    /// <summary>Three-mode AI-Agent session key (<c>0x59 || accountId || sessionKeyHash</c>).</summary>
    internal sealed class SessionKeyRecord(byte scopeMode, uint validUntilBlock, UInt160 allowedContract,
            ulong maxFeePerTx, ulong epoch, ulong rosterGen, ulong sessionEpoch, ReadOnlyMemory<byte> callConstraint = default)
    {
        internal byte ScopeMode { get; } = scopeMode;
        internal uint ValidUntilBlock { get; } = validUntilBlock;
        internal UInt160 AllowedContract { get; } = allowedContract;
        internal ulong MaxFeePerTx { get; } = maxFeePerTx;
        internal ulong Epoch { get; } = epoch;
        internal ulong RosterGen { get; } = rosterGen;
        internal ulong SessionEpoch { get; } = sessionEpoch;
        /// <summary>Non-empty only for <see cref="SmartAccountProtocol.SessionScopeBoundCall"/>.</summary>
        internal ReadOnlyMemory<byte> CallConstraint { get; } = callConstraint;
    }

    /// <summary>Sole time-delayed social recovery request (<c>0x5B || accountId</c>).</summary>
    internal sealed class PendingRecoveryRecord(byte[] rid, byte targetSchemeId, byte[] targetKeyHash,
            uint readyHeight, uint endHeight, ulong epoch, ulong guardianGen)
    {
        internal byte[] Rid { get; } = rid;
        internal byte TargetSchemeId { get; } = targetSchemeId;
        internal byte[] TargetKeyHash { get; } = targetKeyHash;
        internal uint ReadyHeight { get; } = readyHeight;
        internal uint EndHeight { get; } = endHeight;
        internal ulong Epoch { get; } = epoch;
        internal ulong GuardianGen { get; } = guardianGen;
    }
}
