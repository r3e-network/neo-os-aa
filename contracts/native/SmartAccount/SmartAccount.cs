// Copyright (C) 2015-2026 The Neo Project.
//
// SmartAccount.cs file belongs to the neo project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or http://www.opensource.org/licenses/mit-license.php
// for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

#pragma warning disable IDE0051

using Neo.Extensions;
using Neo.Json;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract.Manifest;
using Neo.VM;
using Neo.VM.Types;
using System;
using System.Collections.Immutable;
using System.Numerics;
using Array = Neo.VM.Types.Array;

namespace Neo.SmartContract.Native
{
    /// <summary>
    /// Witness-First SmartAccount native singleton contract (<c>abiVersion = 1</c>, <c>recordSchemaVersion = 1</c>).
    /// Authentication occurs in <see cref="TriggerType.Verification"/> via <see cref="Verify"/> called from each
    /// account's deterministic 60-byte <c>proxyScript</c>; transactions execute arbitrary Neo N3 scripts natively.
    /// </summary>
    public sealed partial class SmartAccount : NativeContract
    {
        private const long BaseCpuFee = SmartAccountProtocol.BaseCpuUnits;

        public override ImmutableHashSet<Hardfork?> Activations => [Hardfork.HF_PostQuantum];

        [ContractEvent(Hardfork.HF_PostQuantum, 0, SmartAccountProtocol.EventKeyRegistered,
            "keyHash", ContractParameterType.ByteArray,
            "schemeId", ContractParameterType.Integer)]
        [ContractEvent(Hardfork.HF_PostQuantum, 1, SmartAccountProtocol.EventAccountCreated,
            "accountId", ContractParameterType.Hash160,
            "receivingAddress", ContractParameterType.Hash160,
            "schemeId", ContractParameterType.Integer,
            "keyHash", ContractParameterType.ByteArray)]
        [ContractEvent(Hardfork.HF_PostQuantum, 2, SmartAccountProtocol.EventCustodyRotated,
            "accountId", ContractParameterType.Hash160,
            "newSchemeId", ContractParameterType.Integer,
            "newKeyHash", ContractParameterType.ByteArray,
            "epoch", ContractParameterType.Integer)]
        [ContractEvent(Hardfork.HF_PostQuantum, 3, SmartAccountProtocol.EventThresholdProposed,
            "accountId", ContractParameterType.Hash160,
            "rid", ContractParameterType.ByteArray,
            "readyHeight", ContractParameterType.Integer,
            "endHeight", ContractParameterType.Integer)]
        [ContractEvent(Hardfork.HF_PostQuantum, 4, SmartAccountProtocol.EventThresholdApplied,
            "accountId", ContractParameterType.Hash160,
            "rid", ContractParameterType.ByteArray,
            "epoch", ContractParameterType.Integer,
            "rosterGen", ContractParameterType.Integer,
            "thresholdM", ContractParameterType.Integer)]
        [ContractEvent(Hardfork.HF_PostQuantum, 5, SmartAccountProtocol.EventThresholdCancelled,
            "accountId", ContractParameterType.Hash160,
            "rid", ContractParameterType.ByteArray)]
        [ContractEvent(Hardfork.HF_PostQuantum, 6, SmartAccountProtocol.EventSessionKeyGranted,
            "accountId", ContractParameterType.Hash160,
            "sessionKeyHash", ContractParameterType.ByteArray,
            "scopeMode", ContractParameterType.Integer,
            "allowedContract", ContractParameterType.Hash160,
            "validUntilBlock", ContractParameterType.Integer,
            "maxFeePerTx", ContractParameterType.Integer)]
        [ContractEvent(Hardfork.HF_PostQuantum, 7, SmartAccountProtocol.EventSessionKeyRevoked,
            "accountId", ContractParameterType.Hash160,
            "sessionKeyHash", ContractParameterType.ByteArray)]
        [ContractEvent(Hardfork.HF_PostQuantum, 8, SmartAccountProtocol.EventAllSessionsRevoked,
            "accountId", ContractParameterType.Hash160,
            "sessionEpoch", ContractParameterType.Integer)]
        [ContractEvent(Hardfork.HF_PostQuantum, 9, SmartAccountProtocol.EventGuardiansUpdated,
            "accountId", ContractParameterType.Hash160,
            "guardianThresholdM", ContractParameterType.Integer,
            "guardianGen", ContractParameterType.Integer,
            "guardianCount", ContractParameterType.Integer)]
        [ContractEvent(Hardfork.HF_PostQuantum, 10, SmartAccountProtocol.EventRecoveryInitiated,
            "accountId", ContractParameterType.Hash160,
            "rid", ContractParameterType.ByteArray,
            "targetSchemeId", ContractParameterType.Integer,
            "targetKeyHash", ContractParameterType.ByteArray,
            "readyHeight", ContractParameterType.Integer,
            "endHeight", ContractParameterType.Integer)]
        [ContractEvent(Hardfork.HF_PostQuantum, 11, SmartAccountProtocol.EventRecoveryFinalized,
            "accountId", ContractParameterType.Hash160,
            "rid", ContractParameterType.ByteArray,
            "newSchemeId", ContractParameterType.Integer,
            "newKeyHash", ContractParameterType.ByteArray,
            "epoch", ContractParameterType.Integer)]
        [ContractEvent(Hardfork.HF_PostQuantum, 12, SmartAccountProtocol.EventRecoveryCancelled,
            "accountId", ContractParameterType.Hash160,
            "rid", ContractParameterType.ByteArray)]
        internal SmartAccount()
        {
            CryptoLib.ValidateStartupCryptoModules();
        }

        protected override void OnManifestCompose(IsHardforkEnabledDelegate checker, uint height, ContractManifest manifest)
        {
            if (checker(Hardfork.HF_PostQuantum, height))
            {
                manifest.Extra = new JObject
                {
                    ["smartAccount"] = new JObject
                    {
                        ["abiVersion"] = SmartAccountProtocol.ProtocolVersion,
                        ["profileParameterDigest"] = SmartAccountProtocol.ProfileDigestHex,
                    }
                };
            }
        }

        // ==================================================================== Storage & engine helpers

        private static bool TryRead(IReadOnlyStore snapshot, StorageKey key, out ReadOnlyMemory<byte> value)
        {
            if (snapshot.TryGet(key, out StorageItem? item) && item is not null)
            {
                value = item.Value;
                return true;
            }
            value = default;
            return false;
        }

        private static void Write(ApplicationEngine engine, StorageKey key, byte[] value)
        {
            int chargeableSize = engine.CalculateChargableSize(key, value, null, out StorageItem? item);
            if (item is null) chargeableSize += sizeof(int);
            engine.AddRequiredStorageFee(chargeableSize);
            if (item is null)
                engine.SnapshotCache.Add(key, new StorageItem(value));
            else
                engine.SnapshotCache.GetAndChange(key)!.Value = value;
        }

        private static void Delete(ApplicationEngine engine, StorageKey key)
        {
            engine.SnapshotCache.Delete(key);
        }

        private static uint CurrentHeight(ApplicationEngine engine) =>
            engine.PersistingBlock?.Index ?? ContractManagement.NextBlockIndex(engine.SnapshotCache);

        private static void RequireApplication(ApplicationEngine engine)
        {
            if (engine.Trigger != TriggerType.Application)
                throw new InvalidOperationException($"{SmartAccountProtocol.ErrorUnauthorized} Method requires Application trigger.");
        }

        private static void RequirePostQuantum(ApplicationEngine engine)
        {
            if (!engine.ProtocolSettings.IsSmartAccountEnabled(CurrentHeight(engine)))
                throw new InvalidOperationException($"{SmartAccountProtocol.ErrorProtocolVersion} SmartAccount is not active.");
        }

        private static void Require(bool condition, string error)
        {
            if (!condition) throw new InvalidOperationException(error);
        }

        private void Notify(ApplicationEngine engine, string name, params StackItem[] fields) =>
            engine.SendNotification(Hash, name, new Array(fields));

        private AccountControlRecord? TryControl(IReadOnlyStore snapshot, UInt160 accountId) =>
            TryRead(snapshot, CreateStorageKey(SmartAccountProtocol.PrefixAccountControl, accountId), out var raw)
                ? SmartAccountRecordCodec.DecodeControl(raw)
                : null;

        private void SaveControl(ApplicationEngine engine, UInt160 accountId, AccountControlRecord control) =>
            Write(engine, CreateStorageKey(SmartAccountProtocol.PrefixAccountControl, accountId),
                SmartAccountRecordCodec.EncodeControl(control));

        internal static bool AccountExists(IReadOnlyStore snapshot, UInt160 accountId)
        {
            int id = NativeContract.SmartAccount.Id;
            UInt160 proxy = SmartAccountProtocol.GetAccountAddress(accountId);
            return snapshot.Contains(StorageKey.Create(id, SmartAccountProtocol.PrefixAccountControl, accountId))
                || snapshot.Contains(StorageKey.Create(id, SmartAccountProtocol.PrefixProxyIndex, proxy))
                || NativeContract.ContractManagement.GetContract(snapshot, proxy) is not null;
        }

        private ThresholdRosterRecord? TryRoster(IReadOnlyStore snapshot, UInt160 accountId) =>
            TryRead(snapshot, CreateStorageKey(SmartAccountProtocol.PrefixThresholdRoster, accountId), out var raw)
                ? SmartAccountRecordCodec.DecodeRoster(raw)
                : null;

        private PendingThresholdRecord? TryProposal(IReadOnlyStore snapshot, UInt160 accountId) =>
            TryRead(snapshot, CreateStorageKey(SmartAccountProtocol.PrefixPendingThreshold, accountId), out var raw)
                ? SmartAccountRecordCodec.DecodeProposal(raw)
                : null;

        private ThresholdRosterRecord? TryGuardians(IReadOnlyStore snapshot, UInt160 accountId) =>
            TryRead(snapshot, CreateStorageKey(SmartAccountProtocol.PrefixGuardianRoster, accountId), out var raw)
                ? SmartAccountRecordCodec.DecodeRoster(raw)
                : null;

        private PendingRecoveryRecord? TryRecovery(IReadOnlyStore snapshot, UInt160 accountId) =>
            TryRead(snapshot, CreateStorageKey(SmartAccountProtocol.PrefixPendingRecovery, accountId), out var raw)
                ? SmartAccountRecordCodec.DecodePendingRecovery(raw)
                : null;

        private ReadOnlySpan<byte> TryProposalRid(ApplicationEngine engine, UInt160 accountId, out StorageKey key)
        {
            key = CreateStorageKey(SmartAccountProtocol.PrefixPendingThreshold, accountId);
            return TryRead(engine.SnapshotCache, key, out var raw) ? SmartAccountRecordCodec.ReadProposalRid(raw.Span) : default;
        }

        private ReadOnlySpan<byte> TryRecoveryRid(ApplicationEngine engine, UInt160 accountId, out StorageKey key)
        {
            key = CreateStorageKey(SmartAccountProtocol.PrefixPendingRecovery, accountId);
            return TryRead(engine.SnapshotCache, key, out var raw) ? SmartAccountRecordCodec.ReadRecoveryRid(raw.Span) : default;
        }

        private void CancelStalePendingThreshold(ApplicationEngine engine, UInt160 accountId)
        {
            var rid = TryProposalRid(engine, accountId, out var key);
            ClearPending(engine, accountId, rid, key, SmartAccountProtocol.EventThresholdCancelled);
        }

        private void CancelStalePendingRecovery(ApplicationEngine engine, UInt160 accountId)
        {
            var rid = TryRecoveryRid(engine, accountId, out var key);
            ClearPending(engine, accountId, rid, key, SmartAccountProtocol.EventRecoveryCancelled);
        }

        private void ClearPending(ApplicationEngine engine, UInt160 accountId, ReadOnlySpan<byte> rid, StorageKey key, string eventName)
        {
            if (rid.IsEmpty) return;
            byte[] cancelled = rid.ToArray();
            Delete(engine, key);
            Notify(engine, eventName, accountId.ToArray(), cancelled);
        }

        private static StorageKey SessionStorageKey(UInt160 accountId, ReadOnlySpan<byte> sessionKeyHash)
        {
            Span<byte> suffix = stackalloc byte[UInt160.Length + SmartAccountProtocol.KeyHashSize];
            accountId.GetSpan().CopyTo(suffix);
            sessionKeyHash.CopyTo(suffix[UInt160.Length..]);
            return StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixSessionKey, suffix);
        }

        internal bool IsRegisteredProxyAddress(IReadOnlyStore snapshot, UInt160 proxy) =>
            snapshot.Contains(CreateStorageKey(SmartAccountProtocol.PrefixProxyIndex, proxy));

        // ==================================================================== Shared Key Registry (0x60)

        // The descriptor validates the stored encoding. Each caller checks eligibility at its own height.
        internal static bool TryResolveRegisteredKey(IReadOnlyStore snapshot, ReadOnlySpan<byte> keyHash,
            out CryptoLib.SignatureSchemeInfo info, out ReadOnlyMemory<byte> publicKey)
        {
            info = default;
            publicKey = default;
            if (keyHash.Length != CryptoLib.KeyHashSize) return false;
            if (!TryRead(snapshot, StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixKeyRegistry, keyHash), out ReadOnlyMemory<byte> value))
                return false;
            if (value.Length < 2)
                throw new FormatException(SmartAccountProtocol.ErrorKeyRegistryMalformed);
            if (!CryptoLib.TryGetScheme(value.Span[0], out info)
                || info.PublicKeySize is not { } pkLen
                || value.Length != 1 + pkLen)
            {
                throw new FormatException(SmartAccountProtocol.ErrorKeyRegistryMalformed);
            }
            Span<byte> actualHash = stackalloc byte[CryptoLib.KeyHashSize];
            System.Security.Cryptography.SHA256.HashData(value.Span, actualHash);
            if (!actualHash.SequenceEqual(keyHash))
                throw new FormatException(SmartAccountProtocol.ErrorKeyRegistryMalformed);
            publicKey = value[1..]; // Borrow only for this snapshot. Copy at the VM boundary.
            return true;
        }

        /// <summary>
        /// Idempotently writes <c>0x60 || keyHash32 -> U8(schemeId) || publicKey</c>.
        /// Database key = 4 B contractId + 1 B prefix + 32 B keyHash = 37 B; total bill = (37 + 1 + len(pk)) * StoragePrice.
        /// </summary>
        internal static byte[] EnsureRegistered(ApplicationEngine engine, BigInteger schemeId, byte[] publicKey)
        {
            if (!CryptoLib.TryGetScheme(schemeId, out CryptoLib.SignatureSchemeInfo info)
                || info.PublicKeySize is not { } pkLen)
                throw new ArgumentException(CryptoLib.ErrorSchemeInvalid);
            if (CryptoLib.GetVisibleSchemeStatus(engine, info) != SignatureSchemeStatus.Active)
                throw new InvalidOperationException($"{SmartAccountProtocol.ErrorSchemeUnavailable} Scheme {info.Id} is not Active.");
            if (publicKey is null || publicKey.Length != pkLen)
                throw new ArgumentException(CryptoLib.ErrorKeySizeMismatch);
            if (!CryptoLib.ValidatePublicKeyFormat(info, publicKey))
                throw new ArgumentException(SmartAccountProtocol.ErrorKeyFormatInvalid);

            byte[] keyHash = CryptoLib.ComputeKeyHash(info.Id, publicKey);
            return PersistVerifiedKey(engine, info.Id, publicKey, keyHash);
        }

        private static byte[] PersistVerifiedKey(ApplicationEngine engine, byte schemeId, ReadOnlySpan<byte> publicKey, byte[] keyHash)
        {
            if (TryResolveRegisteredKey(engine.SnapshotCache, keyHash, out var existingScheme, out var existingPk))
            {
                if (existingScheme.Id != schemeId || !existingPk.Span.SequenceEqual(publicKey))
                    throw new InvalidOperationException(SmartAccountProtocol.ErrorKeyRegistryConflict);
                return keyHash;
            }

            byte[] record = new byte[1 + publicKey.Length];
            record[0] = schemeId;
            publicKey.CopyTo(record.AsSpan(1));
            Write(engine, StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixKeyRegistry, keyHash), record);
            engine.SendNotification(NativeContract.SmartAccount.Hash, SmartAccountProtocol.EventKeyRegistered,
                new Array([keyHash, (BigInteger)schemeId]));
            return keyHash;
        }

        [ContractMethod(Hardfork.HF_PostQuantum, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.States | CallFlags.AllowNotify)]
        private byte[] RegisterKey(ApplicationEngine engine, BigInteger schemeId, byte[] publicKey)
        {
            RequireApplication(engine);
            RequirePostQuantum(engine);
            return EnsureRegistered(engine, schemeId, publicKey);
        }

        [ContractMethod(Hardfork.HF_PostQuantum, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadStates)]
        private Array? GetKey(IReadOnlyStore snapshot, byte[] keyHash)
        {
            if (keyHash is null || !TryResolveRegisteredKey(snapshot, keyHash, out var scheme, out var publicKey))
                return null;
            return new Array([(BigInteger)scheme.Id, publicKey.ToArray()]);
        }

        [ContractMethod(Hardfork.HF_PostQuantum, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadStates)]
        private Array? GetSchemeInfo(ApplicationEngine engine, BigInteger schemeId)
            => CryptoLib.BuildSchemeInfo(engine, schemeId);

        // ==================================================================== Protocol & account queries (REQ-SA-ABI-007)

        /// <summary>
        /// Unified discovery tuple (9 elements):
        /// <c>[1, networkMagic, genesisHash, core20, profileDigest, activationHeight, schemeStatuses, storagePrice, baseCpuUnits]</c>.
        /// </summary>
        [ContractMethod(Hardfork.HF_PostQuantum, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadStates)]
        private Array GetProtocolInfo(ApplicationEngine engine)
        {
            RequirePostQuantum(engine);
            if (!engine.ProtocolSettings.TryGetSmartAccountActivationHeight(out uint saHeight))
                throw new InvalidOperationException($"{SmartAccountProtocol.ErrorProtocolVersion} HF_PostQuantum is not configured.");

            byte[] genesisHash = (NativeContract.Ledger.GetBlockHash(engine.SnapshotCache, 0) ?? UInt256.Zero).ToArray();
            var statuses = new Array();
            foreach (CryptoLib.SignatureSchemeInfo scheme in CryptoLib.RegisteredSchemes)
            {
                if (CryptoLib.GetVisibleSchemeStatus(engine, scheme) is { } status)
                    statuses.Add(new Array([(BigInteger)scheme.Id, (BigInteger)(byte)status]));
            }

            return new Array([
                (BigInteger)SmartAccountProtocol.ProtocolVersion,
                (BigInteger)engine.ProtocolSettings.Network,
                genesisHash,
                Hash.ToArray(),
                SmartAccountProtocol.ProfileDigestBytes,
                (BigInteger)saHeight,
                statuses,
                (BigInteger)NativeContract.Policy.GetStoragePrice(engine.SnapshotCache),
                (BigInteger)BaseCpuFee,
            ]);
        }

        [ContractMethod(Hardfork.HF_PostQuantum, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadStates)]
        public UInt160 GetAccountAddress(UInt160 accountId)
        {
            SmartAccountProtocol.RequireNonZeroAccountId(accountId);
            return SmartAccountProtocol.GetAccountAddress(accountId);
        }

        /// <summary>
        /// Single-call full state snapshot (10 elements):
        /// <c>[exists, custodySchemeId, custodyKeyHash, mode, epoch, rosterGen, thresholdM, members, pendingChange, sessionEpoch]</c>.
        /// </summary>
        [ContractMethod(Hardfork.HF_PostQuantum, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadStates)]
        private Array GetAccount(ApplicationEngine engine, UInt160 accountId)
        {
            SmartAccountProtocol.RequireNonZeroAccountId(accountId);
            AccountControlRecord? control = TryControl(engine.SnapshotCache, accountId);
            if (control is null)
            {
                return new Array([
                    false,
                    BigInteger.Zero,
                    ByteString.Empty,
                    BigInteger.Zero,
                    BigInteger.Zero,
                    BigInteger.Zero,
                    BigInteger.Zero,
                    new Array(),
                    StackItem.Null,
                    BigInteger.Zero,
                ]);
            }

            ThresholdRosterRecord? roster = control.Mode == SmartAccountProtocol.ModeThreshold
                ? TryRoster(engine.SnapshotCache, accountId)
                : null;
            PendingThresholdRecord? pending = TryProposal(engine.SnapshotCache, accountId);

            Array membersArray = new();
            if (roster is not null)
            {
                foreach (byte[] m in roster.Members) membersArray.Add(m);
            }

            StackItem pendingItem = StackItem.Null;
            if (pending is not null)
            {
                Array pendingMembers = new();
                foreach (byte[] m in pending.Members) pendingMembers.Add(m);
                pendingItem = new Array([
                    pending.Rid,
                    new BigInteger(pending.ReadyHeight),
                    new BigInteger(pending.EndHeight),
                    new BigInteger(pending.Epoch),
                    new BigInteger(pending.RosterGen),
                    (BigInteger)pending.ThresholdM,
                    pendingMembers,
                ]);
            }

            return new Array([
                true,
                (BigInteger)control.CustodySchemeId,
                control.CustodyKeyHash,
                (BigInteger)control.Mode,
                new BigInteger(control.AuthorityEpoch),
                new BigInteger(control.RosterGen),
                roster is not null ? (BigInteger)roster.ThresholdM : BigInteger.Zero,
                membersArray,
                pendingItem,
                new BigInteger(control.SessionEpoch),
            ]);
        }

        // ==================================================================== Account creation (bootstrapAccount)

        /// <summary>
        /// Entry-frame zero-prerequisite account creation (REQ-SA-ABI-003).
        /// Independently re-verifies the <c>0x01</c> or <c>0x04</c> witness slot &amp; <c>DsaTx(0, 0, tx.Hash)</c> before any state write.
        /// Additional Neo N3 calls may follow the bootstrap prefix in <c>tx.Script</c>.
        /// </summary>
        [ContractMethod(Hardfork.HF_PostQuantum, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
        private void BootstrapAccount(ApplicationEngine engine, UInt160 accountId)
        {
            RequireApplication(engine);
            RequirePostQuantum(engine);
            SmartAccountProtocol.RequireNonZeroAccountId(accountId);
            Require(ReferenceEquals(engine.CurrentContext!.GetState<ExecutionContextState>().CallingContext,
                engine.EntryContext), SmartAccountProtocol.ErrorUnauthorized);

            if (engine.ScriptContainer is not Transaction tx)
                throw new InvalidOperationException($"{SmartAccountProtocol.ErrorUnauthorized} Requires Transaction container.");

            Require(SmartAccountProtocol.TryReadBootstrapPrefix(tx.Script, out UInt160 scriptAccount) && scriptAccount == accountId,
                $"{SmartAccountProtocol.ErrorProofMalformed} Transaction script must start with canonical bootstrapAccount prefix.");

            UInt160 proxy = SmartAccountProtocol.GetAccountAddress(accountId);
            Require(!AccountExists(engine.SnapshotCache, accountId), SmartAccountProtocol.ErrorAccountExists);

            // Locate the proxy signer & extract its genesis proof from Witness.InvocationScript
            int slot = FindProxySignerSlot(tx, proxy, accountId);
            Require(slot >= 0, $"{SmartAccountProtocol.ErrorUnauthorized} Missing proxy signer or script mismatch.");

            Require(TryReadProxyProof(tx, slot, out var proofBlob), SmartAccountProtocol.ErrorProofMalformed);
            if (proofBlob.Span[0] == SmartAccountProtocol.ProofTagBootstrapThreshold)
            {
                Require(SmartAccountProtocol.TryParseBootstrapThresholdProof(
                        proofBlob, engine.ProtocolSettings, CurrentHeight(engine),
                        out byte m,
                        out byte[][] sortedKeyHashes,
                        out SmartAccountProtocol.BootstrapThresholdMember[] members,
                        out _),
                    SmartAccountProtocol.ErrorProofMalformed);
                Require(SmartAccountProtocol.ComputeThresholdGenesisAccountId(m, sortedKeyHashes, out byte[] genesisRid) == accountId,
                    SmartAccountProtocol.ErrorAccountIdInvalid);

                if (GenesisRosterError(engine, m, members) is { } error)
                    throw new InvalidOperationException(error);
                Require(VerifyGenesisSigners(members, TransactionDigest(engine, tx, accountId, null), engine),
                    SmartAccountProtocol.ErrorSignatureInvalid);

                foreach (var member in members)
                    PersistVerifiedKey(engine, member.SchemeId, member.PublicKey.Span, member.KeyHash);

                var controlTh = new AccountControlRecord(
                    members[0].SchemeId, sortedKeyHashes[0], SmartAccountProtocol.ModeThreshold, 1UL, 1UL, 0UL, 0UL);
                SaveRoster(engine, CreateStorageKey(SmartAccountProtocol.PrefixThresholdRoster, accountId), m, sortedKeyHashes);
                CommitGenesis(engine, accountId, proxy, controlTh);
                Notify(engine, SmartAccountProtocol.EventThresholdApplied,
                    accountId.ToArray(), genesisRid, BigInteger.One, BigInteger.One, (BigInteger)m);
                return;
            }

            Require(SmartAccountProtocol.TryParseBootstrapProof(proofBlob.Span,
                    out var scheme, out ReadOnlySpan<byte> publicKey, out ReadOnlySpan<byte> rawSig),
                SmartAccountProtocol.ErrorProofMalformed);
            Require(CryptoLib.GetVisibleSchemeStatus(engine, scheme) == SignatureSchemeStatus.Active,
                SmartAccountProtocol.ErrorSchemeUnavailable);

            byte[] keyHash = CryptoLib.ComputeKeyHash(scheme.Id, publicKey);
            Require(SmartAccountProtocol.GetAccountIdFromKeyHash(keyHash) == accountId,
                SmartAccountProtocol.ErrorAccountIdInvalid);
            Require(CryptoLib.ValidatePublicKeyFormat(scheme, publicKey), SmartAccountProtocol.ErrorKeyFormatInvalid);

            byte[] digest = TransactionDigest(engine, tx, accountId, null);
            engine.AddNativeCpuFee(scheme.VerificationCpuUnits ?? 0L);
            Require(CryptoLib.VerifySchemeSignature(scheme, digest, publicKey, rawSig),
                SmartAccountProtocol.ErrorSignatureInvalid);

            byte[] registeredHash = PersistVerifiedKey(engine, scheme.Id, publicKey, keyHash);
            var control = new AccountControlRecord(scheme.Id, registeredHash, SmartAccountProtocol.ModeSingleKey, 1UL, 0UL, 0UL, 0UL);
            CommitGenesis(engine, accountId, proxy, control);
        }

        private void CommitGenesis(ApplicationEngine engine, UInt160 accountId, UInt160 proxy, AccountControlRecord control)
        {
            SaveControl(engine, accountId, control);
            Write(engine, CreateStorageKey(SmartAccountProtocol.PrefixProxyIndex, proxy), accountId.ToArray());
            Notify(engine, SmartAccountProtocol.EventAccountCreated,
                accountId.ToArray(), proxy.ToArray(), (BigInteger)control.CustodySchemeId, control.CustodyKeyHash);
        }

        // ==================================================================== Witness verification (TriggerType.Verification)

        /// <summary>
        /// Stateless witness entrypoint called exclusively by the 60-byte <c>proxyScript</c> in
        /// <see cref="TriggerType.Verification"/> (REQ-SA-ABI-004).
        /// </summary>
        [ContractMethod(Hardfork.HF_PostQuantum, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadOnly)]
        private bool Verify(ApplicationEngine engine, UInt160 accountId, byte[] proof)
        {
            RequirePostQuantum(engine);
            SmartAccountProtocol.RequireNonZeroAccountId(accountId);
            if (engine.Trigger != TriggerType.Verification)
                throw new InvalidOperationException($"{SmartAccountProtocol.ErrorUnauthorized} verify requires Verification trigger.");
            if (engine.ScriptContainer is not Transaction tx)
                throw new InvalidOperationException($"{SmartAccountProtocol.ErrorUnauthorized} verify requires Transaction container.");

            UInt160 proxy = SmartAccountProtocol.GetAccountAddress(accountId);
            if (engine.CallingScriptHash != proxy || engine.EntryScriptHash != proxy)
                throw new InvalidOperationException($"{SmartAccountProtocol.ErrorUnauthorized} Caller/Entry must be the account proxy.");

#if SMARTACCOUNT_PAYMASTER
            // Sponsorship exists only in Verification. The live CheckWitness and message paths
            // continue to recognize exactly the original account proofs.
            if (proof is [ProofTagFee])
                return TryGetSponsorship(engine.ProtocolSettings, engine.SnapshotCache, CurrentHeight(engine), tx,
                    out var claim) && claim.SponsorId == accountId;
#endif
            return VerifyProof(engine, tx, accountId, proof, proxy, live: null);
        }

        [ContractMethod(Hardfork.HF_PostQuantum, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadStates)]
        private bool VerifyMessage(ApplicationEngine engine, UInt160 accountId, byte[] appDomain, byte[] payloadHash, byte[] proof)
        {
            RequirePostQuantum(engine);
            SmartAccountProtocol.RequireNonZeroAccountId(accountId);
            if (appDomain is null || appDomain.Length == 0 || appDomain.Length > SmartAccountProtocol.AppDomainMaxBytes)
                return false;
            if (payloadHash is null || payloadHash.Length != SmartAccountProtocol.KeyHashSize)
                return false;
            AccountControlRecord? control = TryControl(engine.SnapshotCache, accountId);
            if (control is null)
                return false;

            try
            {
                byte[] digest = SmartAccountProtocol.ComputeMessageDigest(
                    engine.ProtocolSettings.Network, Hash, accountId, control.AuthorityEpoch, control.RosterGen,
                    appDomain, payloadHash);
                return TryAuthorizeAccount(engine, accountId, control, digest, proof);
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
