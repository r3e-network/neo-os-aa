// Local Neo Express measurement only. All rows belong to this disposable contract.
using Neo.SmartContract.Framework;
using Neo.SmartContract.Framework.Services;

public class MarkerProbe : SmartContract
{
    private const int HashSize = 32;
    private const int Batch = 32;
    private static readonly byte[] Old = new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 255 };
    private static readonly byte[] Current = new byte[] { 0, 0, 0, 0, 0, 0, 0, 1, 0 };

    private static byte[] Prefix(byte tag, byte[] owner)
    {
        ExecutionEngine.Assert(owner.Length == 20);
        return new byte[] { tag }.Concat(owner);
    }

    private static void Check(byte[] hashes)
    {
        ExecutionEngine.Assert(hashes.Length > 0 && hashes.Length <= Batch * HashSize && hashes.Length % HashSize == 0);
    }

    public static void Seed(byte[] owner, byte[] hashes, bool current)
    {
        Check(hashes);
        var generation = current ? Current : Old;
        var compact = Prefix(1, owner);
        var indexed = Prefix(2, owner).Concat(generation);
        var value = new byte[] { 1 }.Concat(generation);
        var context = Storage.CurrentContext;
        for (int offset = 0; offset < hashes.Length; offset += HashSize)
        {
            var digest = hashes.Range(offset, HashSize);
            Storage.Put(context, compact.Concat(digest), value);
            Storage.Put(context, indexed.Concat(digest), new byte[0]);
        }
    }

    public static int Named(byte[] owner, byte[] hashes)
    {
        Check(hashes);
        var prefix = Prefix(1, owner);
        var expected = (ByteString)new byte[] { 1 }.Concat(Old);
        var context = Storage.CurrentContext;
        int removed = 0;
        for (int offset = 0; offset < hashes.Length; offset += HashSize)
        {
            var key = prefix.Concat(hashes.Range(offset, HashSize));
            if (Storage.Get(context, key) == expected)
            {
                Storage.Delete(context, key);
                removed++;
            }
        }
        return removed;
    }

    public static int Range(byte[] owner, int limit)
    {
        ExecutionEngine.Assert(limit > 0 && limit <= Batch);
        var prefix = Prefix(2, owner).Concat(Old);
        var context = Storage.CurrentContext;
        var rows = Storage.Find(context, prefix, FindOptions.KeysOnly);
        int removed = 0;
        while (removed < limit && rows.Next())
        {
            Storage.Delete(context, (ByteString)rows.Value);
            removed++;
        }
        return removed;
    }
}
