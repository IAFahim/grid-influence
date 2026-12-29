using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Gi.Entities.Editor
{
    public sealed class GiProfileDocument
    {
        public int Version = 1;
        public string Name;
        public GiPlaneSpec Plane;
        public GiGridSpec[] Grids;
        public GiLayerSpec[] Layers;
        public string[] LayerNames;
        public GiStampSpec[] Stamps;
        public string[] StampNames;
        public sbyte[] Cells;
        public Binding[] Bindings;
        public Actor[] Actors = Array.Empty<Actor>();

        public sealed class Binding
        {
            public GiBindingKind Kind;
            public byte Layer;
            public bool ExcludeSelf;
            public ushort Period;
            public ushort Since;
            public float Reach;
            public short Threshold;
            public string Value;
            public string Gradient;
            public string Total;
            public string Position;
            public string Coverage;
            public string ReachField;
            public string ThresholdField;
        }

        public sealed class Actor
        {
            public string Id;
            public float[] Position;
            public float[] Rotation;
            public float[] Scale;
            public Source[] Emitters;
            public Source[] Splats;
            public Sensor[] Sensors;
        }

        public sealed class Source
        {
            public byte Layer;
            public byte Stamp;
            public sbyte Gain;
            public bool Moves;
            public bool Oriented;
            public bool Scaled;
            public ushort RampTicks;
        }

        public sealed class Sensor
        {
            public byte Layer;
            public bool Moves;
            public bool Value;
            public bool ValueExcludeSelf;
            public bool Gradient;
            public bool GradientExcludeSelf;
            public bool Area;
            public float AreaReach;
            public bool AreaExcludeSelf;
            public bool Max;
            public float MaxReach;
            public bool Nearest;
            public float NearestReach;
            public short NearestThreshold;
        }

        public byte[] Encode()
        {
            RequireFinite(Plane.OriginX, Plane.OriginY);
            foreach (var grid in Grids) RequireFinite(grid.X, grid.Y, grid.Size);
            foreach (var binding in Bindings) RequireFinite(binding.Reach);
            foreach (var actor in Actors)
            {
                RequireFinite(actor.Position);
                RequireFinite(actor.Rotation);
                RequireFinite(actor.Scale);
                foreach (var sensor in actor.Sensors) RequireFinite(sensor.AreaReach, sensor.MaxReach, sensor.NearestReach);
            }

            using var stream = new MemoryStream();
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, false, true, "  "))
            {
                var serializer = new DataContractJsonSerializer(typeof(GiProfileDocument),
                    new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = int.MaxValue });
                serializer.WriteObject(writer, this);
            }

            var json = Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
            return Encoding.UTF8.GetBytes(json.Replace("\r\n", "\n") + "\n");
        }

        private static void RequireFinite(params float[] values)
        {
            foreach (var value in values)
                if (!float.IsFinite(value)) throw new InvalidDataException("Use finite coordinates, transforms and reaches.");
        }
    }
}
