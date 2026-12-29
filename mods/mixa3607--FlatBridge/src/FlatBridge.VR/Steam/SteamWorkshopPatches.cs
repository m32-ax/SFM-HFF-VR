using System.Collections.Concurrent;
using System.Text;
using HarmonyLib;
using HumanAPI;
using Sfm.FlatBridge.VR.Levels;
using Steamworks;

namespace Sfm.FlatBridge.VR.Steam;

/// <summary>
///     Restores Steam Workshop path resolution, <see cref="LevelSelectMenu2" /> Subscribed tabs/buttons/descriptions,
///     and on-demand Steam UGC downloading when joining multiplayer Steam Workshop levels.
/// </summary>
internal static class SteamWorkshopPatches
{
    private static readonly char[] DirectorySeparators = { '/', '\\', ':' };
    private static readonly ConcurrentDictionary<ulong, string> WorkshopFolderCache = new();

    private static Callback<DownloadItemResult_t>? _downloadCallback;
    private static ulong _activeDownloadId;
    private static Action<WorkshopLevelMetadata?>? _activeDownloadOnRead;

    internal static void CancelActiveDownload(bool invokeNullCallback)
    {
        var cb = _activeDownloadOnRead;
        _activeDownloadId = 0UL;
        _activeDownloadOnRead = null;
        if (invokeNullCallback)
            cb?.Invoke(null);
    }

    internal static void DisposeOnUnload()
    {
        CancelActiveDownload(invokeNullCallback: false);
        WorkshopFolderCache.Clear();
        _downloadCallback?.Dispose();
        _downloadCallback = null;
    }

    // --- 1. FileTools.ToWorkshopPath & WorkshopRepository cache invalidation ---

    [HarmonyPatch(typeof(FileTools), "ToWorkshopPath")]
    [HarmonyPrefix]
    private static bool ResolveWorkshopPathCleanly(string path, ref string __result)
    {
        if (string.IsNullOrEmpty(path))
            return true;

        var sepIdx = path.IndexOfAny(DirectorySeparators);
        var idToken = sepIdx < 0 ? path : path.Substring(0, sepIdx);
        var relPath = sepIdx < 0 ? string.Empty : path.Substring(sepIdx + 1);

        if (!ulong.TryParse(idToken, out var workshopId))
            return true;

        if (!TryResolveWorkshopInstallFolder(workshopId, out var folder))
        {
            __result = string.Empty;
            return false;
        }

        __result = string.IsNullOrEmpty(relPath) ? folder : FileTools.Combine(folder, relPath);
        return false;
    }

    internal static bool TryResolveWorkshopInstallFolder(ulong workshopId, out string folder)
    {
        if (WorkshopFolderCache.TryGetValue(workshopId, out var cached) &&
            !string.IsNullOrEmpty(cached) &&
            Directory.Exists(cached))
        {
            folder = cached;
            return true;
        }

        if (SteamManager.Initialized &&
            SteamUGC.GetItemInstallInfo((PublishedFileId_t)workshopId, out _, out var pchFolder, 1024u, out _) &&
            !string.IsNullOrEmpty(pchFolder) &&
            Directory.Exists(pchFolder))
        {
            WorkshopFolderCache[workshopId] = pchFolder;
            folder = pchFolder;
            return true;
        }

        WorkshopFolderCache.TryRemove(workshopId, out _);
        folder = string.Empty;
        return false;
    }

    [HarmonyPatch(typeof(WorkshopRepository), nameof(WorkshopRepository.ReloadSubscriptions))]
    [HarmonyPrefix]
    private static void InvalidateWorkshopCacheBeforeReload()
    {
        WorkshopFolderCache.Clear();
    }

    [HarmonyPatch(typeof(WorkshopRepository), nameof(WorkshopRepository.ReloadSubscriptions))]
    [HarmonyPostfix]
    private static void LogSubscriptionsReload(WorkshopRepository __instance, bool isLobby, bool __result)
    {
        var subLevels = __instance.levelRepo.BySource(WorkshopItemSource.Subscription).Count;
        var subLobbies = __instance.levelRepo.BySource(WorkshopItemSource.SubscriptionLobbies).Count;
        var subPresets = __instance.presetRepo.BySource(WorkshopItemSource.Subscription).Count;
        Plugin.LogVerbose(
            $"[FlatBridge.Workshop] ReloadSubscriptions(isLobby={isLobby}) -> allInstalled={__result}, " +
            $"levels={subLevels}, lobbies={subLobbies}, presets={subPresets}.");
    }

    // --- 2. Restore LevelSelectMenu2 Subscribed Workshop UI ---

    [HarmonyPatch(typeof(LevelSelectMenu2), nameof(LevelSelectMenu2.Rebind))]
    [HarmonyPostfix]
    private static void RestoreSubscribedListsOnRebind(LevelSelectMenu2 __instance, WorkshopLevelMetadata? ___boundLevel)
    {
        if (!Plugin.Settings.EnableWorkshopUi.Value || WorkshopRepository.instance == null)
            return;

        var mode = LevelSelectMenu2.displayMode;
        if (mode != LevelSelectMenuMode.SubscribedWorkshop && mode != LevelSelectMenuMode.WorkshopLobbies)
            return;

        var isLobbyMode = mode == LevelSelectMenuMode.WorkshopLobbies;
        WorkshopRepository.instance.ReloadSubscriptions(isLobby: isLobbyMode);
        var items = WorkshopRepository.instance.levelRepo.BySource(
            isLobbyMode ? WorkshopItemSource.SubscriptionLobbies : WorkshopItemSource.Subscription);

        if (items.Count == 0)
            return;

        __instance.noSubscribedPrompt.SetActive(false);
        __instance.itemListImage.color = __instance.itemListNormal;
        __instance.levelInfoPanel.SetActive(true);
        __instance.levelImage.SetActive(isLobbyMode);
        __instance.LevelDescriptionPanel.SetActive(!isLobbyMode);
        __instance.list.Bind(items);
        __instance.list.FocusItem(0);
        if (___boundLevel == null)
            __instance.BindLevel(items[0]);
        __instance.topPanel.Invalidate();
    }

    [HarmonyPatch(typeof(LevelSelectMenu2), "EnableShowLevelButtons")]
    [HarmonyPostfix]
    private static void RestoreWorkshopButtons(LevelSelectMenu2 __instance)
    {
        if (!Plugin.Settings.EnableWorkshopUi.Value)
            return;

        var mode = LevelSelectMenu2.displayMode;
        var showSubscribed = mode == LevelSelectMenuMode.Campaign ||
                             mode == LevelSelectMenuMode.EditorPicks;
        var showWorkshopBrowse = mode == LevelSelectMenuMode.Campaign ||
                                 mode == LevelSelectMenuMode.EditorPicks ||
                                 mode == LevelSelectMenuMode.SubscribedWorkshop;
        var showSubscribedLobbies = mode == LevelSelectMenuMode.BuiltInLobbies;

        if (__instance.ShowSubscribedLevelButton != null)
            __instance.ShowSubscribedLevelButton.SetActive(showSubscribed);
        if (__instance.OpenSteamWorkshopButton != null)
            __instance.OpenSteamWorkshopButton.SetActive(showWorkshopBrowse);
        if (__instance.ShowSubscribedLobbiesButton != null)
            __instance.ShowSubscribedLobbiesButton.SetActive(showSubscribedLobbies);
    }

    [HarmonyPatch(typeof(LevelSelectMenu2), "BuildMetaAndDescription")]
    [HarmonyPostfix]
    private static void PopulateWorkshopDescription(StringBuilder ___levelDescriptionBuilder, WorkshopLevelMetadata? ___boundLevel)
    {
        if (!Plugin.Settings.EnableWorkshopUi.Value || ___levelDescriptionBuilder == null)
            return;

        ___levelDescriptionBuilder.Length = 0;
        if (___boundLevel != null && !string.IsNullOrEmpty(___boundLevel.description))
            ___levelDescriptionBuilder.Append(___boundLevel.description);
    }

    // --- 3. Multiplayer Steam Workshop level download (VR stripped LevelRepository.LoadLevel from Game.LoadLevel) ---

    [HarmonyPatch(typeof(LevelRepository), nameof(LevelRepository.GetLevel))]
    [HarmonyPrefix]
    private static bool DownloadWorkshopItemDuringLevelLoad(
        ulong levelId,
        WorkshopItemSource levelType,
        Action<WorkshopLevelMetadata?> onRead)
    {
        if (Game.instance == null ||
            Game.instance.state != GameState.LoadingLevel ||
            levelType != WorkshopItemSource.Subscription ||
            levelId < FlatLevelCatalog.WorkshopMinPublishedId ||
            !SteamManager.Initialized)
        {
            return true;
        }

        DownloadAndLoadWorkshopMetadata(levelId, onRead);
        return false;
    }

    internal static void DownloadAndLoadWorkshopMetadata(ulong workshopId, Action<WorkshopLevelMetadata?> onRead)
    {
        var publishedId = new PublishedFileId_t(workshopId);
        var state = SteamUGC.GetItemState(publishedId);
        var isInstalled = (state & (uint)EItemState.k_EItemStateInstalled) != 0;
        var needsUpdate = (state & (uint)EItemState.k_EItemStateNeedsUpdate) != 0;

        if (isInstalled && !needsUpdate && TryResolveWorkshopInstallFolder(workshopId, out _))
        {
            var meta = WorkshopItemMetadata.Load<WorkshopLevelMetadata>("ws:" + workshopId);
            if (meta != null)
            {
                onRead(meta);
                return;
            }
        }

        // Unblock any superseded coroutine before starting a new download, and keep one persistent Steam callback
        // (never disposing Callback<T> from inside OnWorkshopItemDownloaded while native Steam is on the call stack).
        CancelActiveDownload(invokeNullCallback: true);
        _downloadCallback ??= Callback<DownloadItemResult_t>.Create(OnWorkshopItemDownloaded);
        _activeDownloadId = workshopId;
        _activeDownloadOnRead = onRead;

        Plugin.Log.LogInfo($"[FlatBridge.Workshop] Downloading Steam Workshop item {workshopId} (state=0x{state:X})...");
        if (!SteamUGC.DownloadItem(publishedId, bHighPriority: true))
        {
            Plugin.Log.LogWarning($"[FlatBridge.Workshop] SteamUGC.DownloadItem({workshopId}) returned false.");
            CancelActiveDownload(invokeNullCallback: true);
        }
    }

    private static void OnWorkshopItemDownloaded(DownloadItemResult_t result)
    {
        if (_activeDownloadOnRead == null || result.m_nPublishedFileId.m_PublishedFileId != _activeDownloadId)
            return;

        var workshopId = _activeDownloadId;
        var cb = _activeDownloadOnRead;
        _activeDownloadId = 0UL;
        _activeDownloadOnRead = null;

        if (result.m_eResult != EResult.k_EResultOK)
        {
            Plugin.Log.LogWarning($"[FlatBridge.Workshop] Failed to download Workshop item {workshopId}: {result.m_eResult}.");
            cb(null);
            return;
        }

        WorkshopFolderCache.TryRemove(workshopId, out _);
        var meta = WorkshopItemMetadata.Load<WorkshopLevelMetadata>("ws:" + workshopId);
        Plugin.Log.LogInfo($"[FlatBridge.Workshop] Downloaded Workshop item {workshopId} -> '{meta?.title ?? "<null>"}'.");
        cb(meta);
    }
}
