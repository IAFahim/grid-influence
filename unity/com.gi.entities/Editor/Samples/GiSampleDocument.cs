using System;
using System.Collections.Generic;

namespace Gi.Entities.Editor
{
    [Serializable]
    public sealed class GiSampleDocument
    {
        public int Version = 1;
        public List<Spawner> Territory = new List<Spawner>();
        public List<CrowdSpawner> Crowd = new List<CrowdSpawner>();
        public List<MovingSpawner> Read = new List<MovingSpawner>();
        public List<Guard> Guards = new List<Guard>();
        public List<Player> Players = new List<Player>();

        [Serializable]
        public class Placement
        {
            public string Id;
            public float[] Position;
            public float[] Rotation;
            public float[] Scale;
        }

        [Serializable]
        public class Spawner : Placement
        {
            public int Count;
            public uint Seed;
            public float Radius;
        }

        [Serializable]
        public class MovingSpawner : Spawner
        {
            public float Speed;
        }

        [Serializable]
        public sealed class CrowdSpawner : MovingSpawner
        {
            public int Layer;
            public int Stamp;
            public int Gain;
        }

        [Serializable]
        public sealed class Guard : Placement
        {
            public float Hearing;
            public float SweepRate;
        }

        [Serializable]
        public sealed class Player : Placement
        {
            public int Layer;
            public int Step;
            public int Clash;
            public float Speed;
            public int StepGain;
            public int RunGain;
            public int RunEveryTicks;
        }
    }
}
