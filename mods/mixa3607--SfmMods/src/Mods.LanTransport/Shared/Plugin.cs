using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.Mono;
using HarmonyLib;
using Multiplayer;
using UnityEngine;

namespace Sfm.Mods.LanTransport;

internal static class PluginInfo
{
#if HFF_VR
    public const string Guid = "sfm.mods.lan-transport.vr";
    public const string Name = "Sfm.Mods.LanTransport (VR)";
    public const string TargetLabel = "VR";
#else
    public const string Guid = "sfm.mods.lan-transport.flat";
    public const string Name = "Sfm.Mods.LanTransport (Flat)";
    public const string TargetLabel = "Flat";
#endif
    public const string Version = global::Sfm.Build.ModVersionInfo.Version;
}

/// <summary>
///     Replaces <see cref="NetTransportSteam" /> with a direct UDP/LAN <c>LiteNetLib</c> transport
///     for Steam-free local multiplayer and cross-version testing.
/// </summary>
[BepInPlugin(PluginInfo.Guid, PluginInfo.Name, PluginInfo.Version)]
public sealed class Plugin : BaseUnityPlugin
{
    internal static ManualLogSource Log { get; private set; } = null!;
    internal static LanTransportConfig Settings { get; private set; } = null!;

    private Harmony? _harmony;

    private void Awake()
    {
        Log = Logger;
        Settings = new LanTransportConfig(Config);

        if (!Settings.Enabled.Value)
        {
            Log.LogInfo($"[{PluginInfo.Name}] Disabled in config; leaving NetTransportSteam active.");
            return;
        }

        _harmony = new Harmony(PluginInfo.Guid);
        _harmony.PatchAll(typeof(TransportPatches));
        Log.LogInfo($"[{PluginInfo.Name}] Loaded (target={PluginInfo.TargetLabel}, bind={Settings.BindPort.Value}, connect={Settings.ConnectHost.Value}:{Settings.ConnectPort.Value}).");
    }

    private void Update()
    {
        if (!Settings.Enabled.Value || App.instance == null || NetGame.instance == null)
            return;

        var hostKey = Settings.HostHotkey.Value;
        if (hostKey != KeyCode.None && Input.GetKeyDown(hostKey))
        {
            if (App.state == AppSate.Menu)
            {
                Log.LogInfo($"[{PluginInfo.Name}] Host hotkey ({hostKey}) pressed -> App.HostGame().");
                App.instance.HostGame();
            }
            else
            {
                Log.LogWarning($"[{PluginInfo.Name}] Host hotkey ignored: App.state={App.state} (expected Menu).");
            }
        }

        var joinKey = Settings.JoinHotkey.Value;
        if (joinKey != KeyCode.None && Input.GetKeyDown(joinKey))
        {
            if (App.state == AppSate.Menu)
            {
                var target = $"{Settings.ConnectHost.Value.Trim()}:{Settings.ConnectPort.Value}";
                Log.LogInfo($"[{PluginInfo.Name}] Join hotkey ({joinKey}) pressed -> App.JoinGame({target}).");
                App.instance.JoinGame(target);
            }
            else
            {
                Log.LogWarning($"[{PluginInfo.Name}] Join hotkey ignored: App.state={App.state} (expected Menu).");
            }
        }
    }

    private void OnDestroy()
    {
        _harmony?.UnpatchSelf();
        _harmony = null;
    }

    private static class TransportPatches
    {
        [HarmonyPatch(typeof(NetTransportSteam), nameof(NetTransportSteam.Init))]
        [HarmonyPrefix]
        private static bool SkipSteamTransportInit()
        {
            return !Settings.Enabled.Value;
        }

        [HarmonyPatch(typeof(NetGame), "Awake")]
        [HarmonyPostfix]
        private static void ReplaceTransportInNetGameAwake(NetGame __instance)
        {
            if (!Settings.Enabled.Value)
                return;

            var oldTransport = __instance.transport;
            if (oldTransport != null && oldTransport is not NetTransportLiteNet)
                UnityEngine.Object.Destroy(oldTransport);

            var lanTransport = __instance.gameObject.AddComponent<NetTransportLiteNet>();
            __instance.transport = lanTransport;
            lanTransport.Init();
        }

        [HarmonyPatch(typeof(ChatManager), "GetSteamNameTag")]
        [HarmonyPrefix]
        private static bool OverrideChatSteamNameTag(NetPlayer player, ref string __result)
        {
            if (NetGame.instance == null || NetGame.instance.transport is not NetTransportLiteNet)
                return true;

            var hostName = player != null && player.host != null ? player.host.name : null;
            __result = !string.IsNullOrEmpty(hostName) ? hostName! : (player != null ? player.skinUserId : "Player");
            return false;
        }

#if HFF_VR
        [HarmonyPatch(typeof(FriendButton), "OnButtonPress")]
        [HarmonyPrefix]
        private static bool GuardFriendButtonInvite()
        {
            return NetGame.instance == null || NetGame.instance.transport is NetTransportSteam;
        }
#else
        [HarmonyPatch(typeof(SteamRichPresence), "SetDataToGroupFriends")]
        [HarmonyPrefix]
        private static bool GuardSteamRichPresence()
        {
            return NetGame.instance == null || NetGame.instance.transport is NetTransportSteam;
        }

        [HarmonyPatch(typeof(NetTransportSteam), "RemoveOldPackets")]
        [HarmonyPrefix]
        private static bool GuardRemoveOldPackets()
        {
            return NetGame.instance == null || NetGame.instance.transport is NetTransportSteam;
        }
#endif
    }
}
