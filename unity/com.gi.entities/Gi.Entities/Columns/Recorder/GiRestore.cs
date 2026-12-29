using System;
using System.Collections.Generic;
using GiWorld = Gi.World;

namespace Gi.Entities
{
    public static class GiSourceCapture
    {
        public static bool TryCapture(byte world, in GiTables tables, GiWorld.SourceId id, out GiSourceState state)
        {
            state = default;
            if (!GiWorld.TryGetSourceSpec(world, id, out var spec)) return false;
            if (!tables.TryLayerKey(spec.Layer, out var layerKey) || !tables.TryStampKey(spec.Stamp, out var stampKey)) return false;

            state.Id = id;
            state.LayerKey = layerKey.Index;
            state.StampKey = stampKey.Index;
            state.Gain = spec.Gain;
            state.X = spec.X;
            state.Y = spec.Y;
            state.Heading = spec.HeadingRadians;
            state.Scale = spec.Scale;
            if (GiWorld.TryGetSchedule(world, id, out var gain, out var from, out var to, out var ticks, out var left, out var expire))
            {
                state.Gain = gain;
                state.FadeFrom = from;
                state.FadeTo = to;
                state.FadeTicks = ticks;
                state.FadeTicksLeft = left;
                state.ExpireTicksLeft = expire;
            }

            return true;
        }
    }

    public static class GiRestore
    {
        public const float HalfAngleStep = (float)(Math.PI / 65536.0);

        public static bool Place(byte world, in GiTables tables, in GiSourceState state, out GiWorld.SourceId id)
        {
            id = default;
            if (!tables.TryLayer(new GiLayerKey(state.LayerKey), out var layer) || !tables.TryStamp(new GiStampKey(state.StampKey), out var stamp)) return false;

            id = GiWorld.Place(world, layer, state.X, state.Y, stamp, state.Gain);
            if (id.Generation == 0u) return false;

            GiWorld.Turn(world, id, state.Heading + HalfAngleStep);
            GiWorld.Scale(world, id, state.Scale);
            Schedule(world, id, state);
            return true;
        }

        public static void Schedule(byte world, GiWorld.SourceId id, in GiSourceState state)
        {
            if (state.Fading) GiWorld.Fade(world, id, state.FadeFrom, state.FadeTo, state.FadeTicks, state.FadeTicks - state.FadeTicksLeft);
            else GiWorld.SetGain(world, id, state.Gain);
            if (state.Expiring) GiWorld.Expire(world, id, state.ExpireTicksLeft);
        }

        public static int Sources(byte world, in GiTables tables, GiSourceState[] sources, Dictionary<GiWorld.SourceId, GiWorld.SourceId> map,
            Action beforeProcess = null)
        {
            var placed = 0;
            var created = new GiWorld.SourceId[sources.Length];
            for (var i = 0; i < sources.Length; i++)
            {
                var state = sources[i];
                if (!tables.TryLayer(new GiLayerKey(state.LayerKey), out var layer) || !tables.TryStamp(new GiStampKey(state.StampKey), out var stamp))
                    continue;

                var id = GiWorld.Place(world, layer, state.X, state.Y, stamp, state.Gain);
                if (id.Generation == 0u) continue;

                GiWorld.Turn(world, id, state.Heading + HalfAngleStep);
                GiWorld.Scale(world, id, state.Scale);
                created[i] = id;
                map[state.Id] = id;
                placed++;
            }

            beforeProcess?.Invoke();
            GiWorld.Process(world);
            for (var i = 0; i < sources.Length; i++)
            {
                if (created[i].Generation == 0u) continue;

                if (sources[i].Fading)
                    GiWorld.Fade(world, created[i], sources[i].FadeFrom, sources[i].FadeTo, sources[i].FadeTicks, sources[i].FadeTicks - sources[i].FadeTicksLeft);
                if (sources[i].Expiring) GiWorld.Expire(world, created[i], sources[i].ExpireTicksLeft);
            }

            return placed;
        }
    }
}
