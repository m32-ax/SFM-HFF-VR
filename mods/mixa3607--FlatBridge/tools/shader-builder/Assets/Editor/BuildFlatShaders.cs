using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Sfm.FlatBridge.ShaderBuilder
{
    [Serializable]
    internal sealed class ShaderEntry
    {
        public string name;
        public string source;
        public string fileName;
    }

    [Serializable]
    internal sealed class ShaderManifest
    {
        public string flatVersion;
        public string vrVersion;
        public string bundleName;
        public ShaderEntry[] shaders;
    }

    public static class BuildFlatShaders
    {
        private const string GeneratedRoot = "Assets/FlatCompatShaders/Generated";
        private const string MaterialsRoot = "Assets/FlatCompatShaders/Materials";
        private const string ManifestAssetPath = GeneratedRoot + "/shader-manifest.json";
        private const string DefaultBundleName = "flat-shaders.bundle";

        public static void Build()
        {
            var outputDir = GetArg("-sfmOutputDir") ?? Path.GetFullPath("BuildOutput");
            Directory.CreateDirectory(outputDir);

            // Match HumanFallFlatVR rendering settings (Linear + Single-Pass Instanced stereo)
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.stereoRenderingPath = StereoRenderingPath.Instancing;
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[]
            {
                UnityEngine.Rendering.GraphicsDeviceType.Direct3D11
            });

            if (!File.Exists(ManifestAssetPath))
                throw new FileNotFoundException($"Missing shader manifest at {ManifestAssetPath}");

            var manifest = JsonUtility.FromJson<ShaderManifest>(File.ReadAllText(ManifestAssetPath));
            if (manifest == null || manifest.shaders == null)
                throw new InvalidDataException($"Invalid or empty shader manifest at {ManifestAssetPath}");

            var bundleName = string.IsNullOrEmpty(manifest.bundleName) ? DefaultBundleName : manifest.bundleName;

            if (Directory.Exists(MaterialsRoot))
                Directory.Delete(MaterialsRoot, true);
            Directory.CreateDirectory(MaterialsRoot);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var assetPaths = new List<string>();
            var usedMatNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var missingShaders = new List<string>();
            var errorShaders = new List<string>();

            foreach (var entry in manifest.shaders)
            {
                Shader shader = null;
                if (!string.IsNullOrEmpty(entry.fileName))
                {
                    var shaderAssetPath = $"{GeneratedRoot}/{entry.fileName}";
                    shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderAssetPath);
                    if (shader == null)
                    {
                        // Do not silently fall back to Shader.Find when an explicit shader file failed to import.
                        missingShaders.Add($"{entry.name} (file '{entry.fileName}' failed to import)");
                        Debug.LogError($"[BuildFlatShaders] Explicit shader file failed to import: '{shaderAssetPath}'");
                        continue;
                    }
                    assetPaths.Add(shaderAssetPath);
                }
                else
                {
                    shader = Shader.Find(entry.name);
                }

                if (shader == null)
                {
                    missingShaders.Add(entry.name);
                    Debug.LogError($"[BuildFlatShaders] Shader not found: '{entry.name}' (source={entry.source})");
                    continue;
                }

                if (ShaderUtil.ShaderHasError(shader))
                {
                    errorShaders.Add(entry.name);
                    foreach (var m in ShaderUtil.GetShaderMessages(shader))
                        Debug.LogError($"[BuildFlatShaders] Shader error in '{entry.name}' (line {m.line}): {m.message}");
                }

                // Material pins shader variants into the AssetBundle (especially crucial for Unity built-in shaders)
                var safeName = MakeUniqueFileName(SanitizeFileName(entry.name), usedMatNames);
                var matPath = $"{MaterialsRoot}/{safeName}.mat";
                var mat = new Material(shader) { name = safeName };
                AssetDatabase.CreateAsset(mat, matPath);
                assetPaths.Add(matPath);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            if (missingShaders.Count > 0 || errorShaders.Count > 0)
            {
                throw new Exception(
                    $"[BuildFlatShaders] Failed: missing={missingShaders.Count} ({string.Join(", ", missingShaders)}), " +
                    $"compileErrors={errorShaders.Count} ({string.Join(", ", errorShaders)})");
            }

            var build = new AssetBundleBuild
            {
                assetBundleName = bundleName,
                assetNames = assetPaths.Distinct(StringComparer.Ordinal).ToArray(),
            };

            var abManifest = BuildPipeline.BuildAssetBundles(
                outputDir,
                new[] { build },
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle,
                BuildTarget.StandaloneWindows64);

            if (abManifest == null)
                throw new Exception("[BuildFlatShaders] BuildPipeline.BuildAssetBundles returned null.");

            var outFile = Path.Combine(outputDir, bundleName);
            if (!File.Exists(outFile))
                throw new FileNotFoundException($"[BuildFlatShaders] Expected bundle missing: {outFile}");

            var fi = new FileInfo(outFile);
            Debug.Log($"[BuildFlatShaders] SUCCESS: built {outFile} ({fi.Length:N0} bytes) with {manifest.shaders.Length} shader(s) / {build.assetNames.Length} assets.");
        }

        private static string SanitizeFileName(string name)
        {
            var chars = name.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_').ToArray();
            return new string(chars);
        }

        private static string MakeUniqueFileName(string baseName, HashSet<string> usedNames)
        {
            if (usedNames.Add(baseName))
                return baseName;
            for (var i = 2; ; i++)
            {
                var candidate = $"{baseName}_{i}";
                if (usedNames.Add(candidate))
                    return candidate;
            }
        }

        private static string GetArg(string flag)
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.Ordinal))
                    return args[i + 1];
            }
            return null;
        }
    }
}
