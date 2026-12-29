using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.Mono;
using HarmonyLib;

namespace Sfm.FlatBridge.Flat;

internal static class PluginInfo
{
    public const string Guid = "sfm.flat-bridge.flat";
    public const string Name = "FlatBridge VR Hands (Flat Host)";
    public const string Version = global::Sfm.Build.ModVersionInfo.Version;
}

/// <summary>
///     Optional companion mod for flat Human Fall Flat hosts: advertises <c>+vrhands1</c> to VR
///     FlatBridge clients and simulates full 6DoF VR hands/headset/lean per VR player without
///     affecting vanilla flat clients.
/// </summary>
[BepInPlugin(PluginInfo.Guid, PluginInfo.Name, PluginInfo.Version)]
public sealed class Plugin : BaseUnityPlugin
{
    internal static ManualLogSource Log { get; private set; } = null!;
    internal static ConfigEntry<bool> Enabled { get; private set; } = null!;

    private Harmony? _harmony;

    private void Awake()
    {
        Log = Logger;
        Enabled = Config.Bind("General", "Enabled", true,
            "Advertise '+vrhands1' capability to VR FlatBridge clients and simulate full 6DoF VR hands/headset/lean per VR player without affecting vanilla Flat clients.");

        _harmony = new Harmony(PluginInfo.Guid);
        _harmony.PatchAll(typeof(FlatServerPatches));
        Log.LogInfo($"[{PluginInfo.Name}] Loaded (Enabled={Enabled.Value}, netCode={VersionDisplay.netCode}, tag='{VrServerState.VrHandsCapabilityTag}').");
    }

    private void OnDestroy()
    {
        VrServerState.ClearAll();
        _harmony?.UnpatchSelf();
        _harmony = null;
    }
}
