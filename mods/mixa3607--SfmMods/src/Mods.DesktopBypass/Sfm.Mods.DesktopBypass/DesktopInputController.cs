using System.Reflection;
using HarmonyLib;
using Multiplayer;
using UnityEngine;

namespace Sfm.Mods.DesktopBypass;

/// <summary>
///     Backports flat Human Fall Flat desktop controls (WASD, Space, LMB/RMB hands, Y play dead,
///     per-frame mouse yaw/pitch look, torso lean, and flat HandMuscles targeting)
///     into Human Fall Flat VR whenever no XR headset is connected.
/// </summary>
internal static class DesktopInputController
{
    internal const float MinPitch = -80f;
    internal const float MaxPitch = 80f;
    private const float MouseScale = 1.5f;
    private const ushort HandQuantizeBits = 7;

    private static readonly FieldInfo? HandMusclesHumanField = AccessTools.Field(typeof(HandMuscles), "human");
    private static readonly FieldInfo? HandMusclesRagdollField = AccessTools.Field(typeof(HandMuscles), "ragdoll");
    private static readonly FieldInfo? HandMusclesMotionField = AccessTools.Field(typeof(HandMuscles), "motion");
    private static readonly FieldInfo? HandMusclesLeftMemField = AccessTools.Field(typeof(HandMuscles), "leftMem");
    private static readonly FieldInfo? HandMusclesRightMemField = AccessTools.Field(typeof(HandMuscles), "rightMem");
    private static readonly MethodInfo? HandMusclesProcessHandMethod = AccessTools.Method(typeof(HandMuscles), "ProcessHand");

    private static bool _previousLeftExtend;
    private static bool _previousRightExtend;

    internal static void Tick()
    {
        if (!Plugin.IsGameplayActive() || Cursor.lockState != CursorLockMode.Locked)
            return;

        var local = Human.Localplayer;
        if (local == null || local.controls == null || local.disableInput)
            return;

        if (local.player != null && local.player.blockControlsTimer >= Time.unscaledTime)
            return;

        if (CameraFadeoutController.Instance != null && CameraFadeoutController.Instance.isLoadingLevel)
            return;

        float sens = Plugin.MouseSensitivity.Value * MouseScale;
        float deltaYaw = Input.GetAxisRaw("Mouse X") * sens;
        float rawY = Input.GetAxisRaw("Mouse Y") * sens;
        float deltaPitch = Plugin.InvertMouseY.Value ? -rawY : rawY;

        local.controls.cameraYawAngle += deltaYaw;
        local.controls.cameraPitchAngle = Mathf.Clamp(
            local.controls.cameraPitchAngle - deltaPitch, MinPitch, MaxPitch);
    }

    private static Vector3 ComputeFlatHandTarget(
        HandMuscles muscles,
        Human human,
        Ragdoll ragdoll,
        HumanSegment arm,
        HumanSegment hand,
        float extend,
        float sideSign,
        float targetPitchAngle,
        Quaternion lookRot,
        Quaternion yawRot)
    {
        var mode = hand.sensor.grabJoint != null ? muscles.grabTargetingMode : muscles.targetingMode;

        float pitchDrop = 0f;
        float zOffset = 0f;
        if (targetPitchAngle > 0f && human.onGround)
            zOffset = 0.4f * targetPitchAngle / 90f;

        Vector3 reach = lookRot * new Vector3(0f, 0f, extend * ragdoll.handLength);

        switch (mode)
        {
            case HandMuscles.TargetingMode.Shoulder:
                return arm.transform.position + reach;

            case HandMuscles.TargetingMode.Chest:
                return ragdoll.partChest.transform.position +
                       yawRot * new Vector3(0.2f * sideSign, 0.15f, 0f) +
                       reach;

            case HandMuscles.TargetingMode.Hips:
                if (targetPitchAngle > 0f)
                    pitchDrop = -0.3f * targetPitchAngle / 90f;
                return ragdoll.partHips.transform.position +
                       yawRot * new Vector3(0.2f * sideSign, 0.65f + pitchDrop, zOffset) +
                       reach;

            case HandMuscles.TargetingMode.Ball:
                if (targetPitchAngle > 0f)
                    pitchDrop = -0.2f * targetPitchAngle / 90f;
                if (hand.sensor.grabJoint != null)
                    zOffset = human.isClimbing ? -0.2f : 0f;
                return ragdoll.partBall.transform.position +
                       yawRot * new Vector3(0.2f * sideSign, 0.7f + pitchDrop, zOffset) +
                       reach;

            default:
                return arm.transform.position + reach;
        }
    }

    internal static class Patches
    {
        [HarmonyPatch(typeof(HumanControls), nameof(HumanControls.ReadInput))]
        [HarmonyPrefix]
        private static bool ReadDesktopInput(
            HumanControls __instance,
            Human human,
            out float walkForward,
            out float walkRight,
            out float cameraPitch,
            out float cameraYaw,
            out float cameraAngle,
            out bool leftExtend,
            out bool rightExtend,
            out float lean,
            out bool jump,
            out bool playDead,
            out Vector3 leftHandPos,
            out Vector3 rightHandPos,
            out Quaternion headsetRotation)
        {
            if (!Plugin.IsBypassActive || human == null || !human.IsLocalPlayer)
            {
                walkForward = 0f;
                walkRight = 0f;
                cameraPitch = 0f;
                cameraYaw = 0f;
                cameraAngle = 0f;
                leftExtend = false;
                rightExtend = false;
                lean = 0f;
                jump = false;
                playDead = false;
                leftHandPos = Vector3.zero;
                rightHandPos = Vector3.zero;
                headsetRotation = Quaternion.identity;
                return true;
            }

            __instance.mouseControl = true;
            cameraYaw = __instance.cameraYawAngle;
            cameraPitch = Mathf.Clamp(__instance.cameraPitchAngle, MinPitch, MaxPitch);
            cameraAngle = 0f;
            headsetRotation = Quaternion.identity;

            bool inActiveWorld = Plugin.IsInPlayableWorld() &&
                                 (MenuSystem.instance == null || MenuSystem.instance.state == MenuSystemState.Inactive);
            if (!inActiveWorld || GodModeController.IsActiveFor(human))
            {
                walkForward = 0f;
                walkRight = 0f;
                leftExtend = false;
                rightExtend = false;
                lean = 0f;
                jump = false;
                playDead = false;
                leftHandPos = Vector3.zero;
                rightHandPos = Vector3.zero;
                return false;
            }

            if (Plugin.IsTypingText())
            {
                walkForward = 0f;
                walkRight = 0f;
                leftExtend = _previousLeftExtend;
                rightExtend = _previousRightExtend;
                jump = false;
                playDead = false;
            }
            else
            {
                Vector2 move = Plugin.ReadWasdAxes();
                if (move.sqrMagnitude > 1f)
                    move.Normalize();

                walkRight = move.x;
                walkForward = move.y;

                leftExtend = Input.GetMouseButton(0);
                rightExtend = Input.GetMouseButton(1);
                _previousLeftExtend = leftExtend;
                _previousRightExtend = rightExtend;
                jump = Input.GetKey(KeyCode.Space);
                playDead = Input.GetKey(KeyCode.Y);
            }

            // Match flat TorsoMuscles lean when looking downward (positive pitch = looking down).
            lean = cameraPitch > 0f ? Mathf.Clamp01(Mathf.Sin(cameraPitch * Mathf.Deg2Rad)) : 0f;

            // Populate quantized shoulder-relative hand offsets so multiplayer sync stays sensible.
            Quaternion aimRot = Quaternion.Euler(cameraPitch, cameraYaw, 0f);
            float handLength = human.ragdoll != null ? human.ragdoll.handLength : 0.85f;
            Vector3 leftRaw = leftExtend ? aimRot * new Vector3(0f, 0f, handLength) : Vector3.zero;
            Vector3 rightRaw = rightExtend ? aimRot * new Vector3(0f, 0f, handLength) : Vector3.zero;
            leftHandPos = NetVector3.Dequantize(NetVector3.Quantize(leftRaw, 1f, HandQuantizeBits), 1f, HandQuantizeBits);
            rightHandPos = NetVector3.Dequantize(NetVector3.Quantize(rightRaw, 1f, HandQuantizeBits), 1f, HandQuantizeBits);

            return false;
        }

        [HarmonyPatch(typeof(HandMuscles), nameof(HandMuscles.ProcessVRHands))]
        [HarmonyPrefix]
        private static bool ProcessFlatDesktopHands(HandMuscles __instance)
        {
            if (!Plugin.IsBypassActive)
                return true;

            var human = HandMusclesHumanField?.GetValue(__instance) as Human;
            if (human == null || !human.IsLocalPlayer)
                return true;

            if (GodModeController.IsActiveFor(human))
                return false;

            var ragdoll = HandMusclesRagdollField?.GetValue(__instance) as Ragdoll;
            var motion = HandMusclesMotionField?.GetValue(__instance) as HumanMotion2;
            var leftMem = HandMusclesLeftMemField?.GetValue(__instance);
            var rightMem = HandMusclesRightMemField?.GetValue(__instance);
            if (ragdoll == null || motion == null || leftMem == null || rightMem == null || HandMusclesProcessHandMethod == null)
                return true;

            float targetPitchAngle = human.controls.targetPitchAngle;
            float targetYawAngle = human.controls.targetYawAngle;

            // Capture extend before the arm-stretch grab safety clamp (matches flat HandMuscles).
            bool leftGrab = human.controls.leftGrab;
            bool rightGrab = human.controls.rightGrab;
            float leftExtend = leftGrab ? 1f : 0f;
            float rightExtend = rightGrab ? 1f : 0f;

            if ((ragdoll.partLeftHand.transform.position - ragdoll.partChest.transform.position).sqrMagnitude > 6f)
                leftGrab = false;
            if ((ragdoll.partRightHand.transform.position - ragdoll.partChest.transform.position).sqrMagnitude > 6f)
                rightGrab = false;

            Quaternion lookRot = Quaternion.Euler(targetPitchAngle, targetYawAngle, 0f);
            Quaternion yawRot = Quaternion.Euler(0f, targetYawAngle, 0f);

            Vector3 leftWorldPos = ComputeFlatHandTarget(
                __instance, human, ragdoll, ragdoll.partLeftArm, ragdoll.partLeftHand, leftExtend, -1f, targetPitchAngle, lookRot, yawRot);
            Vector3 rightWorldPos = ComputeFlatHandTarget(
                __instance, human, ragdoll, ragdoll.partRightArm, ragdoll.partRightHand, rightExtend, 1f, targetPitchAngle, lookRot, yawRot);

            HandMusclesProcessHandMethod.Invoke(__instance, new object[]
            {
                leftMem,
                ragdoll.partLeftArm,
                ragdoll.partLeftForearm,
                ragdoll.partLeftHand,
                leftWorldPos,
                leftExtend,
                leftGrab,
                motion.legs.legPhase + 0.5f,
                false
            });

            HandMusclesProcessHandMethod.Invoke(__instance, new object[]
            {
                rightMem,
                ragdoll.partRightArm,
                ragdoll.partRightForearm,
                ragdoll.partRightHand,
                rightWorldPos,
                rightExtend,
                rightGrab,
                motion.legs.legPhase,
                true
            });

            return false;
        }
    }
}
