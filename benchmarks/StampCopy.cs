using Gi;

internal static unsafe class StampCopy
{
    public static bool All(byte from, byte to)
    {
        var source = World.GetContext(from);
        var target = World.GetContext(to);
        if (source == null || target == null) return false;

        for (var id = 1; id < source->StampCount; id++)
        {
            var v = StampCatalog.Get(source, (byte)id);
            if (v->Live == 0) continue;

            var samples = v->Data == null ? null : new sbyte[v->Width * v->Height];
            fixed (sbyte* p = samples)
            {
                if (p != null) StampCatalog.Samples(v, p);
                if (!StampCatalog.Rebuild(target, (byte)id, v->Kind, v->Width, v->Height, v->Constant, v->Arc, p)) return false;
            }

            if (StampCatalog.Fingerprint(target, (byte)id) != StampCatalog.Fingerprint(source, (byte)id)) return false;
        }

        return true;
    }
}
