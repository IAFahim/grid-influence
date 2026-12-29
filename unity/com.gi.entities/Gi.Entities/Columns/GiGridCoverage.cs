using System;
using Gi.Validation;

namespace Gi.Entities
{
    public static class GiGridCoverage
    {
        public static bool TryScaleQ8(GiGridSpec grid, out int scaleQ8)
        {
            return GiValidation.TryGridScaleQ8(grid.Power, grid.Size, out scaleQ8);
        }

        public static bool Contains(GiGridSpec grid, float x, float y)
        {
            return GiValidation.GridContains(grid.Power, grid.X, grid.Y, grid.Size, x, y);
        }

        public static bool Covers(ReadOnlySpan<GiGridSpec> grids, float x, float y)
        {
            for (var i = 0; i < grids.Length; i++)
                if (Contains(grids[i], x, y))
                    return true;
            return false;
        }

        public static int Finest(ReadOnlySpan<GiGridSpec> grids, float x, float y)
        {
            var best = -1;
            var bestScale = 0;
            for (var i = 0; i < grids.Length; i++)
            {
                if (!Contains(grids[i], x, y) || !TryScaleQ8(grids[i], out var scale)) continue;
                if (best >= 0 && scale <= bestScale) continue;

                best = i;
                bestScale = scale;
            }

            return best;
        }

        public static void Map(ReadOnlySpan<GiGridSpec> grids, float x0, float y0, float x1, float y1, int width, int height, byte[] output)
        {
            if (output.Length < width * height) throw new ArgumentException("The map buffer is too small.", nameof(output));

            for (var row = 0; row < height; row++)
            for (var column = 0; column < width; column++)
            {
                var x = x0 + (x1 - x0) * (column + 0.5f) / width;
                var y = y0 + (y1 - y0) * (row + 0.5f) / height;
                output[row * width + column] = (byte)(Finest(grids, x, y) + 1);
            }
        }

    }
}
