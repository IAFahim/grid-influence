using UnityEngine;

namespace Gi.Entities.Authoring
{
    public enum GiLayerPrecision : byte
    {
        Exact,
        Half,
        Quarter,
        Cell,
        Custom,
    }

    public sealed class GiLayerAsset : ScriptableObject
    {
        [HideInInspector] public GiProfile Owner;
        [Tooltip("Persistent: emitters write it and it stays. Transient: splats write it each tick and it clears. Sum, Min, Max, Mask: worked out from two layers above it.")]
        public GiLayerKind Kind;
        [Tooltip("How finely source positions snap inside a cell: Exact (1/256 of a cell), Half, Quarter, Cell (whole cells), or Custom. Coarser snapping lets nearby sources share work.")]
        public GiLayerPrecision Precision;
        [Tooltip("Custom precision: bits of position inside a cell, 0 to 8. 0 snaps to whole cells, 8 to 1/256 of a cell.")]
        public byte PhaseBits = 8;
        [Tooltip("Custom precision: bits of heading, 0 to 16. 16 is 65536 steps a turn.")]
        public byte TurnBits = 16;
        [Tooltip("The first layer this one reads. It must be above this one in the stack.")]
        public GiLayerAsset First;
        [Tooltip("The second layer this one reads. It must be above this one in the stack.")]
        public GiLayerAsset Second;
        [Tooltip("Sum: the first layer is multiplied by this.")]
        public int FirstWeight = 1;
        [Tooltip("Sum: the second layer is multiplied by this. A negative weight subtracts it.")]
        public int SecondWeight = 1;
        [Tooltip("Sum: the result is divided by 2 to this power.")]
        public int Shift;
        [Tooltip("Mask: keep the first layer only where the second is at least this.")]
        public short MaskLow;
        [Tooltip("Mask: keep the first layer only where the second is at most this.")]
        public short MaskHigh = 1;

        public bool IsBase => Kind == GiLayerKind.Persistent || Kind == GiLayerKind.Transient;

        public void Bits(out byte phaseBits, out byte turnBits)
        {
            switch (Precision)
            {
                case GiLayerPrecision.Exact:
                    phaseBits = 8;
                    turnBits = 16;
                    break;
                case GiLayerPrecision.Half:
                    phaseBits = 1;
                    turnBits = 16;
                    break;
                case GiLayerPrecision.Quarter:
                    phaseBits = 2;
                    turnBits = 16;
                    break;
                case GiLayerPrecision.Cell:
                    phaseBits = 0;
                    turnBits = 16;
                    break;
                default:
                    phaseBits = PhaseBits;
                    turnBits = TurnBits;
                    break;
            }
        }
    }
}
