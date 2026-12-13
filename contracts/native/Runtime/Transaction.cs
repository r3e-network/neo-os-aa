// Copyright (C) 2015-2026 The Neo Project.
//
// Transaction.cs file belongs to the neo project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or http://www.opensource.org/licenses/mit-license.php
// for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.Cryptography;
using Neo.Cryptography.ECC;
using Neo.Extensions;
using Neo.IO;
using Neo.Json;
using Neo.Ledger;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using Neo.VM.Types;
using Neo.Wallets;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using static Neo.SmartContract.Helper;
using Array = Neo.VM.Types.Array;

namespace Neo.Network.P2P.Payloads
{
    /// <summary>
    /// Represents a transaction.
    /// </summary>
    public class Transaction : IEquatable<Transaction>, IInventory, IInteroperable
    {
        /// <summary>
        /// The maximum size of a transaction.
        /// </summary>
        public const int MaxTransactionSize = 102400;

        /// <summary>
        /// The maximum number of attributes that can be contained within a transaction.
        /// </summary>
        public const int MaxTransactionAttributes = 16;

        /// <summary>
        /// The version of the transaction.
        /// </summary>
        public byte Version { get; set { field = value; _hash = null; } }

        /// <summary>
        /// The nonce of the transaction.
        /// </summary>
        public uint Nonce { get; set { field = value; _hash = null; } }

        /// <summary>
        /// The system fee of the transaction.
        /// </summary>
        public long SystemFee { get; set { field = value; _hash = null; } }

        /// <summary>
        /// The network fee of the transaction.
        /// </summary>
        public long NetworkFee { get; set { field = value; _hash = null; } }

        /// <summary>
        /// Indicates that the transaction is only valid before this block height.
        /// </summary>
        public uint ValidUntilBlock { get; set { field = value; _hash = null; } }

        /// <summary>
        /// The signers of the transaction.
        /// </summary>
        public required Signer[] Signers { get; set { field = value; _hash = null; _size = 0; } }

        private Dictionary<Type, TransactionAttribute[]>? _attributesCache;
        /// <summary>
        /// The attributes of the transaction.
        /// </summary>
        public required TransactionAttribute[] Attributes { get; set { field = value; _attributesCache = null; _hash = null; _size = 0; } }

        /// <summary>
        /// The script of the transaction.
        /// </summary>
        public ReadOnlyMemory<byte> Script { get; set { field = value; _hash = null; _size = 0; } }

        public required Witness[] Witnesses { get; set { field = value; _size = 0; } }

        /// <summary>
        /// The size of a transaction header.
        /// </summary>
        public const int HeaderSize =
            sizeof(byte) +  //Version
            sizeof(uint) +  //Nonce
            sizeof(long) +  //SystemFee
            sizeof(long) +  //NetworkFee
            sizeof(uint);   //ValidUntilBlock

        /// <summary>
        /// The <see cref="NetworkFee"/> for the transaction divided by its <see cref="Size"/>.
        /// </summary>
        public long FeePerByte => NetworkFee / Size;

        private UInt256? _hash = null;

        /// <inheritdoc/>
        public UInt256 Hash
        {
            get
            {
                if (_hash == null)
                {
                    _hash = this.CalculateHash();
                }
                return _hash;
            }
        }

        InventoryType IInventory.InventoryType => InventoryType.TX;

        /// <summary>
        /// The sender is the first signer of the transaction, regardless of its <see cref="WitnessScope"/>.
        /// </summary>
        /// <remarks>Note: The sender will pay the fees of the transaction.</remarks>
        public UInt160 Sender => Signers[0].Account;

        private int _size;
        private int CanonicalSize => HeaderSize + Signers.GetVarSize() + Attributes.GetVarSize() + Script.GetVarSize() + Witnesses.GetVarSize();
        public int Size => _size == 0 ? _size = CanonicalSize : _size;

        void ISerializable.Deserialize(ref MemoryReader reader)
        {
            int startPosition = reader.Position;
            DeserializeUnsigned(ref reader);
            int unsignedBytes = reader.Position - startPosition;
            if (unsignedBytes >= MaxTransactionSize)
                throw new FormatException($"Transaction unsigned prefix ({unsignedBytes} B) exceeds MaxTransactionSize ({MaxTransactionSize} B).");
            Witnesses = DeserializeWitnesses(ref reader, Signers.Length, MaxTransactionSize - unsignedBytes);
            _size = reader.Position - startPosition;
            if (_size > MaxTransactionSize)
                throw new FormatException($"Transaction size ({_size} B) exceeds MaxTransactionSize ({MaxTransactionSize} B).");
        }

        private static Witness[] DeserializeWitnesses(ref MemoryReader reader, int expectedCount, int remainingBudget)
        {
            int startPos = reader.Position;
            ulong count = reader.ReadVarInt((ulong)expectedCount);
            if (count != (ulong)expectedCount)
                throw new FormatException($"Witnesses.Length({count}) != Signers.Length({expectedCount})");
            int left = remainingBudget - (reader.Position - startPos);
            if (left < expectedCount * 2)
                throw new FormatException("Transaction witnesses exceed MaxTransactionSize.");
            var witnesses = new Witness[expectedCount];
            for (int i = 0; i < expectedCount; i++)
            {
                int wStart = reader.Position;
                ReadOnlyMemory<byte> inv = reader.ReadVarMemory(Math.Min(Witness.MaxInvocationScript, Math.Max(0, left)));
                left -= reader.Position - wStart;
                if (left < 1)
                    throw new FormatException("Transaction witnesses exceed MaxTransactionSize.");
                int vStart = reader.Position;
                ReadOnlyMemory<byte> ver = reader.ReadVarMemory(Math.Min(Witness.MaxVerificationScript, left));
                left -= reader.Position - vStart;
                if (left < 0)
                    throw new FormatException("Transaction witnesses exceed MaxTransactionSize.");
                witnesses[i] = new Witness
                {
                    InvocationScript = inv,
                    VerificationScript = ver,
                };
            }
            return witnesses;
        }

        private static TransactionAttribute[] DeserializeAttributes(ref MemoryReader reader, int maxCount)
        {
            int count = (int)reader.ReadVarInt((ulong)maxCount);
            TransactionAttribute[] attributes = new TransactionAttribute[count];
            HashSet<TransactionAttributeType> hashset = new();
            for (int i = 0; i < count; i++)
            {
                TransactionAttribute attribute = TransactionAttribute.DeserializeFrom(ref reader);
                if (!attribute.AllowMultiple && !hashset.Add(attribute.Type))
                    throw new FormatException($"`{attribute.Type}` in Transaction is duplicate");
                attributes[i] = attribute;
            }
            return attributes;
        }

        private static Signer[] DeserializeSigners(ref MemoryReader reader, int maxCount)
        {
            int count = (int)reader.ReadVarInt((ulong)maxCount);
            if (count == 0) throw new FormatException("Signers in Transaction is empty");
            Signer[] signers = new Signer[count];
            HashSet<UInt160> hashset = new();
            for (int i = 0; i < count; i++)
            {
                Signer signer = reader.ReadSerializable<Signer>();
                if (!hashset.Add(signer.Account)) throw new FormatException($"`{signer.Account}` in Transaction is duplicate");
                signers[i] = signer;
            }
            return signers;
        }

        public void DeserializeUnsigned(ref MemoryReader reader)
        {
            int startPosition = reader.Position;
            Version = reader.ReadByte();
            if (Version > 0) throw new FormatException($"Invalid version: {Version}.");

            Nonce = reader.ReadUInt32();
            SystemFee = reader.ReadInt64();
            if (SystemFee < 0) throw new FormatException($"Invalid system fee: {SystemFee}.");

            NetworkFee = reader.ReadInt64();
            if (NetworkFee < 0) throw new FormatException($"Invalid network fee: {NetworkFee}.");

            if (SystemFee + NetworkFee < SystemFee)
                throw new FormatException($"Invalid fee: {SystemFee} + {NetworkFee} < {SystemFee}.");

            ValidUntilBlock = reader.ReadUInt32();
            Signers = DeserializeSigners(ref reader, MaxTransactionAttributes);
            Attributes = DeserializeAttributes(ref reader, MaxTransactionAttributes - Signers.Length);
            // A UOV registerKey call may carry its 66,576-byte public key in the transaction script.
            // Pre-allocation wire ceiling still enforces total unsigned bytes <= MaxTransactionSize (REQ-SA-FEE-002).
            int maxScriptBytes = MaxTransactionSize - (reader.Position - startPosition);
            if (maxScriptBytes <= 0)
                throw new FormatException($"Transaction unsigned prefix exceeds MaxTransactionSize ({MaxTransactionSize} B).");
            Script = reader.ReadVarMemory(maxScriptBytes);
            if (Script.Length == 0) throw new FormatException("Script in Transaction is empty");
            if (reader.Position - startPosition > MaxTransactionSize)
                throw new FormatException($"Transaction unsigned payload exceeds MaxTransactionSize ({MaxTransactionSize} B).");
        }

        public bool Equals(Transaction? other)
        {
            if (other is null) return false;
            if (ReferenceEquals(this, other)) return true;
            return Hash.Equals(other.Hash);
        }

        public override bool Equals(object? obj)
        {
            return Equals(obj as Transaction);
        }

        void IInteroperable.FromStackItem(StackItem stackItem)
        {
            throw new NotSupportedException();
        }

        /// <summary>
        /// Gets the attribute of the specified type.
        /// </summary>
        /// <typeparam name="T">The type of the attribute.</typeparam>
        /// <returns>The first attribute of this type. Or <see langword="null"/> if there is no attribute of this type.</returns>
        public T? GetAttribute<T>() where T : TransactionAttribute
        {
            return GetAttributes<T>().FirstOrDefault();
        }

        /// <summary>
        /// Gets all attributes of the specified type.
        /// </summary>
        /// <typeparam name="T">The type of the attributes.</typeparam>
        /// <returns>All the attributes of this type.</returns>
        public IEnumerable<T> GetAttributes<T>() where T : TransactionAttribute
        {
            _attributesCache ??= Attributes.GroupBy(p => p.GetType()).ToDictionary(p => p.Key, p => p.ToArray());
            if (_attributesCache.TryGetValue(typeof(T), out var result))
                return result.OfType<T>();
            return Enumerable.Empty<T>();
        }

        public override int GetHashCode()
        {
            return Hash.GetHashCode();
        }

        public UInt160[] GetScriptHashesForVerifying(DataCache snapshot)
        {
            return Signers.Select(p => p.Account).ToArray();
        }

        void ISerializable.Serialize(BinaryWriter writer)
        {
            ((IVerifiable)this).SerializeUnsigned(writer);
            writer.Write(Witnesses);
        }

        void IVerifiable.SerializeUnsigned(BinaryWriter writer)
        {
            writer.Write(Version);
            writer.Write(Nonce);
            writer.Write(SystemFee);
            writer.Write(NetworkFee);
            writer.Write(ValidUntilBlock);
            writer.Write(Signers);
            writer.Write(Attributes);
            writer.WriteVarBytes(Script.Span);
        }

        /// <summary>
        /// Converts the transaction to a JSON object.
        /// </summary>
        /// <param name="settings">The <see cref="ProtocolSettings"/> used during the conversion.</param>
        /// <returns>The transaction represented by a JSON object.</returns>
        public JObject ToJson(ProtocolSettings settings)
        {
            JObject json = new();
            json["hash"] = Hash.ToString();
            json["size"] = Size;
            json["version"] = Version;
            json["nonce"] = Nonce;
            json["sender"] = Sender.ToAddress(settings.AddressVersion);
            json["sysfee"] = SystemFee.ToString();
            json["netfee"] = NetworkFee.ToString();
            json["validuntilblock"] = ValidUntilBlock;
            json["signers"] = Signers.Select(p => p.ToJson()).ToArray();
            json["attributes"] = Attributes.Select(p => p.ToJson()).ToArray();
            json["script"] = Convert.ToBase64String(Script.Span);
            json["witnesses"] = Witnesses.Select(p => p.ToJson()).ToArray();
            return json;
        }

        /// <summary>
        /// Verifies the transaction.
        /// </summary>
        /// <param name="settings">The <see cref="ProtocolSettings"/> used to verify the transaction.</param>
        /// <param name="snapshot">The snapshot used to verify the transaction.</param>
        /// <param name="context">The <see cref="TransactionVerificationContext"/> used to verify the transaction.</param>
        /// <param name="conflictsList">The list of conflicting <see cref="Transaction"/> those fee should be excluded from sender's overall fee during <see cref="TransactionVerificationContext"/>-based verification in case of sender's match.</param>
        /// <returns>The result of the verification.</returns>
        public VerifyResult Verify(ProtocolSettings settings, DataCache snapshot, TransactionVerificationContext context, IEnumerable<Transaction> conflictsList)
        {
            VerifyResult result = VerifyStateIndependent(settings);
            if (result != VerifyResult.Succeed) return result;
            return VerifyStateDependent(settings, snapshot, context, conflictsList);
        }

        /// <summary>
        /// Verifies the state-dependent part of the transaction.
        /// </summary>
        /// <param name="settings">The <see cref="ProtocolSettings"/> used to verify the transaction.</param>
        /// <param name="snapshot">The snapshot used to verify the transaction.</param>
        /// <param name="context">The <see cref="TransactionVerificationContext"/> used to verify the transaction.</param>
        /// <param name="conflictsList">The list of conflicting <see cref="Transaction"/> those fee should be excluded from sender's overall fee during <see cref="TransactionVerificationContext"/>-based verification in case of sender's match.</param>
        /// <returns>The result of the verification.</returns>
        public virtual VerifyResult VerifyStateDependent(ProtocolSettings settings, DataCache snapshot, TransactionVerificationContext context, IEnumerable<Transaction> conflictsList)
        {
            if (SystemFee < 0 || NetworkFee < 0 || NetworkFee > long.MaxValue - SystemFee)
                return VerifyResult.Invalid;
            uint height = NativeContract.Ledger.CurrentIndex(snapshot);
            if (ValidUntilBlock <= height)
                return VerifyResult.Expired;
            if (ValidUntilBlock > height + snapshot.GetMaxValidUntilBlockIncrement(settings))
                return VerifyResult.NotYetValid;
            // Hardfork activation is judged at the height this transaction would be included in, not at the
            // committed tip. The bootstrap witness path and long-witness check read NextBlockIndex, so gating on the
            // tip would disagree on the activation block itself. The validity window and execution fee factor stay
            // tip-relative: those rules are defined against the current chain.
            uint activationHeight = ContractManagement.NextBlockIndex(snapshot);
            bool saActive = settings.IsSmartAccountEnabled(activationHeight);
            if (!saActive && Script.Length > ushort.MaxValue) return VerifyResult.OverSize;
            if (Witnesses.Length != Signers.Length || Signers.Length == 0) return VerifyResult.Invalid;
            for (int i = 0; i < Witnesses.Length; i++)
            {
                var w = Witnesses[i];
                if (w.VerificationScript.Length > Witness.MaxVerificationScript || w.InvocationScript.Length > Witness.MaxInvocationScript) return VerifyResult.OverSize;
                if (w.InvocationScript.Length <= Witness.LegacyMaxInvocationScript) continue;
                if (!IsLongWitnessAllowed(settings, snapshot, activationHeight, w)) return VerifyResult.OverSize;
            }
            UInt160[] hashes = GetScriptHashesForVerifying(snapshot);
            foreach (UInt160 hash in hashes)
                if (NativeContract.Policy.IsBlocked(snapshot, hash))
                    return VerifyResult.PolicyFail;
            if (!(context?.CheckTransaction(this, conflictsList, snapshot) ?? true)) return VerifyResult.InsufficientFunds;
            long attributesFee = 0;
            foreach (TransactionAttribute attribute in Attributes)
            {
                if (attribute.Type == TransactionAttributeType.NotaryAssisted && !settings.IsHardforkEnabled(Hardfork.HF_Echidna, height))
                    return VerifyResult.InvalidAttribute;
                if (!attribute.Verify(snapshot, this))
                    return VerifyResult.InvalidAttribute;
                attributesFee += attribute.CalculateNetworkFee(snapshot, this);
            }
            var netFeeDatoshi = NetworkFee - (Size * NativeContract.Policy.GetFeePerByte(snapshot)) - attributesFee;
            if (netFeeDatoshi < 0) return VerifyResult.InsufficientFunds;

            if (netFeeDatoshi > MaxVerificationGas) netFeeDatoshi = MaxVerificationGas;
            var execFeeFactor = NativeContract.Policy.GetExecFeeFactor(settings, snapshot, height);
            if (!SmartContract.Helper.TrySumDeterministicWitnessMinimumFees(
                    this, settings, snapshot, height, activationHeight, execFeeFactor, hashes,
                    out bool hasInvalidTemplateWitness, out long totalMinWitnessFee))
            {
                return VerifyResult.Invalid;
            }
            if (hasInvalidTemplateWitness) return VerifyResult.Invalid;
            if (totalMinWitnessFee > netFeeDatoshi) return VerifyResult.InsufficientFunds;

            for (int i = 0; i < hashes.Length; i++)
            {
                if (IsSignatureContract(Witnesses[i].VerificationScript.Span) && IsSingleSignatureInvocationScript(Witnesses[i].InvocationScript, out var _))
                    netFeeDatoshi -= execFeeFactor * SignatureContractCost();
                else if (IsMultiSigContract(Witnesses[i].VerificationScript.Span, out int m, out int n) && IsMultiSignatureInvocationScript(m, Witnesses[i].InvocationScript, out var _))
                {
                    netFeeDatoshi -= execFeeFactor * MultiSignatureContractCost(m, n);
                }
                else
                {
                    if (!this.VerifyWitness(settings, snapshot, hashes[i], Witnesses[i], netFeeDatoshi, out long fee))
                        return VerifyResult.Invalid;
                    netFeeDatoshi -= fee;
                }
                if (netFeeDatoshi < 0) return VerifyResult.InsufficientFunds;
            }
            return VerifyResult.Succeed;
        }

        /// <summary>
        /// Verifies the state-independent part of the transaction.
        /// </summary>
        /// <param name="settings">The <see cref="ProtocolSettings"/> used to verify the transaction.</param>
        /// <returns>The result of the verification.</returns>
        public virtual VerifyResult VerifyStateIndependent(ProtocolSettings settings)
        {
            if (SystemFee < 0 || NetworkFee < 0 || NetworkFee > long.MaxValue - SystemFee) return VerifyResult.Invalid;
            if (Signers.Length == 0 || Witnesses.Length != Signers.Length) return VerifyResult.Invalid;
            if (Size > MaxTransactionSize || Witnesses.Any(w => w.InvocationScript.Length > Witness.MaxInvocationScript || w.VerificationScript.Length > Witness.MaxVerificationScript)) return VerifyResult.OverSize;
            try
            {
                _ = new Script(Script, true);
            }
            catch (BadScriptException)
            {
                return VerifyResult.InvalidScript;
            }
            return VerifyTemplateSignatures(settings);
        }

        private VerifyResult VerifyTemplateSignatures(ProtocolSettings settings)
        {
            UInt160[] hashes = GetScriptHashesForVerifying(null!);
            Span<byte> pkDigest = stackalloc byte[32];
            for (int i = 0; i < hashes.Length; i++)
            {
                var witness = Witnesses[i];
                if (IsSignatureContract(witness.VerificationScript.Span) && IsSingleSignatureInvocationScript(witness.InvocationScript, out var signature))
                {
                    if (hashes[i] != witness.ScriptHash) return VerifyResult.Invalid;
                    var pubkey = witness.VerificationScript.Span[2..35];
                    try
                    {
                        if (!Crypto.VerifySignature(this.GetSignData(settings.Network), signature.Span, pubkey, ECCurve.Secp256r1))
                            return VerifyResult.InvalidSignature;
                    }
                    catch
                    {
                        return VerifyResult.Invalid;
                    }
                }
                else if (IsMultiSigContract(witness.VerificationScript.Span, out var m, out ECPoint[]? points) && IsMultiSignatureInvocationScript(m, witness.InvocationScript, out var signatures))
                {
                    if (hashes[i] != witness.ScriptHash) return VerifyResult.Invalid;
                    var n = points.Length;
                    var message = this.GetSignData(settings.Network);
                    try
                    {
                        for (int x = 0, y = 0; x < m && y < n;)
                        {
                            if (Crypto.VerifySignature(message, signatures[x].Span, points[y]))
                                x++;
                            y++;
                            if (m - x > n - y)
                                return VerifyResult.InvalidSignature;
                        }
                    }
                    catch
                    {
                        return VerifyResult.Invalid;
                    }
                }
                else if (SmartContract.Helper.IsUnifiedSignatureContract(witness.VerificationScript.Span))
                {
                    if (NativeContract.IsNative(hashes[i]) || hashes[i] != witness.ScriptHash)
                        return VerifyResult.Invalid;
                    if (!SmartContract.Native.SmartAccountProtocol.TryReadNativeUnifiedInvocation(
                            witness.InvocationScript, Witness.MaxInvocationScript,
                            out byte schemeId, out var pk, out var sig))
                        return VerifyResult.Invalid;
                    if (!SmartContract.Native.CryptoLib.TryGetScheme(schemeId, out var info)
                        || info.PublicKeySize is not { } pkLen || info.SignatureSize is not { } sigLen
                        || pk.Length != pkLen || sig.Length != sigLen)
                        return VerifyResult.Invalid;
                    SmartContract.Native.CryptoLib.ComputeKeyHash(info.Id, pk.Span, pkDigest);
                    if (!pkDigest.SequenceEqual(witness.VerificationScript.Span.Slice(2, 32)))
                        return VerifyResult.Invalid;
                }
                else if (SmartContract.Native.SmartAccountProtocol.IsProxyVerificationScript(witness.VerificationScript.Span, out UInt160 accountId))
                {
                    if (NativeContract.IsNative(hashes[i]) || hashes[i] != witness.ScriptHash)
                        return VerifyResult.Invalid;
                    if (!SmartContract.Native.SmartAccountProtocol.TryReadSingleDataPush(
                            witness.InvocationScript, Witness.MaxInvocationScript, out var proofBlob)
                        || proofBlob.IsEmpty)
                        return VerifyResult.Invalid;
                    byte tag = proofBlob.Span[0];
                    if (tag is not (SmartContract.Native.SmartAccountProtocol.ProofTagSingle
                        or SmartContract.Native.SmartAccountProtocol.ProofTagBootstrap
                        or SmartContract.Native.SmartAccountProtocol.ProofTagThreshold
                        or SmartContract.Native.SmartAccountProtocol.ProofTagSession
                        or SmartContract.Native.SmartAccountProtocol.ProofTagBootstrapThreshold))
                        return VerifyResult.Invalid;
                    if (tag == SmartContract.Native.SmartAccountProtocol.ProofTagBootstrap)
                    {
                        if (!SmartContract.Native.SmartAccountProtocol.TryReadBootstrapPrefix(Script, out UInt160 scriptAcc)
                            || scriptAcc != accountId
                            || !SmartContract.Native.SmartAccountProtocol.TryParseBootstrapProof(proofBlob.Span, out byte bScheme, out var bPk, out _)
                            || SmartContract.Native.SmartAccountProtocol.GetAccountIdFromKeyHash(
                                SmartContract.Native.CryptoLib.ComputeKeyHash(bScheme, bPk)) != accountId)
                            return VerifyResult.Invalid;
                    }
                    else if (tag == SmartContract.Native.SmartAccountProtocol.ProofTagBootstrapThreshold)
                    {
                        if (!SmartContract.Native.SmartAccountProtocol.TryReadBootstrapPrefix(Script, out UInt160 scriptAcc)
                            || scriptAcc != accountId
                            || !SmartContract.Native.SmartAccountProtocol.TryParseBootstrapThresholdProof(
                                proofBlob, _ => SmartContract.Native.SignatureSchemeStatus.Active,
                                out byte bm, out byte[][] bKeys, out _, out _)
                            || SmartContract.Native.SmartAccountProtocol.ComputeThresholdGenesisAccountId(bm, bKeys, out _) != accountId)
                            return VerifyResult.Invalid;
                    }
                }
            }
            return VerifyResult.Succeed;
        }

        public StackItem ToStackItem()
        {
            if (Signers.Length == 0) throw new ArgumentException("Sender is not specified in the transaction.");
            return new Array(new StackItem[]
            {
                // Computed properties
                Hash.ToArray(),

                // Transaction properties
                (int)Version,
                Nonce,
                Sender.ToArray(),
                SystemFee,
                NetworkFee,
                ValidUntilBlock,
                Script,
            });
        }

        internal static bool IsMultiSignatureInvocationScript(int m, ReadOnlyMemory<byte> invocationScript,
            [NotNullWhen(true)] out ReadOnlyMemory<byte>[]? sigs)
        {
            sigs = null;
            ReadOnlySpan<byte> span = invocationScript.Span;
            int i = 0;
            var signatures = new List<ReadOnlyMemory<byte>>();
            while (i < invocationScript.Length)
            {
                if (span[i++] != (byte)OpCode.PUSHDATA1) return false;
                if (i + 65 > invocationScript.Length) return false;
                if (span[i++] != 64) return false;
                signatures.Add(invocationScript[i..(i + 64)]);
                i += 64;
            }
            if (signatures.Count != m) return false;
            sigs = signatures.ToArray();
            return true;
        }

        internal static bool IsSingleSignatureInvocationScript(ReadOnlyMemory<byte> invocationScript,
            [NotNullWhen(true)] out ReadOnlyMemory<byte> sig)
        {
            sig = null;
            if (invocationScript.Length != 66) return false;
            ReadOnlySpan<byte> span = invocationScript.Span;
            if ((span[0] != (byte)OpCode.PUSHDATA1) || (span[1] != 64)) return false;
            sig = invocationScript[2..66];
            return true;
        }
    }
}
