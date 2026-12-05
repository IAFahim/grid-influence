using Xunit;

namespace Gi.Tests;

public sealed class FadeResumeTests
{
    private static readonly int[] Gains = [-16, -9, -1, 0, 3, 7, 16];
    private static readonly int[] Spans = [1, 2, 3, 5, 8, 13, 40];

    private sealed class Pair : IDisposable
    {
        public readonly byte A = World.New();
        public readonly byte B = World.New();
        public readonly byte LayerA;
        public readonly byte LayerB;
        public readonly byte Stamp;

        public Pair()
        {
            Grid.New(A, 6, 0f, 0f, 64f);
            Grid.New(B, 6, 0f, 0f, 64f);
            LayerA = Layer.New(A, Layer.Precision.Cell);
            LayerB = Layer.New(B, Layer.Precision.Cell);
            Stamp = SharedStamp.In(w => Gi.Stamp.Box(w, 5, 5, 20), A, B);
        }

        public void Dispose()
        {
            World.Free(A);
            World.Free(B);
        }
    }

    private static sbyte GainOf(byte world, World.SourceId id)
    {
        Assert.True(World.TryGetSourceSpec(world, id, out var spec));
        return spec.Gain;
    }

    [Fact]
    public void AFadeResumedFromItsReadBackMatchesTheUninterruptedRunOnEveryLaterTick()
    {
        foreach (var from in Gains)
        foreach (var to in Gains)
        foreach (var ticks in Spans)
            for (var cut = 0; cut <= ticks; cut++)
            {
                using var pair = new Pair();
                var a = World.Place(pair.A, pair.LayerA, 20f, 24f, pair.Stamp, (sbyte)from);
                World.Fade(pair.A, a, (sbyte)to, ticks);
                World.Expire(pair.A, a, ticks + 2);
                for (var k = 0; k < cut; k++) World.Process(pair.A);

                Assert.True(World.TryGetSchedule(pair.A, a, out var gain, out var fadeFrom, out var fadeTo, out var fadeTicks, out var left, out var expire));
                var b = World.Place(pair.B, pair.LayerB, 20f, 24f, pair.Stamp, 0);
                if (fadeTicks > 0) World.Fade(pair.B, b, fadeFrom, fadeTo, fadeTicks, fadeTicks - left);
                else World.SetGain(pair.B, b, gain);
                World.Expire(pair.B, b, expire);
                Assert.Equal(gain, GainOf(pair.B, b));
                World.Process(pair.B);
                World.Process(pair.A);

                for (var k = cut + 1; k <= ticks + 3; k++)
                {
                    var aliveA = World.TryGetSourceSpec(pair.A, a, out var specA);
                    var aliveB = World.TryGetSourceSpec(pair.B, b, out var specB);
                    Assert.True(aliveA == aliveB, $"{from}->{to} over {ticks}, cut {cut}, tick {k}: alive {aliveA} vs {aliveB}");
                    if (aliveA) Assert.True(specA.Gain == specB.Gain, $"{from}->{to} over {ticks}, cut {cut}, tick {k}: gain {specA.Gain} vs {specB.Gain}");
                    Assert.Equal(World.LayerHash(pair.A, 0, pair.LayerA), World.LayerHash(pair.B, 0, pair.LayerB));
                    World.Process(pair.A);
                    World.Process(pair.B);
                }
            }
    }

    [Fact]
    public void AResumedFadeReadsBackTheScheduleItWasGiven()
    {
        using var pair = new Pair();
        var id = World.Place(pair.A, pair.LayerA, 20f, 24f, pair.Stamp, 0);
        Assert.Equal(World.WriteStatus.Applied, World.Fade(pair.A, id, 2, 14, 12, 5));

        Assert.True(World.TryGetSchedule(pair.A, id, out var gain, out var from, out var to, out var ticks, out var left, out var expire));
        Assert.Equal((sbyte)7, gain);
        Assert.Equal((sbyte)2, from);
        Assert.Equal((sbyte)14, to);
        Assert.Equal(12, ticks);
        Assert.Equal(7, left);
        Assert.Equal(0, expire);
    }

    [Fact]
    public void AResumedFadeClampsBothEndsToMaxGainAndAFinishedOneLandsOnItsTarget()
    {
        using var pair = new Pair();
        var id = World.Place(pair.A, pair.LayerA, 20f, 24f, pair.Stamp, 0);
        World.Fade(pair.A, id, 100, -100, 8, 0);
        Assert.True(World.TryGetSchedule(pair.A, id, out var gain, out var from, out var to, out _, out _, out _));
        Assert.Equal((sbyte)16, gain);
        Assert.Equal((sbyte)16, from);
        Assert.Equal((sbyte)-16, to);

        World.Fade(pair.A, id, 3, 9, 8, 8);
        Assert.False(World.TryGetSchedule(pair.A, id, out _, out _, out _, out _, out _, out _));
        Assert.Equal((sbyte)9, GainOf(pair.A, id));
        Assert.Equal(World.WriteStatus.StaleSource, World.Fade(pair.A, default, 0, 4, 4, 1));
    }

    [Fact]
    public void ARewindUndoesAResumedFadeAndItsGain()
    {
        using var pair = new Pair();
        var id = World.Place(pair.A, pair.LayerA, 20f, 24f, pair.Stamp, 4);
        World.Process(pair.A);
        var before = World.LayerHash(pair.A, 0, pair.LayerA);

        World.Record(pair.A);
        World.Fade(pair.A, id, -10, 10, 20, 6);
        World.Process(pair.A);
        World.Process(pair.A);
        World.Rewind(pair.A);
        World.Process(pair.A);

        Assert.False(World.TryGetSchedule(pair.A, id, out _, out _, out _, out _, out _, out _));
        Assert.Equal((sbyte)4, GainOf(pair.A, id));
        Assert.Equal(before, World.LayerHash(pair.A, 0, pair.LayerA));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ResumedFadesMatchTheReferenceModelThroughRecordAndRewind(int seed)
    {
        var rng = new Random(seed);
        var setup = new StreamSetup
        {
            Seed = seed,
            Grids = [new GridSpec { Power = 6, X = 0f, Y = 0f, Size = 64f }],
            Layers = [new LayerSpec { Precision = Layer.Precision.Cell }, new LayerSpec { Precision = Layer.Precision.Exact }],
            Stamps = [new StampSpec { Kind = StampKind.Box, Width = 3, Height = 3, Value = 30 }, new StampSpec { Kind = StampKind.Tent, Width = 5, Height = 5, Value = 40 }],
        };
        var commands = new List<StreamCommand>();
        const int sourceCount = 12;
        for (var i = 0; i < sourceCount; i++)
            commands.Add(new StreamCommand
            {
                Op = StreamOp.Place, Layer = (byte)(i % 2), Stamp = (byte)(i % 2), Gain = (sbyte)rng.Next(-16, 17),
                X = 4f + rng.Next(56), Y = 4f + rng.Next(56),
            });
        commands.Add(new StreamCommand { Op = StreamOp.Process });
        for (var frame = 0; frame < 80; frame++)
        {
            if (frame == 20) commands.Add(new StreamCommand { Op = StreamOp.Record });
            if (frame == 35) commands.Add(new StreamCommand { Op = StreamOp.Rewind });
            for (var k = rng.Next(4); k > 0; k--)
            {
                var handle = rng.Next(sourceCount);
                commands.Add(rng.Next(5) switch
                {
                    0 => new StreamCommand { Op = StreamOp.Fade, Handle = handle, Gain = (sbyte)rng.Next(-20, 21), Int0 = rng.Next(0, 20) },
                    1 => new StreamCommand { Op = StreamOp.SetGain, Handle = handle, Gain = (sbyte)rng.Next(-16, 17) },
                    2 => new StreamCommand { Op = StreamOp.Expire, Handle = handle, Int0 = rng.Next(0, 40) },
                    _ => new StreamCommand
                    {
                        Op = StreamOp.FadeResume, Handle = handle, Gain = (sbyte)rng.Next(-20, 21), Int0 = rng.Next(0, 24),
                        Aux = StreamCommand.Resume((sbyte)rng.Next(-20, 21), rng.Next(-2, 26)),
                    },
                });
            }

            commands.Add(new StreamCommand { Op = StreamOp.Process });
        }

        setup.Commands = commands;
        Assert.Null(StreamRunner.TryRun(setup, commands));
    }
}
