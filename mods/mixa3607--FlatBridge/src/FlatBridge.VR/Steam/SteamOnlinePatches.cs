using System.Collections;
using System.Reflection;
using HarmonyLib;
using HumanAPI;
using Multiplayer;
using Sfm.FlatBridge.VR.Crossplay;
using Sfm.FlatBridge.VR.Levels;
using Steamworks;
using UnityEngine;

namespace Sfm.FlatBridge.VR.Steam;

/// <summary>
///     Steam Online matchmaking &amp; invite parity for VR-to-Flat crossplay:
///     accepts both VR (<c>netCode=18</c>) and Flat (<c>netCode=33</c>) Steam lobbies in the browser,
///     filters Flat invite-only (<c>io=1</c>) lobbies, restores gutted Steam friend invites, and renders
///     accurate Flat/VR level titles and thumbnails in <see cref="LevelInformationBox" /> without leaking textures.
/// </summary>
internal static class SteamOnlinePatches
{
    private const string LobbyDataInviteOnlyKey = "io";

    private static readonly AccessTools.FieldRef<NetTransportSteam, Action<List<NetTransport.ILobbyEntry>>?> OnListLobbiesRef =
        AccessTools.FieldRefAccess<NetTransportSteam, Action<List<NetTransport.ILobbyEntry>>?>("onListLobbies");
    private static readonly AccessTools.FieldRef<bool> NetGameFriendlyRef =
        AccessTools.StaticFieldRefAccess<bool>(AccessTools.Field(typeof(NetGame), "friendly"));
    private static readonly AccessTools.FieldRef<NetTransportSteam.FriendInfo, CSteamID> FriendLobbyIdRef =
        AccessTools.FieldRefAccess<NetTransportSteam.FriendInfo, CSteamID>("_lobbyId");
    private static readonly AccessTools.FieldRef<NetTransportSteam.FriendInfo, string> FriendNameRef =
        AccessTools.FieldRefAccess<NetTransportSteam.FriendInfo, string>("_name");
    private static readonly MethodInfo GetNewLobbyDataMethod =
        AccessTools.Method(typeof(NetTransportSteam), "GetNewLobbyData");

    private static readonly Dictionary<int, uint> LastEntryNetCodeByBox = new();
    private static readonly Dictionary<int, WorkshopLevelMetadata> RetainedThumbByBox = new();
    private static bool _subscriptionsPreloadedForBrowser;

    internal static void ResetBrowserState()
    {
        _subscriptionsPreloadedForBrowser = false;
        LastEntryNetCodeByBox.Clear();
        foreach (var item in RetainedThumbByBox.Values)
            item?.ReleaseThumbnailReference();
        RetainedThumbByBox.Clear();
    }

    // --- 1. Public lobby browser: accept VR (18) + Flat (33) and filter Flat invite-only (io=1) ---

    [HarmonyPatch(typeof(NetTransportSteam), nameof(NetTransportSteam.OnLobbyList))]
    [HarmonyPrefix]
    private static bool IncludeFlatLobbiesInPublicList(NetTransportSteam __instance, LobbyMatchList_t param, bool bIOFailure)
    {
        if (!Plugin.Settings.CrossplayEnabled.Value)
            return true;

        var callback = OnListLobbiesRef(__instance);
        if (callback == null)
            return false;

        var matchingLobbies = new List<NetTransport.ILobbyEntry>();
        var vrCount = 0;
        var flatCount = 0;

        if (!bIOFailure)
        {
            for (var i = 0; i < param.m_nLobbiesMatching; i++)
            {
                var lobbyId = SteamMatchmaking.GetLobbyByIndex(i);
                uint.TryParse(SteamMatchmaking.GetLobbyData(lobbyId, NetTransportSteam.FriendInfo.kLobbyDataNet), out var netCode);
                if (netCode != VersionDisplay.netCode && netCode != CrossplaySession.FlatNetCode)
                    continue;

                uint.TryParse(SteamMatchmaking.GetLobbyData(lobbyId, LobbyDataInviteOnlyKey), out var inviteOnly);
                if (inviteOnly == 1u)
                    continue;

                var friend = new NetTransportSteam.FriendInfo
                {
                    steamId = SteamMatchmaking.GetLobbyOwner(lobbyId),
                    version = SteamMatchmaking.GetLobbyData(lobbyId, NetTransportSteam.FriendInfo.kLobbyDataVersion),
                    netcode = netCode
                };
                FriendLobbyIdRef(friend) = lobbyId;
                FriendNameRef(friend) = SteamMatchmaking.GetLobbyData(lobbyId, NetTransportSteam.FriendInfo.kLobbyDataName);
                PopulateLobbyData(__instance, lobbyId, ref friend);
                matchingLobbies.Add(friend);

                if (netCode == CrossplaySession.FlatNetCode)
                    flatCount++;
                else
                    vrCount++;
            }
        }

        Plugin.Log.LogInfo(
            $"[FlatBridge.Online] Steam public lobbies: {matchingLobbies.Count} matched (flat={flatCount}, vr={vrCount}, raw={param.m_nLobbiesMatching}, ioFail={bIOFailure}).");

        OnListLobbiesRef(__instance) = null;
        callback(matchingLobbies);
        return false;
    }

    // --- 2. Friends lobby browser: request/populate lobby data and filter invite-only (matching Flat) ---

    [HarmonyPatch(typeof(NetTransportSteam), nameof(NetTransportSteam.ListLobbies))]
    [HarmonyPrefix]
    private static bool EnrichFriendLobbies(NetTransportSteam __instance, Action<List<NetTransport.ILobbyEntry>> onListLobbies)
    {
        if (!Plugin.Settings.CrossplayEnabled.Value || !NetGameFriendlyRef())
            return true;

        OnListLobbiesRef(__instance) = null;
        var gameId = new CGameID(SteamUtils.GetAppID());
        var friendLobbies = new List<NetTransport.ILobbyEntry>();
        var friendCount = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagAll);

        for (var i = 0; i < friendCount; i++)
        {
            var friendId = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagAll);
            if (!SteamFriends.GetFriendGamePlayed(friendId, out var gameInfo) ||
                gameInfo.m_gameID != gameId ||
                !gameInfo.m_steamIDLobby.IsValid())
            {
                continue;
            }

            SteamMatchmaking.RequestLobbyData(gameInfo.m_steamIDLobby);
            uint.TryParse(SteamMatchmaking.GetLobbyData(gameInfo.m_steamIDLobby, LobbyDataInviteOnlyKey), out var inviteOnly);
            if (inviteOnly == 1u)
                continue;

            uint.TryParse(SteamMatchmaking.GetLobbyData(gameInfo.m_steamIDLobby, NetTransportSteam.FriendInfo.kLobbyDataNet), out var netCode);
            if (netCode != 0u && netCode != VersionDisplay.netCode && netCode != CrossplaySession.FlatNetCode)
                continue;

            var entry = new NetTransportSteam.FriendInfo
            {
                steamId = friendId,
                netcode = netCode
            };
            FriendLobbyIdRef(entry) = gameInfo.m_steamIDLobby;
            FriendNameRef(entry) = SteamFriends.GetFriendPersonaName(friendId);
            PopulateLobbyData(__instance, gameInfo.m_steamIDLobby, ref entry);
            friendLobbies.Add(entry);
        }

        Plugin.LogVerbose($"[FlatBridge.Online] Steam friend lobbies: {friendLobbies.Count}.");
        onListLobbies(friendLobbies);
        return false;
    }

    // --- 3. Restore Steam GameLobbyJoinRequested invite handling (gutted in VR) ---

    [HarmonyPatch(typeof(NetTransportSteam), nameof(NetTransportSteam.OnGameLobbyJoinRequested))]
    [HarmonyPrefix]
    private static bool RestoreSteamLobbyInviteHandling(NetTransportSteam __instance, GameLobbyJoinRequested_t param)
    {
        if (!Plugin.Settings.CrossplayEnabled.Value)
            return true;

        __instance.StartCoroutine(AcceptSteamInviteWhenReady(__instance, param.m_steamIDLobby));
        return false;
    }

    private static IEnumerator AcceptSteamInviteWhenReady(NetTransportSteam transport, CSteamID targetLobbyId)
    {
        while (MenuSystem.instance == null ||
               MenuSystem.instance.state == MenuSystemState.Splash ||
               MenuSystem.instance.state == MenuSystemState.FallingToMenu)
        {
            yield return null;
        }

        if (transport == null || App.instance == null || !targetLobbyId.IsValid())
            yield break;

        if (transport.lobbyID.Equals(targetLobbyId))
            yield break;

        Plugin.Log.LogInfo($"[FlatBridge.Online] Accepting Steam lobby invite {targetLobbyId.m_SteamID}.");
        App.instance.AcceptInvite(targetLobbyId);
    }

    // --- 4. Render accurate Flat/VR/Workshop level previews in LevelInformationBox without leaking textures ---

    [HarmonyReversePatch]
    [HarmonyPatch(typeof(MenuTransition), "Update")]
    private static void CallBaseMenuTransitionUpdate(MenuTransition instance)
    {
        throw new NotImplementedException("Harmony reverse patch stub.");
    }

    [HarmonyPatch(typeof(MultiplayerSelectLobbyMenu), nameof(MultiplayerSelectLobbyMenu.OnGotFocus))]
    [HarmonyPrefix]
    private static void ResetBrowserSubscriptionsOnMenuFocus()
    {
        _subscriptionsPreloadedForBrowser = false;
    }

    [HarmonyPatch(typeof(MultiplayerSelectLobbyMenu), "Update")]
    [HarmonyPrefix]
    private static bool GuardLobbySelectUpdateDuringTransition(MultiplayerSelectLobbyMenu __instance)
    {
        if (App.state == AppSate.Menu &&
            HumanVRController.instance != null &&
            NetGame.instance != null &&
            NetGame.instance.transport != null)
        {
            return true;
        }

        // Preserve MenuTransition fade-out and deactivation while skipping subclass input/refresh NREs.
        if (__instance != null && MenuSystem.instance != null)
            CallBaseMenuTransitionUpdate(__instance);
        return false;
    }

    [HarmonyPatch(typeof(LevelInformationBox), nameof(LevelInformationBox.ClearDisplay))]
    [HarmonyPostfix]
    private static void ReleaseBoxThumbOnClear(LevelInformationBox __instance)
    {
        if (__instance != null)
            ReleaseBoxThumb(__instance.GetInstanceID());
    }

    [HarmonyPatch(typeof(LevelInformationBox), "OnDisable")]
    [HarmonyPostfix]
    private static void ReleaseBoxThumbOnDisable(LevelInformationBox __instance)
    {
        if (__instance == null)
            return;

        var id = __instance.GetInstanceID();
        LastEntryNetCodeByBox.Remove(id);
        ReleaseBoxThumb(id);
    }

    internal static bool IsUpdatingFlatLobbyEntry { get; private set; }

    [HarmonyPatch(typeof(LevelInformationBox), nameof(LevelInformationBox.UpdateDisplay), new[] { typeof(NetTransport.ILobbyEntry) })]
    [HarmonyPrefix]
    private static void RecordLobbyEntryNetCode(LevelInformationBox __instance, NetTransport.ILobbyEntry? data)
    {
        var isFlat = data is NetTransportSteam.FriendInfo flatFriend && flatFriend.netcode == CrossplaySession.FlatNetCode;
        IsUpdatingFlatLobbyEntry = isFlat;

        if (__instance == null)
            return;

        var id = __instance.GetInstanceID();
        if (data is NetTransportSteam.FriendInfo friend && friend.netcode != 0u)
            LastEntryNetCodeByBox[id] = friend.netcode;
        else
            LastEntryNetCodeByBox.Remove(id);
    }

    [HarmonyPatch(typeof(LevelInformationBox), nameof(LevelInformationBox.UpdateDisplay), new[] { typeof(NetTransport.ILobbyEntry) })]
    [HarmonyFinalizer]
    private static void ClearUpdatingFlatLobbyEntry()
    {
        IsUpdatingFlatLobbyEntry = false;
    }

    [HarmonyPatch(typeof(LevelInformationBox), nameof(LevelInformationBox.UpdateDisplay), new[] { typeof(NetTransport.LobbyDisplayInfo) })]
    [HarmonyPostfix]
    private static void ResolveFlatLevelPreviewInLobbyBrowser(LevelInformationBox __instance, NetTransport.LobbyDisplayInfo dispInfo)
    {
        if (!Plugin.Settings.CrossplayEnabled.Value ||
            __instance == null ||
            !__instance.gameObject.activeSelf ||
            __instance.LevelText == null ||
            __instance.LevelImage == null)
        {
            return;
        }

        if ((dispInfo.FeaturesMask & 0x20000000u) == 0u)
            return;

        var boxId = __instance.GetInstanceID();
        var hasKnownNetCode = LastEntryNetCodeByBox.TryGetValue(boxId, out var entryNetCode);
        var isFlatLobby = (hasKnownNetCode && entryNetCode == CrossplaySession.FlatNetCode) ||
                          (!hasKnownNetCode && CrossplaySession.IsFlat);

        // Leave known VR-native (netCode=18) BuiltIn/EditorPick lobbies completely untouched.
        if (hasKnownNetCode && entryNetCode == VersionDisplay.netCode && dispInfo.LevelType != WorkshopItemSource.Subscription)
            return;

        if (dispInfo.LevelType == WorkshopItemSource.Subscription)
        {
            if (string.IsNullOrEmpty(__instance.LevelText.text) || __instance.LevelImage.texture == null)
                TryPopulateSubscribedPreview(__instance, boxId, dispInfo.LevelID);
            return;
        }

        var hasTitle = !string.IsNullOrEmpty(__instance.LevelText.text);
        var hasImage = __instance.LevelImage.texture != null;
        if (!isFlatLobby && hasTitle && hasImage)
            return;

        var sceneName = FlatLevelCatalog.ResolveFlatSceneName(dispInfo.LevelType, dispInfo.LevelID);
        if (string.IsNullOrEmpty(sceneName))
            return;

        ReleaseBoxThumb(boxId);
        __instance.LevelText.text = FlatLevelCatalog.GetFlatLevelDisplayTitle(dispInfo.LevelType, sceneName!);

        var tex = HFFResources.instance != null
            ? HFFResources.instance.FindTextureResource("LevelImages/" + sceneName)
            : null;
        if (tex == null)
            FlatThumbnailCache.TryGetThumbnail("LevelImages/" + sceneName, out tex);

        __instance.LevelImage.texture = tex;
        __instance.LevelImage.enabled = tex != null;
    }

    private static void TryPopulateSubscribedPreview(LevelInformationBox box, int boxId, ulong workshopId)
    {
        var repo = WorkshopRepository.instance;
        if (repo == null || repo.levelRepo == null || workshopId < FlatLevelCatalog.WorkshopMinPublishedId)
            return;

        var path = FlatLevelCatalog.GetCatalogFolderPath(WorkshopItemSource.Subscription, workshopId);
        var item = repo.levelRepo.GetItem(path);
        if (item == null && !_subscriptionsPreloadedForBrowser && SteamManager.Initialized)
        {
            _subscriptionsPreloadedForBrowser = true;
            repo.ReloadSubscriptions(isLobby: false);
            item = repo.levelRepo.GetItem(path);
        }

        if (item != null)
        {
            if (string.IsNullOrEmpty(box.LevelText.text))
                box.LevelText.text = item.title;

            if (box.LevelImage.texture == null)
            {
                var tex = AcquireBoxThumb(boxId, item);
                box.LevelImage.texture = tex;
                box.LevelImage.enabled = tex != null;
            }
        }
        else if (string.IsNullOrEmpty(box.LevelText.text))
        {
            ReleaseBoxThumb(boxId);
            box.LevelText.text = $"Workshop #{workshopId}";
        }
    }

    private static Texture2D? AcquireBoxThumb(int boxId, WorkshopLevelMetadata item)
    {
        if (RetainedThumbByBox.TryGetValue(boxId, out var existing))
        {
            if (ReferenceEquals(existing, item) && item.cachedThumbnail != null)
                return item.cachedThumbnail;
            existing?.ReleaseThumbnailReference();
        }

        RetainedThumbByBox[boxId] = item;
        return item.thumbnailTexture;
    }

    private static void ReleaseBoxThumb(int boxId)
    {
        if (RetainedThumbByBox.TryGetValue(boxId, out var existing))
        {
            existing?.ReleaseThumbnailReference();
            RetainedThumbByBox.Remove(boxId);
        }
    }

    private static void PopulateLobbyData(NetTransportSteam instance, CSteamID lobbyId, ref NetTransportSteam.FriendInfo friend)
    {
        if (GetNewLobbyDataMethod == null)
            return;

        var args = new object[] { lobbyId, friend };
        GetNewLobbyDataMethod.Invoke(instance, args);
        if (args[1] is NetTransportSteam.FriendInfo updated)
            friend = updated;
    }
}
