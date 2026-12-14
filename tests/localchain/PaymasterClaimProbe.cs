// Disposable Neo Express contract. A false result must leave the prior count intact.
using System.Numerics;
using Neo.SmartContract.Framework;
using Neo.SmartContract.Framework.Attributes;
using Neo.SmartContract.Framework.Services;

public class PaymasterClaimProbe : SmartContract
{
    [Safe]
    public static BigInteger Claims(UInt160 user)
    {
        var value = Storage.Get(Storage.CurrentReadOnlyContext, user);
        return value is null ? BigInteger.Zero : (BigInteger)value;
    }

    public static bool Claim(UInt160 user, byte[] campaign)
    {
        if (!Runtime.CheckWitness(user)) return false;
        Storage.Put(Storage.CurrentContext, user, Claims(user) + 1);
        return campaign.Length == 2 && campaign[0] == 7 && campaign[1] != 0;
    }
}
