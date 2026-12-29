namespace Sfm.FlatBridge.VR.Crossplay;

internal enum WireMode
{
    VrNative = 0,
    FlatVanilla = 1,
    FlatWithVrHands = 2,
}

internal static class CrossplaySession
{
    public const uint FlatNetCode = 33u;
    public const string VrHandsCapabilityTag = "+vrhands1";
    public const float FlatNetBodyPosRange = 500f;
    public const ushort FlatNetBodyPosFull = 18;

    public static WireMode Mode { get; private set; } = WireMode.VrNative;
    public static string ServerVersion { get; private set; } = string.Empty;
    public static bool PendingNotice { get; set; }
    public static bool LastDisconnectWasFlat { get; private set; }
    public static bool DisconnectPending { get; set; }

    public static bool IsFlat => Mode != WireMode.VrNative;
    public static bool IsFlatVanilla => Mode == WireMode.FlatVanilla;
    public static bool HasServerVrHands => Mode == WireMode.FlatWithVrHands;
    public static bool IsOrWasFlat => IsFlat || LastDisconnectWasFlat;

    public static void Reset(string reason, bool preserveDisconnectContext = false)
    {
        var wasFlat = Mode != WireMode.VrNative;
        if (wasFlat)
            Plugin.Log.LogInfo($"[FlatBridge.Crossplay] WireMode -> VrNative ({reason}).");

        LastDisconnectWasFlat = preserveDisconnectContext && wasFlat;
        DisconnectPending = false;
        Mode = WireMode.VrNative;
        ServerVersion = string.Empty;
        PendingNotice = false;
    }

    public static void ClearDisconnectContext()
    {
        LastDisconnectWasFlat = false;
        DisconnectPending = false;
    }

    public static bool ConsumeLastDisconnectWasFlat()
    {
        var result = IsFlat || LastDisconnectWasFlat;
        LastDisconnectWasFlat = false;
        return result;
    }

    public static void EnterFlatVanilla(string serverVersion)
    {
        LastDisconnectWasFlat = false;
        DisconnectPending = false;
        Mode = WireMode.FlatVanilla;
        ServerVersion = serverVersion ?? string.Empty;
        PendingNotice = true;
        Plugin.Log.LogWarning($"[FlatBridge.Crossplay] Detected vanilla Flat server (netCode={FlatNetCode}, version='{ServerVersion}') -> WireMode=FlatVanilla.");
    }

    public static void EnterFlatWithVrHands(string serverVersion)
    {
        LastDisconnectWasFlat = false;
        DisconnectPending = false;
        Mode = WireMode.FlatWithVrHands;
        ServerVersion = serverVersion ?? string.Empty;
        PendingNotice = true;
        Plugin.Log.LogInfo($"[FlatBridge.Crossplay] Detected Flat server with VR Hands mod (netCode={FlatNetCode}, version='{ServerVersion}') -> WireMode=FlatWithVrHands.");
    }
}
