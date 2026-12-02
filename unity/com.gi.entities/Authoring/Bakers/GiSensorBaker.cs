using System.Collections.Generic;
using Unity.Entities;

namespace Gi.Entities.Authoring
{
    public sealed class GiSensorBaker : Baker<GiSensorAuthoring>
    {
        public override void Bake(GiSensorAuthoring authoring)
        {
            DependsOn(authoring.Profile);
            DependsOn(authoring.Layer);

            var errors = new List<string>();
            if (!GiSensorResolve.Sensor(authoring, out var settings, errors))
            {
                GiBakerLog.Errors(authoring, "sensor", errors);
                return;
            }

            var entity = GetEntity(authoring.Moves ? TransformUsageFlags.Dynamic : TransformUsageFlags.Renderable);
            var commands = new GiBakerCommands(this, entity);
            GiSensorBuilder.Apply(ref commands, settings);
        }
    }
}
