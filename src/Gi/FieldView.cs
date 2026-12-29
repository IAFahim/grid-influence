using System.Runtime.CompilerServices;

namespace Gi;

public static unsafe partial class World
{
    [MethodImpl(Jit.Hot)]
    public static FieldView View(byte world, byte grid, byte layer)
    {
        var w = GetContext(world);
        if (w == null || grid >= w->GridCount || layer >= w->LayerCount || w->Grids[grid].ScaleQ8 == 0) return default;

        var g = w->Grids + grid;
        return new FieldView(g, g->Layers + layer);
    }

    public ref struct FieldView
    {
        private readonly LayerData* _layer;
        private readonly int _tilesPerSide;
        private readonly int _scaleQ8;
        private readonly float _originX;
        private readonly float _originY;
        private int _tile;
        private short* _page;

        [MethodImpl(Jit.Hot)]
        internal FieldView(GridCtx* g, LayerData* layer)
        {
            _layer = layer;
            Size = g->Size;
            _tilesPerSide = g->TilesPerSide;
            _scaleQ8 = g->ScaleQ8;
            _originX = g->OriginX;
            _originY = g->OriginY;
            _tile = -1;
            _page = null;
        }

        public int Size { get; }

        public short this[int x, int y]
        {
            [MethodImpl(Jit.Inline)]
            get
            {
                if ((uint)x >= (uint)Size || (uint)y >= (uint)Size) return 0;

                var tile = (y >> TileBake.TileBits) * _tilesPerSide + (x >> TileBake.TileBits);
                if (tile != _tile)
                {
                    _tile = tile;
                    _page = _layer->PageOf(tile);
                }

                return _page == null
                    ? (short)0
                    : _page[(y & (TileBake.TileSize - 1)) * TileBake.TileSize + (x & (TileBake.TileSize - 1))];
            }
        }

        [MethodImpl(Jit.Hot)]
        public bool TryCell(float x, float y, out int cx, out int cy)
        {
            cx = 0;
            cy = 0;
            if (Size == 0) return false;

            var qx = CellQ8(x, _originX, _scaleQ8);
            var qy = CellQ8(y, _originY, _scaleQ8);
            if (qx < 0 || qy < 0 || qx >= (long)Size << 8 || qy >= (long)Size << 8) return false;

            cx = (int)(qx >> 8);
            cy = (int)(qy >> 8);
            return true;
        }

        [MethodImpl(Jit.Hot)]
        public short At(float x, float y)
        {
            var qx = CellQ8(x, _originX, _scaleQ8);
            var qy = CellQ8(y, _originY, _scaleQ8);
            return this[(int)(qx >> 8), (int)(qy >> 8)];
        }

        [MethodImpl(Jit.Inline)]
        public bool TryWindow(int x, int y, int reach, out short* center, out int stride)
        {
            var lx = x & (TileBake.TileSize - 1);
            var ly = y & (TileBake.TileSize - 1);
            stride = TileBake.TileSize;
            center = null;
            if ((uint)x >= (uint)Size || (uint)y >= (uint)Size || (uint)reach > (uint)lx || (uint)reach > (uint)ly ||
                lx + reach >= TileBake.TileSize || ly + reach >= TileBake.TileSize) return false;

            var tile = (y >> TileBake.TileBits) * _tilesPerSide + (x >> TileBake.TileBits);
            if (tile != _tile)
            {
                _tile = tile;
                _page = _layer->PageOf(tile);
            }

            if (_page == null) return false;
            center = _page + ly * TileBake.TileSize + lx;
            return true;
        }

        [MethodImpl(Jit.Hot)]
        public short* Window(int x, int y, int reach, short* scratch, out int stride)
        {
            if (TryWindow(x, y, reach, out var center, out stride)) return center;
            if (reach < 0)
            {
                stride = 0;
                return null;
            }

            var side = 2 * reach + 1;
            for (var dy = -reach; dy <= reach; dy++)
            {
                var row = scratch + (dy + reach) * side + reach;
                for (var dx = -reach; dx <= reach; dx++) row[dx] = this[x + dx, y + dy];
            }

            stride = side;
            return scratch + reach * side + reach;
        }

        [MethodImpl(Jit.Hot)]
        public bool Raycast(float x, float y, float dirX, float dirY, float maxDistance, short threshold,
            out float hitX, out float hitY, out short value)
        {
            value = 0;
            var lengthSquared = dirX * dirX + dirY * dirY;
            hitX = x;
            hitY = y;
            if (Size == 0 || !float.IsFinite(x) || !float.IsFinite(y) || !(maxDistance >= 0f)) return false;
            if (!(lengthSquared >= 1.17549435e-38f) || !float.IsFinite(lengthSquared))
            {
                if (!float.IsFinite(dirX) || !float.IsFinite(dirY)) return false;
                var scale = MathF.Max(MathF.Abs(dirX), MathF.Abs(dirY));
                if (!(scale > 0f)) return false;
                dirX /= scale;
                dirY /= scale;
                lengthSquared = dirX * dirX + dirY * dirY;
            }

            var length = MathF.Sqrt(lengthSquared);
            var ux = dirX / length;
            var uy = dirY / length;
            hitX = x + ux * maxDistance;
            hitY = y + uy * maxDistance;
            var perUnit = _scaleQ8 / 256f;
            var px = (x - _originX) * perUnit;
            var py = (y - _originY) * perUnit;
            if (!(px >= 0f) || !(py >= 0f) || px >= Size || py >= Size) return false;

            var cx = (int)MathF.Floor(px);
            var cy = (int)MathF.Floor(py);
            var limit = maxDistance * perUnit;
            var stepX = ux > 0f ? 1 : ux < 0f ? -1 : 0;
            var stepY = uy > 0f ? 1 : uy < 0f ? -1 : 0;
            var deltaX = stepX != 0 ? 1f / MathF.Abs(ux) : float.PositiveInfinity;
            var deltaY = stepY != 0 ? 1f / MathF.Abs(uy) : float.PositiveInfinity;
            var nextX = stepX > 0 ? (cx + 1 - px) * deltaX : stepX < 0 ? (px - cx) * deltaX : float.PositiveInfinity;
            var nextY = stepY > 0 ? (cy + 1 - py) * deltaY : stepY < 0 ? (py - cy) * deltaY : float.PositiveInfinity;
            if (stepX != 0 && float.IsPositiveInfinity(deltaX))
                nextX = (stepX > 0 ? cx + 1 - px : px - cx) / MathF.Abs(ux);
            if (stepY != 0 && float.IsPositiveInfinity(deltaY))
                nextY = (stepY > 0 ? cy + 1 - py : py - cy) / MathF.Abs(uy);
            var t = 0f;
            var tileX = -1;
            var tileY = -1;
            short max = 0;
            while (true)
            {
                if (cx >> TileBake.TileBits != tileX || cy >> TileBake.TileBits != tileY)
                {
                    tileX = cx >> TileBake.TileBits;
                    tileY = cy >> TileBake.TileBits;
                    var cells = _layer->CellsOf(tileY * _tilesPerSide + tileX);
                    max = cells.Page != null ? cells.Summary->Max : (short)0;
                }

                if (max >= threshold)
                {
                    var cell = this[cx, cy];
                    if (cell >= threshold)
                    {
                        value = cell;
                        hitX = x + ux * (t / perUnit);
                        hitY = y + uy * (t / perUnit);
                        return true;
                    }

                    t = Step(ref cx, ref cy, ref nextX, ref nextY, stepX, stepY, deltaX, deltaY);
                }
                else
                {
                    do t = Step(ref cx, ref cy, ref nextX, ref nextY, stepX, stepY, deltaX, deltaY);
                    while (t <= limit && cx >> TileBake.TileBits == tileX && cy >> TileBake.TileBits == tileY);
                }

                if (t > limit || (uint)cx >= (uint)Size || (uint)cy >= (uint)Size) return false;
            }
        }

        [MethodImpl(Jit.Inline)]
        private static float Step(ref int cx, ref int cy, ref float nextX, ref float nextY, int stepX, int stepY,
            float deltaX, float deltaY)
        {
            if (nextX < nextY)
            {
                var t = nextX;
                nextX += deltaX;
                cx += stepX;
                return t;
            }

            var u = nextY;
            nextY += deltaY;
            cy += stepY;
            return u;
        }

        [MethodImpl(Jit.Inline)]
        public void Gradient(int x, int y, out int gx, out int gy)
        {
            var lx = x & (TileBake.TileSize - 1);
            var ly = y & (TileBake.TileSize - 1);
            if ((uint)x < (uint)Size && (uint)y < (uint)Size &&
                (uint)(lx - 1) < TileBake.TileSize - 2 && (uint)(ly - 1) < TileBake.TileSize - 2)
            {
                var tile = (y >> TileBake.TileBits) * _tilesPerSide + (x >> TileBake.TileBits);
                if (tile != _tile)
                {
                    _tile = tile;
                    _page = _layer->PageOf(tile);
                }

                if (_page == null)
                {
                    gx = 0;
                    gy = 0;
                    return;
                }

                var at = _page + ly * TileBake.TileSize + lx;
                gx = at[1] - at[-1];
                gy = at[TileBake.TileSize] - at[-TileBake.TileSize];
                return;
            }

            gx = this[x + 1, y] - this[x - 1, y];
            gy = this[x, y + 1] - this[x, y - 1];
        }
    }
}
