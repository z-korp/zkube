using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.PackageManager;
using UnityEngine;

namespace ZKube.Editor
{
    internal static class ZKubeStoreBillingBuild
    {
        private const string PackagePath = "Packages/com.unity.purchasing/";
        private const string StoreAndroidPath = "Assets/ZKube/Local/Android/";
        [Serializable] private sealed class AssemblyDefinition { public string name; }
        internal static void ConfigurePlugins()
        {
            SessionState.SetBool("SelfDeclaredAndroidDependenciesDisabled:com.unity.purchasing", ZKubeBuild.Identity.name != "store");
            foreach (var path in AssetDatabase.GetAllAssetPaths().Where(path => path.StartsWith(PackagePath, StringComparison.Ordinal) ||
                path.StartsWith(StoreAndroidPath, StringComparison.Ordinal)))
                if (AssetImporter.GetAtPath(path) is PluginImporter plugin)
                    plugin.SetIncludeInBuildDelegate(delegate { return ZKubeBuild.Identity.name == "store"; });
        }
        internal static string[] FilterAssemblies(string[] assemblies)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.WebGL && ZKubeBuild.Identity.name == "store") return assemblies;
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(PackagePath + "package.json");
            if (package == null) return assemblies;
            var excluded = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in Directory.EnumerateFiles(package.resolvedPath, "*.asmdef", SearchOption.AllDirectories))
            {
                var definition = JsonUtility.FromJson<AssemblyDefinition>(File.ReadAllText(path));
                if (string.IsNullOrEmpty(definition?.name)) throw new BuildFailedException("IAP package assembly has no name: " + path);
                excluded.Add(definition.name);
            }
            foreach (var path in Directory.EnumerateFiles(package.resolvedPath, "*.dll", SearchOption.AllDirectories))
                excluded.Add(Path.GetFileNameWithoutExtension(path));
            return assemblies.Where(path => !excluded.Contains(Path.GetFileNameWithoutExtension(path))).ToArray();
        }
    }
}
