using HarmonyLib;
using Steamworks;

namespace Sfm.FlatBridge.VR.Steam;

/// <summary>
///     Spoofs <see cref="SteamAPI.RestartAppIfNecessary" /> to flat Human Fall Flat AppID (<c>477160</c>)
///     and protects the user's flat Steam Cloud saves, stats, and achievements from VR writes.
/// </summary>
internal static class SteamProfileGuard
{
    public const uint VrSteamAppId = 2777220u;
    public const uint FlatSteamAppId = 477160u;

    private static bool IsRunningUnderSpoofedAppId()
    {
        return SteamManager.Initialized && SteamUtils.GetAppID().m_AppId != VrSteamAppId;
    }

    private static bool ShouldGuardFlatProfile()
    {
        return Plugin.Settings.ProtectFlatSteamProfile.Value && IsRunningUnderSpoofedAppId();
    }

    [HarmonyPatch(typeof(SteamAPI), nameof(SteamAPI.RestartAppIfNecessary))]
    [HarmonyPrefix]
    private static bool SpoofRestartAppIfNecessary(ref AppId_t unOwnAppID, ref bool __result)
    {
        if (!Plugin.Settings.UseFlatAppId.Value)
            return true;

        var original = unOwnAppID.m_AppId;
        unOwnAppID = new AppId_t(FlatSteamAppId);
        Plugin.LogVerbose($"[FlatBridge.Steam] SteamAPI.RestartAppIfNecessary({original}) -> {FlatSteamAppId} (skip restart).");
        __result = false;
        return false;
    }

    [HarmonyPatch(typeof(SteamManager), "Awake")]
    [HarmonyPostfix]
    private static void LogSteamInitialization()
    {
        if (!SteamManager.Initialized)
        {
            if (Plugin.Settings.UseFlatAppId.Value)
                Plugin.Log.LogWarning($"[FlatBridge.Steam] SteamManager.Initialized == false (ensure Steam is running and account owns AppID {FlatSteamAppId}).");
            return;
        }

        var appId = SteamUtils.GetAppID().m_AppId;
        var numSub = SteamUGC.GetNumSubscribedItems();
        Plugin.Log.LogInfo($"[FlatBridge.Steam] Steam initialized: AppID={appId}, subscribedWorkshopItems={numSub}.");

        if (Plugin.Settings.UseFlatAppId.Value && appId != FlatSteamAppId)
        {
            Plugin.Log.LogWarning(
                $"[FlatBridge.Steam] Active Steam AppID is {appId} instead of {FlatSteamAppId}; check steam_appid.txt or FlatBridge.Preloader.");
        }
    }

    [HarmonyPatch(typeof(SteamRemoteStorage), nameof(SteamRemoteStorage.FileWrite))]
    [HarmonyPrefix]
    private static bool GuardSteamCloudWrite(string pchFile, ref bool __result)
    {
        if (!ShouldGuardFlatProfile())
            return true;

        Plugin.LogVerbose($"[FlatBridge.Steam] Blocked SteamRemoteStorage.FileWrite('{pchFile}') under spoofed AppID.");
        __result = true;
        return false;
    }

    [HarmonyPatch(typeof(SteamRemoteStorage), nameof(SteamRemoteStorage.FileDelete))]
    [HarmonyPrefix]
    private static bool GuardSteamCloudDelete(string pchFile, ref bool __result)
    {
        if (!ShouldGuardFlatProfile())
            return true;

        Plugin.LogVerbose($"[FlatBridge.Steam] Blocked SteamRemoteStorage.FileDelete('{pchFile}') under spoofed AppID.");
        __result = true;
        return false;
    }

    [HarmonyPatch(typeof(SteamUserStats), nameof(SteamUserStats.SetAchievement))]
    [HarmonyPrefix]
    private static bool GuardSteamSetAchievement(string pchName, ref bool __result)
    {
        if (!ShouldGuardFlatProfile())
            return true;

        Plugin.LogVerbose($"[FlatBridge.Steam] Blocked SteamUserStats.SetAchievement('{pchName}') under spoofed AppID.");
        __result = true;
        return false;
    }

    [HarmonyPatch(typeof(SteamUserStats), nameof(SteamUserStats.ClearAchievement))]
    [HarmonyPrefix]
    private static bool GuardSteamClearAchievement(string pchName, ref bool __result)
    {
        if (!ShouldGuardFlatProfile())
            return true;

        Plugin.LogVerbose($"[FlatBridge.Steam] Blocked SteamUserStats.ClearAchievement('{pchName}') under spoofed AppID.");
        __result = true;
        return false;
    }

    [HarmonyPatch(typeof(SteamUserStats), nameof(SteamUserStats.SetStat), new[] { typeof(string), typeof(int) })]
    [HarmonyPrefix]
    private static bool GuardSteamSetStatInt(ref bool __result)
    {
        if (!ShouldGuardFlatProfile())
            return true;

        __result = true;
        return false;
    }

    [HarmonyPatch(typeof(SteamUserStats), nameof(SteamUserStats.SetStat), new[] { typeof(string), typeof(float) })]
    [HarmonyPrefix]
    private static bool GuardSteamSetStatFloat(ref bool __result)
    {
        if (!ShouldGuardFlatProfile())
            return true;

        __result = true;
        return false;
    }

    [HarmonyPatch(typeof(SteamUserStats), nameof(SteamUserStats.StoreStats))]
    [HarmonyPrefix]
    private static bool GuardSteamStoreStats(ref bool __result)
    {
        if (!ShouldGuardFlatProfile())
            return true;

        __result = true;
        return false;
    }

    [HarmonyPatch(typeof(SteamUserStats), nameof(SteamUserStats.ResetAllStats))]
    [HarmonyPrefix]
    private static bool GuardSteamResetAllStats(ref bool __result)
    {
        if (!ShouldGuardFlatProfile())
            return true;

        Plugin.Log.LogWarning("[FlatBridge.Steam] Blocked SteamUserStats.ResetAllStats() under spoofed AppID.");
        __result = true;
        return false;
    }
}
