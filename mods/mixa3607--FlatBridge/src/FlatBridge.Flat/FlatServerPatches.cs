using System;
using System.Reflection;
using HarmonyLib;
using Multiplayer;
using UnityEngine;

namespace Sfm.FlatBridge.Flat;

internal static class FlatServerPatches
{
    private static readonly FieldInfo NetGameEncoderField =
        AccessTools.Field(typeof(NetGame), "encoder");

    private static readonly AccessTools.FieldRef<NetPlayer, object> MoveLockRef =
        AccessTools.FieldRefAccess<NetPlayer, object>("moveLock");
    private static readonly AccessTools.FieldRef<NetPlayer, int> MoveFramesRef =
        AccessTools.FieldRefAccess<NetPlayer, int>("moveFrames");
    private static readonly AccessTools.FieldRef<NetPlayer, float> WalkForwardRef =
        AccessTools.FieldRefAccess<NetPlayer, float>("walkForward");
    private static readonly AccessTools.FieldRef<NetPlayer, float> WalkRightRef =
        AccessTools.FieldRefAccess<NetPlayer, float>("walkRight");
    private static readonly AccessTools.FieldRef<NetPlayer, float> CameraPitchRef =
        AccessTools.FieldRefAccess<NetPlayer, float>("cameraPitch");
    private static readonly AccessTools.FieldRef<NetPlayer, float> CameraYawRef =
        AccessTools.FieldRefAccess<NetPlayer, float>("cameraYaw");
    private static readonly AccessTools.FieldRef<NetPlayer, float> LeftExtendRef =
        AccessTools.FieldRefAccess<NetPlayer, float>("leftExtend");
    private static readonly AccessTools.FieldRef<NetPlayer, float> RightExtendRef =
        AccessTools.FieldRefAccess<NetPlayer, float>("rightExtend");
    private static readonly AccessTools.FieldRef<NetPlayer, bool> JumpRef =
        AccessTools.FieldRefAccess<NetPlayer, bool>("jump");
    private static readonly AccessTools.FieldRef<NetPlayer, bool> PlayDeadRef =
        AccessTools.FieldRefAccess<NetPlayer, bool>("playDead");
    private static readonly AccessTools.FieldRef<NetPlayer, bool> HoldingRef =
        AccessTools.FieldRefAccess<NetPlayer, bool>("holding");

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.OnServerConnect))]
    [HarmonyPrefix]
    private static bool AdvertiseVrHandsInHelo(NetGame __instance, NetHost client)
    {
        if (!Plugin.Enabled.Value)
            return true;

        for (var i = 0; i < NetGame.kickedUsers.Count; i++)
        {
            if (__instance.transport.ConnectionEquals(NetGame.kickedUsers[i], client))
            {
                __instance.Kick(client);
                return false;
            }
        }

        var stream = NetGame.BeginMessage(NetMsgId.Helo);
        try
        {
            stream.WriteNetId(VersionDisplay.netCode);
            stream.Write(VersionDisplay.fullVersion + VrServerState.VrHandsCapabilityTag);
            stream.Write(NetGame.instance.players.Count > Options.lobbyMaxPlayers);
            stream.WriteNetId(client.hostId);
            stream.Write(__instance.server.name);
            stream.Write(NetGame.lobbyLevel);
            stream.Write(string.Empty + Game.multiplayerLobbyLevel);
            __instance.SendReliable(client, stream);
        }
        finally
        {
            stream?.Release();
        }
        return false;
    }

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.OnClientHelo))]
    [HarmonyPrefix]
    private static void DetectVrClientInHelo(NetHost client, NetStream msg)
    {
        if (!Plugin.Enabled.Value || client == null || msg == null)
            return;

        var savedPos = msg.position;
        try
        {
            var clientNetCode = msg.ReadNetId();
            var clientVersion = msg.ReadString();
            if (clientNetCode == VersionDisplay.netCode
                && !string.IsNullOrEmpty(clientVersion)
                && clientVersion.IndexOf(VrServerState.VrHandsCapabilityTag, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                VrServerState.MarkVrHost(client);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[FlatBridge.Flat] Failed to inspect client Helo: {ex.Message}");
        }
        finally
        {
            msg.Seek(savedPos);
        }
    }

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.OnServerDisconnect))]
    [HarmonyPostfix]
    private static void CleanupOnServerDisconnect(NetHost client)
    {
        VrServerState.RemoveHost(client);
    }

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.DestroyEverything))]
    [HarmonyPostfix]
    private static void CleanupOnDestroyEverything()
    {
        VrServerState.ClearAll();
    }

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.OnServerReceive))]
    [HarmonyPrefix]
    private static bool InterceptVrClientMove(NetGame __instance, NetHost client, NetStream stream)
    {
        if (!Plugin.Enabled.Value || !NetGame.isServer || !VrServerState.IsVrHost(client))
            return true;

        var savedPos = stream.position;
        var msgId = stream.ReadMsgId();
        if (msgId != NetMsgId.Move)
        {
            stream.Seek(savedPos);
            return true;
        }

        var playerId = stream.ReadNetId();
        var isInputPacket = stream.ReadBool();
        var netPlayer = client.FindPlayer(playerId);
        if (netPlayer == null)
            return false;

        var vr = VrServerState.GetOrCreatePlayerData(netPlayer);
        var moveLock = MoveLockRef(netPlayer);
        if (isInputPacket)
        {
            lock (moveLock)
            {
                JumpRef(netPlayer) = stream.ReadBool();
                LeftExtendRef(netPlayer) = stream.ReadBool() ? 1f : 0f;
                RightExtendRef(netPlayer) = stream.ReadBool() ? 1f : 0f;
                PlayDeadRef(netPlayer) = stream.ReadBool();
            }
            return false;
        }

        var walkForward = NetFloat.Dequantize(stream.ReadInt32(4), 1f, 4);
        var walkRight = NetFloat.Dequantize(stream.ReadInt32(4), 1f, 4);
        var pitch = NetFloat.Dequantize(stream.ReadInt32(9), 180f, 9);
        var yaw = NetFloat.Dequantize(stream.ReadInt32(9), 180f, 9);
        var cameraAngle = NetFloat.Dequantize(stream.ReadInt32(9), 180f, 9);
        var lean = NetFloat.Dequantize(stream.ReadInt32(4), 1f, 4);
        var leftHandPos = NetVector3.Read(stream, 7).Dequantize(1f);
        var rightHandPos = NetVector3.Read(stream, 7).Dequantize(1f);
        var headsetRot = NetQuaternion.Read(stream, 7).Dequantize();

        lock (moveLock)
        {
            var frames = ++MoveFramesRef(netPlayer);
            WalkForwardRef(netPlayer) = Mathf.Lerp(WalkForwardRef(netPlayer), walkForward, 1f / frames);
            WalkRightRef(netPlayer) = Mathf.Lerp(WalkRightRef(netPlayer), walkRight, 1f / frames);
            CameraPitchRef(netPlayer) = pitch;
            CameraYawRef(netPlayer) = yaw + cameraAngle;

            vr.CameraAngle = cameraAngle;
            vr.Lean = frames == 1 ? lean : Mathf.Max(vr.Lean, lean);
            vr.LeftHandPos = leftHandPos;
            vr.RightHandPos = rightHandPos;
            vr.HeadsetRotation = headsetRot;

            var ack = NetGame.BeginMessage(NetMsgId.Move);
            try
            {
                ack.WriteNetId(netPlayer.netId);
                ack.Write(HoldingRef(netPlayer));
                __instance.SendUnreliable(client, ack, -1);
            }
            finally
            {
                ack?.Release();
            }
        }

        return false;
    }

    [HarmonyPatch(typeof(HandMuscles), nameof(HandMuscles.OnFixedUpdate))]
    [HarmonyPrefix]
    private static bool OverrideVrHandMuscles(HandMuscles __instance)
    {
        if (!Plugin.Enabled.Value || !NetGame.isServer || !VrServerState.HasAnyVrHost)
            return true;

        return !VrHandsPhysics.TryRunVrHands(__instance);
    }

    [HarmonyPatch(typeof(TorsoMuscles), nameof(TorsoMuscles.ApplyTorsoPose))]
    [HarmonyPrefix]
    private static bool OverrideVrTorsoPose(
        TorsoMuscles __instance,
        float torsoTonus,
        float headTonus,
        float torsoBend,
        float lift,
        ref Vector3 __result)
    {
        if (!Plugin.Enabled.Value || !NetGame.isServer || !VrServerState.HasAnyVrHost)
            return true;

        return !VrHandsPhysics.TryRunVrTorsoPose(__instance, torsoTonus, headTonus, torsoBend, lift, out __result);
    }

    [HarmonyPatch(typeof(Human), "FixedUpdate")]
    [HarmonyPostfix]
    private static void SyncHumanStateToVrHosts(Human __instance)
    {
        if (!Plugin.Enabled.Value || !NetGame.isServer || !VrServerState.HasAnyVrHost)
            return;

        if (__instance.player == null || NetGame.instance == null)
            return;

        var netId = __instance.player.netId;
        var state = __instance.state;
        if (!VrServerState.ShouldBroadcastHumanState(netId, state))
            return;

        var vrHosts = VrServerState.SnapshotReadyVrHosts(NetGame.instance);
        if (vrHosts.Count == 0)
            return;

        var stream = NetGame.BeginMessage(NetMsgId.Achievement);
        try
        {
            stream.Write(0, 2);
            stream.WriteNetId(netId);
            stream.WriteNetId((uint)state);
            for (var i = 0; i < vrHosts.Count; i++)
                NetGame.instance.SendReliable(vrHosts[i], stream);
        }
        finally
        {
            stream?.Release();
        }
    }

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.NotifyUnlockAchievementServer))]
    [HarmonyPrefix]
    private static bool RouteAchievementByClientType(NetGame __instance, NetPlayer? player, Achievement achievement, float amount)
    {
        if (!Plugin.Enabled.Value || !NetGame.isServer || !VrServerState.HasAnyVrHost)
            return true;

        var encoder = (NetFloat)NetGameEncoderField.GetValue(null);

        void SendToHost(NetHost target)
        {
            if (target == null || !target.isReady)
                return;

            var isVr = VrServerState.IsVrHost(target);
            var stream = NetGame.BeginMessage(NetMsgId.Achievement);
            try
            {
                if (isVr)
                    stream.Write(1, 2);
                stream.WriteNetId((uint)achievement);
                encoder.CollectState(stream, amount);
                __instance.SendReliable(target, stream);
            }
            finally
            {
                stream?.Release();
            }
        }

        if (player != null)
        {
            SendToHost(player.host);
        }
        else
        {
            for (var i = 0; i < __instance.readyclients.Count; i++)
                SendToHost(__instance.readyclients[i]);
        }

        return false;
    }
}
