using System;
using GiWorld = Gi.World;

namespace Gi.Entities
{
    public static class GiLiveWorlds
    {
        public static int Count()
        {
            Span<byte> ids = stackalloc byte[256];
            return GiWorld.CopyWorldIds(ids);
        }

        public static int Reclaim()
        {
            Span<byte> ids = stackalloc byte[256];
            var live = GiWorld.CopyWorldIds(ids);
            var freed = 0;
            for (var i = 0; i < live; i++)
                if (GiWorld.Free(ids[i]))
                    freed++;

            GiWorld.Teardown();
            return freed;
        }
    }
}
