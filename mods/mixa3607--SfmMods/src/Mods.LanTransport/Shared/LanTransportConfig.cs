using BepInEx.Configuration;
using UnityEngine;

namespace Sfm.Mods.LanTransport;

internal sealed class LanTransportConfig
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<int> BindPort { get; }
    public ConfigEntry<string> ConnectHost { get; }
    public ConfigEntry<int> ConnectPort { get; }
    public ConfigEntry<string> ConnectionKey { get; }
    public ConfigEntry<string> PlayerName { get; }
    public ConfigEntry<bool> AlwaysShowDirectEntry { get; }
    public ConfigEntry<float> DiscoveryTimeoutSeconds { get; }
    public ConfigEntry<KeyCode> HostHotkey { get; }
    public ConfigEntry<KeyCode> JoinHotkey { get; }
    public ConfigEntry<bool> VerboseLogging { get; }

    public LanTransportConfig(ConfigFile config)
    {
        Enabled = config.Bind("General", "Enabled", true,
            "Replace NetTransportSteam with LiteNetLib UDP LAN transport in NetGame.Awake.");
        BindPort = config.Bind("Network", "BindPort", 7777,
            "UDP port to listen on when hosting a LAN server.");
        ConnectHost = config.Bind("Network", "ConnectHost", "127.0.0.1",
            "Default server IP/hostname for direct join and unicast lobby probe.");
        ConnectPort = config.Bind("Network", "ConnectPort", 7777,
            "Default server UDP port for direct join and unicast lobby probe.");
        ConnectionKey = config.Bind("Network", "ConnectionKey", "HFF_LAN_V1",
            "LiteNetLib connection key required by both host and client.");
        PlayerName = config.Bind("Identity", "PlayerName", "",
            "Display name reported by GetMyName(). Empty uses machine user name + Flat/VR suffix.");
        AlwaysShowDirectEntry = config.Bind("LobbyBrowser", "AlwaysShowDirectEntry", true,
            "Always include a direct-connect entry for ConnectHost:ConnectPort in the Join Lobby menu.");
        DiscoveryTimeoutSeconds = config.Bind("LobbyBrowser", "DiscoveryTimeoutSeconds", 0.35f,
            "How long ListLobbies waits for UDP LAN discovery replies before populating the list.");
        HostHotkey = config.Bind("Hotkeys", "HostHotkey", KeyCode.None,
            "Optional hotkey to host a LAN lobby from the main menu (KeyCode.None to disable).");
        JoinHotkey = config.Bind("Hotkeys", "JoinHotkey", KeyCode.None,
            "Optional hotkey to join ConnectHost:ConnectPort from the main menu (KeyCode.None to disable).");
        VerboseLogging = config.Bind("Diagnostics", "VerboseLogging", false,
            "Log every sent/received LAN packet size and delivery mode.");
    }
}
