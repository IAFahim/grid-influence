using Unity.Burst;
using Unity.Entities;

namespace Gi.Entities
{
    public sealed class GiConfigVarAttribute : System.Attribute
    {
        public GiConfigVarAttribute(string name, bool defaultValue, string description)
        {
        }

        public GiConfigVarAttribute(string name, int defaultValue, string description)
        {
        }
    }

    public sealed class GiConfigurableAttribute : System.Attribute
    {
    }

    public static class GiDebugConfig
    {
        private struct GuardKey
        {
        }

        public static readonly SharedStatic<bool> Guard = SharedStatic<bool>.GetOrCreate<GuardKey>();
    }

    public static class GiRecorderGate
    {
        public static bool Enabled;
        public static int Heard;

        public static void Processed(byte world)
        {
            Heard++;
        }
    }

    public partial struct GiBootstrapSystem : ISystem
    {
    }

    public static partial class GiRuntime
    {
        internal static unsafe GiRoot* RootPtr
        {
            get
            {
                fixed (GiRoot* root = &Runtime.Root) return root;
            }
        }
    }
}
