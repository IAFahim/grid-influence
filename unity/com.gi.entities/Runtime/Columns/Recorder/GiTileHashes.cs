using System;
using GiGrid = Gi.Grid;
using GiWorld = Gi.World;

namespace Gi.Entities
{
    public sealed class GiTileHashes
    {
        public const int TileSide = 32;

        private readonly byte _world;
        private readonly byte[] _grids;
        private readonly byte[] _layers;
        private readonly int[] _tilesPerSide;

        public GiTileHashes(byte world, ReadOnlySpan<byte> grids, ReadOnlySpan<byte> layers)
        {
            _world = world;
            _grids = grids.ToArray();
            _layers = layers.ToArray();
            _tilesPerSide = new int[_grids.Length];
            for (var g = 0; g < _grids.Length; g++)
            {
                GiGrid.TryGetSpec(world, _grids[g], out var power, out _, out _, out _);
                _tilesPerSide[g] = Math.Max(1, (1 << power) / TileSide);
            }
        }

        public int LayerCount => _layers.Length;

        public int GridCount => _grids.Length;

        public int TilesPerSide(int grid)
        {
            return _tilesPerSide[grid];
        }

        public ulong Tile(int grid, int layer, int tile)
        {
            return GiWorld.TileHash(_world, _grids[grid], _layers[layer], tile);
        }

        public ulong Grid(int grid, int layer)
        {
            return GiWorld.LayerHash(_world, _grids[grid], _layers[layer]);
        }

        public ulong Layer(int layer)
        {
            return Of(_world, _grids, _layers[layer]);
        }

        public void Layers(Span<ulong> destination)
        {
            for (var l = 0; l < _layers.Length && l < destination.Length; l++) destination[l] = Layer(l);
        }

        public static ulong Of(byte world, ReadOnlySpan<byte> grids, byte layer)
        {
            var hash = GiContentHash.Start();
            for (var g = 0; g < grids.Length; g++) hash.Add(GiWorld.LayerHash(world, grids[g], layer));
            return hash.Finish();
        }
    }
}
