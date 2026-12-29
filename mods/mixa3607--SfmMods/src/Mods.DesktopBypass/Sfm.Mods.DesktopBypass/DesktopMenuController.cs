using System.Reflection;
using HarmonyLib;
using Multiplayer;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace Sfm.Mods.DesktopBypass;

/// <summary>
///     Bridges VR's world-space CurvedUI menu system to standard desktop mouse + keyboard interaction,
///     suppresses untracked VR hand/controller laser visuals, manages cursor lock state, and frames menus cleanly.
/// </summary>
internal static class DesktopMenuController
{
    internal const float MenuFov = 60f;
    private const float ScrollPixelsPerNotch = 120f;

    private static readonly FieldInfo? VrGameCameraField = AccessTools.Field(typeof(HumanVRController), "gameCamera");
    private static readonly FieldInfo? VrCameraControllerField = AccessTools.Field(typeof(HumanVRController), "cameraController");
    private static readonly FieldInfo? VrLeftHandModelField = AccessTools.Field(typeof(HumanVRController), "leftHandModel");
    private static readonly FieldInfo? VrRightHandModelField = AccessTools.Field(typeof(HumanVRController), "rightHandModel");
    private static readonly FieldInfo? VrLeftControllerModelField = AccessTools.Field(typeof(HumanVRController), "leftControllerModel");
    private static readonly FieldInfo? VrRightControllerModelField = AccessTools.Field(typeof(HumanVRController), "rightControllerModel");
    private static readonly FieldInfo? VrLeftGrabRayField = AccessTools.Field(typeof(HumanVRController), "leftGrabRay");
    private static readonly FieldInfo? VrRightGrabRayField = AccessTools.Field(typeof(HumanVRController), "rightGrabRay");
    private static readonly FieldInfo? VrLeftRayField = AccessTools.Field(typeof(HumanVRController), "leftRay");
    private static readonly FieldInfo? VrRightRayField = AccessTools.Field(typeof(HumanVRController), "rightRay");

    private static readonly FieldInfo? CurvedUiInstanceField = AccessTools.Field(typeof(CurvedUIInputModule), "instance");
    private static readonly FieldInfo? CurvedUiPointerOverrideField = AccessTools.Field(typeof(CurvedUIInputModule), "pointerTransformOverride");
    private static readonly FieldInfo? CurvedUiSubmitField = AccessTools.Field(typeof(CurvedUIInputModule), "submit");
    private static readonly FieldInfo? MenuUseMenuInputField = AccessTools.Field(typeof(MenuSystem), "useMenuInput");

    private static CurvedUIInputModule.CUIControlMethod? _savedControlMethod;
    private static bool? _lastCursorUnlocked;
    private static int _escapeConsumedFrame = -1;
    private static bool _inMouseHoverMove;

    internal static void Tick()
    {
        if (IsMenuDisplayed())
        {
            var cam = ResolveActiveCamera();
            if (cam != null)
            {
                ResetCameraLocalPose(cam);
                cam.fieldOfView = MenuFov;
            }
        }
        else if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null)
        {
            EventSystem.current.SetSelectedGameObject(null);
        }
    }

    internal static void RestoreOnDisable()
    {
        if (_savedControlMethod.HasValue && GetCurvedUiInstanceOrNull() != null)
            CurvedUIInputModule.ControlMethod = _savedControlMethod.Value;

        _savedControlMethod = null;
        _lastCursorUnlocked = null;
        _escapeConsumedFrame = -1;
        _inMouseHoverMove = false;
    }

    internal static bool IsMenuDisplayed()
    {
        if (MenuSystem.instance != null && MenuSystem.instance.state != MenuSystemState.Inactive)
            return true;

        return App.state == AppSate.ServerLoadLobby || App.state == AppSate.ClientLoadLobby;
    }

    internal static bool CanConsumeEscapeForPause()
    {
        if (Time.frameCount == _escapeConsumedFrame)
            return false;

        var menu = MenuSystem.instance;
        return menu == null || (menu.state == MenuSystemState.Inactive && menu.activeMenu == null);
    }

    internal static void MarkEscapeConsumed()
    {
        _escapeConsumedFrame = Time.frameCount;
    }

    internal static void ResetCameraLocalPose(Camera? cam)
    {
        if (cam == null)
            return;

        cam.transform.localPosition = Vector3.zero;
        cam.transform.localRotation = Quaternion.identity;
    }

    internal static GameCamera? ResolveGameCamera()
    {
        var vr = HumanVRController.instance;
        if (vr == null)
            return null;

        if (VrGameCameraField?.GetValue(vr) is GameCamera cached && cached != null)
            return cached;

        if (vr.XROrigin != null && vr.XROrigin.Camera != null)
            return vr.XROrigin.Camera.GetComponentInChildren<GameCamera>();

        if (VrCameraControllerField?.GetValue(vr) is CameraController3 camCtrl && camCtrl != null && camCtrl.gameCam != null)
            return camCtrl.gameCam.GetComponentInChildren<GameCamera>();

        return null;
    }

    internal static Camera? ResolveActiveCamera()
    {
        var vr = HumanVRController.instance;
        if (vr != null)
        {
            if (vr.XROrigin != null && vr.XROrigin.Camera != null)
                return vr.XROrigin.Camera;

            if (VrGameCameraField?.GetValue(vr) is GameCamera cached && cached != null && cached.gameCam != null)
                return cached.gameCam;

            if (VrCameraControllerField?.GetValue(vr) is CameraController3 camCtrl && camCtrl != null && camCtrl.gameCam != null)
                return camCtrl.gameCam;
        }

        return Camera.main;
    }

    private static CurvedUIInputModule? GetCurvedUiInstanceOrNull()
    {
        return CurvedUiInstanceField?.GetValue(null) as CurvedUIInputModule;
    }

    private static void DeactivateGameObjectField(object target, FieldInfo? field)
    {
        if (field?.GetValue(target) is GameObject go && go != null && go.activeSelf)
            go.SetActive(false);
    }

    private static void FrameMenuForDesktop(HumanVRController vr)
    {
        var menu = MenuSystem.instance;
        if (menu == null || vr.XROrigin == null || !IsMenuDisplayed())
            return;

        if (menu.state == MenuSystemState.Splash || menu.state == MenuSystemState.FallingToMenu)
            return;

        Transform menuTransform = menu.transform;
        Transform canvasRoot = menuTransform.parent != null ? menuTransform.parent : menuTransform;

        float dist = Mathf.Clamp(Plugin.MenuDistance.Value, 0.35f, 2.5f);
        var originPos = vr.XROrigin.transform.position;
        float eyeY = vr.XROrigin.CameraFloorOffsetObject != null
            ? vr.XROrigin.CameraFloorOffsetObject.transform.position.y
            : originPos.y;

        Vector3 targetPos = new Vector3(originPos.x, eyeY, originPos.z + dist);
        Vector3 targetScale = new Vector3(0.0005f, 0.0005f, 0.0005f);

        bool moved = (canvasRoot.position - targetPos).sqrMagnitude > 1e-8f ||
                     (canvasRoot.localScale - targetScale).sqrMagnitude > 1e-10f;
        if (moved)
        {
            canvasRoot.position = targetPos;
            canvasRoot.localScale = targetScale;
            // Game sets Physics.autoSyncTransforms = false and Time.timeScale = 0 on pause;
            // sync explicitly so CurvedUIRaycaster's MeshCollider matches the repositioned canvas.
            Physics.SyncTransforms();
        }

        vr.XROrigin.transform.rotation = menuTransform.rotation;

        var cam = vr.XROrigin.Camera;
        if (cam != null)
        {
            ResetCameraLocalPose(cam);
            cam.fieldOfView = MenuFov;
            menu.OverwriteCamera(cam);
        }
    }

    private static bool CanUseKeyboardMenuControls()
    {
        if (!IsMenuDisplayed() || Plugin.IsTypingText())
            return false;

        var menu = MenuSystem.instance;
        return menu != null && menu.activeMenu != null;
    }

    private static Vector3 ReadKeyboardMenuDirection()
    {
        if (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.W))
            return Vector3.up;
        if (Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.S))
            return Vector3.down;
        if (Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A))
            return Vector3.left;
        if (Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D))
            return Vector3.right;
        return Vector3.zero;
    }

    internal static class Patches
    {
        [HarmonyPatch(typeof(CurvedUIInputModule), nameof(CurvedUIInputModule.Process))]
        [HarmonyPrefix]
        private static bool EnsureMouseModeAndCamera(CurvedUIInputModule __instance)
        {
            if (!Plugin.IsBypassActive)
                return true;

            if (CurvedUIInputModule.ControlMethod != CurvedUIInputModule.CUIControlMethod.MOUSE)
            {
                _savedControlMethod ??= CurvedUIInputModule.ControlMethod;
                CurvedUIInputModule.ControlMethod = CurvedUIInputModule.CUIControlMethod.MOUSE;
            }

            Camera? cam = ResolveActiveCamera();
            if (cam == null)
                return false;

            if (__instance.EventCamera != cam)
                __instance.EventCamera = cam;

            if (MenuSystem.instance != null)
            {
                Canvas? canvas = MenuSystem.instance.GetComponentInParent<Canvas>();
                if (canvas != null && canvas.worldCamera != cam)
                    canvas.worldCamera = cam;
            }

            return true;
        }

        [HarmonyPatch(typeof(CurvedUIInputModule), "GetEventData")]
        [HarmonyPostfix]
        private static void PopulateMouseScroll(PointerInputModule.MouseButtonEventData __result)
        {
            if (!Plugin.IsBypassActive || __result?.buttonData == null)
                return;

            // PointerEventData.Reset() does not clear scrollDelta; always overwrite it each frame.
            __result.buttonData.scrollDelta = Mouse.current != null
                ? Mouse.current.scroll.ReadValue() / ScrollPixelsPerNotch
                : Vector2.zero;
        }

        [HarmonyPatch(typeof(CurvedUIInputModule), "ProcessMove")]
        [HarmonyPrefix]
        private static void BeginMouseHoverMove()
        {
            if (Plugin.IsBypassActive)
                _inMouseHoverMove = true;
        }

        [HarmonyPatch(typeof(CurvedUIInputModule), "ProcessMove")]
        [HarmonyFinalizer]
        private static void EndMouseHoverMove()
        {
            _inMouseHoverMove = false;
        }

        [HarmonyPatch(typeof(ListView), "ScrollToItem")]
        [HarmonyPrefix]
        private static bool SuppressCarouselAutoScrollOnHover()
        {
            // CurvedUIInputModule selects Buttons on pointer hover, which triggers ListView.OnSelect ->
            // ScrollToItem and causes an infinite slide loop on edge carousel items. Keep auto-scroll
            // for keyboard navigation and page buttons, but skip it during mouse hover.
            return !(Plugin.IsBypassActive && _inMouseHoverMove);
        }

        [HarmonyPatch(typeof(CurvedUIInputModule), "ProcessNavigation")]
        [HarmonyPrefix]
        private static void AllowKeyboardNavOverHoveredButton(PointerEventData eventData)
        {
            if (!Plugin.IsBypassActive || !CanUseKeyboardMenuControls() || eventData == null)
                return;

            // CurvedUIInputModule aborts keyboard navigation if mouse hover sits on a Button;
            // clear hover when a keyboard direction is actively pressed.
            if (ReadKeyboardMenuDirection() != Vector3.zero && eventData.hovered.Count > 0)
                eventData.hovered.Clear();
        }

        [HarmonyPatch(typeof(CurvedUIInputModule), "ActiveNavigationDirection")]
        [HarmonyPostfix]
        private static void AllowKeyboardMenuNavigation(ref Vector3 __result)
        {
            if (!Plugin.IsBypassActive || __result != Vector3.zero)
                return;

            if (!CanUseKeyboardMenuControls())
                return;

            __result = ReadKeyboardMenuDirection();
        }

        [HarmonyPatch(typeof(CurvedUIInputModule), "ProcessSubmit")]
        [HarmonyPostfix]
        private static void AllowKeyboardMenuSubmit(CurvedUIInputModule __instance)
        {
            if (!Plugin.IsBypassActive || !CanUseKeyboardMenuControls())
                return;

            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected == null || !selected.activeInHierarchy)
                return;

            var submitRef = CurvedUiSubmitField?.GetValue(__instance) as InputActionReference;
            bool alreadySubmitted = submitRef != null &&
                                    submitRef.action != null &&
                                    submitRef.action.WasPressedThisFrame();
            if (alreadySubmitted)
                return;

            if (Input.GetKeyDown(KeyCode.Return) ||
                Input.GetKeyDown(KeyCode.KeypadEnter) ||
                Input.GetKeyDown(KeyCode.Space))
            {
                ExecuteEvents.Execute(
                    selected,
                    new BaseEventData(EventSystem.current),
                    ExecuteEvents.submitHandler);
            }
        }

        [HarmonyPatch(typeof(MenuSystem), "Update")]
        [HarmonyPrefix]
        private static bool GuardEscapeDoubleTrigger()
        {
            // If Escape already opened the Pause/Lobby menu earlier in this same frame, skip
            // MenuSystem.Update for this frame so activeMenu.OnBack() cannot immediately close it.
            return !(Plugin.IsBypassActive && Time.frameCount == _escapeConsumedFrame);
        }

        [HarmonyPatch(typeof(MenuSystem), nameof(MenuSystem.HideMenus))]
        [HarmonyPrefix]
        private static void RecordEscapeOnMenuHide()
        {
            if (Plugin.IsBypassActive && Input.GetKeyDown(KeyCode.Escape))
                MarkEscapeConsumed();
        }

        [HarmonyPatch(typeof(MenuSystem), nameof(MenuSystem.ExitMenus))]
        [HarmonyPrefix]
        private static void RecordEscapeOnMenuExit()
        {
            if (Plugin.IsBypassActive && Input.GetKeyDown(KeyCode.Escape))
                MarkEscapeConsumed();
        }

        [HarmonyPatch(typeof(HumanVRController), "AdjustControllerPosition")]
        [HarmonyPrefix]
        private static bool SuppressVrControllerOverlay(HumanVRController __instance)
        {
            if (!Plugin.IsBypassActive)
                return true;

            var curvedUi = GetCurvedUiInstanceOrNull();
            if (curvedUi != null)
                CurvedUiPointerOverrideField?.SetValue(curvedUi, null);

            DeactivateGameObjectField(__instance, VrLeftHandModelField);
            DeactivateGameObjectField(__instance, VrRightHandModelField);
            DeactivateGameObjectField(__instance, VrLeftControllerModelField);
            DeactivateGameObjectField(__instance, VrRightControllerModelField);
            DeactivateGameObjectField(__instance, VrLeftGrabRayField);
            DeactivateGameObjectField(__instance, VrRightGrabRayField);

            if (VrLeftRayField?.GetValue(__instance) is GameObject leftRay && leftRay != null)
                __instance.ToggleRay(left: true, value: false);
            if (VrRightRayField?.GetValue(__instance) is GameObject rightRay && rightRay != null)
                __instance.ToggleRay(left: false, value: false);

            return false;
        }

        [HarmonyPatch(typeof(HumanVRController), nameof(HumanVRController.AdjustMenuXROrigin))]
        [HarmonyPostfix]
        private static void CenterMenuForDesktop(HumanVRController __instance)
        {
            if (Plugin.IsBypassActive)
                FrameMenuForDesktop(__instance);
        }

        [HarmonyPatch(typeof(CustomizationVRController), nameof(CustomizationVRController.AdjustMenuXROrigin))]
        [HarmonyPostfix]
        private static void CenterCustomizationMenuForDesktop(CustomizationVRController __instance)
        {
            if (Plugin.IsBypassActive)
                FrameMenuForDesktop(__instance);
        }

        [HarmonyPatch(typeof(MenuSystem), "BindCursor")]
        [HarmonyPrefix]
        private static bool ManageDesktopCursor(MenuSystem __instance)
        {
            if (!Plugin.IsBypassActive)
                return true;

            bool useMenuInput = MenuUseMenuInputField?.GetValue(__instance) is true;
            bool unlockCursor = !Application.isFocused || useMenuInput || !Plugin.IsGameplayActive();
            bool desiredBlocker = !unlockCursor;

            if (__instance.mouseBlocker != null && __instance.mouseBlocker.activeSelf != desiredBlocker)
                __instance.mouseBlocker.SetActive(desiredBlocker);

            if (_lastCursorUnlocked == unlockCursor &&
                Cursor.visible == unlockCursor &&
                Cursor.lockState == (unlockCursor ? CursorLockMode.None : CursorLockMode.Locked))
            {
                return false;
            }

            _lastCursorUnlocked = unlockCursor;
            if (unlockCursor)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            }
            else
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            return false;
        }
    }
}
