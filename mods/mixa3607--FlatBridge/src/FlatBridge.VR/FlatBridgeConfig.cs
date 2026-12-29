using BepInEx.Configuration;

namespace Sfm.FlatBridge.VR;

internal sealed class FlatBridgeConfig
{
    public ConfigEntry<bool> Enabled { get; }

    public ConfigEntry<string> RepackedLevelsDir { get; }
    public ConfigEntry<bool> UseFlatLevelsInSingleplayer { get; }
    public ConfigEntry<bool> EnableShaderCompat { get; }
    public ConfigEntry<bool> FallbackMissingSkins { get; }

    public ConfigEntry<bool> UseFlatAppId { get; }
    public ConfigEntry<bool> ProtectFlatSteamProfile { get; }
    public ConfigEntry<bool> EnableWorkshopUi { get; }

    public ConfigEntry<bool> CrossplayEnabled { get; }
    public ConfigEntry<bool> UnlockOnlineMenu { get; }
    public ConfigEntry<bool> ShowVrHandsNotice { get; }

    public ConfigEntry<bool> VerboseLogging { get; }

    public FlatBridgeConfig(ConfigFile config)
    {
        Enabled = config.Bind("General", "Enabled", true,
            "Master switch for FlatBridge. Disable to restore vanilla VR behavior.");

        RepackedLevelsDir = config.Bind("FlatContent", "RepackedLevelsDir", "",
            "Optional custom root directory for repacked Flat levels (<Dir>/<SceneName>/data). Empty defaults to FlatRepackedLevels inside the FlatBridge plugin folder.");
        UseFlatLevelsInSingleplayer = config.Bind("FlatContent", "UseFlatLevelsInSingleplayer", true,
            "Populate singleplayer VR menus with locally repacked official Flat levels and lobbies (leaves VR<->VR multiplayer untouched).");
        EnableShaderCompat = config.Bind("FlatContent", "EnableShaderCompat", true,
            "Rebind missing Flat shaders from assets/flat-shaders.bundle on loaded AssetBundle levels and lobbies.");
        FallbackMissingSkins = config.Bind("FlatContent", "FallbackMissingSkins", true,
            "Substitute builtin:HumanDefaultBody when a player's ModelFull skin does not exist in VR.");

        UseFlatAppId = config.Bind("Steam", "UseFlatAppId", true,
            "Run under flat Human Fall Flat Steam AppID (477160) for Steam Workshop and Steam Online matchmaking with Flat hosts.");
        ProtectFlatSteamProfile = config.Bind("Steam", "ProtectFlatSteamProfile", true,
            "Block Steam Cloud writes/deletes and Steam Stats/Achievements mutations while running under AppID 477160.");
        EnableWorkshopUi = config.Bind("Steam", "EnableWorkshopUi", true,
            "Restore Steam Workshop Subscribed Levels, Subscribed Lobbies, and Open Steam Workshop buttons in LevelSelectMenu2.");

        CrossplayEnabled = config.Bind("Crossplay", "Enabled", true,
            "Auto-detect Flat hosts (netCode=33) and adapt wire protocol, Steam lobby browsing, and level loading while keeping VR<->VR (netCode=18) native.");
        UnlockOnlineMenu = config.Bind("Crossplay", "UnlockOnlineMenu", true,
            "Unhide the disabled ONLINE button in SelectPlayersMenu.");
        ShowVrHandsNotice = config.Bind("Crossplay", "ShowVrHandsNotice", true,
            "Show an in-VR status banner when joining a Flat host (indicating whether 6DoF VR Hands host mod is active).");

        VerboseLogging = config.Bind("Diagnostics", "VerboseLogging", false,
            "Log detailed shader rebinding, Steam guard, Workshop cache, and crossplay lifecycle events.");
    }
}
