using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Gi.Tests;

public sealed class BurstTrapTests
{
    private static readonly string[] VectorOperatorsBurstMiscompiles = ["op_Inequality", "op_OnesComplement"];

    private static readonly string[] VectorHelpersBurstMiscompiles = ["OnesComplement"];

    private static readonly string[] GenericVectorTypes = ["Vector64`1", "Vector128`1", "Vector256`1", "Vector512`1"];

    private static readonly string[] StaticVectorTypes = ["Vector64", "Vector128", "Vector256", "Vector512"];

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
