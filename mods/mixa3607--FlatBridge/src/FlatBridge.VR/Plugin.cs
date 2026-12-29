using System.Collections;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.Mono;
using HarmonyLib;
using Multiplayer;
using Sfm.FlatBridge.VR.Compat;
using Sfm.FlatBridge.VR.Crossplay;
using Sfm.FlatBridge.VR.Levels;
using Sfm.FlatBridge.VR.Steam;
using UnityEngine;

namespace Sfm.FlatBridge.VR;

internal static class PluginInfo
{
    public const string Guid = "sfm.flat-bridge.vr";
    public const string Name = "FlatBridge";
    public const string Version = global::Sfm.Build.ModVersionInfo.Version;
}

/// <summary>
///     Unified VR-to-Flat parity and crossplay mod for Human Fall Flat VR:
///     Flat shaders/skins compatibility, Steam AppID 477160 Workshop &amp; Online matchmaking,
///     locally repacked official Flat levels/thumbnails, and VR-to-Flat crossplay protocol.
/// </summary>
[BepInPlugin(PluginInfo.Guid, PluginInfo.Name, PluginInfo.Version)]
public sealed class Plugin : BaseUnityPlugin
{
    private const float VanillaNoticeSeconds = 12f;
    private const string VanillaNoticeText =
        "Host has no FlatBridge VR Hands mod — hands are linked in flat-aim mode.\nAsk the host to install FlatBridge.Flat for full 6DoF VR hands.";
    private const string VrHandsActiveNoticeText =
        "Flat host VR Hands mod detected (full 6DoF VR hands active).";

    internal static Plugin Instance { get; private set; } = null!;
    internal static ManualLogSource Log { get; private set; } = null!;
    internal static FlatBridgeConfig Settings { get; private set; } = null!;
    internal static string PluginDir { get; private set; } = string.Empty;

    private Harmony? _harmony;
    private float _noticeSettleSeconds;

    internal static void LogVerbose(string message)
    {
        if (Settings.VerboseLogging.Value)
            Log.LogInfo(message);
    }

    private void Awake()
    {
        Instance = this;
        Log = Logger;
        Settings = new FlatBridgeConfig(Config);
        PluginDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? Paths.PluginPath;

        if (!Settings.Enabled.Value)
        {
            Log.LogInfo($"[{PluginInfo.Name}] Disabled in config.");
            return;
        }

        if (Settings.EnableShaderCompat.Value)
            FlatShaderBinder.LoadBundle();

        _harmony = new Harmony(PluginInfo.Guid);
        _harmony.PatchAll(typeof(FlatShaderBinder));
        _harmony.PatchAll(typeof(FlatSkinFallback));
        _harmony.PatchAll(typeof(SteamProfileGuard));
        _harmony.PatchAll(typeof(SteamWorkshopPatches));
        _harmony.PatchAll(typeof(SteamOnlinePatches));
        _harmony.PatchAll(typeof(CrossplayPatches));
        _harmony.PatchAll(typeof(NetStreamSafetyPatches));
        _harmony.PatchAll(typeof(FlatLevelPatches));
        _harmony.PatchAll(typeof(CrossplayMenuPatches));

        Log.LogInfo(
            $"[{PluginInfo.Name}] v{PluginInfo.Version} loaded " +
            $"(shaders={FlatShaderBinder.LoadedCount}, flatAppId={Settings.UseFlatAppId.Value}, " +
            $"crossplay={Settings.CrossplayEnabled.Value}, spFlatMenus={Settings.UseFlatLevelsInSingleplayer.Value}).");
    }

    private void Update()
    {
        if (!Settings.Enabled.Value || !Settings.ShowVrHandsNotice.Value)
            return;

        if (!CrossplaySession.PendingNotice || !NetGame.isClient)
        {
            _noticeSettleSeconds = 0f;
            return;
        }

        if (App.state != AppSate.ClientLobby && App.state != AppSate.ClientPlayLevel)
        {
            _noticeSettleSeconds = 0f;
            return;
        }

        _noticeSettleSeconds += Time.unscaledDeltaTime;
        if (_noticeSettleSeconds < 1.5f)
            return;

        CrossplaySession.PendingNotice = false;
        _noticeSettleSeconds = 0f;

        if (CrossplaySession.IsFlatVanilla)
        {
            Log.LogWarning($"[FlatBridge] {VanillaNoticeText.Replace('\n', ' ')}");
            ShowNotice(VanillaNoticeText, VanillaNoticeSeconds);
        }
        else if (CrossplaySession.HasServerVrHands)
        {
            Log.LogInfo($"[FlatBridge] {VrHandsActiveNoticeText}");
            ShowNotice(VrHandsActiveNoticeText, 4f);
        }
    }

    internal void ScheduleClearFadeout()
    {
        StartCoroutine(ClearFadeoutCoroutine());
    }

    private static IEnumerator ClearFadeoutCoroutine()
    {
        yield return new WaitForSeconds(0.25f);
        FlatLevelPatches.ClearFadeoutAndWarningOverlay();
    }

    private static void ShowNotice(string text, float durationSeconds)
    {
        if (SubtitleManager.instance != null)
        {
            SubtitleManager.instance.Show();
            SubtitleManager.instance.SetInstruction(text, durationSeconds);
        }
        NetChat.OnReceive(0u, "FlatBridge", text.Replace('\n', ' '));
    }

    private void OnDestroy()
    {
        CrossplayPatches.ResetLocalLevelState();
        FlatThumbnailCache.Clear();
        SteamOnlinePatches.ResetBrowserState();
        SteamWorkshopPatches.DisposeOnUnload();
        CrossplaySession.Reset("Plugin.OnDestroy");
        _harmony?.UnpatchSelf();
        _harmony = null;
    }
}
