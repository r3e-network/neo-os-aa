// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.VM.Types;
using System;
using System.Numerics;
using Array = Neo.VM.Types.Array;

namespace Neo.SmartContract.Native
{
    public sealed partial class SmartAccount
    {
        private AccountControlRecord RequireManagedAccount(ApplicationEngine engine, UInt160 accountId)
        {
            RequireApplication(engine);
            RequirePostQuantum(engine);
            SmartAccountProtocol.RequireNonZeroAccountId(accountId);
            return TryControl(engine.SnapshotCache, accountId)
                ?? throw new InvalidOperationException(SmartAccountProtocol.ErrorAccountNotFound);
        }

        private static uint RequireExpiryBlock(BigInteger expiryBlock, uint height)
        {
            if (expiryBlock < 0 || expiryBlock > uint.MaxValue)
                throw new ArgumentException($"{SmartAccountProtocol.ErrorDeadlineExpired} expiryBlock must fit in UInt32.");
            uint expiry = (uint)expiryBlock;
            Require(height <= expiry, SmartAccountProtocol.ErrorDeadlineExpired);
            return expiry;
        }

        private byte[] AdminDigest(ApplicationEngine engine, UInt160 accountId, AccountControlRecord control,
            byte action, ReadOnlySpan<byte> payload) =>
            SmartAccountProtocol.ComputeAdminDigest(engine.ProtocolSettings.Network, Hash, accountId,
                control.AuthorityEpoch, control.RosterGen, action, payload);

        // Re-evaluate against current authority and scheme status at both proposal and application.
        private void RequireThresholdTarget(ApplicationEngine engine, UInt160 accountId, AccountControlRecord control,
            uint height, byte m, byte[][] targets)
        {
            if (m != 0)
            {
                Require(targets.Length >= m, SmartAccountProtocol.ErrorThresholdInvalid);
                var current = control.Mode == SmartAccountProtocol.ModeThreshold ? TryRoster(engine.SnapshotCache, accountId) : null;
                RequireRosterValidAndExpressible(engine, height, m, targets, current?.Members, SmartAccountProtocol.ErrorThresholdInvalid);
                return;
            }

            // Returning to one key must name the incumbent, even when the proposal is already stored.
            Require(control.Mode == SmartAccountProtocol.ModeThreshold && targets.Length == 1
                    && targets[0].AsSpan().SequenceEqual(control.CustodyKeyHash),
                SmartAccountProtocol.ErrorThresholdInvalid);
            Require(TryResolveRegisteredKey(engine.SnapshotCache, control.CustodyKeyHash, out var custody, out _)
                    && custody.Id == control.CustodySchemeId,
                SmartAccountProtocol.ErrorKeyHashMalformed);
            Require(CryptoLib.GetVisibleSchemeStatus(engine.ProtocolSettings, height, custody) is (SignatureSchemeStatus.Active or SignatureSchemeStatus.Retiring),
                SmartAccountProtocol.ErrorSchemeUnavailable);
        }

        private static void SaveRoster(ApplicationEngine engine, StorageKey key, byte m, byte[][] members)
        {
            if (m == 0)
                Delete(engine, key);
            else
                Write(engine, key, SmartAccountRecordCodec.EncodeRoster(new ThresholdRosterRecord(m, members)));
        }

        private bool TryAuthorizeAdmin(ApplicationEngine engine, UInt160 accountId, AccountControlRecord control,
            byte[] digest, byte[]? authProof)
        {
            if (authProof is null)
                return false;
            if (authProof.Length > 0)
                return TryAuthorizeAccount(engine, accountId, control, digest, authProof);

            // Witness-First native self-authentication fast-path:
            // Direct entry-frame call on the account's own signed Transaction witness, strictly excluding OracleResponse & 0x03 sessions.
            if (engine.Trigger != TriggerType.Application
                || engine.ScriptContainer is not Transaction tx
                || tx.GetAttribute<OracleResponse>() is not null)
                return false;
            if (!ReferenceEquals(engine.CurrentContext!.GetState<ExecutionContextState>().CallingContext, engine.EntryContext))
                return false;

            UInt160 proxy = SmartAccountProtocol.GetAccountAddress(accountId);
            int slot = FindProxySignerSlot(tx, proxy, accountId);
            if (!TryReadProxyProof(tx, slot, out var witnessBlob)) return false;

            byte tag = witnessBlob.Span[0];
            bool masterTagMatchesMode = control.Mode switch
            {
                SmartAccountProtocol.ModeSingleKey => tag is SmartAccountProtocol.ProofTagSingle or SmartAccountProtocol.ProofTagBootstrap,
                SmartAccountProtocol.ModeThreshold => tag is SmartAccountProtocol.ProofTagThreshold or SmartAccountProtocol.ProofTagBootstrapThreshold,
                _ => false,
            };
            if (!masterTagMatchesMode)
                return false;

            return VerifyProof(engine, tx, accountId, witnessBlob, proxy, new LiveWitness(slot, IsOracleResponse: false))
                && engine.CheckWitnessInternal(proxy);
        }

        private void RequireAuthorizeAdmin(ApplicationEngine engine, UInt160 accountId, AccountControlRecord control,
            byte[] digest, byte[]? authProof)
        {
            Require(TryAuthorizeAdmin(engine, accountId, control, digest, authProof),
                control.Mode == SmartAccountProtocol.ModeThreshold
                    ? SmartAccountProtocol.ErrorUnauthorized
                    : SmartAccountProtocol.ErrorSignatureInvalid);
        }

        // ==================================================================== Custody Rotation (REQ-SA-ABI-005)

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
        private void RotateCustody(ApplicationEngine engine, UInt160 accountId, BigInteger newSchemeId,
            byte[] newKeyHash, BigInteger expiryBlock, byte[] oldAuth, byte[] newSig)
        {
            var control = RequireManagedAccount(engine, accountId);
            uint expiry = RequireExpiryBlock(expiryBlock, CurrentHeight(engine));

            Require(newKeyHash is not null && newKeyHash.Length == SmartAccountProtocol.KeyHashSize
                    && !newKeyHash.AsSpan().SequenceEqual(control.CustodyKeyHash),
                SmartAccountProtocol.ErrorKeyHashMalformed);
            if (!CryptoLib.TryGetScheme(newSchemeId, out CryptoLib.SignatureSchemeInfo newInfo)
                || newInfo.SignatureSize is not { } newSigLen)
            {
                throw new InvalidOperationException(CryptoLib.ErrorSchemeInvalid);
            }
            Require(CryptoLib.GetVisibleSchemeStatus(engine, newInfo) == SignatureSchemeStatus.Active,
                SmartAccountProtocol.ErrorSchemeUnavailable);
            Require(newSig is not null && newSig.Length == newSigLen,
                SmartAccountProtocol.ErrorSignatureInvalid);

            Require(TryResolveRegisteredKey(engine.SnapshotCache, newKeyHash!, out var registered, out var newPk),
                SmartAccountProtocol.ErrorKeyHashMalformed);
            Require(registered.Id == newInfo.Id, SmartAccountProtocol.ErrorSchemeMismatch);

            byte[] payloadHash = SmartAccountProtocol.ComputeRotatePayloadHash(newInfo.Id, newKeyHash!, expiry);
            byte[] digest = AdminDigest(engine, accountId, control,
                SmartAccountProtocol.AdminActionRotate, payloadHash);

            RequireAuthorizeAdmin(engine, accountId, control, digest, oldAuth);

            engine.AddNativeCpuFee(newInfo.VerificationCpuUnits ?? 0L);
            Require(CryptoLib.VerifySchemeSignature(newInfo, digest, newPk.Span, newSig),
                SmartAccountProtocol.ErrorSignatureInvalid);

            control.CustodySchemeId = newInfo.Id;
            control.CustodyKeyHash = newKeyHash!;
            control.AuthorityEpoch = checked(control.AuthorityEpoch + 1);
            SaveControl(engine, accountId, control);

            CancelStalePendingThreshold(engine, accountId);
            CancelStalePendingRecovery(engine, accountId);

            Notify(engine, SmartAccountProtocol.EventCustodyRotated,
                accountId.ToArray(), (BigInteger)newInfo.Id, newKeyHash!, new BigInteger(control.AuthorityEpoch));
        }

        // ==================================================================== 3-Step Built-in M-of-N Threshold (REQ-SA-ABI-006)

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
        private byte[] ProposeThreshold(ApplicationEngine engine, UInt160 accountId, BigInteger expiryBlock,
            BigInteger thresholdM, Array members, byte[] authProof)
        {
            var control = RequireManagedAccount(engine, accountId);

            uint height = CurrentHeight(engine);
            uint expiry = RequireExpiryBlock(expiryBlock, height);

            Require(thresholdM >= 0 && thresholdM <= SmartAccountProtocol.ThresholdRosterMax,
                SmartAccountProtocol.ErrorThresholdInvalid);
            byte m = (byte)thresholdM;
            byte[][] memberList = members is null ? [] : SmartAccountRecordCodec.ReadMemberArray(members, 0, SmartAccountProtocol.ThresholdRosterMax);

            RequireThresholdTarget(engine, accountId, control, height, m, memberList);

            byte[] payloadHash = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(expiry, m, memberList);
            byte[] rid = AdminDigest(engine, accountId, control,
                SmartAccountProtocol.AdminActionProposeThreshold, payloadHash);

            var staleRid = TryProposalRid(engine, accountId, out var key);
            Require(!staleRid.SequenceEqual(rid), SmartAccountProtocol.ErrorProposalMismatch);

            RequireAuthorizeAdmin(engine, accountId, control, rid, authProof);
            if (!staleRid.IsEmpty)
            {
                Notify(engine, SmartAccountProtocol.EventThresholdCancelled, accountId.ToArray(), staleRid.ToArray());
                control.RosterGen = checked(control.RosterGen + 1);
                SaveControl(engine, accountId, control);
            }

            var (readyHeight, endHeight) = SmartAccountProtocol.ComputeTimelockWindow(height,
                SmartAccountProtocol.ThresholdDelayBlocks, SmartAccountProtocol.ThresholdWindowBlocks, ReadBlockInterval(engine));

            var proposal = new PendingThresholdRecord(rid, readyHeight, endHeight, control.AuthorityEpoch, control.RosterGen, m, memberList);
            Write(engine, key, SmartAccountRecordCodec.EncodeProposal(proposal));

            Notify(engine, SmartAccountProtocol.EventThresholdProposed,
                accountId.ToArray(), rid, new BigInteger(readyHeight), new BigInteger(endHeight));
            return rid;
        }

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
        private void ApplyThreshold(ApplicationEngine engine, UInt160 accountId)
        {
            var control = RequireManagedAccount(engine, accountId);
            PendingThresholdRecord proposal = TryProposal(engine.SnapshotCache, accountId)
                ?? throw new InvalidOperationException(SmartAccountProtocol.ErrorProposalNotFound);

            uint height = CurrentHeight(engine);
            Require(height >= proposal.ReadyHeight && height <= proposal.EndHeight,
                SmartAccountProtocol.ErrorProposalWindowInvalid);
            Require(proposal.Epoch == control.AuthorityEpoch && proposal.RosterGen == control.RosterGen,
                SmartAccountProtocol.ErrorProposalMismatch);

            RequireThresholdTarget(engine, accountId, control, height, proposal.ThresholdM, proposal.Members);
            SaveRoster(engine, CreateStorageKey(SmartAccountProtocol.PrefixThresholdRoster, accountId),
                proposal.ThresholdM, proposal.Members);
            control.Mode = proposal.ThresholdM == 0 ? SmartAccountProtocol.ModeSingleKey : SmartAccountProtocol.ModeThreshold;

            control.RosterGen = checked(control.RosterGen + 1);
            control.AuthorityEpoch = checked(control.AuthorityEpoch + 1);
            SaveControl(engine, accountId, control);
            Delete(engine, CreateStorageKey(SmartAccountProtocol.PrefixPendingThreshold, accountId));
            CancelStalePendingRecovery(engine, accountId);

            Notify(engine, SmartAccountProtocol.EventThresholdApplied,
                accountId.ToArray(), proposal.Rid, new BigInteger(control.AuthorityEpoch),
                new BigInteger(control.RosterGen), (BigInteger)proposal.ThresholdM);
        }

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
        private void CancelThreshold(ApplicationEngine engine, UInt160 accountId, byte[] rid, byte[] authProof)
        {
            var control = RequireManagedAccount(engine, accountId);
            var pendingRid = TryProposalRid(engine, accountId, out var key);
            Require(!pendingRid.IsEmpty, SmartAccountProtocol.ErrorProposalNotFound);
            Require(pendingRid.SequenceEqual(rid), SmartAccountProtocol.ErrorProposalMismatch);

            byte[] digest = AdminDigest(engine, accountId, control,
                SmartAccountProtocol.AdminActionCancelThreshold, rid);

            RequireAuthorizeAdmin(engine, accountId, control, digest, authProof);

            Delete(engine, key);
            control.RosterGen = checked(control.RosterGen + 1);
            SaveControl(engine, accountId, control);
            Notify(engine, SmartAccountProtocol.EventThresholdCancelled, accountId.ToArray(), rid);
        }

        // ==================================================================== Three-Mode AI-Agent Session Keys (0x59)

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
        private void GrantSessionKey(ApplicationEngine engine, UInt160 accountId, byte[] sessionKeyHash,
            BigInteger scopeMode, UInt160 allowedContract, BigInteger validUntilBlock, BigInteger maxFeePerTx,
            byte[] callConstraint, BigInteger expiryBlock, byte[] authProof)
        {
            var control = RequireManagedAccount(engine, accountId);

            uint height = CurrentHeight(engine);
            uint expiry = RequireExpiryBlock(expiryBlock, height);

            Require(scopeMode == SmartAccountProtocol.SessionScopeDirectContract
                    || scopeMode == SmartAccountProtocol.SessionScopeCalledByGuard
                    || scopeMode == SmartAccountProtocol.SessionScopeBoundCall,
                SmartAccountProtocol.ErrorSessionScopeInvalid);
            byte modeByte = (byte)scopeMode;
            bool bound = modeByte == SmartAccountProtocol.SessionScopeBoundCall;

            UInt160 proxy = SmartAccountProtocol.GetAccountAddress(accountId);
            Require(allowedContract is not null && allowedContract != UInt160.Zero
                    && allowedContract != Hash && allowedContract != proxy,
                SmartAccountProtocol.ErrorSessionScopeInvalid);

            // A bound call always carries its constraint; the other two modes never do.
            Require(bound ? callConstraint is { Length: > 0 } : callConstraint is null or { Length: 0 },
                SmartAccountProtocol.ErrorSessionScopeInvalid);
            if (bound)
                Require(TryReadCallConstraint(engine.SnapshotCache, allowedContract!, callConstraint!, out _),
                    SmartAccountProtocol.ErrorSessionScopeInvalid);

            if (validUntilBlock <= height || validUntilBlock > uint.MaxValue)
                throw new ArgumentException($"{SmartAccountProtocol.ErrorDeadlineExpired} validUntilBlock must exceed current height.");
            uint sessionExpiry = (uint)validUntilBlock;

            Require(maxFeePerTx > 0 && maxFeePerTx <= long.MaxValue, SmartAccountProtocol.ErrorSessionFeeExceeded);
            ulong feeCap = (ulong)maxFeePerTx;

            CryptoLib.SignatureSchemeInfo sessionScheme = default;
            Require(sessionKeyHash is not null && sessionKeyHash.Length == SmartAccountProtocol.KeyHashSize
                    && TryResolveRegisteredKey(engine.SnapshotCache, sessionKeyHash, out sessionScheme, out _),
                SmartAccountProtocol.ErrorKeyHashMalformed);
            Require(CryptoLib.GetVisibleSchemeStatus(engine, sessionScheme) == SignatureSchemeStatus.Active,
                SmartAccountProtocol.ErrorSchemeUnavailable);

            StorageKey sessionStorageKey = SessionStorageKey(accountId, sessionKeyHash!);
            if (TryRead(engine.SnapshotCache, sessionStorageKey, out var existingSessionRaw)
                && SmartAccountRecordCodec.IsCurrentSessionSlot(existingSessionRaw, control, out _))
                throw new InvalidOperationException(SmartAccountProtocol.ErrorUnauthorized);

            byte[] payloadHash = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                sessionKeyHash!, modeByte, allowedContract!, sessionExpiry, feeCap, expiry, control.SessionEpoch,
                bound ? callConstraint.AsSpan() : default);
            byte[] digest = AdminDigest(engine, accountId, control,
                SmartAccountProtocol.AdminActionGrantSession, payloadHash);
            RequireAuthorizeAdmin(engine, accountId, control, digest, authProof);

            var session = new SessionKeyRecord(
                modeByte, sessionExpiry, allowedContract!, feeCap,
                control.AuthorityEpoch, control.RosterGen, control.SessionEpoch,
                bound ? callConstraint.AsMemory() : default);
            Write(engine, sessionStorageKey, SmartAccountRecordCodec.EncodeSession(session));

            Notify(engine, SmartAccountProtocol.EventSessionKeyGranted,
                accountId.ToArray(), sessionKeyHash!, (BigInteger)modeByte,
                allowedContract!.ToArray(), new BigInteger(sessionExpiry), new BigInteger(feeCap));
        }

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
        private void RevokeSessionKey(ApplicationEngine engine, UInt160 accountId, byte[] sessionKeyHash,
            BigInteger expiryBlock, byte[] authProof)
        {
            var control = RequireManagedAccount(engine, accountId);

            uint expiry = RequireExpiryBlock(expiryBlock, CurrentHeight(engine));
            Require(sessionKeyHash is not null && sessionKeyHash.Length == SmartAccountProtocol.KeyHashSize,
                SmartAccountProtocol.ErrorKeyHashMalformed);

            StorageKey storageKey = SessionStorageKey(accountId, sessionKeyHash!);
            Require(TryRead(engine.SnapshotCache, storageKey, out var raw)
                && SmartAccountRecordCodec.IsCurrentSessionSlot(raw, control, out bool revoked) && !revoked,
                SmartAccountProtocol.ErrorSessionNotFound);

            byte[] payloadHash = SmartAccountProtocol.ComputeRevokeSessionPayloadHash(sessionKeyHash!, expiry);
            byte[] digest = AdminDigest(engine, accountId, control,
                SmartAccountProtocol.AdminActionRevokeSession, payloadHash);
            RequireAuthorizeAdmin(engine, accountId, control, digest, authProof);

            Write(engine, storageKey, SmartAccountRecordCodec.EncodeRevokedSessionTombstone(
                control.AuthorityEpoch, control.RosterGen, control.SessionEpoch));
            Notify(engine, SmartAccountProtocol.EventSessionKeyRevoked, accountId.ToArray(), sessionKeyHash!);
        }

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
        private void RevokeAllSessions(ApplicationEngine engine, UInt160 accountId, BigInteger expiryBlock, byte[] authProof)
        {
            var control = RequireManagedAccount(engine, accountId);

            uint expiry = RequireExpiryBlock(expiryBlock, CurrentHeight(engine));

            byte[] payloadHash = SmartAccountProtocol.ComputeRevokeAllSessionsPayloadHash(expiry, control.SessionEpoch);
            byte[] digest = AdminDigest(engine, accountId, control,
                SmartAccountProtocol.AdminActionRevokeAllSessions, payloadHash);
            RequireAuthorizeAdmin(engine, accountId, control, digest, authProof);

            control.SessionEpoch = checked(control.SessionEpoch + 1);
            SaveControl(engine, accountId, control);
            Notify(engine, SmartAccountProtocol.EventAllSessionsRevoked,
                accountId.ToArray(), new BigInteger(control.SessionEpoch));
        }

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadStates)]
        private Array? GetSessionKey(IReadOnlyStore snapshot, UInt160 accountId, byte[] sessionKeyHash)
        {
            SmartAccountProtocol.RequireNonZeroAccountId(accountId);
            if (!TryReadCurrentSession(snapshot, accountId, sessionKeyHash, out SessionKeyRecord session))
                return null;
            return new Array([
                new BigInteger(session.ValidUntilBlock),
                session.AllowedContract.ToArray(),
                new BigInteger(session.Epoch),
                new BigInteger(session.RosterGen),
                (BigInteger)session.ScopeMode,
                new BigInteger(session.MaxFeePerTx),
                new BigInteger(session.SessionEpoch),
                session.CallConstraint.ToArray(),
            ]);
        }

        // ==================================================================== Native Non-Reentrant Social Recovery (0x5A / 0x5B)

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
        private void SetGuardians(ApplicationEngine engine, UInt160 accountId, BigInteger expiryBlock,
            BigInteger thresholdM, Array guardians, byte[] authProof)
        {
            var control = RequireManagedAccount(engine, accountId);

            uint height = CurrentHeight(engine);
            uint expiry = RequireExpiryBlock(expiryBlock, height);

            Require(thresholdM >= 0 && thresholdM <= SmartAccountProtocol.GuardianRosterMax,
                SmartAccountProtocol.ErrorGuardianInvalid);
            byte m = (byte)thresholdM;
            byte[][] guardianList = guardians is null
                ? []
                : SmartAccountRecordCodec.ReadMemberArray(guardians, 0, SmartAccountProtocol.GuardianRosterMax);

            ThresholdRosterRecord? existing = TryGuardians(engine.SnapshotCache, accountId);
            if (m == 0)
            {
                Require(guardianList.Length == 0, SmartAccountProtocol.ErrorGuardianInvalid);
            }
            else
            {
                Require(guardianList.Length >= m && guardianList.Length <= SmartAccountProtocol.GuardianRosterMax,
                    SmartAccountProtocol.ErrorGuardianInvalid);
                RequireRosterValidAndExpressible(engine, height, m, guardianList, existing?.Members, SmartAccountProtocol.ErrorGuardianInvalid);
            }

            byte[] payloadHash = SmartAccountProtocol.ComputeSetGuardiansPayloadHash(expiry, control.GuardianGen, m, guardianList);
            byte[] digest = AdminDigest(engine, accountId, control,
                SmartAccountProtocol.AdminActionSetGuardians, payloadHash);
            RequireAuthorizeAdmin(engine, accountId, control, digest, authProof);

            CancelStalePendingRecovery(engine, accountId);
            control.GuardianGen = checked(control.GuardianGen + 1);
            SaveControl(engine, accountId, control);
            SaveRoster(engine, CreateStorageKey(SmartAccountProtocol.PrefixGuardianRoster, accountId), m, guardianList);

            Notify(engine, SmartAccountProtocol.EventGuardiansUpdated,
                accountId.ToArray(), (BigInteger)m, new BigInteger(control.GuardianGen), (BigInteger)guardianList.Length);
        }

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
        private byte[] InitiateRecovery(ApplicationEngine engine, UInt160 accountId, BigInteger newSchemeId,
            byte[] newKeyHash, BigInteger expiryBlock, byte[] guardianProof)
        {
            var control = RequireManagedAccount(engine, accountId);

            ThresholdRosterRecord guardians = TryGuardians(engine.SnapshotCache, accountId)
                ?? throw new InvalidOperationException(SmartAccountProtocol.ErrorGuardianInvalid);

            uint height = CurrentHeight(engine);
            PendingRecoveryRecord? existingRecovery = TryRecovery(engine.SnapshotCache, accountId);
            if (existingRecovery is not null)
            {
                Require(height > existingRecovery.EndHeight
                        || existingRecovery.Epoch != control.AuthorityEpoch
                        || existingRecovery.GuardianGen != control.GuardianGen,
                    SmartAccountProtocol.ErrorRecoveryExists);
            }

            uint expiry = RequireExpiryBlock(expiryBlock, height);

            if (!CryptoLib.TryGetScheme(newSchemeId, out CryptoLib.SignatureSchemeInfo newInfo)
                || newInfo.SignatureSize is null)
                throw new ArgumentException(CryptoLib.ErrorSchemeInvalid);
            Require(CryptoLib.GetVisibleSchemeStatus(engine, newInfo) == SignatureSchemeStatus.Active,
                SmartAccountProtocol.ErrorSchemeUnavailable);

            CryptoLib.SignatureSchemeInfo resolvedScheme = default;
            Require(newKeyHash is not null && newKeyHash.Length == SmartAccountProtocol.KeyHashSize
                    && TryResolveRegisteredKey(engine.SnapshotCache, newKeyHash, out resolvedScheme, out _),
                SmartAccountProtocol.ErrorKeyHashMalformed);
            Require(resolvedScheme.Id == newInfo.Id, SmartAccountProtocol.ErrorSchemeMismatch);
            Require(control.Mode != SmartAccountProtocol.ModeSingleKey
                    || !newKeyHash!.AsSpan().SequenceEqual(control.CustodyKeyHash),
                SmartAccountProtocol.ErrorKeyHashMalformed);

            byte[] payloadHash = SmartAccountProtocol.ComputeInitiateRecoveryPayloadHash(newInfo.Id, newKeyHash!, expiry);
            byte[] rid = SmartAccountProtocol.ComputeGuardianDigest(
                engine.ProtocolSettings.Network, Hash, accountId, control.AuthorityEpoch, control.GuardianGen,
                SmartAccountProtocol.GuardianActionInitiateRecovery, payloadHash);

            Require(guardianProof is not null
                    && VerifyThresholdRoster(engine, guardianProof, guardians.ThresholdM, guardians.Members, rid),
                SmartAccountProtocol.ErrorUnauthorized);

            if (existingRecovery is not null)
            {
                Notify(engine, SmartAccountProtocol.EventRecoveryCancelled, accountId.ToArray(), existingRecovery.Rid);
            }

            control.GuardianGen = checked(control.GuardianGen + 1);
            SaveControl(engine, accountId, control);

            var (readyHeight, endHeight) = SmartAccountProtocol.ComputeTimelockWindow(height,
                SmartAccountProtocol.RecoveryMinDelayBlocks, SmartAccountProtocol.RecoveryWindowBlocks, ReadBlockInterval(engine));

            var pending = new PendingRecoveryRecord(
                rid, newInfo.Id, newKeyHash!, readyHeight, endHeight, control.AuthorityEpoch, control.GuardianGen);
            Write(engine, CreateStorageKey(SmartAccountProtocol.PrefixPendingRecovery, accountId),
                SmartAccountRecordCodec.EncodePendingRecovery(pending));

            Notify(engine, SmartAccountProtocol.EventRecoveryInitiated,
                accountId.ToArray(), rid, (BigInteger)newInfo.Id, newKeyHash!,
                new BigInteger(readyHeight), new BigInteger(endHeight));
            return rid;
        }

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
        private void CancelRecovery(ApplicationEngine engine, UInt160 accountId, byte[] rid, byte[] authProof)
        {
            var control = RequireManagedAccount(engine, accountId);
            var pendingRid = TryRecoveryRid(engine, accountId, out var key);
            Require(!pendingRid.IsEmpty, SmartAccountProtocol.ErrorRecoveryNotFound);
            Require(pendingRid.SequenceEqual(rid), SmartAccountProtocol.ErrorRecoveryMismatch);

            byte[] digest = AdminDigest(engine, accountId, control,
                SmartAccountProtocol.AdminActionCancelRecovery, rid);
            RequireAuthorizeAdmin(engine, accountId, control, digest, authProof);

            Delete(engine, key);
            control.GuardianGen = checked(control.GuardianGen + 1);
            SaveControl(engine, accountId, control);
            Notify(engine, SmartAccountProtocol.EventRecoveryCancelled, accountId.ToArray(), rid);
        }

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
        private void FinalizeRecovery(ApplicationEngine engine, UInt160 accountId)
        {
            var control = RequireManagedAccount(engine, accountId);
            PendingRecoveryRecord recovery = TryRecovery(engine.SnapshotCache, accountId)
                ?? throw new InvalidOperationException(SmartAccountProtocol.ErrorRecoveryNotFound);
            Require(TryGuardians(engine.SnapshotCache, accountId) is not null, SmartAccountProtocol.ErrorGuardianInvalid);

            uint height = CurrentHeight(engine);
            Require(height >= recovery.ReadyHeight && height <= recovery.EndHeight,
                SmartAccountProtocol.ErrorRecoveryWindowInvalid);
            Require(recovery.Epoch == control.AuthorityEpoch && recovery.GuardianGen == control.GuardianGen,
                SmartAccountProtocol.ErrorRecoveryMismatch);

            Require(TryResolveRegisteredKey(engine.SnapshotCache, recovery.TargetKeyHash, out var target, out _)
                    && target.Id == recovery.TargetSchemeId,
                SmartAccountProtocol.ErrorKeyHashMalformed);
            Require(CryptoLib.GetVisibleSchemeStatus(engine, target) == SignatureSchemeStatus.Active,
                SmartAccountProtocol.ErrorSchemeUnavailable);

            if (control.Mode == SmartAccountProtocol.ModeThreshold)
                Delete(engine, CreateStorageKey(SmartAccountProtocol.PrefixThresholdRoster, accountId));
            CancelStalePendingThreshold(engine, accountId);

            control.CustodySchemeId = recovery.TargetSchemeId;
            control.CustodyKeyHash = recovery.TargetKeyHash;
            control.Mode = SmartAccountProtocol.ModeSingleKey;
            control.RosterGen = checked(control.RosterGen + 1);
            control.AuthorityEpoch = checked(control.AuthorityEpoch + 1);
            SaveControl(engine, accountId, control);
            Delete(engine, CreateStorageKey(SmartAccountProtocol.PrefixPendingRecovery, accountId));

            Notify(engine, SmartAccountProtocol.EventRecoveryFinalized,
                accountId.ToArray(), recovery.Rid, (BigInteger)control.CustodySchemeId,
                control.CustodyKeyHash, new BigInteger(control.AuthorityEpoch));
        }

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadStates)]
        private Array? GetRecovery(IReadOnlyStore snapshot, UInt160 accountId)
        {
            SmartAccountProtocol.RequireNonZeroAccountId(accountId);
            AccountControlRecord? control = TryControl(snapshot, accountId);
            ThresholdRosterRecord? guardians = TryGuardians(snapshot, accountId);
            PendingRecoveryRecord? pending = TryRecovery(snapshot, accountId);
            if (control is null && guardians is null && pending is null)
                return null;

            Array guardianArray = new();
            if (guardians is not null)
            {
                foreach (byte[] g in guardians.Members) guardianArray.Add(g);
            }

            StackItem pendingItem = StackItem.Null;
            if (pending is not null)
            {
                pendingItem = new Array([
                    pending.Rid,
                    (BigInteger)pending.TargetSchemeId,
                    pending.TargetKeyHash,
                    new BigInteger(pending.ReadyHeight),
                    new BigInteger(pending.EndHeight),
                    new BigInteger(pending.Epoch),
                    new BigInteger(pending.GuardianGen),
                ]);
            }

            return new Array([
                guardians is not null ? (BigInteger)guardians.ThresholdM : BigInteger.Zero,
                control is not null ? new BigInteger(control.GuardianGen) : BigInteger.Zero,
                guardianArray,
                pendingItem,
            ]);
        }

        private static uint ReadBlockInterval(ApplicationEngine engine) =>
            engine.IsHardforkEnabled(Hardfork.HF_Echidna)
                && engine.SnapshotCache.TryGet(StorageKey.Create(NativeContract.Policy.Id, 21), out _)
                ? NativeContract.Policy.GetMillisecondsPerBlock(engine.SnapshotCache)
                : engine.ProtocolSettings.MillisecondsPerBlock;

        private static bool ContainsKeyHash(byte[][]? members, ReadOnlySpan<byte> target)
        {
            if (members is null) return false;
            foreach (byte[] member in members)
            {
                if (member.AsSpan().SequenceEqual(target)) return true;
            }
            return false;
        }

        private static void RequireRosterValidAndExpressible(ApplicationEngine engine, uint height, byte thresholdM,
            byte[][] members, byte[][]? existingRosterMembers, string invalidError)
        {
            Require(members.Length <= SmartAccountProtocol.ThresholdRosterMax, invalidError);
            Span<int> entrySizes = stackalloc int[members.Length];
            Span<long> entryCpus = stackalloc long[members.Length];
            for (int i = 0; i < members.Length; i++)
            {
                byte[] keyHash = members[i];
                Require(TryResolveRegisteredKey(engine.SnapshotCache, keyHash, out var info, out _), invalidError);
                var status = CryptoLib.GetVisibleSchemeStatus(engine.ProtocolSettings, height, info);
                bool allowed = status == SignatureSchemeStatus.Active
                    || (status == SignatureSchemeStatus.Retiring && ContainsKeyHash(existingRosterMembers, keyHash));
                Require(allowed, SmartAccountProtocol.ErrorSchemeUnavailable);

                entrySizes[i] = info.SignatureSize ?? throw new InvalidOperationException(SmartAccountProtocol.ErrorSchemeUnavailable);
                entryCpus[i] = info.VerificationCpuUnits ?? throw new InvalidOperationException(SmartAccountProtocol.ErrorSchemeUnavailable);
            }

            // Worst-case expressibility: ANY M-of-N subset must fit under both WitnessInvocationMaxBytes and MaxVerificationGas.
            Require(SmartAccountProtocol.IsThresholdRosterExpressible(
                    engine.ProtocolSettings, engine.SnapshotCache, height, thresholdM, entrySizes, entryCpus),
                invalidError);
        }
    }
}
