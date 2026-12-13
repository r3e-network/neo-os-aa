// Isolated VM cost experiment. No account control or transfer methods.
using Neo.SmartContract.Framework;
using Neo.SmartContract.Framework.Attributes;
using Neo.SmartContract.Framework.Native;
using Neo.SmartContract.Framework.Services;

[ContractPermission(Temporary, "get", "put", "getExpiration")]
public class LeaseLayoutProbe : SmartContract
{
    private const string Temporary = "0x93463501fc72d6a55ba38ead9c8b1ae91b15c2bb";
    [InitialValue(Temporary, ContractParameterType.Hash160)]
    private static readonly UInt160 Store = default!;
    private const byte Combined = 1;
    private const byte Resident = 2;
    private const byte Split = 3;

    private static byte[] Slot(byte[] key) => new byte[] { 1 }.Concat(key);
    private static byte[] TermsKey(byte[] key) =>
        (byte[])CryptoLib.Sha256((ByteString)new byte[] { 2 }.Concat(key));

    private static void Put(byte[] key, byte[] value, ulong end) =>
        Contract.Call(Store, "put", CallFlags.All, key, value, end);

    private static ByteString Get(byte[] key) =>
        (ByteString)Contract.Call(Store, "get", CallFlags.ReadOnly, key);

    public static void Grant(byte layout, UInt160 owner, byte[] material, byte[] terms,
        ulong until, ulong horizon, byte generation)
    {
        ExecutionEngine.Assert(Runtime.CheckWitness(owner));
        ExecutionEngine.Assert(layout >= Combined && layout <= Split && terms.Length == 33);
        ExecutionEngine.Assert(Runtime.Time < until && until <= horizon && generation >= 1 && generation <= 7);
        bool supplied = material.Length != 32;
        ExecutionEngine.Assert(supplied == (generation == 1 || layout == Combined));
        byte[] hash = supplied ? (byte[])CryptoLib.Sha256((ByteString)material) : material;
        byte[] key = ((byte[])owner).Concat(hash);
        var context = Storage.CurrentContext;
        var old = Storage.Get(context, Slot(key));
        ExecutionEngine.Assert(old == null ? generation == 1 : old[0] == layout && old[1] + 1 == generation);
        byte[] marker = new byte[] { layout, generation };
        if (layout == Combined)
        {
            Put(key, terms.Concat(material), until);
        }
        else
        {
            if (supplied) Put(key, material, horizon);
            else ExecutionEngine.Assert((ulong)Contract.Call(Store, "getExpiration", CallFlags.ReadOnly, key) == horizon);
            if (layout == Resident)
            {
                byte[] time = (byte[])(ByteString)(System.Numerics.BigInteger)until;
                marker = marker.Concat(terms).Concat(time.Concat(new byte[8]).Range(0, 8));
            }
            else Put(TermsKey(key), terms, until);
        }
        Storage.Put(context, Slot(key), marker);
    }

    public static ByteString Read(UInt160 owner, byte[] hash, byte generation)
    {
        byte[] key = ((byte[])owner).Concat(hash);
        var row = Storage.Get(Storage.CurrentReadOnlyContext, Slot(key));
        if (row == null || row[1] != generation) return ByteString.Empty;
        if (row[0] == Combined) return Get(key) ?? ByteString.Empty;
        ByteString terms;
        if (row[0] == Resident)
        {
            if (Runtime.Time > (ulong)(System.Numerics.BigInteger)(ByteString)((byte[])row).Range(35, 8))
                return ByteString.Empty;
            terms = (ByteString)((byte[])row).Range(2, 33);
        }
        else
        {
            terms = Get(TermsKey(key));
            if (terms == null) return ByteString.Empty;
        }
        var tagged = Get(key);
        return tagged == null ? ByteString.Empty : (ByteString)((byte[])terms).Concat((byte[])tagged);
    }
}
