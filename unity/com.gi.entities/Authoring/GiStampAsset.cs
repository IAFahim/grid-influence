using System.Collections.Generic;
using UnityEngine;

namespace Gi.Entities.Authoring
{
    [CreateAssetMenu(menuName = "Gi/Stamp", fileName = "GiStamp")]
    public sealed class GiStampAsset : ScriptableObject
    {
        [Tooltip("Box, Tent and Bell use Width and Height. Disk, Cone and Dome use Radius and Arc. Raster uses imported Cells.")]
        public GiStampShape Shape;
        [Tooltip("Box, Tent and Bell: the width, in world units (metres).")]
        public ushort Width = 3;
        [Tooltip("Box, Tent and Bell: the height, in world units (metres).")]
        public ushort Height = 3;
        [Tooltip("Disk, Cone and Dome: the radius, in world units (metres).")]
        public ushort Radius = 4;
        [Tooltip("Disk, Cone and Dome: how much of the circle is filled, in degrees. 360 is the whole circle.")]
        public ushort Arc = 360;
        [Tooltip("The stamp's value at its strongest point, -128 to 127. A cell gets the source's Gain times this.")]
        public sbyte Value = 50;
        [Tooltip("Raster: the imported cell values. Make them with Gi > Stamp Studio.")]
        public sbyte[] Cells = System.Array.Empty<sbyte>();

        public bool IsRaster => Shape == GiStampShape.Raster;

        public GiStampSpec ToSpec(List<sbyte> cells)
        {
            var spec = new GiStampSpec { Shape = Shape, Value = Value };
            if (Shape == GiStampShape.Raster)
            {
                spec.Width = Width;
                spec.Height = Height;
                spec.CellOffset = cells.Count;
                spec.CellCount = Cells.Length;
                cells.AddRange(Cells);
            }
            else if (Shape == GiStampShape.Disk || Shape == GiStampShape.Cone || Shape == GiStampShape.Dome)
            {
                spec.Radius = Radius;
                spec.Arc = Arc;
            }
            else
            {
                spec.Width = Width;
                spec.Height = Height;
            }

            return spec;
        }

        public static sbyte[] FromGray(byte[] gray, int width, int height)
        {
            return GiRasterImport.FromGray(gray, width, height);
        }
    }
}
