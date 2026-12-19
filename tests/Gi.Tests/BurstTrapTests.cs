using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
#if !GI_NETSTANDARD
using System.Runtime.Intrinsics;
#endif
using Xunit;

namespace Gi.Tests;

public sealed class BurstTrapTests
{
    private static readonly string[] VectorOperatorsBurstMiscompiles = ["op_Inequality", "op_OnesComplement"];

    private static readonly string[] VectorHelpersBurstMiscompiles = ["OnesComplement"];

    private static readonly string[] GenericVectorTypes = ["Vector64`1", "Vector128`1", "Vector256`1", "Vector512`1"];

    private static readonly string[] StaticVectorTypes = ["Vector64", "Vector128", "Vector256", "Vector512"];

#if !GI_NETSTANDARD
    [Fact]
    public void SplatConversionTruncatesAndRejectsOutOfRangeLanes()
    {
        var finite = Vector256.Create(-1.5f, -0.9999f, -0f, 0.9999f, 1.5f, -2147483648f, 2147483520f, 2147483648f);
        var invalid = Vector256.Create(float.NaN, float.NegativeInfinity, float.PositiveInfinity, float.MaxValue,
            float.MinValue, float.Epsilon, -float.Epsilon, MathF.BitDecrement(-2147483648f));
        Assert.Equal(Vector256.Create(-1, 0, 0, 0, 1, int.MinValue, 2147483520, int.MinValue),
            SimdOps.TruncateToInt32OrMin(finite));
        Assert.Equal(Vector256.Create(int.MinValue, int.MinValue, int.MinValue, int.MinValue, int.MinValue, 0, 0, int.MinValue),
            SimdOps.TruncateToInt32OrMin(invalid));
    }
#endif

#if GI_HOSTED && !GI_NETSTANDARD
    [Fact]
    public void BurstProcessCanReachTheHostedPackWithoutArmNarrowingStubs()
    {
        using var stream = File.OpenRead(typeof(World).Assembly.Location);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            if (OwnerTypeName(metadata, member.Parent) != "AdvSimd") continue;
            var name = metadata.GetString(member.Name);
            Assert.False(name is "ExtractNarrowingSaturateLower" or "ExtractNarrowingSaturateUpper",
                $"Burst rejects the return type of AdvSimd.{name} even for the x64 Process job.");
        }
    }
#endif

    [Fact]
    public void TheEngineCallsNoVectorOperatorBurstCompilesWrong()
    {
        using var stream = File.OpenRead(typeof(World).Assembly.Location);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var found = new List<string>();
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            var name = metadata.GetString(member.Name);
            var owner = OwnerTypeName(metadata, member.Parent);
            if (VectorOperatorsBurstMiscompiles.Contains(name) && GenericVectorTypes.Contains(owner)) found.Add(owner + "." + name);
            if (VectorHelpersBurstMiscompiles.Contains(name) && StaticVectorTypes.Contains(owner)) found.Add(owner + "." + name);
        }

        Assert.True(found.Count == 0,
            "Burst compiles these to a constant (vector != reads false, ~ reads all bits set; IAFahim/grid-influence#162, IAFahim/sv#131); " +
            "write !Vector256.EqualsAll(a, b) and a ^ Vector256<T>.AllBitsSet instead: " + string.Join(", ", found));
    }

    private static string OwnerTypeName(MetadataReader metadata, EntityHandle parent)
    {
        if (parent.Kind == HandleKind.TypeReference) return metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)parent).Name);
        if (parent.Kind != HandleKind.TypeSpecification) return "";

        var blob = metadata.GetBlobReader(metadata.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);
        if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return "";
        blob.ReadSignatureTypeCode();
        var generic = blob.ReadTypeHandle();
        return generic.Kind == HandleKind.TypeReference ? metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)generic).Name) : "";
    }
}
