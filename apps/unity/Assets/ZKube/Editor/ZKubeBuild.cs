using System;
using System.IO;
using System.Linq;
using UnityEditor;
#if !UNITY_WEBGL
using UnityEditor.Android;
#endif
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using ZKube.Core;

namespace ZKube.Editor
{
    public static class ZKubeBuild
    {
        [Serializable]
        internal sealed class Toolchain
        {
            public string editor;
            public int androidApi;
            public int androidMinimumApi;
            public AndroidIdentity[] androidIdentities;
            public AndroidAbi[] androidAbis;
        }

        [Serializable] internal sealed class Network
        {
            public string baseUri, secondBaseUri, routerUri, expectedGenesis, standingsUri, nameUri;
        }
        [Serializable] internal sealed class AndroidIdentity
        {
            public string name, package, format, locks, productName;
            public string[] abis, excludedAssemblies;
            public string[] dependencies;
            public string playGamesAppId, playGamesDailyLeaderboard;
            public Network network;
        }
        [Serializable] internal sealed class AndroidAbi
        {
            public string name, rustTarget, linkerPrefix, unityCpu;
            public int elfMachine;
        }
        internal static AndroidIdentity Identity =>
            IdentityNamed(Environment.GetEnvironmentVariable("ZKUBE_UNITY_IDENTITY") ?? "store");

        internal static AndroidIdentity IdentityNamed(string name)
        {
            var config = JsonUtility.FromJson<Toolchain>(File.ReadAllText("toolchain.json"));
            var profile = config.androidIdentities.SingleOrDefault(item => item.name == name);
            if (profile == null || (name != "money" && name != "store"))
                throw new InvalidOperationException("Unknown Android identity");
            return profile;
        }

#if !UNITY_WEBGL
        public static void Configure()
        {
            var config = JsonUtility.FromJson<Toolchain>(File.ReadAllText("toolchain.json"));
            if (Application.unityVersion != config.editor)
                throw new InvalidOperationException("Unity patch differs from toolchain.json");

            var android = Path.Combine(EditorApplication.applicationContentsPath,
                "PlaybackEngines", "AndroidPlayer");
            AndroidExternalToolsSettings.sdkRootPath = Path.Combine(android, "SDK");
            AndroidExternalToolsSettings.ndkRootPath = Path.Combine(android, "NDK");
            AndroidExternalToolsSettings.jdkRootPath = Path.Combine(android, "OpenJDK");

            PlayerSettings.companyName = "zKorp";
            PlayerSettings.productName = Identity.productName;
            var identity = Identity;
            var store = identity.name == "store";
            if (PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android).Split(';').Contains("ZKUBE_STORE"))
                throw new InvalidOperationException("Remove persistent ZKUBE_STORE; the selected build identity supplies it");
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, identity.package);
            var production = Environment.GetEnvironmentVariable("ZKUBE_ANDROID_PRODUCTION") == "1";
            var versionCode = Environment.GetEnvironmentVariable("ZKUBE_ANDROID_VERSION_CODE") ?? (production ? "" : "1");
            if (!int.TryParse(versionCode, out var code) || code < 1)
                throw new InvalidOperationException("ZKUBE_ANDROID_VERSION_CODE must be a positive integer");
            PlayerSettings.Android.bundleVersionCode = code;
            PlayerSettings.bundleVersion = Environment.GetEnvironmentVariable("ZKUBE_ANDROID_VERSION_NAME") ?? "1.0";
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = identity.abis
                .Select(name => config.androidAbis.Single(abi => abi.name == name).unityCpu)
                .Select(cpu => (AndroidArchitecture)Enum.Parse(typeof(AndroidArchitecture), cpu, true))
                .Aggregate((left, right) => left | right);
            EditorUserBuildSettings.buildAppBundle = identity.format == "aab";
            PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)config.androidMinimumApi;
            PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)config.androidApi;
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            ClearSigning();
            if (production) MissingSigning();
            PlayerSettings.runInBackground = false;
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.SplashScreen.showUnityLogo = false;
            EditorSettings.serializationMode = SerializationMode.ForceText;

            ImportBrand();
            Texture2D Icon(string name) => AssetDatabase.LoadAssetAtPath<Texture2D>(Brand + name)
                ?? throw new InvalidOperationException("Missing staged product icon " + name);
            foreach (var kind in new[] { AndroidPlatformIconKind.Adaptive, AndroidPlatformIconKind.Round, AndroidPlatformIconKind.Legacy })
            {
                var icons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, kind);
                foreach (var icon in icons)
                    icon.SetTextures(kind == AndroidPlatformIconKind.Adaptive
                        ? new[] { Icon("IconBackground.png"), Icon("IconForeground.png") }
                        : new[] { Icon("Icon.png") });
                PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, kind, icons);
            }

            ConfigurePlugin("Assets/Plugins/x86_64/libzkube_core_ffi.so", null, true);
            foreach (var abi in config.androidAbis)
            {
                var path = "Assets/Plugins/Android/" + abi.name + "/libzkube_core_ffi.so";
                var enabled = identity.abis.Contains(abi.name);
                if (enabled || File.Exists(path)) ConfigurePlugin(path, abi.unityCpu, enabled);
            }
            const string cryptoPath = "Assets/ThirdParty/Solana/Chaos.NaCl.dll";
            var crypto = AssetImporter.GetAtPath(cryptoPath) as PluginImporter;
            if (crypto == null) throw new InvalidOperationException("Missing pinned managed crypto plugin");
            crypto.SetCompatibleWithAnyPlatform(false);
            crypto.SetCompatibleWithEditor(true);
            crypto.SetCompatibleWithPlatform(BuildTarget.StandaloneLinux64, true);
            crypto.SetCompatibleWithPlatform(BuildTarget.Android, !store);
            crypto.DefineConstraints = new[] { "!ZKUBE_STORE" };
            crypto.SaveAndReimport();
            const string walletPath = "Assets/Plugins/Android/zkube-unity-wallet-release.aar";
            if (File.Exists(walletPath))
            {
                var wallet = AssetImporter.GetAtPath(walletPath) as PluginImporter;
                if (wallet == null) throw new InvalidOperationException("Native wallet plugin did not import");
                wallet.SetCompatibleWithAnyPlatform(false);
                wallet.SetCompatibleWithEditor(false);
                wallet.SetCompatibleWithPlatform(BuildTarget.Android, !store);
                wallet.SaveAndReimport();
            }
            ZKubeStoreBillingBuild.ConfigurePlugins();
            AssetDatabase.SaveAssets();
        }

        private static void ConfigurePlugin(string path, string androidCpu, bool enabled)
        {
            var plugin = AssetImporter.GetAtPath(path) as PluginImporter;
            if (plugin == null) throw new InvalidOperationException("Missing native plugin: " + path);
            plugin.SetCompatibleWithAnyPlatform(false);
            var android = androidCpu != null;
            plugin.SetCompatibleWithEditor(!android && enabled);
            plugin.SetCompatibleWithPlatform(BuildTarget.Android, android && enabled);
            plugin.SetCompatibleWithPlatform(BuildTarget.StandaloneLinux64, !android && enabled);
            if (android) plugin.SetPlatformData(BuildTarget.Android, "CPU", androidCpu);
            else
            {
                plugin.SetEditorData("OS", "Linux");
                plugin.SetEditorData("CPU", "x86_64");
                plugin.SetPlatformData(BuildTarget.StandaloneLinux64, "CPU", "x86_64");
            }
            plugin.SaveAndReimport();
        }

        public static void Probe()
        {
            Configure();
            if (NativeEngine.AbiVersion() != ZKube.Core.Generated.NativeSchema.AbiVersion)
                throw new InvalidOperationException("Native boundary probe failed");
            Debug.Log($"ZKUBE_NATIVE_PROBE abi={NativeEngine.AbiVersion()}");
        }

#endif
        public static void Prepare()
        {
            try
            {
#if UNITY_WEBGL
                ImportBrand();
#else
                Probe();
#endif
                EditorSettings.spritePackerMode = SpritePackerMode.SpriteAtlasV2;
                const string settings = "Assets/TextMesh Pro/Resources/TMP Settings.asset";
                if (!File.Exists(settings))
                {
                    var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.unity.ugui");
                    if (package == null) throw new InvalidOperationException("Pinned uGUI package is unavailable");
                    AssetDatabase.importPackageCompleted += EssentialResourcesImported;
                    AssetDatabase.importPackageFailed += EssentialResourcesFailed;
                    AssetDatabase.importPackageCancelled += EssentialResourcesCancelled;
                    AssetDatabase.ImportPackage(Path.Combine(package.resolvedPath,
                        "Package Resources", "TMP Essential Resources.unitypackage"), false);
                    return;
                }
                FinishPreparation();
            }
            catch (Exception error) { PreparationFailed(error); }
        }

        private static void ClearImportHandlers()
        {
            AssetDatabase.importPackageCompleted -= EssentialResourcesImported;
            AssetDatabase.importPackageFailed -= EssentialResourcesFailed;
            AssetDatabase.importPackageCancelled -= EssentialResourcesCancelled;
        }

        private static void EssentialResourcesImported(string package)
        {
            ClearImportHandlers();
            FinishPreparation();
        }

        private static void EssentialResourcesFailed(string package, string error)
            => PreparationFailed(new InvalidOperationException(package + ": " + error));

        private static void EssentialResourcesCancelled(string package)
            => PreparationFailed(new InvalidOperationException(package + " import was cancelled"));

        private static void PreparationFailed(Exception error)
        {
            ClearImportHandlers();
            Debug.LogException(error);
            EditorApplication.Exit(1);
        }

        public static readonly string[] SigningVariables =
            { "ZKUBE_ANDROID_KEYSTORE", "ZKUBE_ANDROID_KEYSTORE_PASS", "ZKUBE_ANDROID_KEY_ALIAS", "ZKUBE_ANDROID_KEY_PASS" };
        public static void MissingSigning()
        {
            var missing = SigningVariables.Where(name => string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name))).ToArray();
            if (missing.Length > 0) throw new InvalidOperationException("Production signing requires " + string.Join(", ", missing));
        }
        public static void ApplySigning()
        {
            MissingSigning();
            string Value(int index) => Environment.GetEnvironmentVariable(SigningVariables[index]);
            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = Value(0); PlayerSettings.Android.keystorePass = Value(1);
            PlayerSettings.Android.keyaliasName = Value(2); PlayerSettings.Android.keyaliasPass = Value(3);
        }
        public static void ClearSigning()
        {
            PlayerSettings.Android.keystorePass = PlayerSettings.Android.keyaliasPass = "";
            PlayerSettings.Android.keystoreName = PlayerSettings.Android.keyaliasName = "";
            PlayerSettings.Android.useCustomKeystore = false;
        }

        public const string Brand = "Assets/ZKube/Branding/Generated/";
        private static void ImportBrand()
        {
            var marks = Directory.Exists(Brand + "Resources/ZKube/Marks")
                ? Directory.GetFiles(Brand + "Resources/ZKube/Marks", "*.png").Select(path => path.Substring(Brand.Length).Replace('\\', '/')).OrderBy(path => path)
                : Enumerable.Empty<string>();
            foreach (var name in new[] { "IconBackground.png", "IconForeground.png", "Icon.png", "Resources/ZKube/Splash.jpg", "Resources/ZKube/Wordmark.png" }.Concat(marks))
            {
                AssetDatabase.ImportAsset(Brand + name, ImportAssetOptions.ForceSynchronousImport);
                var importer = AssetImporter.GetAtPath(Brand + name) as TextureImporter
                    ?? throw new InvalidOperationException("Missing staged brand file " + name);
                bool splash = name.EndsWith(".jpg"), sprite = name.StartsWith("Resources/"), mark = name.Contains("/Marks/");
                importer.textureType = sprite ? TextureImporterType.Sprite : TextureImporterType.Default;
                importer.textureShape = TextureImporterShape.Texture2D;
                importer.spriteImportMode = sprite ? SpriteImportMode.Single : SpriteImportMode.None;
                importer.mipmapEnabled = mark; importer.alphaIsTransparency = !splash;
                if (mark)
                {
                    importer.filterMode = FilterMode.Trilinear; importer.npotScale = TextureImporterNPOTScale.None; importer.wrapMode = TextureWrapMode.Clamp;
                    var settings = new TextureImporterSettings(); importer.ReadTextureSettings(settings);
                    settings.spriteMeshType = SpriteMeshType.FullRect; importer.SetTextureSettings(settings);
                }
                importer.maxTextureSize = splash ? 4096 : sprite ? 1024 : 512;
                importer.textureCompression = splash ? TextureImporterCompression.Compressed : TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
        }

        private static void FinishPreparation()
        {
            try
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.LoadAssetAtPath<Shader>("Assets/TextMesh Pro/Shaders/TMP_SDF-Mobile.shader");
                ZKubeAssetImports.Prepare();
                ZKubeAppScene.Create(Identity.name);
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ZKubeAppScene.Path, true) };
                AssetDatabase.SaveAssets();
                ZKubeBatchCommand.Complete();
                EditorApplication.Exit(0);
            }
            catch (Exception error) { PreparationFailed(error); }
        }

#if !UNITY_WEBGL
        public static void BuildAndroid()
        {
            Probe();
            const string walletPath = "Assets/Plugins/Android/zkube-unity-wallet-release.aar";
            if (Identity.name == "money" && !File.Exists(walletPath)) throw new InvalidOperationException("Missing verified native wallet plugin");
            var output = Environment.GetEnvironmentVariable("ZKUBE_UNITY_APK");
            if (string.IsNullOrEmpty(output)) throw new InvalidOperationException("ZKUBE_UNITY_APK is required");
            string scenePath = ZKubeAppScene.Path;
            if (!File.Exists(scenePath)) throw new InvalidOperationException("Prepare the selected application scene before building");
            var previousExport = EditorUserBuildSettings.exportAsGoogleAndroidProject;
            EditorUserBuildSettings.exportAsGoogleAndroidProject =
                Environment.GetEnvironmentVariable("ZKUBE_EXPORT_LOCKS") == "1";
            BuildReport report;
            try
            {
                if (Environment.GetEnvironmentVariable("ZKUBE_ANDROID_PRODUCTION") == "1") ApplySigning();
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { scenePath },
                    locationPathName = output,
                    target = BuildTarget.Android,
                    options = BuildOptions.None,
                    extraScriptingDefines = Identity.name == "store" ? new[] { "ZKUBE_STORE" } : Array.Empty<string>()
                });
            }
            finally { ClearSigning(); EditorUserBuildSettings.exportAsGoogleAndroidProject = previousExport; }
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Android build failed: " + report.summary.result);
            Debug.Log("ZKUBE_ANDROID_BUILD " + output);
        }
#endif
    }
}
