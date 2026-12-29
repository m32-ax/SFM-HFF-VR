using HumanAPI;
using Sfm.FlatBridge.VR.Steam;
using UnityEngine;

namespace Sfm.FlatBridge.VR.Levels;

/// <summary>
///     Discovers and mounts locally repacked official Flat streamed-scene AssetBundles (defaulting to
///     <c>&lt;FlatBridgePluginDir&gt;/FlatRepackedLevels</c>) and subscribed Steam Workshop lobby bundles,
///     and arms explicit scene paths so shared-name Flat levels bypass VR's <c>BuildSettings</c>.
/// </summary>
internal static class FlatLevelLoader
{
    private const string DefaultRepackedDirName = "FlatRepackedLevels";
    private const float RepackedProbeCacheTtlSeconds = 5f;

    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

    private static string? _pendingShortSceneName;
    private static string? _pendingFullScenePath;

    private static string? _cachedProbeRootDir;
    private static bool _cachedHasAnyRepacked;
    private static float _cachedProbeExpiresAt = -1f;

    public static bool HasAnyRepackedLevels()
    {
        var rootDir = ResolveRootDir(forDisplay: false);
        var now = Time.realtimeSinceStartup;
        if (string.Equals(_cachedProbeRootDir, rootDir, StringComparison.OrdinalIgnoreCase) &&
            now < _cachedProbeExpiresAt)
        {
            return _cachedHasAnyRepacked;
        }

        var found = false;
        try
        {
            if (Directory.Exists(rootDir))
            {
                foreach (var dir in Directory.EnumerateDirectories(rootDir))
                {
                    if (File.Exists(Path.Combine(dir, "data")))
                    {
                        found = true;
                        break;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            found = false;
        }

        _cachedProbeRootDir = rootDir;
        _cachedHasAnyRepacked = found;
        _cachedProbeExpiresAt = now + RepackedProbeCacheTtlSeconds;
        return found;
    }

    public static bool HasRepackedBundle(string sceneName)
    {
        return TryResolveRepackedBundleDir(sceneName, out _, out _);
    }

    public static void ArmPendingRepackedScenePath(string sceneName, string? explicitFullScenePath = null)
    {
        _pendingShortSceneName = sceneName;
        _pendingFullScenePath = string.IsNullOrEmpty(explicitFullScenePath)
            ? $"Assets/{sceneName}.unity"
            : explicitFullScenePath;
    }

    public static bool TryConsumePendingRepackedScenePath(string requestedSceneName, out string fullScenePath)
    {
        fullScenePath = string.Empty;
        if (string.IsNullOrEmpty(_pendingShortSceneName) || string.IsNullOrEmpty(_pendingFullScenePath))
            return false;

        if (!string.Equals(requestedSceneName, _pendingShortSceneName, StringComparison.OrdinalIgnoreCase))
            return false;

        fullScenePath = _pendingFullScenePath!;
        ClearPendingScenePath();
        return true;
    }

    public static void ClearPendingScenePath()
    {
        _pendingShortSceneName = null;
        _pendingFullScenePath = null;
    }

    public static string FormatIncompatibleLevelError()
    {
        return FormatRepackHint("Level version mismatch with Flat host (IncompatibleLevel).");
    }

    public static bool CanLoadFlatLevel(WorkshopItemSource levelType, ulong levelNumber, out string failureReason)
    {
        failureReason = string.Empty;

        if (levelType == WorkshopItemSource.Subscription)
        {
            if (levelNumber >= FlatLevelCatalog.WorkshopMinPublishedId)
                return true;

            failureReason = $"Host started invalid Workshop subscription level (#{levelNumber}).";
            return false;
        }

        if (levelType == WorkshopItemSource.LocalWorkshop)
        {
            failureReason = "Host started a local-only custom Workshop level that cannot be downloaded automatically.";
            return false;
        }

        var flatSceneName = FlatLevelCatalog.ResolveFlatSceneName(levelType, levelNumber);
        if (string.IsNullOrEmpty(flatSceneName))
        {
            failureReason = FormatRepackHint($"Host started unknown Flat level ({levelType} #{levelNumber}).");
            return false;
        }

        if (CanUseRepackedBundle(flatSceneName!, out _, out _))
            return true;

        if (FlatLevelCatalog.HasExactVrBuiltInMatch(levelType, levelNumber, flatSceneName!))
            return true;

        failureReason = FormatRepackHint($"Flat level '{flatSceneName}' ({levelType} #{levelNumber}) is missing in VR.");
        return false;
    }

    public static bool CanLoadFlatLobby(string lobbySceneName, ulong lobbyId, out string failureReason)
    {
        failureReason = string.Empty;

        if (lobbyId >= FlatLevelCatalog.BuiltInLobbyMaxId)
        {
            if (TryResolveWorkshopLobbyDataPath(lobbyId, out _))
                return true;

            failureReason = $"Host is using Steam Workshop lobby #{lobbyId} which is not installed locally.\nSubscribe to it in Steam Workshop and reconnect.";
            return false;
        }

        var effectiveName = FlatLevelCatalog.ResolveAuthoritativeFlatLobbyName(lobbySceneName, lobbyId);
        if (string.IsNullOrWhiteSpace(effectiveName))
            return true;

        if (TryResolveRepackedBundleDir(effectiveName, out _, out _))
            return true;

        if (Application.CanStreamedLevelBeLoaded(effectiveName))
            return true;

        failureReason = FormatRepackHint($"Flat lobby '{effectiveName}' is missing in VR.");
        return false;
    }

    public static bool TryPrepareRepackedLevel(
        WorkshopItemSource levelType,
        ulong levelNumber,
        out string levelFolder,
        out string sceneName)
    {
        levelFolder = string.Empty;
        sceneName = string.Empty;

        var resolvedName = FlatLevelCatalog.ResolveFlatSceneName(levelType, levelNumber);
        if (string.IsNullOrEmpty(resolvedName))
            return false;

        if (!CanUseRepackedBundle(resolvedName!, out var sceneDir, out var repo))
            return false;

        var meta = new WorkshopLevelMetadata
        {
            folder = sceneDir,
            title = "Flat: " + resolvedName,
            itemType = WorkshopItemType.Level,
            levelType = WorkshopItemSource.LocalWorkshop
        };
        repo!.AddItem(WorkshopItemSource.LocalWorkshop, meta);

        ArmPendingRepackedScenePath(resolvedName!);
        levelFolder = sceneDir;
        sceneName = resolvedName!;
        return true;
    }

    public static bool TryPrepareFlatLobby(
        string lobbySceneName,
        ulong lobbyId,
        out AssetBundle? repackedBundle,
        out string resolvedSceneName,
        out string failureReason)
    {
        repackedBundle = null;
        resolvedSceneName = lobbySceneName;
        failureReason = string.Empty;

        if (lobbyId >= FlatLevelCatalog.BuiltInLobbyMaxId)
        {
            if (!TryResolveWorkshopLobbyDataPath(lobbyId, out var wsDataPath))
            {
                failureReason = $"Steam Workshop lobby #{lobbyId} is not installed locally.\nSubscribe to it in Steam Workshop and reconnect.";
                return false;
            }

            Plugin.Log.LogInfo($"[FlatBridge.Levels] Loading Workshop lobby #{lobbyId} from '{wsDataPath}'.");
            var wsBundle = AssetBundle.LoadFromFile(wsDataPath);
            if (wsBundle == null)
            {
                failureReason = $"Failed to load Steam Workshop lobby bundle #{lobbyId}.";
                return false;
            }

            var scenePaths = wsBundle.GetAllScenePaths();
            if (scenePaths == null || scenePaths.Length == 0)
            {
                wsBundle.Unload(unloadAllLoadedObjects: true);
                failureReason = $"Steam Workshop lobby #{lobbyId} bundle contains no scenes.";
                return false;
            }

            var fullPath = scenePaths[0];
            var shortName = Path.GetFileNameWithoutExtension(fullPath);
            ArmPendingRepackedScenePath(shortName, fullPath);
            resolvedSceneName = shortName;
            repackedBundle = wsBundle;
            return true;
        }

        var effectiveName = FlatLevelCatalog.ResolveAuthoritativeFlatLobbyName(lobbySceneName, lobbyId);
        resolvedSceneName = effectiveName;

        if (string.IsNullOrWhiteSpace(effectiveName))
            return true;

        if (TryResolveRepackedBundleDir(effectiveName, out _, out var dataPath))
        {
            Plugin.LogVerbose($"[FlatBridge.Levels] Loading Flat lobby '{effectiveName}' (id={lobbyId}) from repacked bundle '{dataPath}'.");
            var bundle = AssetBundle.LoadFromFile(dataPath);
            if (bundle == null)
            {
                failureReason = $"Failed to load repacked Flat lobby bundle for '{effectiveName}' from '{dataPath}'.";
                return false;
            }

            ArmPendingRepackedScenePath(effectiveName);
            repackedBundle = bundle;
            return true;
        }

        if (Application.CanStreamedLevelBeLoaded(effectiveName))
            return true;

        failureReason = FormatRepackHint($"Flat lobby '{effectiveName}' is missing in VR.");
        return false;
    }

    private static bool TryResolveWorkshopLobbyDataPath(ulong lobbyId, out string dataPath)
    {
        dataPath = string.Empty;
        if (!SteamWorkshopPatches.TryResolveWorkshopInstallFolder(lobbyId, out var folder))
            return false;

        var candidate = Path.Combine(folder, "data");
        if (!File.Exists(candidate))
            return false;

        dataPath = candidate;
        return true;
    }

    private static bool CanUseRepackedBundle(string sceneName, out string sceneDir, out LevelRepository? repo)
    {
        sceneDir = string.Empty;
        repo = null;

        var workshopRepo = WorkshopRepository.instance;
        if (workshopRepo == null || workshopRepo.levelRepo == null)
            return false;

        if (!TryResolveRepackedBundleDir(sceneName, out sceneDir, out _))
            return false;

        repo = workshopRepo.levelRepo;
        return true;
    }

    private static bool TryResolveRepackedBundleDir(string sceneName, out string sceneDir, out string dataPath)
    {
        sceneDir = string.Empty;
        dataPath = string.Empty;

        if (!IsSafeSceneSegment(sceneName))
            return false;

        var rootDir = ResolveRootDir(forDisplay: false);
        string fullRoot;
        string fullCandidateDir;
        try
        {
            fullRoot = Path.GetFullPath(rootDir);
            if (!Directory.Exists(fullRoot))
                return false;

            fullCandidateDir = Path.GetFullPath(Path.Combine(fullRoot, sceneName));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        var rootPrefix = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullCandidateDir.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            return false;

        var candidateData = Path.Combine(fullCandidateDir, "data");
        if (!File.Exists(candidateData))
            return false;

        sceneDir = fullCandidateDir;
        dataPath = candidateData;
        return true;
    }

    internal static string ResolveRootDir(bool forDisplay)
    {
        var configuredDir = Plugin.Settings.RepackedLevelsDir.Value;
        if (!string.IsNullOrWhiteSpace(configuredDir))
            return configuredDir.Trim();

        return forDisplay
            ? $"BepInEx/plugins/FlatBridge/{DefaultRepackedDirName}"
            : Path.Combine(Plugin.PluginDir, DefaultRepackedDirName);
    }

    internal static string FormatRepackHint(string headline)
    {
        var rootDisplay = ResolveRootDir(forDisplay: true);
        return $"{headline}\n" +
               $"Drop your flat Human Fall Flat folder onto RepackFlatLevels.bat (outputs to {rootDisplay}) and reconnect.";
    }

    private static bool IsSafeSceneSegment(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        var trimmed = name!.Trim();
        if (trimmed != name || trimmed == "." || trimmed == ".." || trimmed.Contains(".."))
            return false;

        if (trimmed.IndexOf('/') >= 0 || trimmed.IndexOf('\\') >= 0 || trimmed.IndexOf(':') >= 0)
            return false;

        return trimmed.IndexOfAny(InvalidFileNameChars) < 0;
    }
}
