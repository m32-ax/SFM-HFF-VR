using System.Reflection;
using HarmonyLib;
using Lab42;
using Multiplayer;
using Sfm.FlatBridge.VR.Crossplay;
using UnityEngine;
using UnityEngine.UI;

namespace Sfm.FlatBridge.VR.Levels;

/// <summary>
///     Single owner for level &amp; lobby bundle lifecycle:
///     redirects official Flat levels/lobbies to locally repacked UnityFS bundles,
///     fixes VR's <see cref="App.LaunchCustomLevel" /> fadeout black screen, keeps <see cref="App.PauseLeave" />
///     returning to <see cref="MainMenu" /> for repacked official levels, and disconnects cleanly with actionable errors.
/// </summary>
internal static class FlatLevelPatches
{
    private static readonly MethodInfo AppExitGameMethod =
        AccessTools.Method(typeof(App), "ExitGame", Type.EmptyTypes);
    private static readonly MethodInfo AppEnterMenuMethod =
        AccessTools.Method(typeof(App), "EnterMenu", Type.EmptyTypes);
    private static readonly FieldInfo AppLobbyAssetBundleField =
        AccessTools.Field(typeof(App), "lobbyAssetbundle");
    private static readonly FieldInfo AppQueueAfterLevelLoadField =
        AccessTools.Field(typeof(App), "queueAfterLevelLoad");
    private static readonly FieldInfo? GameCameraWarningBgField =
        AccessTools.Field(typeof(GameCamera), "warningBG");

    private static bool _isDisconnecting;
    private static bool _isCurrentLevelRepackedOfficial;

    internal static void ClearRepackedOfficialFlag()
    {
        _isCurrentLevelRepackedOfficial = false;
    }

    // --- 1. Official Flat level redirection & PauseLeave handling ---

    [HarmonyPatch(typeof(Game), "LoadLevel")]
    [HarmonyPrefix]
    private static void RedirectFlatLevelToRepackedBundle(
        Game __instance,
        ref string levelId,
        ulong levelNumber,
        ref WorkshopItemSource levelType)
    {
        _isCurrentLevelRepackedOfficial = false;
        FlatLevelLoader.ClearPendingScenePath();

        if (!string.IsNullOrEmpty(levelId))
            return;

        var shouldRedirect = CrossplaySession.IsFlat || FlatLevelCatalog.ShouldUseLocalFlatContent(requireRepackedPresent: false);
        if (!shouldRedirect)
            return;

        if (!FlatLevelLoader.TryPrepareRepackedLevel(levelType, levelNumber, out var repackedFolder, out var sceneName))
            return;

        _isCurrentLevelRepackedOfficial = true;

        Plugin.LogVerbose(
            $"[FlatBridge.Levels] Redirecting Flat level ({levelType}, #{levelNumber} '{sceneName}') -> repacked bundle '{repackedFolder}'.");
        levelId = repackedFolder;
        levelType = WorkshopItemSource.LocalWorkshop;
        __instance.currentLevelNumber = -1;
    }

    [HarmonyPatch(typeof(Game), nameof(Game.AfterUnload))]
    [HarmonyPostfix]
    private static void ResetRepackedOfficialFlagOnUnload()
    {
        _isCurrentLevelRepackedOfficial = false;
        FlatLevelLoader.ClearPendingScenePath();
    }

    [HarmonyPatch(typeof(App), nameof(App.PauseLeave))]
    [HarmonyPrefix]
    private static void TreatRepackedOfficialLevelAsNonWorkshopOnPauseLeave()
    {
        if (!_isCurrentLevelRepackedOfficial)
            return;

        if (Game.instance != null && Game.instance.workshopLevel != null)
            Game.instance.workshopLevel = null;
    }

    // --- 2. Unified Workshop / custom bundle launch & fadeout fix ---

    [HarmonyPatch(typeof(App), nameof(App.LaunchCustomLevel))]
    [HarmonyPrefix]
    private static void PrepareWorkshopLevelLaunch()
    {
        if (Game.instance != null)
        {
            Game.instance.Resume();
            Game.instance.currentLevelNumber = -1;
        }

        if (MenuSystem.instance != null)
            MenuSystem.instance.HideMenus();
    }

    [HarmonyPatch(typeof(Game), nameof(Game.AfterLoad))]
    [HarmonyPostfix]
    private static void ClearFadeoutAfterBundleLoad()
    {
        if (Game.instance != null && Game.instance.workshopLevel != null && Plugin.Instance != null)
            Plugin.Instance.ScheduleClearFadeout();
    }

    [HarmonyPatch(typeof(App), nameof(App.ServerFailedToLoad))]
    [HarmonyPostfix]
    private static void ClearFadeoutOnLoadFailure()
    {
        FlatLevelLoader.ClearPendingScenePath();
        ClearFadeoutAndWarningOverlay();
    }

    [HarmonyPatch(typeof(SceneLoadHelper), nameof(SceneLoadHelper.LoadSceneAsync))]
    [HarmonyPrefix]
    private static void ForceRepackedBundleScenePath(ref string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName))
            return;

        if (FlatLevelLoader.TryConsumePendingRepackedScenePath(sceneName, out var fullScenePath))
        {
            Plugin.LogVerbose($"[FlatBridge.Levels] Loading bundle scene path '{fullScenePath}' instead of '{sceneName}'.");
            sceneName = fullScenePath;
        }
    }

    // --- 3. Lobby loading & null-camera guards ---

    [HarmonyPatch(typeof(HumanVRController), nameof(HumanVRController.GameCamera), MethodType.Getter)]
    [HarmonyPrefix]
    private static bool GuardVrGameCameraGetter(HumanVRController __instance, GameCamera? ___gameCamera, ref GameCamera? __result)
    {
        if (__instance == null)
        {
            __result = null;
            return false;
        }

        if (___gameCamera != null)
            return true;

        if (__instance.XROrigin == null || __instance.XROrigin.Camera == null)
        {
            __result = null;
            return false;
        }

        return true;
    }

    [HarmonyPatch(typeof(CameraFadeoutController), "Update")]
    [HarmonyPrefix]
    private static bool GuardCameraFadeoutUpdateWithoutCamera()
    {
        var vr = HumanVRController.instance;
        return vr != null && vr.GameCamera != null;
    }

    [HarmonyPatch(typeof(MultiplayerLobbyController), "Awake")]
    [HarmonyPrefix]
    private static bool GuardLobbyControllerNullCamera(MultiplayerLobbyController __instance)
    {
        if (__instance == null || __instance.gameCamera != null)
            return true;

        Plugin.Log.LogWarning("[FlatBridge.Levels] MultiplayerLobbyController.gameCamera is null; skipping SetActive(false).");
        if (Game.instance != null)
            Game.instance.BeforeLoad();
        return false;
    }

    [HarmonyPatch(typeof(App), "EnterLobby", new[] { typeof(bool), typeof(Action) })]
    [HarmonyPrefix]
    private static bool PreloadFlatLobbyBundleIfMissing(App __instance)
    {
        if (!CrossplaySession.IsFlat)
            return true;

        if (AppLobbyAssetBundleField != null &&
            AppLobbyAssetBundleField.GetValue(__instance) is AssetBundle existing &&
            existing != null)
        {
            existing.Unload(unloadAllLoadedObjects: false);
            AppLobbyAssetBundleField.SetValue(__instance, null);
        }

        if (!FlatLevelLoader.TryPrepareFlatLobby(
                NetGame.lobbyLevel,
                Game.multiplayerLobbyLevel,
                out var bundle,
                out var resolvedSceneName,
                out var missingLobbyReason))
        {
            DisconnectWithError("Crossplay Lobby Missing", missingLobbyReason);
            return false;
        }

        if (!string.IsNullOrEmpty(resolvedSceneName))
            NetGame.lobbyLevel = resolvedSceneName;

        if (bundle != null)
        {
            if (AppLobbyAssetBundleField == null)
            {
                bundle.Unload(unloadAllLoadedObjects: false);
                FlatLevelLoader.ClearPendingScenePath();
                DisconnectWithError(
                    "Crossplay Lobby Error",
                    $"Internal error: App.lobbyAssetbundle field not found while loading lobby '{NetGame.lobbyLevel}'.");
                return false;
            }

            AppLobbyAssetBundleField.SetValue(__instance, bundle);
        }

        return true;
    }

    // --- 4. Actionable disconnect & error dialog handling ---

    [HarmonyPatch(typeof(Dialogs), nameof(Dialogs.ConnectionFailed))]
    [HarmonyPrefix]
    private static void EnrichFlatIncompatibleLevelError(ref string error)
    {
        if (!CrossplaySession.ConsumeLastDisconnectWasFlat())
            return;

        if (string.Equals(error, "IncompatibleLevel", StringComparison.OrdinalIgnoreCase))
            error = FlatLevelLoader.FormatIncompatibleLevelError();
    }

    [HarmonyPatch(typeof(MultiplayerErrorMenu), nameof(MultiplayerErrorMenu.Show))]
    [HarmonyPostfix]
    private static void ClearLoadingCurtainOnErrorMenu()
    {
        if (!CrossplaySession.IsOrWasFlat)
            return;

        ClearLoadingCurtain(hideDialogOverlay: false);
    }

    internal static void InvokeAppExitGame(App app)
    {
        AppExitGameMethod?.Invoke(app, null);
    }

    internal static bool HasAppQueueAfterLevelLoad(App app)
    {
        return AppQueueAfterLevelLoadField != null && AppQueueAfterLevelLoadField.GetValue(app) != null;
    }

    internal static bool TrySetAppQueueAfterLevelLoad(App app, Action? callback)
    {
        if (AppQueueAfterLevelLoadField == null)
            return false;

        AppQueueAfterLevelLoadField.SetValue(app, callback);
        return true;
    }

    internal static void DisconnectWithError(string title, string reason)
    {
        if (_isDisconnecting)
            return;

        var app = App.instance;
        if (app != null &&
            (App.state == AppSate.ClientLoadLobby || App.state == AppSate.ClientLoadLevel) &&
            TrySetAppQueueAfterLevelLoad(app, () => DisconnectWithError(title, reason)))
        {
            Plugin.Log.LogWarning($"[FlatBridge] Deferring disconnect until in-flight {App.state} finishes: {reason.Replace('\n', ' ')}");
            CrossplaySession.DisconnectPending = true;
            return;
        }

        _isDisconnecting = true;
        try
        {
            Plugin.Log.LogError($"[FlatBridge] Disconnecting from Flat host: {reason.Replace('\n', ' ')}");
            FlatLevelLoader.ClearPendingScenePath();

            try
            {
                if (app != null)
                    TrySetAppQueueAfterLevelLoad(app, null);
                if (NetGame.instance != null)
                    NetGame.instance.LeaveGame();
                if (app != null)
                {
                    InvokeAppExitGame(app);
                    AppEnterMenuMethod?.Invoke(app, null);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[FlatBridge] Error during disconnect cleanup: {ex}");
            }

            CrossplaySession.ClearDisconnectContext();
            ClearLoadingCurtain(hideDialogOverlay: true);

            if (MenuSystem.instance != null)
            {
                MultiplayerErrorMenu.Show(
                    title,
                    reason,
                    Dialogs.T("MULTIPLAYER/CONNECTIONFAILED.CONTINUE"),
                    () =>
                    {
                        if (MenuSystem.instance != null)
                            MenuSystem.instance.ShowMainMenu<MainMenu>();
                    },
                    hideOldMenu: true);
            }
            else if (MenuCameraEffects.instance != null)
            {
                MenuCameraEffects.FadeOut(0.5f);
            }
        }
        finally
        {
            _isDisconnecting = false;
        }
    }

    internal static void ClearFadeoutAndWarningOverlay()
    {
        var vr = HumanVRController.instance;
        if (vr != null && vr.GameCamera != null && GameCameraWarningBgField != null)
        {
            if (GameCameraWarningBgField.GetValue(vr.GameCamera) is Image warningBg && warningBg != null)
                warningBg.gameObject.SetActive(false);
        }

        ResetCameraFadeFlags();
    }

    internal static void ResetCameraFadeFlags()
    {
        if (CameraFadeoutController.Instance != null)
        {
            CameraFadeoutController.Instance.isLoadingLevel = false;
            CameraFadeoutController.Instance.isSwitchingScenes = false;
        }
    }

    internal static void ClearLoadingCurtain(bool hideDialogOverlay)
    {
        if (hideDialogOverlay && DialogOverlay.IsOnIncludingDelay())
            Dialogs.HideProgress();
        if (SubtitleManager.instance != null)
            SubtitleManager.instance.ClearProgress();
        ResetCameraFadeFlags();
    }

    // --- 5. Flat scene & Unity 2022 runtime compatibility guards ---

    [HarmonyPatch(typeof(Ragdoll), "FindSegment")]
    [HarmonyPrefix]
    private static void EnsureFirstPersonCamSegment(Ragdoll __instance, Dictionary<string, Transform> children, string name)
    {
        if (children == null || !string.Equals(name, "firstPersonCam", StringComparison.OrdinalIgnoreCase))
            return;

        var key = name.ToLower();
        if (children.TryGetValue(key, out var existing) && existing != null)
            return;

        var parent = children.TryGetValue("head", out var head) && head != null
            ? head
            : (__instance != null ? __instance.transform : null);
        if (parent == null)
            return;

        var camAnchor = new GameObject("firstPersonCam").transform;
        camAnchor.SetParent(parent, worldPositionStays: false);
        camAnchor.localPosition = Vector3.zero;
        camAnchor.localRotation = Quaternion.identity;
        children[key] = camAnchor;
    }

    // Unity 2022 PhysX logs a warning every FixedUpdate when Flat/Workshop level scripts (e.g.
    // SignalSetAngularVelocity) assign velocity/angularVelocity to client-side kinematic NetBody Rigidbodies.
    // Plugin.Awake() only installs these patches when FlatBridge is enabled.
    [HarmonyPatch(typeof(Rigidbody), nameof(Rigidbody.angularVelocity), MethodType.Setter)]
    [HarmonyPrefix]
    private static bool GuardKinematicAngularVelocity(Rigidbody __instance)
    {
        return __instance == null || !__instance.isKinematic;
    }

    [HarmonyPatch(typeof(Rigidbody), nameof(Rigidbody.velocity), MethodType.Setter)]
    [HarmonyPrefix]
    private static bool GuardKinematicVelocity(Rigidbody __instance)
    {
        return __instance == null || !__instance.isKinematic;
    }
}
