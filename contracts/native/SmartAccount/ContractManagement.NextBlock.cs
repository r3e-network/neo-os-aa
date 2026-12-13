// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Neo.Persistence;

namespace Neo.SmartContract.Native
{
    public sealed partial class ContractManagement
    {
        /// <summary>Height of the next block to be persisted over <paramref name="snapshot"/>.</summary>
        internal static uint NextBlockIndex(IReadOnlyStore snapshot) =>
            checked(NativeContract.Ledger.CurrentIndex(snapshot) + 1);
    }
}
