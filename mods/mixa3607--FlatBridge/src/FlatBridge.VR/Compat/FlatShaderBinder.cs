using HarmonyLib;
using Sfm.Mods.Shared;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sfm.FlatBridge.VR.Compat;

/// <summary>
///     Loads <c>assets/flat-shaders.bundle</c> and rebinds missing Flat shaders on loaded AssetBundle scenes,
///     preferring native VR Single-Pass Instanced shaders first, then Flat bundle shaders, then smart fallback.
/// </summary>
internal static class FlatShaderBinder
{
    private const string ErrorShaderName = "Hidden/InternalErrorShader";
    private static readonly Dictionary<string, Shader> FlatShaders = new(StringComparer.Ordinal);

    public static int LoadedCount => FlatShaders.Count;

    public static void LoadBundle()
    {
        FlatShaders.Clear();
        var bundlePath = ModAssetBundleLoader.ResolvePluginAssetPath(
            typeof(Plugin).Assembly.Location,
            Path.Combine("assets", "flat-shaders.bundle"));

        var bundle = ModAssetBundleLoader.LoadBundle(bundlePath, Plugin.Log);
        if (bundle == null)
            return;

        foreach (var shader in bundle.LoadAllAssets<Shader>())
            RegisterShader(shader);

        foreach (var mat in bundle.LoadAllAssets<Material>())
        {
            if (mat != null)
            {
                mat.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                RegisterShader(mat.shader);
            }
        }

        Plugin.LogVerbose($"[FlatBridge.Shaders] Indexed {FlatShaders.Count} Flat shaders: {string.Join(", ", FlatShaders.Keys.OrderBy(k => k))}");
    }

    private static void RegisterShader(Shader? shader)
    {
        if (!IsUsableShader(shader))
            return;

        shader!.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        FlatShaders[shader.name] = shader;
    }

    private static bool IsUsableShader(Shader? shader)
    {
        return shader != null
               && shader.isSupported
               && !string.IsNullOrEmpty(shader.name)
               && !string.Equals(shader.name, ErrorShaderName, StringComparison.Ordinal);
    }

    internal static void RebindSceneWithFlatShaders()
    {
        if (!Plugin.Settings.EnableShaderCompat.Value || FlatShaders.Count == 0)
            return;

        var scene = SceneManager.GetActiveScene();
        var roots = scene.GetRootGameObjects();

        var reboundNative = 0;
        var reboundFlat = 0;
        var fallbackCount = 0;
        var flatUsedNames = new HashSet<string>(StringComparer.Ordinal);
        var unknownNames = new HashSet<string>(StringComparer.Ordinal);

        var standardShader = Shader.Find("Standard");
        var particleFallback = Shader.Find("Particles/Standard Unlit") ?? standardShader;

        void FixMaterial(Material? mat)
        {
            if (mat == null)
                return;

            var orig = mat.shader;
            var name = orig != null ? orig.name : string.Empty;
            var queue = mat.renderQueue;

            if (!string.IsNullOrEmpty(name) && !string.Equals(name, ErrorShaderName, StringComparison.Ordinal))
            {
                var resolved = Shader.Find(name);
                var fromFlatBundle = FlatShaders.TryGetValue(name, out var flatShader)
                                     && flatShader != null
                                     && ReferenceEquals(resolved, flatShader);

                if (IsUsableShader(resolved))
                {
                    if (resolved != orig)
                    {
                        mat.shader = resolved;
                        mat.renderQueue = queue;
                        if (fromFlatBundle)
                        {
                            reboundFlat++;
                            flatUsedNames.Add(name);
                        }
                        else
                        {
                            reboundNative++;
                        }
                    }
                    return;
                }

                if (IsUsableShader(flatShader))
                {
                    if (flatShader != orig)
                    {
                        mat.shader = flatShader;
                        mat.renderQueue = queue;
                        reboundFlat++;
                        flatUsedNames.Add(name);
                    }
                    return;
                }
            }

            // Preserve a valid, supported scene-local shader instead of clobbering it with Standard.
            if (IsUsableShader(orig))
                return;

            unknownNames.Add(string.IsNullOrEmpty(name) ? "<null>" : name);
            var isTransparent = name.IndexOf("Particle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0;
            var fallback = isTransparent ? particleFallback : standardShader;
            if (fallback != null && fallback != orig)
            {
                mat.shader = fallback;
                mat.renderQueue = queue;
                fallbackCount++;
            }
        }

        foreach (var root in roots)
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r.sharedMaterials == null)
                    continue;
                foreach (var mat in r.sharedMaterials)
                    FixMaterial(mat);
            }
        }

        if (RenderSettings.skybox != null)
            FixMaterial(RenderSettings.skybox);

        Plugin.LogVerbose(
            $"[FlatBridge.Shaders] Scene '{scene.name}': nativeRebound={reboundNative}, " +
            $"flatBundleRebound={reboundFlat} ({string.Join(", ", flatUsedNames.OrderBy(s => s))}), " +
            $"fallback={fallbackCount}.");

        if (unknownNames.Count > 0)
            Plugin.Log.LogWarning($"[FlatBridge.Shaders] Unknown Flat shaders in '{scene.name}': {string.Join(", ", unknownNames.OrderBy(s => s))}");
    }

    [HarmonyPatch(typeof(Shader), nameof(Shader.Find))]
    [HarmonyPostfix]
    private static void ResolveFlatShaderOnFind(string name, ref Shader? __result)
    {
        if (IsUsableShader(__result) || !Plugin.Settings.EnableShaderCompat.Value || string.IsNullOrEmpty(name))
            return;

        if (FlatShaders.TryGetValue(name, out var flatShader) && IsUsableShader(flatShader))
            __result = flatShader;
    }

    [HarmonyPatch(typeof(Game), "FixAssetBundleShaders")]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.First)]
    private static void OnFixAssetBundleShaders(bool lobby)
    {
        if (Game.instance == null)
            return;

        var isAssetBundleLobby = lobby && (Crossplay.CrossplaySession.IsFlat || Game.multiplayerLobbyLevel >= Levels.FlatLevelCatalog.BuiltInLobbyMaxId);
        if (Game.instance.workshopLevel != null || isAssetBundleLobby)
            RebindSceneWithFlatShaders();
    }
}
