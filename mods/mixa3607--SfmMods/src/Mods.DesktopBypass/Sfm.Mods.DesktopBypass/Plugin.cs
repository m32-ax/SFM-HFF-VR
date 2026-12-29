using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.Mono;
using HarmonyLib;
using Multiplayer;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;

namespace Sfm.Mods.DesktopBypass;

/// <summary>
///     Allows launching, playing, and debugging Human Fall Flat VR on a flat desktop without a VR headset connected.
///     Backports flat mouse/keyboard controls, mouse/keyboard menu interaction, and a toggleable fly+noclip god mode.
///     Automatically stays dormant whenever an XR display device is active.
/// </summary>
[BepInPlugin(PluginInfo.Guid, PluginInfo.Name, PluginInfo.Version)]
public sealed class Plugin : BaseUnityPlugin
{
    private static readonly FieldInfo? GameCameraWarningBgField = AccessTools.Field(typeof(GameCamera), "warningBG");
    private static readonly FieldInfo? GameCameraWarningTextField = AccessTools.Field(typeof(GameCamera), "warningText");
    private static readonly MethodInfo? AppLeaveCustomizationMethod = AccessTools.Method(typeof(App), "LeaveCustomization");

    internal static ConfigEntry<bool> EnabledConfig { get; private set; } = null!;
    internal static ConfigEntry<bool> AutoDismissWarning { get; private set; } = null!;
    internal static ConfigEntry<bool> KeepUnityLogsEnabled { get; private set; } = null!;
    internal static ConfigEntry<float> MouseSensitivity { get; private set; } = null!;
    internal static ConfigEntry<bool> InvertMouseY { get; private set; } = null!;
    internal static ConfigEntry<float> MenuDistance { get; private set; } = null!;
    internal static ConfigEntry<KeyCode> ConfirmStartKey { get; private set; } = null!;
    internal static ConfigEntry<KeyCode> SkipStartupKey { get; private set; } = null!;
    internal static ConfigEntry<KeyCode> QuickLaunchLevelKey { get; private set; } = null!;
    internal static ConfigEntry<int> QuickLaunchLevelIndex { get; private set; } = null!;
    internal static ConfigEntry<KeyCode> GodModeKey { get; private set; } = null!;
    internal static ConfigEntry<float> GodModeFlySpeed { get; private set; } = null!;
    internal static ConfigEntry<float> GodModeBoostMultiplier { get; private set; } = null!;

    private Harmony? _harmony;
    private bool _wasBypassActive;

    internal static bool IsBypassActive => EnabledConfig.Value && !XRSettings.isDeviceActive;

    private void Awake()
    {
        EnabledConfig = Config.Bind("DesktopBypass", "Enabled", true,
            "Enable desktop no-headset bypass when no XR headset is connected.");
        AutoDismissWarning = Config.Bind("DesktopBypass", "AutoDismissWarning", false,
            "Automatically confirm the VR safety warning and startup press-any-key prompt.");
        KeepUnityLogsEnabled = Config.Bind("DesktopBypass", "KeepUnityLogsEnabled", true,
            "Prevent StartupExperienceController from disabling Debug.unityLogger.");
        MouseSensitivity = Config.Bind("Controls", "MouseSensitivity", 2.0f,
            "Mouse look sensitivity for desktop camera and aiming.");
        InvertMouseY = Config.Bind("Controls", "InvertMouseY", false,
            "Invert vertical mouse look axis.");
        MenuDistance = Config.Bind("Menu", "MenuDistance", 0.7f,
            "Distance in meters from the desktop camera to the world-space menu canvas.");

        GodModeKey = Config.Bind("GodMode", "ToggleKey", KeyCode.F,
            "Toggle fly + noclip god mode while playing a level.");
        GodModeFlySpeed = Config.Bind("GodMode", "FlySpeed", 10.0f,
            "Base movement speed in meters per second while flying in god mode.");
        GodModeBoostMultiplier = Config.Bind("GodMode", "BoostMultiplier", 3.0f,
            "Speed multiplier while holding Left Shift in god mode.");

        ConfirmStartKey = Config.Bind("Hotkeys", "ConfirmStartKey", KeyCode.Space,
            "Keyboard key mapped to VR (A) Start button on the safety warning screen.");
        SkipStartupKey = Config.Bind("Hotkeys", "SkipStartupKey", KeyCode.F8,
            "Skip the startup sequence directly into the Main Menu.");
        QuickLaunchLevelKey = Config.Bind("Hotkeys", "QuickLaunchLevelKey", KeyCode.F9,
            "Quick-launch the configured single-player level index from anywhere.");
        QuickLaunchLevelIndex = Config.Bind("Hotkeys", "QuickLaunchLevelIndex", 0,
            "Built-in level index launched by QuickLaunchLevelKey (0=Intro, 6=River, 11=Ice_merged).");

        _harmony = new Harmony(PluginInfo.Guid);
        _harmony.PatchAll(typeof(CoreBypassPatches));
        _harmony.PatchAll(typeof(DesktopMenuController.Patches));
        _harmony.PatchAll(typeof(DesktopInputController.Patches));
        _harmony.PatchAll(typeof(DesktopCameraController.Patches));
        _harmony.PatchAll(typeof(GodModeController.Patches));

        Logger.LogInfo($"{PluginInfo.Name} {PluginInfo.Version} loaded " +
                       $"(XRDeviceActive={XRSettings.isDeviceActive}, GodMode={GodModeKey.Value}, " +
                       $"Skip={SkipStartupKey.Value}, QuickLaunch={QuickLaunchLevelKey.Value})");
    }

    private void Update()
    {
        if (!IsBypassActive)
        {
            if (_wasBypassActive)
            {
                _wasBypassActive = false;
                GodModeController.DeactivateIfNeeded();
                DesktopMenuController.RestoreOnDisable();
            }

            return;
        }

        _wasBypassActive = true;

        if (KeepUnityLogsEnabled.Value && !Debug.unityLogger.logEnabled)
            Debug.unityLogger.logEnabled = true;

        // Clear headset-unfocused pause for both HumanVRController and CustomizationVRController.
        if (HumanVRController.instance != null)
            HumanVRController.instance.isPaused = false;

        DesktopMenuController.Tick();
        DesktopInputController.Tick();
        GodModeController.Tick(Logger);

        if (SkipStartupKey.Value != KeyCode.None && Input.GetKeyDown(SkipStartupKey.Value))
            SkipStartupToMainMenu();

        if (QuickLaunchLevelKey.Value != KeyCode.None && Input.GetKeyDown(QuickLaunchLevelKey.Value))
            QuickLaunchLevel(QuickLaunchLevelIndex.Value);
    }

    private void OnGUI()
    {
        if (!IsBypassActive)
            return;

        GodModeController.DrawHud();
    }

    private void OnDestroy()
    {
        GodModeController.DeactivateIfNeeded();
        DesktopMenuController.RestoreOnDisable();
        _harmony?.UnpatchSelf();
        _harmony = null;
    }

    internal static bool IsTypingText()
    {
        if (MenuSystem.keyboardState != KeyboardState.None || NetChat.typing)
            return true;

        var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (selected == null)
            return false;

        if (selected.TryGetComponent<InputField>(out var legacyInput) && legacyInput.isFocused)
            return true;

        return selected.TryGetComponent<TMP_InputField>(out var tmpInput) && tmpInput.isFocused;
    }

    internal static bool IsInPlayableWorld()
    {
        if (StartupExperienceController.instance != null)
            return false;

        if (Game.instance != null && Game.instance.state == GameState.PlayingLevel)
            return true;

        return (App.state == AppSate.ServerLobby || App.state == AppSate.ClientLobby) &&
               MultiplayerLobbyController.instance != null;
    }

    internal static bool IsGameplayActive()
    {
        if (!IsInPlayableWorld() || IsTypingText())
            return false;

        return MenuSystem.instance == null || MenuSystem.instance.state == MenuSystemState.Inactive;
    }

    internal static Vector2 ReadWasdAxes()
    {
        float forward = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
        float right = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
        return new Vector2(right, forward);
    }

    private void SkipStartupToMainMenu()
    {
        if (StartupExperienceController.instance == null ||
            StartupExperienceUI.instance == null ||
            Human.all.Count == 0)
        {
            return;
        }

        DismissStartupSequence();
        if (MenuSystem.instance != null)
            MenuSystem.instance.curvedUIDirty = true;

        HumanVRController.instance?.AdjustMenuXROrigin();
        Logger.LogInfo("DesktopBypass: skipped startup to Main Menu.");
    }

    private void QuickLaunchLevel(int levelIndex)
    {
        if (App.instance == null || App.InLoadingState || Game.instance == null || Game.instance.levels == null ||
            Game.instance.levels.Length == 0)
        {
            return;
        }

        if (App.state == AppSate.Customize)
            AppLeaveCustomizationMethod?.Invoke(App.instance, null);

        DismissStartupSequence();

        int clamped = Mathf.Clamp(levelIndex, 0, Game.instance.levels.Length - 1);
        App.instance.LaunchSinglePlayer((ulong)clamped, WorkshopItemSource.BuiltIn, 0, 0);
        Logger.LogInfo($"DesktopBypass: launching built-in level index {clamped}.");
    }

    private static void DismissStartupSequence()
    {
        GodModeController.DeactivateIfNeeded();
        Physics.gravity = new Vector3(0f, -9.81f, 0f);
        RenderSettings.fog = true;

        if (StartupExperienceController.instance != null &&
            StartupExperienceUI.instance != null &&
            Human.all.Count > 0)
        {
            StartupExperienceController.instance.SkipStartupExperience(null);
        }

        HideWarningOverlay();

        var cam = DesktopMenuController.ResolveActiveCamera();
        if (cam != null && cam.farClipPlane > 1000f)
            cam.farClipPlane = 300f;
    }

    private static void HideWarningOverlay()
    {
        var gc = DesktopMenuController.ResolveGameCamera();
        if (gc == null)
            return;

        gc.StopAllCoroutines();
        if (GameCameraWarningBgField?.GetValue(gc) is Image warningBg && warningBg != null)
            warningBg.gameObject.SetActive(false);
        if (GameCameraWarningTextField?.GetValue(gc) is TextMeshProUGUI warningText && warningText != null)
            warningText.gameObject.SetActive(false);
    }

    private static class CoreBypassPatches
    {
        [HarmonyPatch(typeof(StartupExperienceController), nameof(StartupExperienceController.Awake))]
        [HarmonyPostfix]
        private static void KeepLogsOnStartupAwake()
        {
            if (IsBypassActive && KeepUnityLogsEnabled.Value)
                Debug.unityLogger.logEnabled = true;
        }

        [HarmonyPatch(typeof(HumanVRController), "Update")]
        [HarmonyPostfix]
        private static void ClearHeadsetUnfocusedPause(HumanVRController __instance)
        {
            if (IsBypassActive)
                __instance.isPaused = false;
        }

        [HarmonyPatch(typeof(HumanVRController), nameof(HumanVRController.GetStartGame))]
        [HarmonyPostfix]
        private static void AllowKeyboardStart(ref bool __result)
        {
            if (!IsBypassActive || __result)
                return;

            if (AutoDismissWarning.Value ||
                (ConfirmStartKey.Value != KeyCode.None && Input.GetKey(ConfirmStartKey.Value)) ||
                Input.GetKey(KeyCode.Return))
            {
                __result = true;
            }
        }

        [HarmonyPatch(typeof(HumanVRController), nameof(HumanVRController.GetPause))]
        [HarmonyPostfix]
        private static void AllowEscapePause(ref bool __result)
        {
            if (!IsBypassActive || __result)
                return;

            if (DesktopMenuController.CanConsumeEscapeForPause() &&
                !IsTypingText() &&
                Input.GetKeyDown(KeyCode.Escape))
            {
                DesktopMenuController.MarkEscapeConsumed();
                __result = true;
            }
        }
    }
}
