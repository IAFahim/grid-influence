using Xunit;

namespace Gi.Entities.Columns.Tests;

public sealed class PulseLifetimeTests
{
    private static GiTables Tables()
    {
        var tables = default(GiTables);
        tables.AddGrid(0);
        tables.AddLayer(10);
        tables.AddStamp(20);
        return tables;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APulseWithZeroTicksExpiresAfterOneTickInsteadOfNever(bool fadeOut)
    {
        var pulse = new GiPulse { Layer = new GiLayerKey(0), Stamp = new GiStampKey(0), Scale = 1f, Gain = 8, FadeOut = fadeOut };
        var plan = GiPulseExpand.Plan(pulse, Tables(), 0);

        Assert.Equal(GiFaultCode.None, plan.Fault);
        Assert.Equal(GiPulseExpand.Count(pulse), plan.Count);
        var expire = fadeOut ? plan.Third : plan.Second;
        Assert.Equal(GiCommandKind.Expire, expire.Kind);
        Assert.Equal(1, expire.Ticks);
        if (fadeOut) Assert.Equal(1, plan.Second.Ticks);
    }

    [Fact]
    public void APulseKeepsTheTicksItAskedFor()
    {
        var pulse = new GiPulse { Layer = new GiLayerKey(0), Stamp = new GiStampKey(0), Scale = 1f, Gain = 8, Ticks = 7, FadeOut = true };
        var plan = GiPulseExpand.Plan(pulse, Tables(), 0);

        Assert.Equal(7, plan.Second.Ticks);
        Assert.Equal(7, plan.Third.Ticks);
    }
}
