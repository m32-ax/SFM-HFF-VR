using HarmonyLib;
using HumanAPI;
using Multiplayer;
using Sfm.FlatBridge.VR.Levels;
using Sfm.FlatBridge.VR.Steam;
using UnityEngine;

namespace Sfm.FlatBridge.VR.Crossplay;

/// <summary>
///     Menu UX patches: unlocks the disabled ONLINE button in <see cref="SelectPlayersMenu" />,
///     populates VR's level &amp; lobby catalogs with Flat maps when repacked Flat bundles exist,
///     serves missing Flat menu thumbnails, and keeps <see cref="MultiplayerLobbyMenu" /> synchronized
///     with the Flat host's selected level.
/// </summary>
internal static class CrossplayMenuPatches
{
    private static WorkshopLevelMetadata? _retainedLobbyThumbItem;

    // --- 1. Unlock ONLINE in SelectPlayersMenu ---

    [HarmonyPatch(typeof(SelectPlayersMenu), "OnEnable")]
    [HarmonyPostfix]
    private static void UnlockOnlineButtonOnEnable(SelectPlayersMenu __instance)
    {
        UnlockOnlineButton(__instance);
    }

    [HarmonyPatch(typeof(MenuTransition), nameof(MenuTransition.OnGotFocus))]
    [HarmonyPostfix]
    private static void UnlockOnlineButtonOnFocus(MenuTransition __instance)
    {
        if (__instance is SelectPlayersMenu selectPlayers)
            UnlockOnlineButton(selectPlayers);
    }

    private static void UnlockOnlineButton(SelectPlayersMenu menu)
    {
        if (!Plugin.Settings.UnlockOnlineMenu.Value || menu == null)
            return;

        var onlineTransform = FindDescendantByName(menu.transform, "OnlineButton");
        if (onlineTransform == null)
            return;

        if (!onlineTransform.gameObject.activeSelf)
        {
            onlineTransform.gameObject.SetActive(true);
            Plugin.LogVerbose("[FlatBridge.Menu] Unlocked OnlineButton in SelectPlayersMenu.");
        }

        var alphaOverlay = onlineTransform.Find("Alpha");
        if (alphaOverlay != null && alphaOverlay.gameObject.activeSelf)
            alphaOverlay.gameObject.SetActive(false);

        foreach (var autoNav in menu.GetComponentsInChildren<AutoNavigation>(true))
            autoNav.Invalidate();

        var buttonGroup = menu.GetComponentInChildren<ButtonGroup>(true);
        if (buttonGroup != null)
            buttonGroup.RebuildLinks(makeExplicit: true);
    }

    private static Transform? FindDescendantByName(Transform root, string targetName)
    {
        for (var i = 0; i < root.childCount; i++)
        {
            var child = root.GetChild(i);
            if (string.Equals(child.name, targetName, StringComparison.Ordinal))
                return child;

            var nested = FindDescendantByName(child, targetName);
            if (nested != null)
                return nested;
        }
        return null;
    }

    // --- 2. Replace VR level & lobby catalog with Flat maps in singleplayer & Flat crossplay ---

    [HarmonyPatch(typeof(WorkshopRepository), nameof(WorkshopRepository.LoadEditorPickLevels))]
    [HarmonyPrefix]
    private static bool PopulateFlatEditorPicks(WorkshopRepository __instance, bool requestLobbies)
    {
        if (!FlatLevelCatalog.ShouldUseFlatMenuCatalog())
        {
            FlatLevelCatalog.ClearStaleFlatCatalogIfNeeded(
                __instance,
                requestLobbies ? WorkshopItemSource.BuiltInLobbies : WorkshopItemSource.EditorPick);
            return true;
        }

        if (requestLobbies)
            FlatLevelCatalog.PopulateFlatBuiltInLobbies(__instance, includeUnavailableForLobbyUi: CrossplaySession.IsFlat);
        else
            FlatLevelCatalog.PopulateFlatEditorPickLevels(__instance, includeUnavailableForLobbyUi: CrossplaySession.IsFlat);

        return false;
    }

    [HarmonyPatch(typeof(WorkshopRepository), nameof(WorkshopRepository.LoadBuiltinLevels))]
    [HarmonyPrefix]
    private static bool PopulateFlatBuiltInLobbies(WorkshopRepository __instance, bool requestLobbies)
    {
        if (!FlatLevelCatalog.ShouldUseFlatMenuCatalog())
        {
            FlatLevelCatalog.ClearStaleFlatCatalogIfNeeded(
                __instance,
                requestLobbies ? WorkshopItemSource.BuiltInLobbies : WorkshopItemSource.BuiltIn);
            return true;
        }

        if (!requestLobbies)
            return true;

        FlatLevelCatalog.PopulateFlatBuiltInLobbies(__instance, includeUnavailableForLobbyUi: CrossplaySession.IsFlat);
        return false;
    }

    [HarmonyPatch(typeof(WorkshopRepository), nameof(WorkshopRepository.LoadBuiltinLevels))]
    [HarmonyPostfix]
    private static void AddFlatBuiltInExtras(WorkshopRepository __instance, bool requestLobbies)
    {
        if (requestLobbies || !CrossplaySession.IsFlat)
            return;

        FlatLevelCatalog.EnsureFlatBuiltInExtras(__instance);
    }

    private static bool ShouldInterceptLobbyLookup(ulong id)
    {
        if (!Plugin.Settings.Enabled.Value)
            return false;

        return id >= FlatLevelCatalog.VrBuiltInLobbyCount ||
               FlatLevelCatalog.ShouldUseFlatMenuCatalog() ||
               (Plugin.Settings.CrossplayEnabled.Value && SteamOnlinePatches.IsUpdatingFlatLobbyEntry);
    }

    [HarmonyPatch(typeof(WorkshopRepository), nameof(WorkshopRepository.GetLobbyFilename))]
    [HarmonyPrefix]
    private static bool ResolveFlatLobbyFilename(ulong id, ref string __result)
    {
        if (!ShouldInterceptLobbyLookup(id))
            return true;

        __result = FlatLevelCatalog.ResolveFlatBuiltInLobbyName(id) ?? "Lobby";
        return false;
    }

    [HarmonyPatch(typeof(WorkshopRepository), nameof(WorkshopRepository.GetLobbyName))]
    [HarmonyPrefix]
    private static bool ResolveFlatLobbyName(ulong id, ref string __result)
    {
        if (!ShouldInterceptLobbyLookup(id))
            return true;

        __result = FlatLevelCatalog.GetFlatLobbyDisplayTitle(id);
        return false;
    }

    [HarmonyPatch(typeof(HFFResources), nameof(HFFResources.FindTextureResource))]
    [HarmonyPostfix]
    private static void FallbackToRepackedFlatThumbnail(string path, ref Texture2D? __result)
    {
        if (__result != null || string.IsNullOrEmpty(path))
            return;

        if (!FlatLevelCatalog.ShouldUseFlatMenuCatalog() && !MultiplayerSelectLobbyMenu.InLobbySelectMenu)
            return;

        if (FlatThumbnailCache.TryGetThumbnail(path, out var repackedTex) && repackedTex != null)
            __result = repackedTex;
    }

    // --- 3. Sync selected level UI on VR client lobby ---

    [HarmonyPatch(typeof(MultiplayerLobbyMenu), nameof(MultiplayerLobbyMenu.OnGotFocus))]
    [HarmonyPostfix]
    private static void RefreshLobbyFocusForCrossplay(MultiplayerLobbyMenu __instance)
    {
        if (FlatLevelCatalog.ShouldUseFlatMenuCatalog())
            FlatLevelPatches.ResetCameraFadeFlags();

        if (CrossplaySession.IsFlat)
            SyncClientLobbyLevelDisplay(__instance);
    }

    [HarmonyPatch(typeof(MultiplayerLobbyMenu), nameof(MultiplayerLobbyMenu.OnLostFocus))]
    [HarmonyPostfix]
    private static void ReleaseLobbyThumbOnLostFocus()
    {
        ReleaseRetainedLobbyThumb();
    }

    [HarmonyPatch(typeof(MultiplayerLobbyMenu), nameof(MultiplayerLobbyMenu.RebindLevel))]
    [HarmonyPrefix]
    private static bool SyncClientLobbyLevelOnRebind(MultiplayerLobbyMenu __instance)
    {
        if (!CrossplaySession.IsFlat || NetGame.isServer || __instance == null)
            return true;

        var netGame = NetGame.instance;
        var workshopRepo = WorkshopRepository.instance;
        if (netGame != null && workshopRepo != null)
        {
            switch (netGame.currentLevelType)
            {
                case WorkshopItemSource.BuiltIn:
                    workshopRepo.LoadBuiltinLevels();
                    break;
                case WorkshopItemSource.BuiltInLobbies:
                    workshopRepo.LoadBuiltinLevels(requestLobbies: true);
                    break;
                case WorkshopItemSource.EditorPick:
                    workshopRepo.LoadEditorPickLevels();
                    break;
            }
        }

        SyncClientLobbyLevelDisplay(__instance);
        return false;
    }

    [HarmonyPatch(typeof(MultiplayerLobbyMenu), "OnLobbyDataUpdate")]
    [HarmonyPostfix]
    private static void PreserveClientLobbyLevelOnTransportRefresh(MultiplayerLobbyMenu __instance)
    {
        if (!CrossplaySession.IsFlat || __instance == null)
            return;

        SyncClientLobbyLevelDisplay(__instance);
    }

    private static void SyncClientLobbyLevelDisplay(MultiplayerLobbyMenu menu)
    {
        var netGame = NetGame.instance;
        if (netGame == null || NetGame.isServer)
            return;

        var levelType = netGame.currentLevelType;
        var levelId = netGame.currentLevel;

        string? title = null;
        Texture2D? thumb = null;
        WorkshopLevelMetadata? resolvedItem = null;

        var repo = WorkshopRepository.instance != null ? WorkshopRepository.instance.levelRepo : null;
        if (repo != null)
        {
            var path = FlatLevelCatalog.GetCatalogFolderPath(levelType, levelId);
            resolvedItem = repo.GetItem(path);
            if (resolvedItem != null)
            {
                title = resolvedItem.title;
                thumb = AcquireLobbyThumbnail(resolvedItem);
            }
        }

        if (resolvedItem == null)
            ReleaseRetainedLobbyThumb();

        if (string.IsNullOrEmpty(title))
        {
            var sceneName = FlatLevelCatalog.ResolveFlatSceneName(levelType, levelId);
            if (!string.IsNullOrEmpty(sceneName))
                title = FlatLevelCatalog.GetFlatLevelDisplayTitle(levelType, sceneName!);
        }

        if (string.IsNullOrEmpty(title))
            return;

        if (menu.levelName != null)
            menu.levelName.text = title;
        if (menu.levelThumbnail != null)
            menu.levelThumbnail.texture = thumb;

        var infoBox = menu.informationBox;
        if (infoBox != null)
        {
            if (!infoBox.gameObject.activeSelf)
                infoBox.gameObject.SetActive(true);
            if (infoBox.LevelText != null)
                infoBox.LevelText.text = title;
            if (infoBox.LevelImage != null)
            {
                infoBox.LevelImage.texture = thumb;
                infoBox.LevelImage.enabled = thumb != null;
            }
        }
    }

    private static Texture2D? AcquireLobbyThumbnail(WorkshopLevelMetadata item)
    {
        if (ReferenceEquals(_retainedLobbyThumbItem, item) && item.cachedThumbnail != null)
            return item.cachedThumbnail;

        ReleaseRetainedLobbyThumb();
        _retainedLobbyThumbItem = item;
        return item.thumbnailTexture;
    }

    internal static void ReleaseRetainedLobbyThumb()
    {
        if (_retainedLobbyThumbItem != null)
        {
            _retainedLobbyThumbItem.ReleaseThumbnailReference();
            _retainedLobbyThumbItem = null;
        }
    }
}
