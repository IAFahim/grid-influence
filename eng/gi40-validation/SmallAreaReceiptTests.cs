using System;
using System.IO;
using System.Security.Cryptography;
using System.Reflection;
using Xunit;
namespace Gi.Tests;
public sealed class SmallAreaReceiptTests
{
    [Fact]
    public void OrdinarySignedMovingWorldAreaReceipt()
    {
        const int n=96,size=128;
        var world=World.New();
        try
        {
            byte grid=Grid.New(world,7,0,0,size);
            byte a=Layer.New(world), b=Layer.New(world);
            byte derived=Layer.Sum(world,a,1,b,-2);
            byte box=Stamp.Box(world,8,7,91), tent=Stamp.Tent(world,13,9,103);
            var ids=new World.SourceId[n];
            var xs=new float[n]; var ys=new float[n];
            for(int i=0;i<n;i++)
            {
                xs[i]=1.125f+(i*17)%125; ys[i]=1.375f+(i*29)%125;
                var gain=(sbyte)((i%2==0?1:-1)*(1+i%5));
                ids[i]=World.Place(world,i%3==0?b:a,xs[i],ys[i],i%2==0?box:tent,gain);
                Assert.NotEqual(default,ids[i]);
            }
            float[] radii=[0f,1/256f,.5f,8f,32f,64f];
            using var data=new MemoryStream();
            using var writer=new BinaryWriter(data);
            int reads=0,positive=0,negative=0,partial=0;
            for(int frame=0;frame<3;frame++)
            {
                if(frame!=0)
                    for(int i=0;i<n;i++)
                        Assert.Equal(World.WriteStatus.Applied,World.Move(world,ids[i],xs[i]+frame*.25f,ys[i]+frame*.125f));
                World.Process(world);
                writer.Write(frame);writer.Write(World.Tick(world));
                foreach(byte layer in new[]{a,b,derived})
                    writer.Write(World.Query(world,grid,layer,0,0,size,size));
                for(int i=0;i<n;i++)
                foreach(byte layer in new[]{a,derived})
                foreach(float radius in radii)
                {
                    float x=xs[i]+frame*.25f,y=ys[i]+frame*.125f;
                    bool whole=World.TrySenseArea(world,layer,x,y,radius,out long sum);
                    bool wholeEx=World.TrySenseArea(world,layer,x,y,radius,ids[i],out long excluded);
                    writer.Write(whole);writer.Write(sum);writer.Write(wholeEx);writer.Write(excluded);
                    Assert.Equal(whole,wholeEx);
                    reads+=2;if(!whole) partial+=2;
                    if(sum>0) positive++;if(sum<0) negative++;
                    if(excluded>0) positive++;if(excluded<0) negative++;
                }
            }
            Assert.Equal(6912,reads);
            Assert.True(positive>0&&negative>0&&partial>0);
            writer.Flush();
            var result=Environment.GetEnvironmentVariable("GI_AREA_PROOF_RECEIPT")!;
            using(var file=new FileStream(result,FileMode.CreateNew,FileAccess.Write))
                data.WriteTo(file);
            var engine=typeof(World).Assembly;
            var test=typeof(SmallAreaReceiptTests).Assembly;
            static string Hash(Assembly x)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(x.Location))).ToLowerInvariant();
            File.WriteAllText(result+".identity",
                $"reads={reads} positive={positive} negative={negative} partial={partial}\nengine={engine.Location}\nengine_sha256={Hash(engine)}\ntest={test.Location}\ntest_sha256={Hash(test)}\nruntime={Environment.Version}\n");
        }
        finally { World.Free(world); }
    }
}
