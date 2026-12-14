#if SMARTACCOUNT_PAYMASTER
using Neo.Cryptography;
using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract.Native;
using Neo.VM;
using System;
using System.Linq;

namespace Neo.SmartContract;

public partial class ApplicationEngine
{
    // Observe the original stack at the final ASSERT without changing the script.
    internal bool ReturnedTrueBeforeAssertion(int offset)
    {
        State = VMState.NONE;
        while (State == VMState.NONE && CurrentContext is { } context)
        {
            if (ReferenceEquals(context, EntryContext) && context.InstructionPointer == offset)
                return context.CurrentInstruction?.OpCode == OpCode.ASSERT &&
                    context.EvaluationStack.Count > 0 &&
                    context.EvaluationStack.Peek() is VM.Types.Boolean value && value.GetBoolean();
            // Same-script functions share the deployment state. Reject external dispatch
            // before executing it, even if the caller could handle the exception.
            if (!ReferenceEquals(context, EntryContext))
            {
                var state = context.GetState<ExecutionContextState>();
                if (state.Contract is null || !ReferenceEquals(state.CallingContext, EntryContext)) return false;
                var instruction = context.CurrentInstruction;
                if (instruction?.OpCode == OpCode.CALLT) return false;
                if (instruction?.OpCode == OpCode.SYSCALL)
                {
                    uint token = instruction.TokenU32;
                    if (token == System_Contract_Call || token == System_Runtime_LoadScript) return false;
                    // Bootstrap and native token transfers use their own native dispatch stubs.
                    if (token == System_Contract_CallNative && !NativeContract.IsNative(CurrentScriptHash!)) return false;
                }
            }
            ExecuteNext();
        }
        return false;
    }

    internal static bool CanAdmitSponsorship(ProtocolSettings settings, DataCache snapshot, Transaction tx)
    {
        if (!SmartAccount.IsFeeWitness(tx)) return true;
        var block = CreateDummyBlock(snapshot, settings);
        block.Header.MerkleRoot = tx.Hash;
        block.Transactions = [tx];
        return PaymasterCandidate.Validate(settings, snapshot, block);
    }
}

/// <summary>Pre-vote validation for the opt-in fee extension. The caller retains the parent.</summary>
public static class PaymasterCandidate
{
    private static readonly Script OnPersist = NativeTrigger(ApplicationEngine.System_Contract_NativeOnPersist);
    private static readonly Script PostPersist = NativeTrigger(ApplicationEngine.System_Contract_NativePostPersist);

    private static Script NativeTrigger(InteropDescriptor service)
    {
        using var sb = new ScriptBuilder();
        sb.EmitSysCall(service);
        return sb.ToArray();
    }

    public static bool NeedsTrial(Transaction tx) => SmartAccount.IsFeeWitness(tx);

    // dBFT has not filled the Merkle root or consensus witness. Build a
    // separate header to keep the original proposal's cached hash intact.
    public static bool ValidateProposal(ProtocolSettings settings, DataCache parent, Header header, Transaction[] transactions)
    {
        if (!transactions.Any(NeedsTrial)) return true;
        var block = new Block
        {
            Header = new Header
            {
                Version = header.Version, Index = header.Index, PrevHash = header.PrevHash,
                Timestamp = header.Timestamp, Nonce = header.Nonce, PrimaryIndex = header.PrimaryIndex,
                NextConsensus = header.NextConsensus, Witness = Witness.Empty,
                MerkleRoot = MerkleTree.ComputeRoot(transactions.Select(tx => tx.Hash).ToArray())
            },
            Transactions = transactions
        };
        return block.VerifyTransactionsAgainstParent(settings, parent);
    }

    internal static bool Validate(ProtocolSettings settings, DataCache parent, Block block)
    {
        if (!block.Transactions.Any(NeedsTrial)) return true;
        if (!SmartAccount.FeeServiceReady(settings, parent, block.Index)) return false;
        var trial = parent.CloneCache();
        using (var start = ApplicationEngine.Create(TriggerType.OnPersist, null, trial, block, settings, 0))
        {
            start.LoadScript(OnPersist);
            if (start.Execute() != VMState.HALT) return false;
        }

        // Keep the outer snapshot private. An ordinary fault discards just its
        // child. A failed sponsorship invalidates the entire trial.
        foreach (var tx in block.Transactions)
        {
            var changes = trial.CloneCache();
            using var vm = ApplicationEngine.Create(TriggerType.Application, tx, changes, block, settings, tx.SystemFee);
            vm.LoadScript(tx.Script);
            if (NeedsTrial(tx))
            {
                if (!SmartAccount.TryGetSponsorship(settings, parent, block.Index, tx, out var claim)) return false;
                if (claim.Action is { } action && !SmartAccount.DeploymentStillMatches(parent, changes, action)) return false;
                if ((claim.Action is not null || claim.Token is not null)
                    && !vm.ReturnedTrueBeforeAssertion(tx.Script.Length - 1)) return false;
                if (vm.Execute() != VMState.HALT || (claim.Action is null && !Matches(vm, changes, claim))) return false;
            }
            else vm.Execute();
            if (vm.State == VMState.HALT) changes.Commit();
            NativeContract.Ledger.SetTransactionVMState(trial, tx.Hash, vm.State);
        }
        using var end = ApplicationEngine.Create(TriggerType.PostPersist, null, trial, block, settings, 0);
        end.LoadScript(PostPersist);
        return end.Execute() == VMState.HALT;
    }

    private static bool Matches(ApplicationEngine engine, DataCache changes, SmartAccount.Sponsorship claim)
    {
        if (!SmartAccount.AccountExists(changes, claim.AccountId)) return false;
        var address = SmartAccountProtocol.GetAccountAddress(claim.AccountId);
        bool created = false, transferred = claim.Token is null;
        foreach (var note in engine.Notifications)
        {
            var data = note.State;
            if (note.ScriptHash == NativeContract.SmartAccount.Hash && note.EventName == "AccountCreated" &&
                data.Count == 4 && data[0] is VM.Types.ByteString id && id.GetSpan().SequenceEqual(claim.AccountId.GetSpan()) &&
                data[1] is VM.Types.ByteString holder && holder.GetSpan().SequenceEqual(address.GetSpan()) &&
                data[2] is VM.Types.Integer scheme && scheme.GetInteger() == 4 &&
                data[3] is VM.Types.ByteString key && key.GetSpan().SequenceEqual(claim.KeyHash))
                created = true;
            if (claim.Source is not null && note.ScriptHash == claim.Token && note.EventName == "Transfer" &&
                data.Count == 3 && data[0] is VM.Types.ByteString from && from.GetSpan().SequenceEqual(claim.Source.GetSpan()) &&
                data[1] is VM.Types.ByteString to && to.GetSpan().SequenceEqual(address.GetSpan()) &&
                data[2] is VM.Types.Integer amount && amount.GetInteger() == claim.Amount)
                transferred = true;
        }
        return created && transferred;
    }
}
#endif
