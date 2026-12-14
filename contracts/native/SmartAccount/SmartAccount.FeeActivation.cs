#if SMARTACCOUNT_PAYMASTER
using Neo.Persistence;
using System;

namespace Neo.SmartContract.Native;

public sealed partial class SmartAccount
{
    internal static bool FeeServiceReady(ProtocolSettings settings, DataCache snapshot, uint height)
    {
        if (!settings.Hardforks.TryGetValue(Hardfork.HF_Paymaster, out uint activation) ||
            height < activation || !settings.IsSmartAccountEnabled(height) ||
            height == 0 || Ledger.CurrentIndex(snapshot) < activation)
            return false;
        var contract = ContractManagement.GetContract(snapshot, NativeContract.SmartAccount.Hash);
        return contract?.Manifest.Abi.GetMethod("setFeePlan", 3) is not null;
    }

    internal override ContractTask OnPersistAsync(ApplicationEngine engine)
    {
        var block = engine.PersistingBlock!;
        if (!engine.ProtocolSettings.IsHardforkEnabled(Hardfork.HF_Paymaster, block.Index))
            return ContractTask.CompletedTask;
        foreach (var tx in block.Transactions)
        {
            if (!IsFeeWitness(tx)) continue;
            if (!TryGetSponsorship(engine.ProtocolSettings, engine.SnapshotCache, block.Index, tx, out var claim))
                throw new InvalidOperationException("Invalid or exhausted fee plan");
            DebitFeePlan(engine.SnapshotCache, claim.SponsorId, claim.PlanId, claim.AccountId,
                checked(tx.NetworkFee + tx.SystemFee), block.Index);
        }
        return ContractTask.CompletedTask;
    }
}
#endif
