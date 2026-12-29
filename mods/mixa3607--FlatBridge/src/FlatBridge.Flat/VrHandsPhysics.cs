using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Sfm.FlatBridge.Flat;

internal static class VrHandsPhysics
{
    private static readonly AccessTools.FieldRef<HandMuscles, Human> HandHumanRef =
        AccessTools.FieldRefAccess<HandMuscles, Human>("human");
    private static readonly AccessTools.FieldRef<HandMuscles, Ragdoll> HandRagdollRef =
        AccessTools.FieldRefAccess<HandMuscles, Ragdoll>("ragdoll");
    private static readonly AccessTools.FieldRef<HandMuscles, HumanMotion2> HandMotionRef =
        AccessTools.FieldRefAccess<HandMuscles, HumanMotion2>("motion");
    private static readonly FieldInfo LeftMemField =
        AccessTools.Field(typeof(HandMuscles), "leftMem");
    private static readonly FieldInfo RightMemField =
        AccessTools.Field(typeof(HandMuscles), "rightMem");
    private static readonly MethodInfo ProcessHandMethod =
        AccessTools.Method(typeof(HandMuscles), "ProcessHand");

    private static readonly AccessTools.FieldRef<TorsoMuscles, Human> TorsoHumanRef =
        AccessTools.FieldRefAccess<TorsoMuscles, Human>("human");
    private static readonly AccessTools.FieldRef<TorsoMuscles, Ragdoll> TorsoRagdollRef =
        AccessTools.FieldRefAccess<TorsoMuscles, Ragdoll>("ragdoll");
    private static readonly AccessTools.FieldRef<TorsoMuscles, float> TimeSinceUnconsciousRef =
        AccessTools.FieldRefAccess<TorsoMuscles, float>("timeSinceUnconsious");
    private static readonly AccessTools.FieldRef<TorsoMuscles, float> TimeSinceOffGroundRef =
        AccessTools.FieldRefAccess<TorsoMuscles, float>("timeSinceOffGround");
    private static readonly MethodInfo UnblockArmMethod =
        AccessTools.Method(typeof(TorsoMuscles), "UnblockArmBehindTheBack", new[] { typeof(HumanSegment), typeof(float) });
    private static readonly MethodInfo StabilizeHorizontalMethod =
        AccessTools.Method(typeof(TorsoMuscles), "StabilizeHorizontal", new[] { typeof(Rigidbody), typeof(Rigidbody), typeof(float) });

    public static bool TryRunVrHands(HandMuscles muscles)
    {
        var human = HandHumanRef(muscles);
        if (!VrServerState.TryGetPlayerData(human, out var vr) || vr == null)
            return false;

        var ragdoll = HandRagdollRef(muscles);
        var motion = HandMotionRef(muscles);
        var leftMem = LeftMemField.GetValue(muscles);
        var rightMem = RightMemField.GetValue(muscles);

        var leftGrab = human.controls.leftGrab;
        var rightGrab = human.controls.rightGrab;

        if ((ragdoll.partLeftHand.transform.position - ragdoll.partChest.transform.position).sqrMagnitude > 6f)
            leftGrab = false;
        if ((ragdoll.partRightHand.transform.position - ragdoll.partChest.transform.position).sqrMagnitude > 6f)
            rightGrab = false;

        var leftShoulder = ragdoll.partLeftArm.transform.position;
        var rightShoulder = ragdoll.partRightArm.transform.position;

        if (!vr.ArmPosInitialized)
        {
            vr.LastLeftArmPos = vr.LastRawLeftArmPos = leftShoulder;
            vr.LastRightArmPos = vr.LastRawRightArmPos = rightShoulder;
            vr.ArmPosInitialized = true;
        }

        var horizSpeedSqr = human.velocity.x * human.velocity.x + human.velocity.z * human.velocity.z;
        if (horizSpeedSqr < 0.04f && Mathf.Abs(human.controls.walkSpeed) < 0.05f)
            vr.StandingStillFor += Time.fixedDeltaTime;
        else
            vr.StandingStillFor = 0f;

        if (vr.StandingStillFor > 0.2f && Time.unscaledDeltaTime > 0f)
        {
            var dt = Time.unscaledDeltaTime;
            var velL = (leftShoulder - vr.LastRawLeftArmPos) / dt;
            vr.LastRawLeftArmPos = leftShoulder;
            leftShoulder = StabilizeTarget(vr.LastLeftArmPos, leftShoulder, velL, dt);

            var velR = (rightShoulder - vr.LastRawRightArmPos) / dt;
            vr.LastRawRightArmPos = rightShoulder;
            rightShoulder = StabilizeTarget(vr.LastRightArmPos, rightShoulder, velR, dt);
        }
        else
        {
            vr.LastRawLeftArmPos = leftShoulder;
            vr.LastRawRightArmPos = rightShoulder;
        }

        vr.LastLeftArmPos = leftShoulder;
        vr.LastRightArmPos = rightShoulder;

        Vector3 targetLeft;
        Vector3 targetRight;
        if (human.isClimbing && ragdoll.partRightHand.sensor.grabJoint != null && ragdoll.partLeftHand.sensor.grabJoint != null)
        {
            var pitch = human.controls.targetPitchAngle;
            var yaw = human.controls.targetYawAngle;
            var pitchYawRot = Quaternion.Euler(pitch, yaw, 0f);
            var yawRot = Quaternion.Euler(0f, yaw, 0f);
            var yOff = pitch > 0f ? -0.2f * pitch / 90f : 0f;
            var zOff = human.isClimbing ? -0.2f : 0f;
            targetLeft = ragdoll.partBall.transform.position + yawRot * new Vector3(-0.2f, 0.7f + yOff, zOff) + pitchYawRot * new Vector3(0f, 0f, ragdoll.handLength);
            targetRight = ragdoll.partBall.transform.position + yawRot * new Vector3(0.2f, 0.7f + yOff, zOff) + pitchYawRot * new Vector3(0f, 0f, ragdoll.handLength);
        }
        else
        {
            targetLeft = leftShoulder + vr.LeftHandPos;
            targetRight = rightShoulder + vr.RightHandPos;
        }

        ProcessHandMethod.Invoke(muscles, new[]
        {
            leftMem, ragdoll.partLeftArm, ragdoll.partLeftForearm, ragdoll.partLeftHand,
            targetLeft, 1f, leftGrab, motion.legs.legPhase + 0.5f, false
        });
        ProcessHandMethod.Invoke(muscles, new[]
        {
            rightMem, ragdoll.partRightArm, ragdoll.partRightForearm, ragdoll.partRightHand,
            targetRight, 1f, rightGrab, motion.legs.legPhase, true
        });
        return true;
    }

    public static bool TryRunVrTorsoPose(TorsoMuscles torso, float torsoTonus, float headTonus, float torsoBend, float lift, out Vector3 result)
    {
        result = Vector3.zero;
        var human = TorsoHumanRef(torso);
        if (!VrServerState.TryGetPlayerData(human, out var vr) || vr == null)
            return false;

        var ragdoll = TorsoRagdollRef(torso);
        var timeSinceUnconscious = TimeSinceUnconsciousRef(torso);
        var timeSinceOffGround = TimeSinceOffGroundRef(torso);

        lift *= Mathf.Clamp01(timeSinceUnconscious / 3f) * Mathf.Clamp01(timeSinceOffGround * 0.2f + 0.8f);
        torsoTonus *= Mathf.Clamp01(timeSinceUnconscious);
        torsoTonus *= 2f;
        headTonus *= 2f;

        var weightLift = human.weight * 0.8f * lift;
        var headPitch = human.controls.targetPitchAngle;
        if (human.hasGrabbed)
            headPitch = (headPitch + 80f) * 0.5f - 80f;

        if (vr.HeadsetRotation != Quaternion.identity)
        {
            var euler = (vr.HeadsetRotation * ragdoll.partWaist.transform.rotation).eulerAngles;
            euler.x = headPitch / 4f;
            euler.z = 0f;
            HumanMotion2.AlignLook(ragdoll.partHead, Quaternion.Euler(euler), 2f * headTonus, 10f * headTonus);
        }
        else
        {
            HumanMotion2.AlignLook(ragdoll.partHead, Quaternion.Euler(headPitch, human.controls.targetYawAngle, 0f), 2f * headTonus, 10f * headTonus);
        }

        if (human.onGround || human.state == HumanState.Climb)
        {
            torsoBend *= 40f;
            HumanMotion2.AlignLook(ragdoll.partChest, Quaternion.Euler(human.controls.targetPitchAngle + torsoBend, human.controls.targetYawAngle, 0f), 2f * torsoTonus, 10f * torsoTonus);
            HumanMotion2.AlignLook(ragdoll.partWaist, Quaternion.Euler(human.controls.targetPitchAngle + torsoBend / 2f, human.controls.targetYawAngle, 0f), 1f * torsoTonus, 15f * torsoTonus);
            HumanMotion2.AlignLook(ragdoll.partHips, Quaternion.Euler(human.controls.targetPitchAngle, human.controls.targetYawAngle, 0f), 0.5f * torsoTonus, 20f * torsoTonus);
        }

        float leanFactor;
        if (human.targetDirection.y > 0f)
        {
            leanFactor = human.targetDirection.y * 0.25f;
            if (human.onGround && ragdoll.partLeftHand.sensor.grabBody != null)
                leanFactor *= 1.5f;
            if (human.onGround && ragdoll.partRightHand.sensor.grabBody != null)
                leanFactor *= 1.5f;
        }
        else
        {
            leanFactor = 0f - human.targetDirection.y;
            if (human.state == HumanState.Idle || human.state == HumanState.Walk || human.state == HumanState.Jump)
                leanFactor = vr.Lean;
            if (human.isClimbing)
                leanFactor = 1f;
        }

        var headForce = Mathf.Lerp(0.2f, 0f, leanFactor) * weightLift * headTonus * Vector3.up;
        var chestForce = Mathf.Lerp(0.6f, 0f, leanFactor) * weightLift * torsoTonus * Vector3.up;
        var waistForce = Mathf.Lerp(0.2f, 0.5f, leanFactor) * weightLift * torsoTonus * Vector3.up;
        var hipsForce = Mathf.Lerp(0f, 0.5f, leanFactor) * weightLift * torsoTonus * Vector3.up;

        if (human.controls.leftGrab)
            UnblockArmMethod.Invoke(torso, new object[] { ragdoll.partLeftHand, -1f });
        if (human.controls.rightGrab)
            UnblockArmMethod.Invoke(torso, new object[] { ragdoll.partRightHand, 1f });

        ragdoll.partHead.rigidbody.SafeAddForce(headForce);
        ragdoll.partChest.rigidbody.SafeAddForce(chestForce);
        ragdoll.partWaist.rigidbody.SafeAddForce(waistForce);
        ragdoll.partHips.rigidbody.SafeAddForce(hipsForce);

        StabilizeHorizontalMethod.Invoke(torso, new object[] { ragdoll.partHips.rigidbody, ragdoll.partBall.rigidbody, 1f * lift * Mathf.Lerp(1f, 0.25f, Mathf.Abs(leanFactor)) });
        StabilizeHorizontalMethod.Invoke(torso, new object[] { ragdoll.partHead.rigidbody, ragdoll.partBall.rigidbody, 0.2f * lift * Mathf.Lerp(1f, 0f, Mathf.Abs(leanFactor)) });

        result = -(headForce + chestForce + waistForce + hipsForce);
        return true;
    }

    private static Vector3 StabilizeTarget(Vector3 lastTarget, Vector3 target, Vector3 velocity, float dt)
    {
        const float maxLength = 0.7f;
        const float halfLife = 0.5f;
        if (dt <= 0f)
            return lastTarget;

        var delta = target - lastTarget;
        var decay = -Mathf.Log(0.5f) / halfLife;
        delta -= velocity * dt;
        var steady = velocity / decay;
        delta = steady + (delta - steady) * Mathf.Exp(-dt * decay);
        delta = Vector3.ClampMagnitude(delta, maxLength);
        return target - delta;
    }
}
