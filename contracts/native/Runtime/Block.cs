// Copyright (C) 2015-2026 The Neo Project.
//
// Block.cs file belongs to the neo project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or http://www.opensource.org/licenses/mit-license.php
// for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.Cryptography;
using Neo.Extensions;
using Neo.IO;
using Neo.Ledger;
using Neo.Json;
using Neo.Persistence;
using Neo.SmartContract.Native;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace Neo.Network.P2P.Payloads
{
    /// <summary>
    /// Represents a block.
    /// </summary>
    public sealed class Block : IEquatable<Block>, IInventory
    {
        /// <summary>
        /// The header of the block.
        /// </summary>
        public required Header Header;

        /// <summary>
        /// The transaction list of the block.
        /// </summary>
        public required Transaction[] Transactions;

        /// <inheritdoc/>
        public UInt256 Hash => Header.Hash;

        /// <summary>
        /// The version of the block.
        /// </summary>
        public uint Version => Header.Version;

        /// <summary>
        /// The hash of the previous block.
        /// </summary>
        public UInt256 PrevHash => Header.PrevHash;

        /// <summary>
        /// The merkle root of the transactions.
        /// </summary>
        public UInt256 MerkleRoot => Header.MerkleRoot;

        /// <summary>
        /// The timestamp of the block.
        /// </summary>
        public ulong Timestamp => Header.Timestamp;

        /// <summary>
        /// The random number of the block.
        /// </summary>
        public ulong Nonce => Header.Nonce;

        /// <summary>
        /// The index of the block.
        /// </summary>
        public uint Index => Header.Index;

        /// <summary>
        /// The primary index of the consensus node that generated this block.
        /// </summary>
        public byte PrimaryIndex => Header.PrimaryIndex;

        /// <summary>
        /// The multi-signature address of the consensus nodes that generates the next block.
        /// </summary>
        public UInt160 NextConsensus => Header.NextConsensus;

        /// <summary>
        /// The witness of the block.
        /// </summary>
        public Witness Witness => Header.Witness;

        InventoryType IInventory.InventoryType => InventoryType.Block;

        public int Size => Header.Size + Transactions.GetVarSize();

        Witness[] IVerifiable.Witnesses
        {
            get => ((IVerifiable)Header).Witnesses;
            set => throw new NotSupportedException();
        }

        public void Deserialize(ref MemoryReader reader)
        {
            Header = reader.ReadSerializable<Header>();
            Transactions = DeserializeTransactions(ref reader, ushort.MaxValue, Header.MerkleRoot);
        }

        private static Transaction[] DeserializeTransactions(ref MemoryReader reader, int maxCount, UInt256 merkleRoot)
        {
            var count = (int)reader.ReadVarInt((ulong)maxCount);
            int initialCap = Math.Min(count, 4096);
            var hashes = new List<UInt256>(initialCap);
            var txs = new List<Transaction>(initialCap);

            if (count > 0)
            {
                var hashset = new HashSet<UInt256>(initialCap);
                for (var i = 0; i < count; i++)
                {
                    var tx = reader.ReadSerializable<Transaction>();
                    if (!hashset.Add(tx.Hash))
                        throw new FormatException($"TxHash({tx.Hash}) in Block is duplicate");
                    txs.Add(tx);
                    hashes.Add(tx.Hash);
                }
            }

            if (MerkleTree.ComputeRoot(hashes.ToArray()) != merkleRoot)
                throw new FormatException("The computed Merkle root does not match the expected value.");
            return txs.ToArray();
        }

        void IVerifiable.DeserializeUnsigned(ref MemoryReader reader) => throw new NotSupportedException();

        public bool Equals(Block? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return Hash.Equals(other.Hash);
        }

        public override bool Equals(object? obj)
        {
            return Equals(obj as Block);
        }

        public override int GetHashCode()
        {
            return Hash.GetHashCode();
        }

        UInt160[] IVerifiable.GetScriptHashesForVerifying(DataCache snapshot) => ((IVerifiable)Header).GetScriptHashesForVerifying(snapshot);

        public void Serialize(BinaryWriter writer)
        {
            writer.Write(Header);
            writer.Write(Transactions);
        }

        void IVerifiable.SerializeUnsigned(BinaryWriter writer) => ((IVerifiable)Header).SerializeUnsigned(writer);

        /// <summary>
        /// Converts the block to a JSON object.
        /// </summary>
        /// <param name="settings">The <see cref="ProtocolSettings"/> used during the conversion.</param>
        /// <returns>The block represented by a JSON object.</returns>
        public JObject ToJson(ProtocolSettings settings)
        {
            var json = Header.ToJson(settings);
            json["size"] = Size;
            json["tx"] = Transactions.Select(p => p.ToJson(settings)).ToArray();
            return json;
        }

        internal bool Verify(ProtocolSettings settings, DataCache snapshot)
        {
            return Header.Verify(settings, snapshot) && VerifyPayloadCeilings(settings);
        }

        internal bool Verify(ProtocolSettings settings, DataCache snapshot, HeaderCache headerCache)
        {
            return Header.Verify(settings, snapshot, headerCache) && VerifyPayloadCeilings(settings);
        }

        internal bool RequiresTransactionChecks(ProtocolSettings settings)
        {
            return Transactions.Any(RequiresTransactionChecks);
        }

        private static bool RequiresTransactionChecks(Transaction tx) =>
            tx.Script.Length > ushort.MaxValue ||
            tx.Witnesses.Any(w => w.InvocationScript.Length > Witness.LegacyMaxInvocationScript ||
                w.VerificationScript.Length > Witness.MaxVerificationScript ||
                SmartContract.Helper.IsUnifiedSignatureContract(w.VerificationScript.Span) ||
                SmartAccountProtocol.IsProxyVerificationScript(w.VerificationScript.Span, out _));

        // Transaction verification resolves the inclusion height from the committed tip, so a cached parent
        // header cannot substitute for the matching parent state.
        internal bool VerifyTransactionsAgainstParent(ProtocolSettings settings, DataCache snapshot)
        {
            if (Index == 0 || Index - 1 != NativeContract.Ledger.CurrentIndex(snapshot) ||
                PrevHash != NativeContract.Ledger.CurrentHash(snapshot))
                return false;

            var hashes = new UInt256[Transactions.Length];
            var distinctHashes = new HashSet<UInt256>();
            var flagged = new bool[Transactions.Length];
            var feePayers = new HashSet<(UInt160 Primary, UInt160? Secondary)>();
            for (int i = 0; i < Transactions.Length; i++)
            {
                Transaction tx = Transactions[i];
                if (tx.Signers.Length == 0 || !tx.TryGetHash(out var hash) || !distinctHashes.Add(hash))
                    return false;
                hashes[i] = hash;
                if (!RequiresTransactionChecks(tx)) continue;
                flagged[i] = true;
                feePayers.Add(MemoryPool.GetPayer(tx, out _));
            }
            if (MerkleTree.ComputeRoot(hashes) != MerkleRoot) return false;

            if (!HasSufficientTransactionFeeBalances(snapshot, feePayers)) return false;

            var context = new TransactionVerificationContext();
            uint maxTraceableBlocks = snapshot.GetMaxTraceableBlocks(settings);
            for (int i = 0; i < Transactions.Length; i++)
            {
                Transaction tx = Transactions[i];
                if (flagged[i])
                {
                    if (tx.Witnesses.Length != tx.Signers.Length || NativeContract.Ledger.ContainsTransaction(snapshot, tx.Hash) ||
                        NativeContract.Ledger.ContainsConflictHash(snapshot, tx.Hash, tx.Signers.Select(s => s.Account), maxTraceableBlocks) ||
                        tx.Verify(settings, snapshot, context, []) != VerifyResult.Succeed)
                        return false;
                }
                context.AddTransaction(tx);
            }
            return true;
        }

        internal bool HasSufficientTransactionFeeBalances(DataCache snapshot,
            IReadOnlySet<(UInt160 Primary, UInt160? Secondary)> feePayers)
        {
            var feesByPayer = new Dictionary<(UInt160 Primary, UInt160? Secondary), BigInteger>();
            foreach (Transaction tx in Transactions)
            {
                var payer = MemoryPool.GetPayer(tx, out _);
                if (!feePayers.Contains(payer)) continue;
                if (tx.SystemFee < 0 || tx.NetworkFee < 0 || tx.NetworkFee > long.MaxValue - tx.SystemFee)
                    return false;
                feesByPayer.TryGetValue(payer, out BigInteger fees);
                feesByPayer[payer] = fees + tx.SystemFee + tx.NetworkFee;
            }

            foreach (var (payer, fees) in feesByPayer)
            {
                BigInteger balance = payer.Secondary is null
                    ? NativeContract.GAS.BalanceOf(snapshot, payer.Primary)
                    : NativeContract.Notary.BalanceOf(snapshot, payer.Secondary);
                if (balance < fees) return false;
            }
            return true;
        }

        // Enforce height-specific payload ceilings and PQ witness templates even for known headers and unverified imports.
        internal bool VerifyPayloadCeilings(ProtocolSettings settings)
        {
            if (Header.Witness is not null
                && (Header.Witness.InvocationScript.Length > Witness.LegacyMaxInvocationScript
                    || Header.Witness.VerificationScript.Length > Witness.MaxVerificationScript))
                return false;
            bool active = settings.IsHardforkEnabled(Hardfork.HF_PostQuantum, Index);
            bool pqWitnessActive = settings.IsPostQuantumWitnessEnabled(Index);
            int invocationMaximum = active ? Witness.MaxInvocationScript : Witness.LegacyMaxInvocationScript;
            int scriptMaximum = active ? Transaction.MaxTransactionSize : ushort.MaxValue;
            foreach (Transaction tx in Transactions)
            {
                if (tx.Size > Transaction.MaxTransactionSize || tx.Script.Length > scriptMaximum) return false;
                foreach (Witness witness in tx.Witnesses)
                {
                    if (witness.VerificationScript.Length > Witness.MaxVerificationScript ||
                        witness.InvocationScript.Length > invocationMaximum)
                        return false;
                    if (witness.InvocationScript.Length <= Witness.LegacyMaxInvocationScript) continue;
                    bool isValidPqTemplate =
                        (SmartAccountProtocol.IsProxyVerificationScript(witness.VerificationScript.Span, out _)
                            && SmartAccountProtocol.TryReadSingleDataPush(witness.InvocationScript, Witness.MaxInvocationScript, out _))
                        || (pqWitnessActive
                            && SmartContract.Helper.IsUnifiedSignatureContract(witness.VerificationScript.Span)
                            && SmartAccountProtocol.TryReadNativeUnifiedInvocation(witness.InvocationScript, Witness.MaxInvocationScript, out _, out _, out _));
                    if (!isValidPqTemplate) return false;
                }
            }
            return true;
        }
    }
}
