using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Sfm.Mods.DesktopBypass;

/// <summary>
///     Backports flat Human Fall Flat pitched 3rd-person orbit and 1st-person camera behavior
///     with true 3D frustum-corner wall collision (replacing VR's horizontal-only XZ wall check).
/// </summary>
internal static class DesktopCameraController
{
    private const float MinCameraFov = 45f;
    private const float MaxCameraFov = 110f;

    private static readonly FieldInfo? CamRagdollField = AccessTools.Field(typeof(CameraController3), "ragdoll");
    private static readonly FieldInfo? CamNearClipField = AccessTools.Field(typeof(CameraController3), "nearClip");
    private static readonly FieldInfo? CamPitchField = AccessTools.Field(typeof(CameraController3), "cameraPitchAngle");
    private static readonly FieldInfo? CamHoldPhaseField = AccessTools.Field(typeof(CameraController3), "holdPhase");
    private static readonly FieldInfo? CamStandPhaseField = AccessTools.Field(typeof(CameraController3), "standPhase");
    private static readonly FieldInfo? CamLastTargetField = AccessTools.Field(typeof(CameraController3), "lastTarget");
    private static readonly FieldInfo? CamLastGroundYField = AccessTools.Field(typeof(CameraController3), "lastGroundY");
    private static readonly FieldInfo? CamLastValidField = AccessTools.Field(typeof(CameraController3), "lastValid");
    private static readonly MethodInfo? CamSpringArmMethod = AccessTools.Method(typeof(CameraController3), "SpringArm");
    private static readonly MethodInfo? CamHandleCustomizationHeadMethod = AccessTools.Method(typeof(CameraController3), "HandleCustomizationHead");
    private static readonly FieldInfo? GrabRayLineRendererField = AccessTools.Field(typeof(GrabRay), "lineRenderer");

    private static void UpdateDesktopCamera(CameraController3 camCtrl)
    {
        var human = camCtrl.human;
        var ragdoll = CamRagdollField?.GetValue(camCtrl) as Ragdoll ?? human?.ragdoll;
        if (human == null || ragdoll == null || camCtrl.gameCam == null)
            return;

        bool godMode = GodModeController.IsActiveFor(human);
        bool inMenu = DesktopMenuController.IsMenuDisplayed();
        float yaw = human.controls.cameraYawAngle;
        float rawPitch = human.controls.cameraPitchAngle;

        if (Options.firstPersonEnabled == 0)
        {
            CalculateDesktopFarCam(
                camCtrl,
                godMode,
                out yaw,
                out float pitch,
                out float camDist,
                out float minDist,
                out float fov,
                out float nearClip);

            camDist = Mathf.Max(camDist, minDist);
            Quaternion lookRot = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 forward = lookRot * Vector3.forward;

            float height = CameraController3.cameraHeight;
            if (!godMode)
            {
                float t = Mathf.Clamp01(
                    (Time.unscaledTime - camCtrl.narrowSpaceLastUpdate[NarrowSpaceTrigger.NarrowSpaceType.Ceiling]) / 0.5f);
                height = camCtrl.narrowSpaceCounter[NarrowSpaceTrigger.NarrowSpaceType.Ceiling] <= 0
                    ? Mathf.Lerp(0.6f, height, t)
                    : Mathf.Lerp(height, 0.6f, t);
            }

            Vector3 newPos = ragdoll.partBall.transform.position * 0.6f +
                             ragdoll.partHips.transform.position * 0.4f +
                             Vector3.up * height;

            bool lastValid = CamLastValidField?.GetValue(camCtrl) is true;
            float lastGroundY = CamLastGroundYField?.GetValue(camCtrl) is float g ? g : newPos.y;
            Vector3 lastTarget = CamLastTargetField?.GetValue(camCtrl) is Vector3 lt ? lt : newPos;

            if (godMode)
            {
                lastTarget = newPos;
                lastGroundY = newPos.y;
                lastValid = true;
            }
            else
            {
                Vector3 velocity = ragdoll.partBall.rigidbody.velocity * 0.6f +
                                   ragdoll.partHips.rigidbody.velocity * 0.4f;
                if (!lastValid)
                {
                    lastTarget = newPos;
                    lastGroundY = newPos.y;
                    lastValid = true;
                }

                newPos = camCtrl.StabilizeJump(ref lastGroundY, newPos, human.onGround, Time.unscaledDeltaTime);
                newPos = lastTarget = camCtrl.SmoothTargetFollow(
                    lastTarget, newPos, velocity, Time.unscaledDeltaTime);
            }

            CamLastValidField?.SetValue(camCtrl, lastValid);
            CamLastGroundYField?.SetValue(camCtrl, lastGroundY);
            CamLastTargetField?.SetValue(camCtrl, lastTarget);

            nearClip *= Mathf.Clamp(camCtrl.gameCam.transform.position.magnitude / 500f, 1f, 2f);
            camCtrl.gameCam.nearClipPlane = nearClip;

            float clampedFov = Mathf.Clamp(fov + CameraController3.fovAdjust, MinCameraFov, MaxCameraFov);
            if (!inMenu)
                camCtrl.gameCam.fieldOfView = clampedFov;

            camCtrl.wallOffset = godMode || camCtrl.ignoreWalls || Options.cameraCollisionEnabled == 0
                ? 10000f
                : CompensateForWalls3D(camCtrl, newPos, lookRot, camDist, minDist, clampedFov, nearClip);

            if (MenuSystem.instance != null && MenuSystem.instance.state == MenuSystemState.Inactive && camCtrl.prevOffset != -1f)
            {
                camDist = camCtrl.prevTargetOffset;
                camCtrl.offset = camCtrl.prevOffset;
                camCtrl.wallOffset = camCtrl.prevWallOffset;
                camCtrl.prevTargetOffset = -1f;
                camCtrl.prevOffset = -1f;
                camCtrl.prevWallOffset = -1f;
            }

            if (CamSpringArmMethod != null)
            {
                camCtrl.offset = (float)CamSpringArmMethod.Invoke(
                    camCtrl, new object[] { camCtrl.offset, camDist, camCtrl.wallOffset, Time.unscaledDeltaTime });
            }
            else
            {
                camCtrl.offset = Mathf.Min(camDist, camCtrl.wallOffset);
            }

            if (MenuSystem.instance != null && MenuSystem.instance.state == MenuSystemState.PauseMenu && camCtrl.prevOffset == -1f)
            {
                camCtrl.prevOffset = camCtrl.offset;
                camCtrl.prevTargetOffset = camDist;
                camCtrl.prevWallOffset = camCtrl.wallOffset;
            }

            Vector3 camPos = newPos - forward * camCtrl.offset;
            camCtrl.ApplyCamera(camPos, lookRot);
        }
        else
        {
            Quaternion lookRot = Quaternion.Euler(rawPitch, yaw, 0f);
            if (!inMenu)
                camCtrl.gameCam.fieldOfView = Mathf.Clamp(75f + CameraController3.fovAdjust, MinCameraFov, MaxCameraFov);

            if (Options.steadyCamera == 0 && ragdoll.firstPersonCam != null)
            {
                camCtrl.ApplyCamera(ragdoll.firstPersonCam.transform.position, lookRot);
            }
            else
            {
                Vector3 yawForward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                Vector3 pos = ragdoll.partBall.transform.position * 0.6f +
                              ragdoll.partHips.transform.position * 0.4f +
                              Vector3.up * (1f + Options.firstPersonVerticalOffset) +
                              yawForward * Options.firstPersonHorizontalOffset;
                camCtrl.ApplyCamera(pos, lookRot);
            }
        }

        // Always update customization head visibility so switching 1st-person -> 3rd-person restores it.
        CamHandleCustomizationHeadMethod?.Invoke(camCtrl, null);

        if (HumanVRController.instance != null)
        {
            DesktopMenuController.ResetCameraLocalPose(HumanVRController.instance.XROrigin?.Camera);
            HumanVRController.instance.AdjustMenuXROrigin();
            HumanVRController.instance.AdjustInGameXROrigin();
        }

        DisableGrabRay(camCtrl.leftRay);
        DisableGrabRay(camCtrl.rightRay);
    }

    /// <summary>
    ///     3D frustum near-plane corner raycast matching flat CameraController3.CompensateForWallsNearPlane,
    ///     safe for arbitrary pitch angles (unlike VR's XZ-only horizontal distance check).
    /// </summary>
    private static float CompensateForWalls3D(
        CameraController3 camCtrl,
        Vector3 targetPos,
        Quaternion lookRot,
        float desiredDist,
        float minDist,
        float fov,
        float nearClip)
    {
        Vector3 forward = lookRot * Vector3.forward;
        Vector3 right = lookRot * Vector3.right;
        Vector3 up = lookRot * Vector3.up;

        float halfH = nearClip * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
        float halfW = halfH * camCtrl.gameCam.aspect;
        float maxRayDist = Mathf.Max(0f, desiredDist - nearClip);
        float closest = maxRayDist;

        for (int sx = -1; sx <= 1; sx += 2)
        {
            for (int sy = -1; sy <= 1; sy += 2)
            {
                Vector3 origin = targetPos + right * (halfW * sx) + up * (halfH * sy);
                if (Physics.Raycast(origin, -forward, out RaycastHit hitInfo, closest, camCtrl.wallLayers, QueryTriggerInteraction.Ignore) &&
                    hitInfo.distance < closest)
                {
                    closest = hitInfo.distance;
                }
            }
        }

        if (Physics.Raycast(targetPos, -forward, out RaycastHit centerHit, closest, camCtrl.wallLayers, QueryTriggerInteraction.Ignore) &&
            centerHit.distance < closest)
        {
            closest = centerHit.distance;
        }

        return Mathf.Max(closest - 0.1f, minDist * 2f);
    }

    private static void CalculateDesktopFarCam(
        CameraController3 camCtrl,
        bool godMode,
        out float yaw,
        out float pitch,
        out float camDist,
        out float minDist,
        out float fov,
        out float nearClip)
    {
        var human = camCtrl.human;
        fov = 70f;
        nearClip = CamNearClipField?.GetValue(camCtrl) is float nc ? nc : 0.01f;
        yaw = human.controls.cameraYawAngle;
        float camPitchAngle = human.controls.cameraPitchAngle;
        CamPitchField?.SetValue(camCtrl, camPitchAngle);

        float rangeAction = CameraController3.farRangeAction > 0.1f ? CameraController3.farRangeAction : 3.5f;

        if (godMode)
        {
            pitch = Mathf.Clamp(camPitchAngle, DesktopInputController.MinPitch, DesktopInputController.MaxPitch);
            camDist = rangeAction;
            minDist = 0.025f;
            return;
        }

        float holdPhase = CamHoldPhaseField?.GetValue(camCtrl) is float hp ? hp : 0f;
        float standPhase = CamStandPhaseField?.GetValue(camCtrl) is float sp ? sp : 0f;

        float num = 0.5f + 0.5f * Mathf.InverseLerp(0f, 80f, Mathf.Abs(camPitchAngle));
        // VR's HumanControls.HandleInput has an upstream typo leaving controls.holding permanently false;
        // check human.hasGrabbed as well so holdPhase matches flat HFF.
        if (human.controls.holding || human.hasGrabbed)
        {
            holdPhase = Mathf.MoveTowards(
                holdPhase,
                1f,
                human.state == HumanState.Climb
                    ? 0f
                    : Time.fixedDeltaTime * Mathf.InverseLerp(0.5f, 0f, human.controls.walkSpeed));
        }
        else
        {
            holdPhase = Mathf.MoveTowards(holdPhase, 0f, Time.fixedDeltaTime / 0.5f);
        }

        num *= Mathf.Lerp(Mathf.InverseLerp(0.5f, 0f, human.controls.walkSpeed), 1f, holdPhase);
        standPhase = Mathf.MoveTowards(standPhase, num, Time.fixedDeltaTime);

        CamHoldPhaseField?.SetValue(camCtrl, holdPhase);
        CamStandPhaseField?.SetValue(camCtrl, standPhase);

        const float minPitch = -50f;
        const float maxPitch = 80f;
        float widePitch = camPitchAngle / 80f * 60f + 10f;
        float tightPitch = camPitchAngle / 80f * 20f + 10f;
        pitch = Mathf.Lerp(tightPitch, widePitch, standPhase);

        float farRange = camCtrl.farRange > 0.1f ? camCtrl.farRange : 5.5f;
        if (camCtrl.narrowSpaceCounter[NarrowSpaceTrigger.NarrowSpaceType.Walls] > 0)
            rangeAction = 0.5f;

        if (human.controls.leftGrab || human.controls.rightGrab)
            camDist = Options.LogMap(pitch, minPitch, 0f, maxPitch, rangeAction * 0.6f, rangeAction, (farRange + rangeAction) / 2f);
        else
            camDist = Options.LogMap(pitch, minPitch, 0f, maxPitch, rangeAction * 0.6f, rangeAction, farRange);

        fov = Mathf.Lerp(70f, 80f, Mathf.InverseLerp(0f, minPitch, pitch));
        minDist = 0.025f;
    }

    private static void DisableGrabRay(GrabRay? ray)
    {
        if (ray == null)
            return;

        if (GrabRayLineRendererField?.GetValue(ray) is LineRenderer lr && lr != null && lr.enabled)
            lr.enabled = false;
    }

    internal static class Patches
    {
        [HarmonyPatch(typeof(CameraController3), nameof(CameraController3.LateUpdate))]
        [HarmonyPrefix]
        private static bool UpdateDesktopCameraPatch(CameraController3 __instance)
        {
            if (!Plugin.IsBypassActive || __instance.human == null || !__instance.human.IsLocalPlayer)
                return true;

            UpdateDesktopCamera(__instance);
            return false;
        }
    }
}
