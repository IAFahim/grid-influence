using Xunit;

namespace Gi.Tests;

public sealed class ColumnSenseTests : IDisposable
{
    private readonly byte _box;
    private readonly byte _cone;
    private readonly byte _derived;
    private readonly byte _layer;
    private readonly World.SourceId _second;
    private readonly World.SourceId _third;
    private readonly byte _world = World.New();

    public ColumnSenseTests()
    {
        Grid.New(_world, 7, 0f, 0f, 128f);
        _box = Stamp.Box(_world, 8, 8, 100);
        _cone = Stamp.Cone(_world, 5, -80, 270);
        var dome = Stamp.Dome(_world, 6, 90);
        _layer = Layer.New(_world);
        _derived = Layer.Sum(_world, _layer, 1, _layer, 2);
        var first = World.Place(_world, _layer, 40f, 40f, _box, 3);
        _second = World.Place(_world, _layer, 44f, 44f, dome, 2);
        _third = World.Place(_world, _layer, 60f, 40f, _cone, -2);
        World.Turn(_world, _third, 1.1f);
        World.Scale(_world, _third, 1.5f);
        World.Process(_world);
        Assert.True(first != default && _second != default && _third != default);
    }

    public void Dispose()
    {
        World.Free(_world);
    }

    private World.SourceId ExcludeAt(int index)
    {
        return index % 3 == 0 ? default : index % 3 == 1 ? _second : _third;
    }

    [Fact]
    public unsafe void ValueAndGradientColumnsMatchScalarAtGridAndFloatBoundaries()
    {
        float[] xs = [39.999f, 40f, 40.999f, 41f, 127.999f, 128f, -float.Epsilon, 0f,
            float.PositiveInfinity, float.MinValue, float.NaN, float.MaxValue, 2f, 40f, 41f, 60f, 64f];
        float[] ys = [40f, 40f, 40f, 41f, 64f, 64f, 40f, 40f,
            42f, 43f, 44f, 45f, float.NegativeInfinity, float.NaN, 0f, 127f, 64f];
        Span<short> values = stackalloc short[xs.Length];
        Span<short> valuesWithGradient = stackalloc short[xs.Length];
        Span<float> gradientX = stackalloc float[xs.Length];
        Span<float> gradientY = stackalloc float[xs.Length];
        ulong valueCoverage;
        ulong gradientCoverage;
        fixed (float* x = xs, y = ys, gx = gradientX, gy = gradientY)
        fixed (short* value = values, valueWithGradient = valuesWithGradient)
        {
            Assert.Equal(World.ReadStatus.Partial,
                World.SenseColumn(_world, _layer, x, y, xs.Length, value, &valueCoverage));
            Assert.Equal(World.ReadStatus.Partial,
                World.SenseGradientColumn(_world, _layer, x, y, null, xs.Length, valueWithGradient, gx, gy,
                    &gradientCoverage));
        }

        for (var i = 0; i < xs.Length; i++)
        {
            var valueCovered = World.TrySense(_world, _layer, xs[i], ys[i], out var expected);
            var gradientCovered = World.TrySenseGradient(_world, _layer, xs[i], ys[i], out var gx, out var gy);
            var bit = 1ul << i;
            Assert.Equal(valueCovered, (valueCoverage & bit) != 0);
            Assert.Equal(gradientCovered, (gradientCoverage & bit) != 0);
            Assert.Equal(expected, values[i]);
            Assert.Equal(expected, valuesWithGradient[i]);
            Assert.Equal(gx, gradientX[i]);
            Assert.Equal(gy, gradientY[i]);
        }
    }

    [Fact]
    public unsafe void SenseColumnWithExcludes_MatchesScalarSense()
    {
        const int count = 48;
        var random = new Random(1400);
        Span<float> xs = stackalloc float[count];
        Span<float> ys = stackalloc float[count];
        Span<World.SourceId> excludes = stackalloc World.SourceId[count];
        Span<short> batch = stackalloc short[count];
        Span<short> scalar = stackalloc short[count];
        Span<ulong> whole = stackalloc ulong[(count + 63) >> 6];
        FillCoordinates(random, xs, ys, count);
        for (var i = 0; i < count; i++) excludes[i] = ExcludeAt(i);

        var scalarComplete = true;
        fixed (float* xPointer = xs)
        fixed (float* yPointer = ys)
        fixed (World.SourceId* excludePointer = excludes)
        fixed (short* batchPointer = batch)
        fixed (short* scalarPointer = scalar)
        fixed (ulong* wholePointer = whole)
        {
            for (var i = 0; i < count; i++)
            {
                bool filled;
                if (excludes[i].Generation != 0)
                    filled = World.TrySense(_world, _layer, xs[i], ys[i], excludes[i], out scalarPointer[i]);
                else
                    filled = World.TrySense(_world, _layer, xs[i], ys[i], out scalarPointer[i]);
                scalarComplete &= filled;
            }

            var batchComplete =
                World.SenseColumn(_world, _layer, xPointer, yPointer, excludePointer, count, batchPointer,
                    wholePointer) == World.ReadStatus.Complete;
            Assert.Equal(scalarComplete, batchComplete);
        }

        Assert.True(batch.SequenceEqual(scalar));
        AssertMaskMatchesCompleteness(whole, count, scalarComplete);
    }

    [Fact]
    public unsafe void SenseGradientColumn_MatchesScalarGradient()
    {
        const int count = 48;
        var random = new Random(1401);
        Span<float> xs = stackalloc float[count];
        Span<float> ys = stackalloc float[count];
        Span<World.SourceId> excludes = stackalloc World.SourceId[count];
        Span<float> batchX = stackalloc float[count];
        Span<float> batchY = stackalloc float[count];
        Span<float> scalarX = stackalloc float[count];
        Span<float> scalarY = stackalloc float[count];
        Span<ulong> whole = stackalloc ulong[(count + 63) >> 6];
        FillCoordinates(random, xs, ys, count);
        for (var i = 0; i < count; i++) excludes[i] = ExcludeAt(i);

        var scalarComplete = true;
        fixed (float* xPointer = xs)
        fixed (float* yPointer = ys)
        fixed (World.SourceId* excludePointer = excludes)
        fixed (float* batchXPointer = batchX)
        fixed (float* batchYPointer = batchY)
        fixed (float* scalarXPointer = scalarX)
        fixed (float* scalarYPointer = scalarY)
        fixed (ulong* wholePointer = whole)
        {
            for (var i = 0; i < count; i++)
            {
                bool filled;
                if (excludes[i].Generation != 0)
                    filled = World.TrySenseGradient(_world, _layer, xs[i], ys[i], excludes[i], out scalarXPointer[i],
                        out scalarYPointer[i]);
                else
                    filled = World.TrySenseGradient(_world, _layer, xs[i], ys[i], out scalarXPointer[i],
                        out scalarYPointer[i]);
                scalarComplete &= filled;
            }

            var batchComplete = World.SenseGradientColumn(
                _world, _layer, xPointer, yPointer, excludePointer, count, batchXPointer, batchYPointer,
                wholePointer) == World.ReadStatus.Complete;
            Assert.Equal(scalarComplete, batchComplete);
        }

        Assert.True(batchX.SequenceEqual(scalarX));
        Assert.True(batchY.SequenceEqual(scalarY));
        AssertMaskMatchesCompleteness(whole, count, scalarComplete);
    }

    [Fact]
    public unsafe void SenseAreaColumn_MatchesScalarArea()
    {
        const int count = 48;
        var random = new Random(1402);
        Span<float> xs = stackalloc float[count];
        Span<float> ys = stackalloc float[count];
        Span<float> reaches = stackalloc float[count];
        Span<World.SourceId> excludes = stackalloc World.SourceId[count];
        Span<long> batch = stackalloc long[count];
        Span<long> scalar = stackalloc long[count];
        Span<ulong> whole = stackalloc ulong[(count + 63) >> 6];
        FillCoordinates(random, xs, ys, count);
        for (var i = 0; i < count; i++)
        {
            reaches[i] = 2f + i % 12;
            excludes[i] = ExcludeAt(i);
        }

        var scalarComplete = true;
        fixed (float* xPointer = xs)
        fixed (float* yPointer = ys)
        fixed (float* reachPointer = reaches)
        fixed (World.SourceId* excludePointer = excludes)
        fixed (long* batchPointer = batch)
        fixed (long* scalarPointer = scalar)
        fixed (ulong* wholePointer = whole)
        {
            for (var i = 0; i < count; i++)
            {
                bool filled;
                if (excludes[i].Generation != 0)
                    filled = World.TrySenseArea(_world, _layer, xs[i], ys[i], reaches[i], excludes[i],
                        out scalarPointer[i]);
                else
                    filled = World.TrySenseArea(_world, _layer, xs[i], ys[i], reaches[i], out scalarPointer[i]);
                scalarComplete &= filled;
            }

            var batchComplete = World.SenseAreaColumn(
                                    _world, _layer, xPointer, yPointer, reachPointer, excludePointer, count,
                                    batchPointer, wholePointer) ==
                                World.ReadStatus.Complete;
            Assert.Equal(scalarComplete, batchComplete);
        }

        Assert.True(batch.SequenceEqual(scalar));
        AssertMaskMatchesCompleteness(whole, count, scalarComplete);
    }

    [Fact]
    public unsafe void SenseMaxColumn_MatchesScalarMax()
    {
        const int count = 48;
        var random = new Random(1403);
        Span<float> xs = stackalloc float[count];
        Span<float> ys = stackalloc float[count];
        Span<float> reaches = stackalloc float[count];
        Span<short> batch = stackalloc short[count];
        Span<short> scalar = stackalloc short[count];
        Span<float> batchX = stackalloc float[count];
        Span<float> batchY = stackalloc float[count];
        Span<float> scalarX = stackalloc float[count];
        Span<float> scalarY = stackalloc float[count];
        Span<ulong> whole = stackalloc ulong[(count + 63) >> 6];
        FillCoordinates(random, xs, ys, count);
        for (var i = 0; i < count; i++) reaches[i] = 3f + i % 15;

        var scalarComplete = true;
        fixed (float* xPointer = xs)
        fixed (float* yPointer = ys)
        fixed (float* reachPointer = reaches)
        fixed (short* batchPointer = batch)
        fixed (short* scalarPointer = scalar)
        fixed (float* batchXPointer = batchX)
        fixed (float* batchYPointer = batchY)
        fixed (float* scalarXPointer = scalarX)
        fixed (float* scalarYPointer = scalarY)
        fixed (ulong* wholePointer = whole)
        {
            for (var i = 0; i < count; i++)
                scalarComplete &= World.TrySenseMax(_world, _layer, xs[i], ys[i], reaches[i],
                    out scalarPointer[i], out scalarXPointer[i], out scalarYPointer[i]);

            var batchComplete = World.SenseMaxColumn(
                _world, _layer, xPointer, yPointer, reachPointer, count, batchPointer, batchXPointer, batchYPointer,
                wholePointer) == World.ReadStatus.Complete;
            Assert.Equal(scalarComplete, batchComplete);
        }

        Assert.True(batch.SequenceEqual(scalar));
        Assert.True(batchX.SequenceEqual(scalarX));
        Assert.True(batchY.SequenceEqual(scalarY));
        AssertMaskMatchesCompleteness(whole, count, scalarComplete);
    }

    [Fact]
    public unsafe void SenseNearestColumn_MatchesScalarNearest()
    {
        const int count = 48;
        var random = new Random(1404);
        Span<float> xs = stackalloc float[count];
        Span<float> ys = stackalloc float[count];
        Span<float> reaches = stackalloc float[count];
        Span<short> thresholds = stackalloc short[count];
        Span<short> batch = stackalloc short[count];
        Span<short> scalar = stackalloc short[count];
        Span<float> batchX = stackalloc float[count];
        Span<float> batchY = stackalloc float[count];
        Span<float> scalarX = stackalloc float[count];
        Span<float> scalarY = stackalloc float[count];
        Span<ulong> found = stackalloc ulong[(count + 63) >> 6];
        FillCoordinates(random, xs, ys, count);
        for (var i = 0; i < count; i++)
        {
            reaches[i] = 4f + i % 20;
            thresholds[i] = (short)(20 * (i % 4));
        }

        var scalarComplete = true;
        fixed (float* xPointer = xs)
        fixed (float* yPointer = ys)
        fixed (float* reachPointer = reaches)
        fixed (short* thresholdPointer = thresholds)
        fixed (short* batchPointer = batch)
        fixed (short* scalarPointer = scalar)
        fixed (float* batchXPointer = batchX)
        fixed (float* batchYPointer = batchY)
        fixed (float* scalarXPointer = scalarX)
        fixed (float* scalarYPointer = scalarY)
        fixed (ulong* foundPointer = found)
        {
            for (var i = 0; i < count; i++)
                scalarComplete &= World.TrySenseNearest(_world, _layer, xs[i], ys[i], reaches[i], thresholds[i],
                    out scalarPointer[i], out scalarXPointer[i], out scalarYPointer[i]);

            var batchComplete = World.SenseNearestColumn(
                _world, _layer, xPointer, yPointer, reachPointer, thresholdPointer, count,
                batchPointer, batchXPointer, batchYPointer, foundPointer) == World.ReadStatus.Complete;
            Assert.Equal(scalarComplete, batchComplete);
        }

        Assert.True(batch.SequenceEqual(scalar));
        Assert.True(batchX.SequenceEqual(scalarX));
        Assert.True(batchY.SequenceEqual(scalarY));
        for (var i = 0; i < count; i++)
        {
            var bit = (found[i >> 6] & (1ul << (i & 63))) != 0;
            Assert.Equal(scalar[i] != short.MinValue, bit);
        }
    }

    [Fact]
    public unsafe void NearestFoundMaskDistinguishesSaturatedMatchFromMissingCell()
    {
        var layer = Layer.New(_world);
        var stamp = Stamp.Box(_world, 4, 4, sbyte.MinValue);
        for (var i = 0; i < 17; i++)
            Assert.NotEqual(default, World.Place(_world, layer, 10.5f, 10.5f, stamp, 16));
        World.Process(_world);
        Assert.Equal(short.MinValue, World.Query(_world, 0, layer, 10, 10));

        const int count = 7;
        var xs = stackalloc float[count] { 10.5f, 10f, 10.5f, -1f, 25.5f, 25.5f, 10.5f };
        var ys = stackalloc float[count] { 10.5f, 10f, 10.5f, 10.5f, 25.5f, 25.5f, 10.5f };
        var reaches = stackalloc float[count] { 0f, 0f, 0f, 0f, 0f, 0f, 16f };
        var thresholds = stackalloc short[count]
            { short.MinValue, short.MinValue, short.MinValue + 1, short.MinValue, 0, 1, short.MinValue };
        var values = stackalloc short[count];
        var nearestXs = stackalloc float[count];
        var nearestYs = stackalloc float[count];
        var found = ulong.MaxValue;

        Assert.Equal(World.ReadStatus.Partial, World.SenseNearestColumn(_world, layer, xs, ys, reaches,
            thresholds, count, values, nearestXs, nearestYs, &found));
        var expectedValues = stackalloc short[count]
            { short.MinValue, short.MinValue, short.MinValue, short.MinValue, 0, short.MinValue, short.MinValue };
        var expected = stackalloc float[count] { 10.5f, 10.5f, 10.5f, 0f, 25.5f, 25.5f, 10.5f };
        for (var i = 0; i < count; i++)
        {
            Assert.Equal(expectedValues[i], values[i]);
            Assert.Equal(expected[i], nearestXs[i]);
            Assert.Equal(expected[i], nearestYs[i]);
        }

        Assert.Equal(0b1010011ul, found);
    }

    [Fact]
    public unsafe void BatchSensing_RejectsInvalidWorldLayerAndNullBuffers()
    {
        Span<float> xs = stackalloc float[2];
        Span<float> ys = stackalloc float[2];
        Span<short> values = stackalloc short[2];
        fixed (float* xPointer = xs)
        fixed (float* yPointer = ys)
        fixed (short* valuePointer = values)
        {
            Assert.False(World.SenseColumn(255, _layer, xPointer, yPointer, null, 2, valuePointer, null) ==
                         World.ReadStatus.Complete);
            Assert.False(World.SenseColumn(_world, 31, xPointer, yPointer, null, 2, valuePointer, null) ==
                         World.ReadStatus.Complete);
            Assert.True(World.SenseColumn(_world, _layer, xPointer, yPointer, null, 0, valuePointer, null) ==
                        World.ReadStatus.Complete);
            Assert.False(World.SenseColumn(_world, _layer, null, yPointer, null, 2, valuePointer, null) ==
                         World.ReadStatus.Complete);
        }
    }

    [Fact]
    public void SourceSpec_ReflectsPlacementTurnAndScale()
    {
        var source = World.Place(_world, _layer, 33.5f, 21.5f, _box, 2);
        World.Turn(_world, source, 1.25f);
        World.Scale(_world, source, 2f);

        Assert.True(World.TryGetSourceSpec(_world, source, out var spec));
        Assert.Equal(33.5f, spec.X);
        Assert.Equal(21.5f, spec.Y);
        Assert.Equal(1.25f, spec.HeadingRadians, 3);
        Assert.Equal(2f, spec.Scale, 3);
        Assert.Equal(2, spec.Gain);
        Assert.Equal(_layer, spec.Layer);
        Assert.Equal(_box, spec.Stamp);

        Assert.False(World.TryGetSourceSpec(_world, default, out _));
        World.Remove(_world, source);
        Assert.False(World.TryGetSourceSpec(_world, source, out _));
    }

    [Fact]
    public void LayerRecipe_And_StampSpec_ExposeDistilledState()
    {
        Assert.True(Layer.TryGetRecipe(_world, _layer, out var baseRecipe));
        Assert.Equal(Layer.Derivation.Base, baseRecipe.Op);

        Assert.True(Layer.TryGetRecipe(_world, _derived, out var derivedRecipe));
        Assert.Equal(Layer.Derivation.Sum, derivedRecipe.Op);
        Assert.Equal(_layer, derivedRecipe.FirstLayer);
        Assert.Equal(_layer, derivedRecipe.SecondLayer);
        Assert.Equal(1, derivedRecipe.FirstWeight);
        Assert.Equal(2, derivedRecipe.SecondWeight);
        Assert.False(Layer.TryGetRecipe(_world, 31, out _));

        Assert.True(Stamp.TryGetSpec(_world, _box, out var boxSpec));
        Assert.Equal(Stamp.Shape.Box, boxSpec.StampShape);
        Assert.Equal(8, boxSpec.Width);
        Assert.Equal(100, boxSpec.Value);
        Assert.Equal(360, boxSpec.ArcDegrees);

        Assert.True(Stamp.TryGetSpec(_world, _cone, out var coneSpec));
        Assert.Equal(Stamp.Shape.Cone, coneSpec.StampShape);
        Assert.Equal(270, coneSpec.ArcDegrees);
        Assert.Equal(-80, coneSpec.Value);

        for (ushort arc = 1; arc <= 360; arc++)
        {
            var custom = Stamp.Dome(_world, 4, 42, arc);
            try
            {
                Assert.True(Stamp.TryGetSpec(_world, custom, out var customSpec));
                Assert.Equal(Stamp.Shape.Dome, customSpec.StampShape);
                Assert.Equal(arc, customSpec.ArcDegrees);
            }
            finally
            {
                Assert.True(Stamp.Free(_world, custom));
            }
        }

        Assert.False(Stamp.TryGetSpec(_world, 0, out _));
    }

    private static void FillCoordinates(Random random, Span<float> xs, Span<float> ys, int count)
    {
        for (var i = 0; i < count; i++)
        {
            xs[i] = 8f + (float)(random.NextDouble() * 110);
            ys[i] = 8f + (float)(random.NextDouble() * 110);
        }
    }

    private static void AssertMaskMatchesCompleteness(Span<ulong> whole, int count, bool allComplete)
    {
        if (!allComplete) return;
        for (var i = 0; i < count; i++)
            Assert.True((whole[i >> 6] & (1ul << (i & 63))) != 0);
    }
}
