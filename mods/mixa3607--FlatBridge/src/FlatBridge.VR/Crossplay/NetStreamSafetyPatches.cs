using HarmonyLib;
using Multiplayer;
using UnityEngine;

namespace Sfm.FlatBridge.VR.Crossplay;

/// <summary>
///     Defensive network-stream bounds guards and self-healing delta recovery for Flat crossplay:
///     prevents corrupted or stale-lobby <see cref="NetStream.ReadArray" /> / <see cref="NetStream.ReadArray2" />
///     calls (e.g., <c>GiftProgress.ReadString()</c> reading a garbage 32-bit length) from allocating
///     multi-gigabyte arrays and OOM-hanging VR, and drops desynced <see cref="NetScope" /> deltas cleanly.
/// </summary>
internal static class NetStreamSafetyPatches
{
    private const float WarnThrottleSeconds = 2f;
    private const int FlushFramesAfterConsecutiveFailures = 3;

    // Unity 2022 Mono enforces private field visibility on direct ldfld/stfld despite IgnoresAccessChecksTo.
    // Harmony FieldRefAccess emits DynamicMethods that bypass visibility checks with zero per-call reflection cost.
    private static readonly AccessTools.FieldRef<NetStream, int> NetStreamCurrentByteRef =
        AccessTools.FieldRefAccess<NetStream, int>("currentByte");
    private static readonly AccessTools.FieldRef<NetStream, int> NetStreamCurrentBitRef =
        AccessTools.FieldRefAccess<NetStream, int>("currentBit");
    private static readonly AccessTools.FieldRef<NetScope, NetFrames?> NetScopeFramesRef =
        AccessTools.FieldRefAccess<NetScope, NetFrames?>("frames");

    private static readonly Dictionary<int, int> ConsecutiveFailuresByScope = new();
    private static float _lastDeltaWarnTime = -10f;

    internal static void ResetFailureTracking()
    {
        ConsecutiveFailuresByScope.Clear();
    }

    [HarmonyPatch(typeof(NetStream), nameof(NetStream.ReadArray))]
    [HarmonyPrefix]
    private static bool GuardReadArrayBounds(NetStream __instance, ushort lenBits, ref byte[] __result)
    {
        if (!CrossplaySession.IsFlat)
            return true;

        var buf = __instance.GetOriginalBuffer();
        if (buf == null || lenBits > 32)
            throw new InvalidDataException($"NetStream.ReadArray invalid buffer or lenBits={lenBits}.");

        __instance.PadToByte();
        var currentByte = NetStreamCurrentByteRef(__instance);
        var currentBit = NetStreamCurrentBitRef(__instance);
        var lenBytes = (lenBits + 7) / 8;
        if (currentBit != 0 || currentByte < 0 || currentByte > buf.Length - lenBytes)
            throw new InvalidDataException($"NetStream.ReadArray header out of bounds (pos={currentByte}, bit={currentBit}, len={buf.Length}, lenBits={lenBits}).");

        var num = __instance.ReadInt32(lenBits);
        __result = ReadBoundedBytes(__instance, buf, num, "NetStream.ReadArray");
        return false;
    }

    [HarmonyPatch(typeof(NetStream), nameof(NetStream.ReadArray2))]
    [HarmonyPrefix]
    private static bool GuardReadArray2Bounds(NetStream __instance, ushort lenBits, ref byte[] __result)
    {
        if (!CrossplaySession.IsFlat)
            return true;

        var buf = __instance.GetOriginalBuffer();
        var currentByte = NetStreamCurrentByteRef(__instance);
        var currentBit = NetStreamCurrentBitRef(__instance);
        if (buf == null || lenBits > 32 || currentByte < 0 || currentBit < 0 || currentBit >= 8)
            throw new InvalidDataException($"NetStream.ReadArray2 invalid buffer/cursor or lenBits={lenBits}.");

        var bitPos = (long)currentByte * 8 + currentBit;
        if (bitPos + lenBits > (long)buf.Length * 8)
            throw new InvalidDataException($"NetStream.ReadArray2 header out of bounds (bitPos={bitPos}, lenBits={lenBits}, bufBits={(long)buf.Length * 8}).");

        var num = __instance.ReadUInt32(lenBits);
        __instance.PadToByte();
        __result = ReadBoundedBytes(__instance, buf, num, "NetStream.ReadArray2");
        return false;
    }

    private static byte[] ReadBoundedBytes(NetStream stream, byte[] buf, long length, string methodName)
    {
        ref var currentByte = ref NetStreamCurrentByteRef(stream);
        var remaining = (long)buf.Length - currentByte;
        if (currentByte < 0 || remaining < 0 || length < 0 || length > remaining)
            throw new InvalidDataException($"{methodName} length {length} exceeds remaining buffer ({remaining} bytes).");

        var len = (int)length;
        var array = new byte[len];
        if (len > 0)
            Buffer.BlockCopy(buf, currentByte, array, 0, len);
        currentByte += len;
        return array;
    }

    [HarmonyPatch(typeof(NetScope), nameof(NetScope.OnReceiveDelta))]
    [HarmonyFinalizer]
    private static Exception? RecoverFromDesyncedDelta(NetScope __instance, Exception? __exception)
    {
        if (!CrossplaySession.IsFlat)
            return __exception;

        var scopeKey = __instance != null ? __instance.GetInstanceID() : 0;
        if (__exception == null)
        {
            if (scopeKey != 0)
                ConsecutiveFailuresByScope.Remove(scopeKey);
            return null;
        }

        if (__exception is not (InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException or OutOfMemoryException))
            return __exception;

        // Only flush cached states after repeated consecutive failures on the same scope so a single
        // transient bad packet does not drop a healthy base frame and stall sync until server eviction.
        var failures = ConsecutiveFailuresByScope.TryGetValue(scopeKey, out var prev) ? prev + 1 : 1;
        ConsecutiveFailuresByScope[scopeKey] = failures;
        var frames = __instance != null ? NetScopeFramesRef(__instance) : null;
        if (failures >= FlushFramesAfterConsecutiveFailures && frames != null)
        {
            lock (frames.framesLock)
                frames.DropOldStates(int.MaxValue);
            ConsecutiveFailuresByScope[scopeKey] = 0;
        }

        var now = Time.realtimeSinceStartup;
        if (now - _lastDeltaWarnTime >= WarnThrottleSeconds)
        {
            _lastDeltaWarnTime = now;
            Plugin.Log.LogWarning(
                $"[FlatBridge.Crossplay] Dropped desynced delta on NetScope netId={(__instance != null ? __instance.netId : 0u)} " +
                $"(streak={failures}, {__exception.GetType().Name}: {__exception.Message}).");
        }

        return null;
    }
}
