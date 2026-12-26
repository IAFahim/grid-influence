using GiWorld = Gi.World;
using NUnit.Framework;

namespace Gi.Entities.Tests
{
    public sealed class GiWorldSmokeTests
    {
        [TestCase(17f, 17f, 25)]
        [TestCase(16.5f, 16.5f, 25)]
        [TestCase(16f, 17f, 13)]
        public void SubcellBoxUsesCoveredArea(float x, float y, int expected)
        {
            var world = GiWorld.New();
            try
            {
                var grid = Gi.Grid.New(world, 5, 0, 0, 64);
                var layer = Gi.Layer.New(world);
                var box = Gi.Stamp.Box(world, 1, 1, 100);
                GiWorld.Place(world, layer, x, y, box, 1);
                GiWorld.Process(world);
                Assert.That(GiWorld.Query(world, grid, layer, 8, 8), Is.EqualTo(expected));
            }
            finally
            {
                GiWorld.Free(world);
            }
        }

        [Test]
        public void NewWorldReportsRevisionAndFrees()
        {
            var world = GiWorld.New();
            var revision = GiWorld.Revision(world);
            Assert.That(revision, Is.GreaterThan(0));
            Assert.That(GiWorld.Free(world), Is.True);
        }
    }
}
