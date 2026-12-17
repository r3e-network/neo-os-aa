// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.Network.P2P.Payloads.Conditions;
using Neo.Persistence;
using System;

namespace Neo.SmartContract.Native
{
    public sealed partial class SmartAccount
    {
        // Only runtime liveness checks use the slot cache. Verification and explicit
        // signatures always pay their own CPU fees, including on a warm snapshot.
        private readonly record struct LiveWitness(int Slot, bool IsOracleResponse);

        private static bool TryReadProxyProof(Transaction tx, int slot, out ReadOnlyMemory<byte> proof)
        {
            proof = default;
            return tx.Witnesses is not null && slot >= 0 && slot < tx.Witnesses.Length
                && SmartAccountProtocol.TryReadSingleDataPush(tx.Witnesses[slot].InvocationScript,
                    SmartAccountProtocol.WitnessInvocationMaxBytes, out proof)
                && !proof.IsEmpty;
        }

        internal bool IsProxyWitnessLiveInSnapshot(ApplicationEngine engine, Transaction authTx, bool isOracleResponse, int slot, UInt160 accountId) =>
            TryReadProxyProof(authTx, slot, out var proof)
            && VerifyProof(engine, authTx, accountId, proof, proxy: null, live: new LiveWitness(slot, isOracleResponse));

        private bool VerifyProof(ApplicationEngine engine, Transaction tx, UInt160 accountId,
            ReadOnlyMemory<byte> proof, UInt160? proxy, LiveWitness? live)
        {
            if (proof.IsEmpty) return false;
            try
            {
                byte tag = proof.Span[0];
                return tag switch
                {
                    SmartAccountProtocol.ProofTagSingle or SmartAccountProtocol.ProofTagThreshold =>
                        VerifyOwnerTransaction(engine, tx, accountId, proof, tag, live),
                    SmartAccountProtocol.ProofTagBootstrap or SmartAccountProtocol.ProofTagBootstrapThreshold =>
                        VerifyGenesis(engine, tx, accountId, proof, tag, live),
                    SmartAccountProtocol.ProofTagSession =>
                        VerifySession(engine, tx, accountId, proxy, proof, live),
                    _ => false,
                };
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private byte[] TransactionDigest(ApplicationEngine engine, Transaction tx, UInt160 accountId, (ulong Epoch, ulong RosterGen)? authority) =>
            SmartAccountProtocol.ComputeTxDigest(engine.ProtocolSettings.Network, Hash, accountId,
                authority?.Epoch ?? 0UL, authority?.RosterGen ?? 0UL, tx.Hash.GetSpan());

        private bool VerifyOwnerTransaction(ApplicationEngine engine, Transaction tx, UInt160 accountId,
            ReadOnlyMemory<byte> proof, byte tag, LiveWitness? live)
        {
            var control = TryControl(engine.SnapshotCache, accountId);
            byte mode = tag == SmartAccountProtocol.ProofTagSingle
                ? SmartAccountProtocol.ModeSingleKey : SmartAccountProtocol.ModeThreshold;
            if (control is null || control.Mode != mode) return false;
            if (live is { } prior && engine.TryGetProxyWitnessCache(prior.Slot, accountId,
                    control.AuthorityEpoch, control.RosterGen, tag, out bool cached))
                return cached;

            byte[] digest = TransactionDigest(engine, tx, accountId, (control.AuthorityEpoch, control.RosterGen));
            bool valid = TryAuthorizeAccount(engine, accountId, control, digest, proof,
                live is null ? ProofUse.Transaction : ProofUse.Live);
            if (live is { } current)
                engine.SetProxyWitnessCache(current.Slot, accountId, control.AuthorityEpoch, control.RosterGen, tag, valid);
            return valid;
        }

        // Only a direct opening may have no control yet. Check occupancy before using the slot cache.
        private bool TryReadOpeningState(IReadOnlyStore snapshot, UInt160 accountId, LiveWitness live, out AccountControlRecord? control)
        {
            control = TryControl(snapshot, accountId);
            return control is not null || (!live.IsOracleResponse && !AccountExists(snapshot, accountId));
        }

        private bool VerifyGenesis(ApplicationEngine engine, Transaction tx, UInt160 accountId,
            ReadOnlyMemory<byte> proof, byte tag, LiveWitness? live)
        {
            if (live is null && AccountExists(engine.SnapshotCache, accountId)) return false;
            if (!SmartAccountProtocol.TryReadBootstrapPrefix(tx.Script, out UInt160 scriptAccount) || scriptAccount != accountId)
                return false;

            bool valid;
            if (tag == SmartAccountProtocol.ProofTagBootstrap)
            {
                if (!SmartAccountProtocol.TryParseBootstrapProof(proof.Span, out var scheme, out var pk, out var sig)
                    || CryptoLib.GetVisibleSchemeStatus(engine, scheme) != SignatureSchemeStatus.Active)
                    return false;
                byte[] keyHash = CryptoLib.ComputeKeyHash(scheme.Id, pk);
                if (SmartAccountProtocol.GetAccountIdFromKeyHash(keyHash) != accountId) return false;
                if (live is { } check)
                {
                    if (!TryReadOpeningState(engine.SnapshotCache, accountId, check, out var control)) return false;
                    if (control is not null && (control.AuthorityEpoch != 1 || control.RosterGen != 0
                        || control.Mode != SmartAccountProtocol.ModeSingleKey || control.CustodySchemeId != scheme.Id
                        || !control.CustodyKeyHash.AsSpan().SequenceEqual(keyHash)))
                        return false;
                    if (engine.TryGetProxyWitnessCache(check.Slot, accountId, 0, 0, tag, out bool cached)) return cached;
                }
                valid = CryptoLib.ValidatePublicKeyFormat(scheme, pk);
                if (valid)
                {
                    byte[] digest = TransactionDigest(engine, tx, accountId, null);
                    if (live is null) engine.AddNativeCpuFee(scheme.VerificationCpuUnits ?? 0L);
                    valid = CryptoLib.VerifySchemeSignature(scheme, digest, pk, sig);
                }
            }
            else
            {
                if (!SmartAccountProtocol.TryParseBootstrapThresholdProof(proof, engine.ProtocolSettings, CurrentHeight(engine),
                        out byte m, out var keys, out var members, out _)
                    || SmartAccountProtocol.ComputeThresholdGenesisAccountId(m, keys, out _) != accountId)
                    return false;
                if (live is { } check)
                {
                    if (!TryReadOpeningState(engine.SnapshotCache, accountId, check, out var control)) return false;
                    if (control is not null)
                    {
                        var roster = TryRoster(engine.SnapshotCache, accountId);
                        if (control.AuthorityEpoch != 1 || control.RosterGen != 1 || control.Mode != SmartAccountProtocol.ModeThreshold
                            || roster is null || roster.ThresholdM != m || !RosterEquals(roster.Members, keys))
                            return false;
                    }
                    if (engine.TryGetProxyWitnessCache(check.Slot, accountId, 0, 0, tag, out bool cached)) return cached;
                }
                else if (GenesisRosterError(engine, m, members) is not null) return false;

                valid = VerifyGenesisSigners(members, TransactionDigest(engine, tx, accountId, null), live is null ? engine : null);
            }
            if (live is { } current) engine.SetProxyWitnessCache(current.Slot, accountId, 0, 0, tag, valid);
            return valid;
        }

        private static string? GenesisRosterError(ApplicationEngine engine, byte m,
            SmartAccountProtocol.BootstrapThresholdMember[] members)
        {
            foreach (ref readonly var member in members.AsSpan())
            {
                if (!CryptoLib.ValidatePublicKeyFormat(member.SchemeId, member.PublicKey.Span))
                    return SmartAccountProtocol.ErrorKeyFormatInvalid;
            }
            return SmartAccountProtocol.IsGenesisRosterExpressible(
                engine.ProtocolSettings, engine.SnapshotCache, CurrentHeight(engine), m, members)
                ? null : SmartAccountProtocol.ErrorThresholdInvalid;
        }

        private static bool VerifyGenesisSigners(
            SmartAccountProtocol.BootstrapThresholdMember[] members, byte[] digest, ApplicationEngine? feeEngine)
        {
            foreach (var member in members)
            {
                if (!member.IsSigner) continue;
                feeEngine?.AddNativeCpuFee(member.CpuUnits);
                if (!CryptoLib.VerifySchemeSignature(member.SchemeId, digest, member.PublicKey.Span, member.Signature.Span))
                    return false;
            }
            return true;
        }

        private static bool RosterEquals(byte[][] a, byte[][] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (!a[i].AsSpan().SequenceEqual(b[i])) return false;
            }
            return true;
        }

        private enum ProofUse { SignedPayload, Transaction, Live }

        private bool TryAuthorizeAccount(ApplicationEngine engine, UInt160 accountId, AccountControlRecord control,
            byte[] digest, ReadOnlyMemory<byte> authProof, ProofUse use = ProofUse.SignedPayload)
        {
            if (authProof.IsEmpty)
                return false;
            if (control.Mode == SmartAccountProtocol.ModeSingleKey)
            {
                if (!TryResolveRegisteredKey(engine.SnapshotCache, control.CustodyKeyHash, out var info, out var custodyPk)
                    || info.Id != control.CustodySchemeId
                    || CryptoLib.GetVisibleSchemeStatus(engine, info) is not (SignatureSchemeStatus.Active or SignatureSchemeStatus.Retiring)
                    || info.SignatureSize is not { } sigLen || (use == ProofUse.SignedPayload && info.VerificationCpuUnits is null))
                    return false;
                if (!SmartAccountProtocol.TryParseSingleProof(authProof.Span, sigLen, out ReadOnlySpan<byte> rawSig))
                    return false;
                if (use != ProofUse.Live) engine.AddNativeCpuFee(info.VerificationCpuUnits ?? 0L);
                return CryptoLib.VerifySchemeSignature(info, digest, custodyPk.Span, rawSig);
            }
            if (control.Mode == SmartAccountProtocol.ModeThreshold)
            {
                ThresholdRosterRecord? roster = TryRoster(engine.SnapshotCache, accountId);
                return roster is not null
                    && VerifyThresholdRoster(engine, authProof, roster.ThresholdM, roster.Members, digest, chargeFee: use != ProofUse.Live);
            }
            return false;
        }

        private bool VerifyThresholdRoster(ApplicationEngine engine, ReadOnlyMemory<byte> proof, byte thresholdM,
            byte[][] rosterMembers, byte[] digest, bool chargeFee = true)
        {
            SmartAccountProtocol.SignatureBuffer entries = default;
            if (!SmartAccountProtocol.TryParseThresholdProof(engine.SnapshotCache, proof, thresholdM, rosterMembers,
                    engine.ProtocolSettings, CurrentHeight(engine), entries, out _))
                return false;
            foreach (ref readonly var entry in entries[..thresholdM])
            {
                if (chargeFee) engine.AddNativeCpuFee(entry.CpuUnits);
                if (!CryptoLib.VerifySchemeSignature(entry.SchemeId, digest, entry.PublicKey.Span, entry.Signature.Span))
                    return false;
            }
            return true;
        }

        // A current record can be expired. Only transaction checks impose a height boundary.
        internal static bool TryReadCurrentSession(IReadOnlyStore snapshot, UInt160 accountId, ReadOnlySpan<byte> sessionKeyHash,
            out SessionKeyRecord session)
        {
            session = null!;
            if (sessionKeyHash.Length != SmartAccountProtocol.KeyHashSize) return false;
            if (!TryRead(snapshot, StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixAccountControl, accountId), out var controlRaw))
                return false;
            var control = SmartAccountRecordCodec.ReadControlFields(controlRaw.Span);
            if (!TryRead(snapshot, SessionStorageKey(accountId, sessionKeyHash), out var sessionRaw))
                return false;
            if (SmartAccountRecordCodec.IsRevokedSessionTombstone(sessionRaw, out _, out _, out _))
                return false;
            session = SmartAccountRecordCodec.DecodeSession(sessionRaw);
            return session.Epoch == control.AuthorityEpoch
                && session.RosterGen == control.RosterGen
                && session.SessionEpoch == control.SessionEpoch;
        }

        private bool VerifySession(ApplicationEngine engine, Transaction tx, UInt160 accountId, UInt160? proxy,
            ReadOnlyMemory<byte> proof, LiveWitness? live)
        {
            ReadOnlySpan<byte> span = proof.Span;
            if (span.Length <= 1 + SmartAccountProtocol.KeyHashSize)
                return false;
            if (!TryReadCurrentSession(engine.SnapshotCache, accountId, span.Slice(1, SmartAccountProtocol.KeyHashSize),
                    out SessionKeyRecord session))
                return false;
            return ValidateAndVerifyLoadedSession(engine, tx, accountId, proxy ?? SmartAccountProtocol.GetAccountAddress(accountId),
                session, proof, live?.IsOracleResponse == true ? SessionCheck.OracleCallback : SessionCheck.Transaction, out _, live?.Slot);
        }

        internal enum SessionCheck { Transaction, Quote, OracleCallback }

        internal static bool WithinSessionFeeCap(long systemFee, long networkFee, ulong cap) =>
            systemFee >= 0 && networkFee >= 0 && (ulong)systemFee + (ulong)networkFee <= cap;

        // A bound session needs the current state to check the target ABI; pricing and verification both pass it.
        internal static bool AllowsSessionTransaction(Transaction tx, UInt160 proxy, SessionKeyRecord session,
            uint height, SessionCheck check, DataCache? snapshot = null)
        {
            // A callback uses an included request. A quote uses the final calculated network fee in Wallets.Helper.
            if (height > session.ValidUntilBlock ||
                (check != SessionCheck.OracleCallback && tx.ValidUntilBlock > session.ValidUntilBlock))
                return false;
            if (check == SessionCheck.Quote ? tx.SystemFee < 0 : !WithinSessionFeeCap(tx.SystemFee, tx.NetworkFee, session.MaxFeePerTx))
                return false;
            if (!IsSessionScopeSatisfied(tx, proxy, session.ScopeMode, session.AllowedContract))
                return false;
            if (session.ScopeMode != SmartAccountProtocol.SessionScopeBoundCall) return true;
            // The exact call is read from the transaction itself. A callback runs the Oracle script, so it never matches.
            return check != SessionCheck.OracleCallback && snapshot is not null
                && TryReadCallConstraint(snapshot, session.AllowedContract, session.CallConstraint, out var constraint)
                && MatchesCallConstraint(tx, proxy, session.AllowedContract, in constraint);
        }

        private bool ValidateAndVerifyLoadedSession(ApplicationEngine engine, Transaction authTx, UInt160 accountId, UInt160 proxy,
            SessionKeyRecord session, ReadOnlyMemory<byte> proof, SessionCheck check,
            out ReadOnlyMemory<byte> sessionKeyHash, int? liveSlot = null)
        {
            sessionKeyHash = default;
            uint height = CurrentHeight(engine);
            if (!AllowsSessionTransaction(authTx, proxy, session, height, check, engine.SnapshotCache))
                return false;

            // Scope, lifetime and fee cap must be checked even on a cache hit.
            const byte tag = SmartAccountProtocol.ProofTagSession;
            if (liveSlot is int prior && engine.TryGetProxyWitnessCache(prior, accountId,
                    session.Epoch, session.RosterGen, tag, out bool cached))
                return cached;

            bool valid = SmartAccountProtocol.TryParseSessionProof(engine.SnapshotCache, proof,
                engine.ProtocolSettings, height, out sessionKeyHash, out var entry);
            if (valid)
            {
                byte[] digest = TransactionDigest(engine, authTx, accountId, (session.Epoch, session.RosterGen));
                if (liveSlot is null) engine.AddNativeCpuFee(entry.CpuUnits);
                valid = CryptoLib.VerifySchemeSignature(entry.SchemeId, digest, entry.PublicKey.Span, entry.Signature.Span);
            }
            if (liveSlot is int slot)
                engine.SetProxyWitnessCache(slot, accountId, session.Epoch, session.RosterGen, tag, valid);
            return valid;
        }

        internal static bool IsSessionScopeSatisfied(Transaction tx, UInt160 proxy, byte scopeMode, UInt160 allowedContract)
        {
            if (tx.Signers is null) return false;
            foreach (Signer signer in tx.Signers)
            {
                if (signer.Account != proxy) continue;
                return scopeMode switch
                {
                    SmartAccountProtocol.SessionScopeDirectContract or SmartAccountProtocol.SessionScopeBoundCall =>
                        (signer.Scopes == WitnessScope.CustomContracts
                            && signer.AllowedContracts is { Length: 1 } allowed
                            && allowed[0] == allowedContract)
                        || (signer.Scopes == WitnessScope.WitnessRules
                            && HasSoundSessionRules(signer.Rules, allowedContract, requireCaller: false)),
                    SmartAccountProtocol.SessionScopeCalledByGuard =>
                        signer.Scopes == WitnessScope.WitnessRules
                        && HasSoundSessionRules(signer.Rules, allowedContract, requireCaller: true),
                    _ => false,
                };
            }
            return false;
        }

        private static bool HasSoundSessionRules(WitnessRule[]? rules, UInt160 boundaryHash, bool requireCaller)
        {
            const int maxWitnessRules = 16;
            if (rules is null || rules.Length == 0 || rules.Length > maxWitnessRules)
                return false;
            bool hasAllow = false;
            foreach (WitnessRule rule in rules)
            {
                if (rule is null || rule.Condition is null)
                    return false;
                if (rule.Action == WitnessRuleAction.Deny)
                {
                    if (!IsWellFormedWitnessCondition(rule.Condition, 0))
                        return false;
                    continue;
                }
                if (rule.Action != WitnessRuleAction.Allow)
                    return false;
                if (!ConditionEnforcesBoundary(rule.Condition, boundaryHash, requireCaller, 0))
                    return false;
                hasAllow = true;
            }
            return hasAllow;
        }

        private static bool ConditionEnforcesBoundary(WitnessCondition? cond, UInt160 boundaryHash, bool requireCaller, int depth)
        {
            if (cond is null || depth >= WitnessCondition.MaxNestingDepth)
                return false;
            if (!requireCaller && cond is ScriptHashCondition scriptHash)
                return scriptHash.Hash is not null && scriptHash.Hash == boundaryHash;
            if (requireCaller && cond is CalledByContractCondition calledBy)
                return calledBy.Hash is not null && calledBy.Hash == boundaryHash;
            if (cond is AndCondition andCond)
            {
                WitnessCondition[]? exprs = andCond.Expressions;
                if (exprs is null || exprs.Length == 0 || exprs.Length > WitnessCondition.MaxSubitems)
                    return false;
                bool boundaryFound = false;
                foreach (WitnessCondition child in exprs)
                {
                    if (!IsWellFormedWitnessCondition(child, depth + 1))
                        return false;
                    if (!boundaryFound && ConditionEnforcesBoundary(child, boundaryHash, requireCaller, depth + 1))
                        boundaryFound = true;
                }
                return boundaryFound;
            }
            if (cond is OrCondition orCond)
            {
                WitnessCondition[]? exprs = orCond.Expressions;
                if (exprs is null || exprs.Length == 0 || exprs.Length > WitnessCondition.MaxSubitems)
                    return false;
                foreach (WitnessCondition child in exprs)
                {
                    if (!ConditionEnforcesBoundary(child, boundaryHash, requireCaller, depth + 1))
                        return false;
                }
                return true;
            }
            return false;
        }

        private static bool IsWellFormedWitnessCondition(WitnessCondition? cond, int depth)
        {
            if (cond is null || depth >= WitnessCondition.MaxNestingDepth)
                return false;
            if (cond is ScriptHashCondition sh)
                return sh.Hash is not null;
            if (cond is CalledByContractCondition cbc)
                return cbc.Hash is not null;
            if (cond is GroupCondition grp)
                return grp.Group is not null;
            if (cond is CalledByGroupCondition cbg)
                return cbg.Group is not null;
            if (cond is NotCondition notCond)
                return IsWellFormedWitnessCondition(notCond.Expression, depth + 1);
            if (cond is AndCondition andCond)
                return AreChildrenWellFormed(andCond.Expressions, depth + 1);
            if (cond is OrCondition orCond)
                return AreChildrenWellFormed(orCond.Expressions, depth + 1);
            return true;
        }

        private static bool AreChildrenWellFormed(WitnessCondition[]? exprs, int nextDepth)
        {
            if (exprs is null || exprs.Length == 0 || exprs.Length > WitnessCondition.MaxSubitems)
                return false;
            foreach (WitnessCondition child in exprs)
            {
                if (!IsWellFormedWitnessCondition(child, nextDepth))
                    return false;
            }
            return true;
        }

        private static int FindProxySignerSlot(Transaction tx, UInt160 proxy, UInt160 accountId)
        {
            if (tx.Signers is null || tx.Witnesses is null || tx.Signers.Length != tx.Witnesses.Length)
                return -1;
            for (int i = 0; i < tx.Signers.Length; i++)
            {
                if (tx.Signers[i].Account == proxy
                    && SmartAccountProtocol.IsProxyVerificationScript(tx.Witnesses[i].VerificationScript.Span, out UInt160 wAcc)
                    && wAcc == accountId)
                {
                    return i;
                }
            }
            return -1;
        }

        [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadStates)]
        private byte[]? GetTxSessionKey(ApplicationEngine engine, UInt160 accountId)
        {
            RequirePostQuantum(engine);
            SmartAccountProtocol.RequireNonZeroAccountId(accountId);
            if (engine.ScriptContainer is not Transaction containerTx)
                return null;
            OracleResponse? response = containerTx.GetAttribute<OracleResponse>();
            Transaction? authTx;
            if (response is null)
            {
                authTx = containerTx;
            }
            else
            {
                OracleRequest? req = NativeContract.Oracle.GetRequest(engine.SnapshotCache, response.Id);
                authTx = req is null ? null : NativeContract.Ledger.GetTransaction(engine.SnapshotCache, req.OriginalTxid);
                if (authTx is null)
                    throw new InvalidOperationException(SmartAccountProtocol.ErrorSessionNotFound);
            }

            UInt160 proxy = SmartAccountProtocol.GetAccountAddress(accountId);
            int slot = FindProxySignerSlot(authTx, proxy, accountId);
            if (!TryReadProxyProof(authTx, slot, out var proofBlob)) return null;
            ReadOnlySpan<byte> proofSpan = proofBlob.Span;
            if (proofSpan.Length <= 1 + SmartAccountProtocol.KeyHashSize || proofSpan[0] != SmartAccountProtocol.ProofTagSession)
                return null;

            // Once the authenticating transaction used a 0x03 session witness (directly or via OracleResponse callback),
            // mid-tx, intra-block, or intervening-block invalidation/expiry MUST fail closed rather than returning null
            // (which dual-authority contracts treat as master 0x00/0x02 custody).
            ReadOnlySpan<byte> sessionKeyHashSlice = proofSpan.Slice(1, SmartAccountProtocol.KeyHashSize);
            if (!TryReadCurrentSession(engine.SnapshotCache, accountId, sessionKeyHashSlice,
                    out SessionKeyRecord activeSession)
                || CurrentHeight(engine) > activeSession.ValidUntilBlock)
                throw new InvalidOperationException(SmartAccountProtocol.ErrorSessionNotFound);
            if (engine.CallingScriptHash != activeSession.AllowedContract)
                return null;
            if (!ValidateAndVerifyLoadedSession(engine, authTx, accountId, proxy, activeSession, proofBlob,
                    response is null ? SessionCheck.Transaction : SessionCheck.OracleCallback, out var sessionKeyHash))
                throw new InvalidOperationException(SmartAccountProtocol.ErrorSignatureInvalid);
            return sessionKeyHash.ToArray();
        }
    }
}
