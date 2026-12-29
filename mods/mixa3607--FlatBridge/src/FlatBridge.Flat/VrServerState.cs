using System.Collections.Generic;
using Multiplayer;
using UnityEngine;

namespace Sfm.FlatBridge.Flat;

internal sealed class VrPlayerData
{
    public Vector3 LeftHandPos;
    public Vector3 RightHandPos;
    public Quaternion HeadsetRotation = Quaternion.identity;
    public float Lean;
    public float CameraAngle;

    public float StandingStillFor;
    public Vector3 LastLeftArmPos;
    public Vector3 LastRightArmPos;
    public Vector3 LastRawLeftArmPos;
    public Vector3 LastRawRightArmPos;
    public bool ArmPosInitialized;
}

internal static class VrServerState
{
    public const string VrHandsCapabilityTag = "+vrhands1";

    private static readonly object Sync = new object();
    private static readonly HashSet<NetHost> VrHosts = new HashSet<NetHost>();
    private static readonly Dictionary<NetHost, HashSet<uint>> HostPlayerNetIds = new Dictionary<NetHost, HashSet<uint>>();
    private static readonly Dictionary<uint, VrPlayerData> PlayersByNetId = new Dictionary<uint, VrPlayerData>();
    private static readonly Dictionary<uint, HumanState> BroadcastHumanStates = new Dictionary<uint, HumanState>();

    public static bool HasAnyVrHost
    {
        get
        {
            lock (Sync)
                return VrHosts.Count > 0;
        }
    }

    public static void MarkVrHost(NetHost host)
    {
        lock (Sync)
        {
            if (VrHosts.Add(host))
                Plugin.Log.LogInfo($"[FlatBridge.Flat] Registered VR client hostId={host.hostId} (name='{host.name}') for full 6DoF VR hands.");
        }
    }

    public static bool IsVrHost(NetHost? host)
    {
        if (host == null)
            return false;

        lock (Sync)
            return VrHosts.Contains(host);
    }

    public static void RemoveHost(NetHost? host)
    {
        if (host == null)
            return;

        lock (Sync)
        {
            if (VrHosts.Remove(host))
                Plugin.Log.LogInfo($"[FlatBridge.Flat] Unregistered VR client hostId={host.hostId}.");

            if (HostPlayerNetIds.TryGetValue(host, out var trackedIds))
            {
                foreach (var pid in trackedIds)
                {
                    PlayersByNetId.Remove(pid);
                    BroadcastHumanStates.Remove(pid);
                }
                HostPlayerNetIds.Remove(host);
            }

            if (host.players != null)
            {
                for (var i = 0; i < host.players.Count; i++)
                {
                    var pid = host.players[i].netId;
                    PlayersByNetId.Remove(pid);
                    BroadcastHumanStates.Remove(pid);
                }
            }
        }
    }

    public static void ClearAll()
    {
        lock (Sync)
        {
            VrHosts.Clear();
            HostPlayerNetIds.Clear();
            PlayersByNetId.Clear();
            BroadcastHumanStates.Clear();
        }
    }

    public static VrPlayerData GetOrCreatePlayerData(NetPlayer player)
    {
        lock (Sync)
            return GetOrCreateLocked(player.host, player.netId);
    }

    public static bool TryGetPlayerData(Human? human, out VrPlayerData? data)
    {
        data = null;
        var player = human != null ? human.player : null;
        var host = player != null ? player.host : null;
        if (player == null || host == null)
            return false;

        lock (Sync)
        {
            if (!VrHosts.Contains(host))
                return false;

            data = GetOrCreateLocked(host, player.netId);
            return true;
        }
    }

    public static bool ShouldBroadcastHumanState(uint playerNetId, HumanState state)
    {
        lock (Sync)
        {
            if (BroadcastHumanStates.TryGetValue(playerNetId, out var prev) && prev == state)
                return false;

            BroadcastHumanStates[playerNetId] = state;
            return true;
        }
    }

    public static List<NetHost> SnapshotReadyVrHosts(NetGame game)
    {
        var result = new List<NetHost>();
        lock (Sync)
        {
            if (VrHosts.Count == 0 || game.readyclients == null)
                return result;

            for (var i = 0; i < game.readyclients.Count; i++)
            {
                var client = game.readyclients[i];
                if (client != null && client.isReady && VrHosts.Contains(client))
                    result.Add(client);
            }
        }
        return result;
    }

    private static VrPlayerData GetOrCreateLocked(NetHost? host, uint playerNetId)
    {
        if (host != null)
        {
            if (!HostPlayerNetIds.TryGetValue(host, out var ids))
            {
                ids = new HashSet<uint>();
                HostPlayerNetIds[host] = ids;
            }
            ids.Add(playerNetId);
        }

        if (!PlayersByNetId.TryGetValue(playerNetId, out var data))
        {
            data = new VrPlayerData();
            PlayersByNetId[playerNetId] = data;
        }
        return data;
    }
}
