using HarmonyLib;
using HumanAPI;
using Multiplayer;
using UnityEngine;

namespace Sfm.FlatBridge.VR.Crossplay;

internal static class FlatWireCodec
{
    private static readonly AccessTools.FieldRef<NetPlayer, float> WalkForwardRef =
        AccessTools.FieldRefAccess<NetPlayer, float>("walkForward");
    private static readonly AccessTools.FieldRef<NetPlayer, float> WalkRightRef =
        AccessTools.FieldRefAccess<NetPlayer, float>("walkRight");
    private static readonly AccessTools.FieldRef<NetPlayer, float> CameraPitchRef =
        AccessTools.FieldRefAccess<NetPlayer, float>("cameraPitch");
    private static readonly AccessTools.FieldRef<NetPlayer, float> CameraYawRef =
        AccessTools.FieldRefAccess<NetPlayer, float>("cameraYaw");
    private static readonly AccessTools.FieldRef<NetPlayer, float> CameraAngleRef =
        AccessTools.FieldRefAccess<NetPlayer, float>("cameraAngle");
    private static readonly AccessTools.FieldRef<NetPlayer, bool> LeftExtendRef =
        AccessTools.FieldRefAccess<NetPlayer, bool>("leftExtend");
    private static readonly AccessTools.FieldRef<NetPlayer, bool> RightExtendRef =
        AccessTools.FieldRefAccess<NetPlayer, bool>("rightExtend");
    private static readonly AccessTools.FieldRef<NetPlayer, bool> JumpRef =
        AccessTools.FieldRefAccess<NetPlayer, bool>("jump");
    private static readonly AccessTools.FieldRef<NetPlayer, bool> PlayDeadRef =
        AccessTools.FieldRefAccess<NetPlayer, bool>("playDead");
    private static readonly AccessTools.FieldRef<NetPlayer, Vector3> LeftHandPosRef =
        AccessTools.FieldRefAccess<NetPlayer, Vector3>("leftHandPos");
    private static readonly AccessTools.FieldRef<NetPlayer, Vector3> RightHandPosRef =
        AccessTools.FieldRefAccess<NetPlayer, Vector3>("rightHandPos");
    private static readonly AccessTools.FieldRef<NetPlayer, bool> HoldingRef =
        AccessTools.FieldRefAccess<NetPlayer, bool>("holding");

    public static void SendFlatMove(NetPlayer player)
    {
        if (player.host == null || !player.host.isReady)
            return;

        var walkForward = WalkForwardRef(player);
        var walkRight = WalkRightRef(player);
        var yaw = CameraYawRef(player) + CameraAngleRef(player);
        var pitch = ComputeFlatPitch(player);
        var leftExtend = LeftExtendRef(player) ? 1f : 0f;
        var rightExtend = RightExtendRef(player) ? 1f : 0f;

        var stream = NetGame.BeginMessage(NetMsgId.Move);
        try
        {
            stream.WriteNetId(player.netId);
            stream.Write(NetFloat.Quantize(walkForward, 1f, 8), 8);
            stream.Write(NetFloat.Quantize(walkRight, 1f, 8), 8);
            stream.Write(NetFloat.Quantize(Math2d.NormalizeAngleDeg(pitch), 180f, 9), 9);
            stream.Write(NetFloat.Quantize(Math2d.NormalizeAngleDeg(yaw), 180f, 9), 9);
            stream.Write(NetFloat.Quantize(leftExtend, 1f, 5), 5);
            stream.Write(NetFloat.Quantize(rightExtend, 1f, 5), 5);
            stream.Write(JumpRef(player));
            stream.Write(PlayDeadRef(player));
            stream.Write(false);
            NetGame.instance.SendUnreliableToServer(stream, -1);
        }
        finally
        {
            stream?.Release();
        }
    }

    private static float ComputeFlatPitch(NetPlayer player)
    {
        var basePitch = CameraPitchRef(player);
        var leftPos = LeftHandPosRef(player);
        var rightPos = RightHandPosRef(player);
        var useLeft = LeftExtendRef(player) && leftPos.sqrMagnitude > 0.0004f;
        var useRight = RightExtendRef(player) && rightPos.sqrMagnitude > 0.0004f;
        if (!useLeft && !useRight)
            return basePitch;

        var sum = Vector3.zero;
        var count = 0;
        if (useLeft)
        {
            sum += leftPos;
            count++;
        }
        if (useRight)
        {
            sum += rightPos;
            count++;
        }

        var avg = sum / count;
        var horiz = Mathf.Sqrt(avg.x * avg.x + avg.z * avg.z);
        if (horiz < 0.001f && Mathf.Abs(avg.y) < 0.001f)
            return basePitch;

        return Mathf.Clamp(-Mathf.Atan2(avg.y, Mathf.Max(0.05f, horiz)) * Mathf.Rad2Deg, -80f, 80f);
    }

    public static void ApproximateLocalHumanState(NetPlayer player)
    {
        var human = player.human;
        if (human == null)
            return;

        var walkForward = WalkForwardRef(player);
        var walkRight = WalkRightRef(player);

        if (HoldingRef(player))
        {
            human.state = HumanState.Climb;
        }
        else if (Mathf.Abs(walkForward) > 0.05f || Mathf.Abs(walkRight) > 0.05f)
        {
            human.state = HumanState.Walk;
        }
        else if (human.state == HumanState.Spawning || human.state == HumanState.Climb || human.state == HumanState.Walk)
        {
            human.state = HumanState.Idle;
        }
    }

    public static void SendFlatRequestSkin(NetGame game, uint localCoopIndex, string skinUserId)
    {
        var stream = NetGame.BeginMessage(NetMsgId.RequestSkin);
        try
        {
            stream.WriteNetId(localCoopIndex);
            stream.Write(skinUserId ?? string.Empty);
            game.SendReliableToServer(stream);
        }
        finally
        {
            stream?.Release();
        }
    }

    public static void SendFlatLocalSkin(NetGame game, uint localCoopIndex)
    {
        var localSkin = NetPlayer.GetLocalSkin(localCoopIndex);
        if (localSkin == null)
            return;

        var userId = game.transport.getUserId((int)localCoopIndex);
        var serialized = localSkin.GetSerialized();
        var stream = NetGame.BeginMessage(NetMsgId.SendSkin);
        try
        {
            stream.WriteNetId(localCoopIndex);
            stream.Write(userId ?? string.Empty);
            stream.WriteArray(serialized, 32);
            game.SendReliableToServer(stream);
        }
        finally
        {
            stream?.Release();
        }
    }

    public static void HandleFlatReceiveSkin(NetGame game, NetStream stream)
    {
        var localCoopIndex = stream.ReadNetId();
        var skinUserId = stream.ReadString();
        var skinBytes = stream.ReadArray(32);

        for (var i = 0; i < game.players.Count; i++)
        {
            var player = game.players[i];
            if (!string.Equals(player.skinUserId, skinUserId, StringComparison.Ordinal) || player.localCoopIndex != localCoopIndex)
                continue;

            try
            {
                player.ApplySkin(skinBytes);
                if (player.skin != null)
                    player.ApplyPreset(player.skin);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[FlatBridge.Crossplay] Failed to apply Flat skin for '{skinUserId}': {ex.Message}; keeping fallback skin.");
            }
            break;
        }
    }

    public static void SendFlatChatMessage(NetGame game, string msg)
    {
        var myName = game.transport.GetMyName();
        NetChat.OnReceive(game.local.hostId, myName, msg);

        if (game.server == null || !game.server.isReady)
            return;

        var stream = NetGame.BeginMessage(NetMsgId.Chat);
        try
        {
            stream.WriteNetId(game.local.hostId);
            stream.Write(myName);
            stream.Write(msg);
            game.SendReliableToServer(stream);
        }
        finally
        {
            stream?.Release();
        }
    }
}
