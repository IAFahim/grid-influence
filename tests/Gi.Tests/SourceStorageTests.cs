using Xunit;

namespace Gi.Tests;

public sealed unsafe class SourceStorageTests
{
    [Fact]
    public void OddBulkRestoreAndNextGrowthPreserveTheSnapshot()
    {
        var original = World.New();
        var restored = World.New();
        try
        {
            var stamp = Stamp.Box(original, 1, 1, 2);
            Grid.New(original, 6, 0, 0, 64);
            var layer = Layer.New(original);
            for (var i = 0; i < 65; i++)
            {
                var (row, column) = Math.DivRem(i, 32);
                World.Place(original, layer, column + 0.5f, row + 0.5f, stamp, 1);
            }

            World.Process(original);
            var snapshot = new byte[World.SnapshotSize(original)];
            Assert.True(World.TrySnapshot(original, snapshot, out _));
            Assert.True(World.TryRestore(restored, snapshot));
            var sources = &World.GetContext(restored)->Sources;
            Assert.Equal(65, sources->Slots);
            Assert.Equal((nuint)0, (nuint)sources->Mark.Chunks[0] % sizeof(long));
            Assert.Equal((nuint)0, (nuint)sources->Gen.Chunks[0] % sizeof(uint));

            Assert.Equal(World.Place(original, layer, 4.5f, 4.5f, stamp, -2),
                World.Place(restored, layer, 4.5f, 4.5f, stamp, -2));
            World.Process(original);
            World.Process(restored);
            var expected = new byte[World.SnapshotSize(original)];
            var actual = new byte[World.SnapshotSize(restored)];
            Assert.True(World.TrySnapshot(original, expected, out _));
            Assert.True(World.TrySnapshot(restored, actual, out _));
            Assert.Equal(expected, actual);
        }
        finally
        {
            World.Free(original);
            World.Free(restored);
        }
    }

    [Fact]
    public void FirstSourceStartsSmallAndGrowthKeepsSourceStateAcrossChunks()
    {
        var world = World.New();
        try
        {
            Grid.New(world, 6, 0, 0, 64);
            var layer = Layer.New(world);
            var stamp = Stamp.Box(world, 3, 3, 10);
            var first = World.Place(world, layer, 10.5f, 20.5f, stamp, -2);
            var sources = &World.GetContext(world)->Sources;
            Assert.InRange(sources->Slots, 1, 64);
            Assert.InRange(sources->GenFloor.Capacity, 1, 64);

            World.Process(world);
            Assert.Equal(-20, World.Query(world, 0, layer, 10, 20));
            World.Expire(world, first, 2);
            var count = SourceColumns.ChunkSlots * 2 + 1;
            var ids = new World.SourceId[count];
            ids[0] = first;
            for (var i = 1; i < count; i++)
                ids[i] = World.Place(world, layer, 42.5f, 40.5f, stamp, 1);

            Assert.Equal(3, sources->Chunks);
            Assert.Equal(3 * SourceColumns.ChunkSlots, sources->Slots);
            Assert.True(World.TryGetSourceSpec(world, first, out var spec));
            Assert.Equal(-2, spec.Gain);
            Assert.Equal(10.5f, spec.X);
            Assert.Equal(20.5f, spec.Y);
            foreach (var slot in new[] { 63, 64, SourceColumns.ChunkSlots - 1, SourceColumns.ChunkSlots, count - 1 })
            {
                Assert.Equal((uint)slot, ids[slot].Slot);
                Assert.True(World.TryGetSourceSpec(world, ids[slot], out _));
            }

            World.Process(world);
            Assert.Equal(-20, World.Query(world, 0, layer, 10, 20));
            Assert.Equal(short.MaxValue, World.Query(world, 0, layer, 42, 40));
            World.Process(world);
            Assert.Equal(0, World.Query(world, 0, layer, 10, 20));
            Assert.False(World.TryGetSourceSpec(world, first, out _));

            var replacement = World.Place(world, layer, 10.5f, 20.5f, stamp, 1);
            Assert.Equal(first.Slot, replacement.Slot);
            Assert.True(replacement.Generation > first.Generation);
            Assert.False(World.TryGetSourceSpec(world, first, out _));
        }
        finally
        {
            World.Free(world);
        }
    }
}
