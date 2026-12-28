using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Transforms;

namespace Gi.Entities
{
    public unsafe struct GiReconcileView
    {
        [ReadOnly] public EntityTypeHandle Entities;
        [ReadOnly] public ComponentTypeHandle<GiSource> Sources;
        [ReadOnly] public ComponentTypeHandle<GiEmitter> Emitters;
        [ReadOnly] public ComponentTypeHandle<GiGainRamp> Ramps;
        [ReadOnly] public ComponentTypeHandle<GiOriented> Oriented;
        [ReadOnly] public ComponentTypeHandle<GiScaled> Scaled;
        [ReadOnly] public ComponentTypeHandle<Disabled> Disabled;
        [ReadOnly] public ComponentTypeHandle<Prefab> Prefabs;
        [ReadOnly] public ComponentTypeHandle<LocalTransform> Transforms;
        [ReadOnly] public ComponentTypeHandle<LocalToWorld> Matrices;
        [ReadOnly] public ComponentTypeHandle<Parent> Parents;
        public ComponentTypeHandle<GiDirty> Dirty;
        public ComponentTypeHandle<GiFault> Faults;

        public int Visit(in ArchetypeChunk chunk, in GiReconcileContext context, uint lastVersion, int baseIndex,
            GiCommand* commands, Entity* owners)
        {
            if (!context.Alive) return 0;

            var hasEmitter = chunk.Has(ref Emitters);
            var useMatrix = chunk.Has(ref Parents) || !chunk.Has(ref Transforms);
            var inputsChanged = hasEmitter && (chunk.DidChange(ref Emitters, lastVersion) ||
                chunk.DidChange(ref Sources, lastVersion) ||
                chunk.DidOrderChange(lastVersion) ||
                (chunk.Has(ref Ramps) && chunk.DidChange(ref Ramps, lastVersion)) ||
                (!useMatrix && chunk.DidChange(ref Transforms, lastVersion)) ||
                (useMatrix && chunk.Has(ref Matrices) && chunk.DidChange(ref Matrices, lastVersion)) ||
                (chunk.Has(ref Parents) && chunk.DidChange(ref Parents, lastVersion)));
            var hasDirty = chunk.Has(ref Dirty);
            var full = !hasEmitter || context.Force || inputsChanged || !hasDirty;
            var mask = hasDirty ? chunk.GetEnabledMask(ref Dirty) : default;
            var any = !hasDirty;
            if (!full)
            {
                for (var d = 0; d < chunk.Count; d++)
                    if (mask[d]) { any = true; break; }
                if (!GiReconcileFilter.ShouldVisitChunk(context.Force, inputsChanged, any)) return 0;
            }

            var sources = chunk.GetNativeArray(ref Sources);
            var emitters = hasEmitter ? chunk.GetNativeArray(ref Emitters) : default;
            var enabled = hasEmitter ? chunk.GetEnabledMask(ref Emitters) : default;
            var disabled = chunk.Has(ref Disabled) || chunk.Has(ref Prefabs);
            var ramps = chunk.Has(ref Ramps) ? chunk.GetNativeArray(ref Ramps) : default;
            var oriented = chunk.Has(ref Oriented);
            var scaled = chunk.Has(ref Scaled);
            var transforms = !useMatrix ? chunk.GetNativeArray(ref Transforms) : default;
            var matrices = useMatrix && chunk.Has(ref Matrices) ? chunk.GetNativeArray(ref Matrices) : default;
            var entities = chunk.GetNativeArray(Entities);
            var hasFault = commands != null && chunk.Has(ref Faults);
            var faults = hasFault ? chunk.GetNativeArray(ref Faults) : default;

            var count = 0;
            for (var i = 0; i < chunk.Count; i++)
            {
                if (!full && hasDirty && !GiReconcileFilter.ShouldProcessEntity(mask[i])) continue;

                var desired = default(GiDesired);
                desired.Want = hasEmitter && !disabled && enabled[i];
                if (desired.Want)
                {
                    desired.Layer = emitters[i].Layer;
                    desired.Stamp = emitters[i].Stamp;
                    desired.Gain = emitters[i].Gain;
                    desired.Ramp = ramps.IsCreated ? ramps[i].Ticks : (ushort)0;
                    desired.Oriented = oriented;
                    desired.Scaled = scaled;
                    GiPose.Read(context.Plane, useMatrix, transforms, matrices, i, out desired.X, out desired.Y, out desired.Heading, out desired.Scale);
                }

                var source = sources[i];
                var applied = new GiApplied
                {
                    Placed = source.Placed,
                    Layer = source.Layer,
                    Stamp = source.Stamp,
                    Gain = source.Gain,
                    Source = source.Id,
                };

                var plan = GiDiff.Plan(desired, applied, context.Tables, 0, baseIndex + count);
                if (commands != null)
                {
                    for (var k = 0; k < plan.Count; k++)
                    {
                        commands[baseIndex + count + k] = plan[k];
                        owners[baseIndex + count + k] = entities[i];
                    }

                    if (hasFault && plan.Fault != GiFaultCode.None)
                    {
                        faults[i] = new GiFault { Code = plan.Fault };
                        chunk.SetComponentEnabled(ref Faults, i, true);
                    }

                    var keep = GiReconcileFilter.KeepDirty(plan.Count);
                    if (hasDirty && mask[i] != keep) chunk.SetComponentEnabled(ref Dirty, i, keep);
                }

                count += plan.Count;
            }

            return count;
        }
    }
}
