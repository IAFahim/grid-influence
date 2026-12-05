namespace Gi.Tests;

internal static class SharedStamp
{
    public static byte In(Func<byte, byte> make, params byte[] worlds)
    {
        var id = make(worlds[0]);
        for (var i = 1; i < worlds.Length; i++)
            if (make(worlds[i]) != id)
                throw new InvalidOperationException("the worlds did not make their stamps in the same order");
        return id;
    }
}
