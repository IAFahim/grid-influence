using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using UnityEngine;
using GiWorld = Gi.World;

namespace Gi.Entities.Editor.Tests
{
    public sealed class GiRetargetProbeTests
    {
        [Test]
        public void TheEditorLoadsTheCompiledScripts()
        {
            var location = (typeof(GiWorld).Assembly.GetLoadedAssemblyPath() ?? string.Empty).Replace('\\', '/');
            Assert.That(location, Does.Contain("/ScriptAssemblies/Gi.dll"), location);
        }

        [Test]
        public void TheCoreReferencesTheEditorIntrinsics()
        {
            var references = typeof(GiWorld).Assembly.GetReferencedAssemblies();
            Assert.That(references.Any(r => r.Name == "System.Runtime.Intrinsics"), Is.True);
        }

        [Test]
        public void TheHostCanAccessTheSharedRoot()
        {
            var friends = typeof(GiWorld).Assembly.GetCustomAttributes<InternalsVisibleToAttribute>();
            Assert.That(friends.Select(friend => friend.AssemblyName), Does.Contain("Gi.Entities"));
        }

        [Test]
        public void TheVectorPathIsLive()
        {
            var vector = typeof(object).Assembly.GetType("System.Runtime.Intrinsics.Vector128");
            var flag = vector?.GetProperty("IsHardwareAccelerated", BindingFlags.Public | BindingFlags.Static);
            Assert.That(flag?.GetValue(null), Is.EqualTo(true));
        }
    }
}
