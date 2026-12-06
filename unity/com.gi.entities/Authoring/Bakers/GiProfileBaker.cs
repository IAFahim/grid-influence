using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Entities;

namespace Gi.Entities.Authoring
{
    public sealed class GiProfileBaker : Baker<GiProfileAuthoring>
    {
        public override void Bake(GiProfileAuthoring authoring)
        {
            var profile = authoring.Profile;
            if (profile == null)
            {
                GiBakerLog.Errors(authoring, "profile", new List<string> { "No profile is assigned." });
                return;
            }

            DependsOn(profile);
            foreach (var layer in profile.Layers) DependsOn(layer);
            foreach (var stamp in profile.Stamps) DependsOn(stamp);

            var issues = profile.Check();
            if (issues.Count > 0)
            {
                var errors = new List<string>();
                foreach (var issue in issues) errors.Add(issue.ToString());
                GiBakerLog.Errors(authoring, "profile", errors);
                return;
            }

            var blob = GiProfileBlobBuilder.Create(profile.ToSpec(), Allocator.Persistent);
            AddBlobAsset(ref blob, out _);
            var entity = GetEntity(TransformUsageFlags.None);
            AddComponent(entity, new GiProfileReference { Value = blob });

            var names = new string[profile.Layers.Count];
            for (var i = 0; i < names.Length; i++) names[i] = profile.Layers[i].name;
            var utf8 = Encoding.UTF8.GetBytes(string.Join("\0", names));
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<GiLayerNamesBlob>();
            var bytes = builder.Allocate(ref root.Utf8, utf8.Length);
            for (var i = 0; i < utf8.Length; i++) bytes[i] = utf8[i];
            var labels = builder.CreateBlobAssetReference<GiLayerNamesBlob>(Allocator.Persistent);
            AddBlobAsset(ref labels, out _);
            AddComponent(entity, new GiLayerNames { Value = labels });
        }
    }
}
