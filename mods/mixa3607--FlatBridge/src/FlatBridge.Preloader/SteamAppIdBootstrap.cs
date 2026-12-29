using BepInEx;
using BepInEx.Logging;

namespace Sfm.FlatBridge.Preloader;

/// <summary>
///     Reads the shared <c>sfm.flat-bridge.vr.cfg</c> before Unity initializes Steamworks and sets
///     <c>SteamAppId</c> / <c>SteamGameId</c> to Flat Human Fall Flat (<c>477160</c>) when enabled.
/// </summary>
internal static class SteamAppIdBootstrap
{
    private const string ConfigFileName = "sfm.flat-bridge.vr.cfg";
    private const string FlatSteamAppId = "477160";

    /// <summary>
    ///     Applies Steam AppID environment configuration and returns whether FlatBridge is globally enabled.
    /// </summary>
    public static bool Apply(ManualLogSource log)
    {
        var enabled = true;
        var useFlatAppId = true;

        var configPath = Path.Combine(Paths.ConfigPath, ConfigFileName);
        if (File.Exists(configPath))
        {
            try
            {
                ReadConfigFlags(configPath, ref enabled, ref useFlatAppId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning($"[FlatBridge.Preloader] Could not read {configPath} ({ex.Message}); using default Steam AppID settings.");
            }
        }

        if (!enabled)
        {
            log.LogInfo("[FlatBridge.Preloader] Disabled in config ([General] Enabled = false); skipping all preloader patches.");
            return false;
        }

        if (!useFlatAppId)
        {
            log.LogInfo("[FlatBridge.Preloader] Flat Steam AppID disabled in config ([Steam] UseFlatAppId = false).");
            return true;
        }

        Environment.SetEnvironmentVariable("SteamAppId", FlatSteamAppId);
        Environment.SetEnvironmentVariable("SteamGameId", FlatSteamAppId);
        log.LogInfo($"[FlatBridge.Preloader] Configured SteamAppId={FlatSteamAppId} in process environment.");
        return true;
    }

    private static void ReadConfigFlags(string configPath, ref bool enabled, ref bool useFlatAppId)
    {
        var section = string.Empty;
        foreach (var raw in File.ReadLines(configPath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#' || line[0] == ';')
                continue;

            if (line[0] == '[' && line[line.Length - 1] == ']')
            {
                section = line.Substring(1, line.Length - 2).Trim();
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;

            var key = line.Substring(0, eq).Trim();
            var value = line.Substring(eq + 1).Trim();
            if (!bool.TryParse(value, out var parsed))
                continue;

            if (string.Equals(section, "General", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(key, "Enabled", StringComparison.OrdinalIgnoreCase))
            {
                enabled = parsed;
            }
            else if (string.Equals(section, "Steam", StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(key, "UseFlatAppId", StringComparison.OrdinalIgnoreCase))
            {
                useFlatAppId = parsed;
            }
        }
    }
}
