using UnityEngine;

namespace Sfm.FlatBridge.VR.Levels;

/// <summary>
///     Lazily loads repacked official Flat menu thumbnails (<c>thumbnails.bundle</c>) produced by
///     <c>FlatLevelRepacker</c> and serves them for <c>LevelImages/*</c> and <c>LobbyImages/*</c>
///     lookups missing from VR's <see cref="HFFResources" />.
/// </summary>
internal static class FlatThumbnailCache
{
    private const string ThumbnailBundleFileName = "thumbnails.bundle";
    private const float NegativeRetryTtlSeconds = 5f;

    private static string? _cachedRootDir;
    private static float _retryAfterTime = -1f;
    private static Dictionary<string, Texture2D>? _repackedThumbnails;

    public static bool TryGetThumbnail(string resourcePath, out Texture2D? texture)
    {
        texture = null;
        if (string.IsNullOrWhiteSpace(resourcePath))
            return false;

        EnsureLoaded();
        if (_repackedThumbnails == null || _repackedThumbnails.Count == 0)
            return false;

        var normalized = resourcePath.Trim().Replace('\\', '/');
        if (normalized.StartsWith("res:", StringComparison.OrdinalIgnoreCase))
            normalized = normalized.Substring(4);

        if (_repackedThumbnails.TryGetValue(normalized, out var found) && found != null)
        {
            texture = found;
            return true;
        }

        return false;
    }

    public static void Clear()
    {
        if (_repackedThumbnails != null)
        {
            foreach (var tex in _repackedThumbnails.Values)
            {
                if (tex != null)
                    UnityEngine.Object.Destroy(tex);
            }
            _repackedThumbnails.Clear();
            _repackedThumbnails = null;
        }
        _cachedRootDir = null;
        _retryAfterTime = -1f;
    }

    private static void EnsureLoaded()
    {
        var rootDir = FlatLevelLoader.ResolveRootDir(forDisplay: false);
        var sameRoot = string.Equals(_cachedRootDir, rootDir, StringComparison.OrdinalIgnoreCase);
        if (sameRoot)
        {
            if (_repackedThumbnails != null)
                return;
            if (Time.realtimeSinceStartup < _retryAfterTime)
                return;
        }
        else
        {
            Clear();
        }

        _cachedRootDir = rootDir;
        _retryAfterTime = Time.realtimeSinceStartup + NegativeRetryTtlSeconds;

        string thumbBundlePath;
        try
        {
            thumbBundlePath = Path.Combine(Path.GetFullPath(rootDir), ThumbnailBundleFileName);
            if (!File.Exists(thumbBundlePath))
                return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            return;
        }

        var bundle = AssetBundle.LoadFromFile(thumbBundlePath);
        if (bundle == null)
        {
            Plugin.Log.LogWarning($"[FlatBridge.Levels] Failed to load repacked thumbnails bundle '{thumbBundlePath}'.");
            return;
        }

        try
        {
            var map = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            foreach (var assetName in bundle.GetAllAssetNames())
            {
                var tex = bundle.LoadAsset<Texture2D>(assetName);
                if (tex != null)
                    map[assetName] = tex;
            }
            _repackedThumbnails = map;
            Plugin.LogVerbose($"[FlatBridge.Levels] Loaded {map.Count} Flat menu thumbnail(s) from '{thumbBundlePath}'.");
        }
        finally
        {
            bundle.Unload(unloadAllLoadedObjects: false);
        }
    }
}
