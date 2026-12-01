using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Gi.Tests;

public sealed class BurstTrapTests
{
    private static readonly string[] VectorOperatorsBurstMiscompiles = ["op_Inequality", "op_OnesComplement"];

    private static readonly string[] VectorTypes = ["Vector64`1", "Vector128`1", "Vector256`1", "Vector512`1"];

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
            if (!VectorOperatorsBurstMiscompiles.Contains(name)) continue;
            if (member.Parent.Kind != HandleKind.TypeSpecification) continue;

            var spec = metadata.GetTypeSpecification((TypeSpecificationHandle)member.Parent);
            var blob = metadata.GetBlobReader(spec.Signature);
            if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) continue;
            blob.ReadSignatureTypeCode();
            var generic = blob.ReadTypeHandle();
            if (generic.Kind != HandleKind.TypeReference) continue;

            var type = metadata.GetTypeReference((TypeReferenceHandle)generic);
            var typeName = metadata.GetString(type.Name);
            if (VectorTypes.Contains(typeName)) found.Add(typeName + "." + name);
        }

        Assert.True(found.Count == 0,
            "Burst compiles these to a constant (vector != reads false, ~ reads all bits set; IAFahim/grid-influence#162, IAFahim/sv#131); " +
            "write !Vector256.EqualsAll(a, b) and a ^ Vector256<T>.AllBitsSet instead: " + string.Join(", ", found));
    }
}
