using System;
using Xunit;

namespace Gi.Entities.Columns.Tests;

public sealed class RecordingHostileInputTests
{
    private static byte[] KeyframeClaiming(int sources)
    {
        var writer = new GiByteWriter(64);
        foreach (var b in "GIRC"u8) writer.Byte(b);
        writer.Varint(GiRecordingCodec.Version);
        writer.Byte(0);
        writer.Float(0f);
        writer.Float(0f);
        writer.Varint(0);
        writer.Varint(0);
        writer.Varint(0);
        writer.Varint(0);
        writer.Varint(1);
        writer.Varint(0);
        writer.Varint((ulong)sources);
        var bytes = new byte[writer.Length];
        Array.Copy(writer.Buffer, bytes, writer.Length);
        return bytes;
    }

    [Fact]
    public void ATinyRecordingThatClaimsMillionsOfKeyframeSourcesIsRefusedBeforeItAllocatesThem()
    {
        var hostile = KeyframeClaiming(1 << 22);
        GiRecordingCodec.TryDecode(KeyframeClaiming(1), out _);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var decoded = GiRecordingCodec.TryDecode(hostile, out _);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.False(decoded);
        Assert.True(allocated < 1 << 20, $"decoding {hostile.Length} bytes allocated {allocated} bytes");
    }
}
