using Studio.Authoring;

namespace Gi.Entities.Editor.Studio
{
    public sealed class GiJsonExport : IJsonExport
    {
        public string Id => "com.gi.entities";
        public string DisplayName => "Gi influence field";
        public bool CanExport => GiProfileExport.CanExport;

        public void Write(string directory)
        {
            GiProfileExport.Write(directory);
        }
    }
}
