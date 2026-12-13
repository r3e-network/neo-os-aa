// Local measurement fixture only. This contract stores synthetic session markers.
using Neo.SmartContract.Framework;
using Neo.SmartContract.Framework.Services;

public class PackedMarkerProbe : SmartContract
{
    private const int Header = 10;
    private const int Suffix = 31;
    private const int Capacity = 4;
    private static readonly byte[] Clock = new byte[] { 0 };
    private static readonly byte[] Old = new byte[] { 1, 0, 0, 0, 0, 0, 0, 0, 0, 255 };
    private static readonly byte[] Current = new byte[] { 1, 0, 0, 0, 0, 0, 0, 0, 1, 0 };

    public static int Advance()
    {
        var context = Storage.CurrentContext;
        ExecutionEngine.Assert(Storage.Get(context, Clock) == null);
        Storage.Put(context, Clock, Current);
        return 256;
    }

    private static ByteString Stamp(StorageContext context, byte[] owner, byte[] digest)
    {
        ExecutionEngine.Assert(owner.Length == 20 && digest.Length == 32);
        return Storage.Get(context, Clock) ?? (ByteString)Old;
    }

    public static int Plain(byte[] owner, byte[] digest)
    {
        var context = Storage.CurrentContext;
        var stamp = Stamp(context, owner, digest);
        var key = new byte[] { 1 }.Concat(owner).Concat(digest);
        if (Storage.Get(context, key) == stamp) return 0;
        Storage.Put(context, key, stamp);
        return 1;
    }

    public static int Group(byte[] owner, byte[] digest)
    {
        var context = Storage.CurrentContext;
        var stamp = Stamp(context, owner, digest);
        var single = new byte[] { 2 }.Concat(owner).Concat(digest);
        var prior = Storage.Get(context, single);
        // An overflow digest always reuses the same row in later generations.
        if (prior != null)
        {
            if (prior == stamp) return 0;
            Storage.Put(context, single, stamp);
            return 1;
        }

        var key = new byte[] { 3 }.Concat(owner).Concat(digest.Range(0, 1));
        var tail = (ByteString)digest.Range(1, Suffix);
        var value = Storage.Get(context, key);
        if (value == null || (ByteString)((byte[])value).Range(0, Header) != stamp)
        {
            Storage.Put(context, key, stamp.Concat(tail));
            return 1;
        }
        for (int pos = Header; pos < value.Length; pos += Suffix)
            if ((ByteString)((byte[])value).Range(pos, Suffix) == tail) return 0;
        if (value.Length == Header + Capacity * Suffix)
            Storage.Put(context, single, stamp);
        else
            Storage.Put(context, key, value.Concat(tail));
        return 1;
    }
}
