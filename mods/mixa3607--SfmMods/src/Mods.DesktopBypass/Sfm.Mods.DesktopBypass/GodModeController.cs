using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using HumanAPI;
using UnityEngine;

namespace Sfm.Mods.DesktopBypass;

/// <summary>
///     Toggleable desktop debugging god mode (default hotkey: F):
///     enables 3D look-plane flight and full noclip while protecting the local ragdoll
///     from gravity, wall collisions, unconscious knockouts, drowning, and out-of-bounds respawns.
/// </summary>
internal static class GodModeController
{
    private static readonly FieldInfo? HumanFallTimerField = AccessTools.Field(typeof(Human), "fallTimer");
    private static readonly FieldInfo? HumanThisFrameHitField = AccessTools.Field(typeof(Human), "thisFrameHit");
    private static readonly FieldInfo? HumanLastFrameHitField = AccessTools.Field(typeof(Human), "lastFrameHit");
    private static readonly FieldInfo? HumanVelocitiesField = AccessTools.Field(typeof(Human), "velocities");
    private static readonly FieldInfo? MotionHumanField = AccessTools.Field(typeof(HumanMotion2), "human");

    private readonly struct SavedRigidbodyState
    {
        public readonly Rigidbody Body;
        public readonly bool IsKinematic;
        public readonly bool UseGravity;

        public SavedRigidbodyState(Rigidbody body)
        {
            Body = body;
            IsKinematic = body.isKinematic;
            UseGravity = body.useGravity;
        }
    }

    private readonly struct SavedColliderState
    {
        public readonly Collider Collider;
        public readonly bool IsTrigger;
        public readonly bool Enabled;

        public SavedColliderState(Collider collider)
        {
            Collider = collider;
            IsTrigger = collider.isTrigger;
            Enabled = collider.enabled;
        }
    }

    private static readonly List<SavedRigidbodyState> SavedBodies = new();
    private static readonly List<SavedColliderState> SavedColliders = new();

    private static Human? _activeHuman;
    private static GUIStyle? _hudStyle;

    internal static bool IsActiveFor(HumanBase? human)
    {
        return _activeHuman != null && human != null && ReferenceEquals(_activeHuman, human);
    }

    internal static void Tick(ManualLogSource logger)
    {
        // Use ReferenceEquals on the outer guard so Unity-destroyed _activeHuman still cleans up cached lists.
        if (!ReferenceEquals(_activeHuman, null) || SavedBodies.Count > 0 || SavedColliders.Count > 0)
        {
            bool stillInWorld = Plugin.IsInPlayableWorld() ||
                                (Game.instance != null && Game.instance.state == GameState.Paused);
            bool invalidState = _activeHuman == null ||
                                !_activeHuman.gameObject.activeInHierarchy ||
                                !stillInWorld;
            if (invalidState)
            {
                DeactivateIfNeeded();
                return;
            }
        }

        if (Plugin.GodModeKey.Value != KeyCode.None &&
            Plugin.IsGameplayActive() &&
            Input.GetKeyDown(Plugin.GodModeKey.Value))
        {
            if (_activeHuman != null)
            {
                DeactivateIfNeeded();
                logger.LogInfo("DesktopBypass: God Mode OFF.");
            }
            else
            {
                var local = Human.Localplayer;
                if (local != null)
                {
                    Activate(local);
                    logger.LogInfo("DesktopBypass: God Mode ON (fly + noclip).");
                }
            }
        }

        if (_activeHuman != null && Plugin.IsGameplayActive())
            UpdateFlight(_activeHuman);
    }

    internal static void DeactivateIfNeeded()
    {
        if (ReferenceEquals(_activeHuman, null) && SavedBodies.Count == 0 && SavedColliders.Count == 0)
            return;

        var human = _activeHuman;
        _activeHuman = null;

        for (int i = 0; i < SavedColliders.Count; i++)
        {
            var entry = SavedColliders[i];
            if (entry.Collider == null)
                continue;

            entry.Collider.enabled = entry.Enabled;
            if (entry.Collider is not MeshCollider mc || mc.convex)
                entry.Collider.isTrigger = entry.IsTrigger;
        }

        SavedColliders.Clear();

        for (int i = 0; i < SavedBodies.Count; i++)
        {
            var entry = SavedBodies[i];
            if (entry.Body == null)
                continue;

            entry.Body.useGravity = entry.UseGravity;
            entry.Body.isKinematic = entry.IsKinematic;
            if (!entry.Body.isKinematic)
            {
                entry.Body.velocity = Vector3.zero;
                entry.Body.angularVelocity = Vector3.zero;
            }
        }

        SavedBodies.Clear();

        if (human != null)
        {
            ClearHitAndFallState(human);
            human.skipLimiting = true;
            if (HumanVelocitiesField?.GetValue(human) is Vector3[] velocities)
                Array.Clear(velocities, 0, velocities.Length);
        }
    }

    internal static void DrawHud()
    {
        if (_activeHuman == null || !Plugin.IsGameplayActive())
            return;

        _hudStyle ??= new GUIStyle(GUI.skin.box)
        {
            fontSize = 14,
            alignment = TextAnchor.MiddleLeft,
            normal = { textColor = new Color(0.75f, 1f, 0.75f, 1f) }
        };

        string label = $"GOD MODE [{Plugin.GodModeKey.Value}]  WASD: Fly (look plane) | Space/Ctrl: Up/Down | Shift: Fast";
        GUI.Box(new Rect(14f, 14f, 520f, 28f), label, _hudStyle);
    }

    private static void ClearHitAndFallState(Human human)
    {
        HumanFallTimerField?.SetValue(human, 0f);
        HumanThisFrameHitField?.SetValue(human, 0f);
        HumanLastFrameHitField?.SetValue(human, 0f);
        human.unconsciousTime = 0f;
        human.state = HumanState.Idle;
    }

    private static void Activate(Human human)
    {
        DeactivateIfNeeded();

        human.ReleaseGrab();
        ClearHitAndFallState(human);

        var colliders = human.GetComponentsInChildren<Collider>(includeInactive: true);
        for (int i = 0; i < colliders.Length; i++)
        {
            var col = colliders[i];
            if (col == null)
                continue;

            SavedColliders.Add(new SavedColliderState(col));
            if (col is MeshCollider mc && !mc.convex)
                col.enabled = false;
            else
                col.isTrigger = true;
        }

        var bodies = human.rigidbodies ?? human.GetComponentsInChildren<Rigidbody>(includeInactive: true);
        for (int i = 0; i < bodies.Length; i++)
        {
            var rb = bodies[i];
            if (rb == null)
                continue;

            SavedBodies.Add(new SavedRigidbodyState(rb));
            if (!rb.isKinematic)
            {
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            rb.useGravity = false;
            rb.isKinematic = true;
        }

        _activeHuman = human;
    }

    private static void UpdateFlight(Human human)
    {
        if (human.controls == null)
            return;

        Vector2 axes = Plugin.ReadWasdAxes();
        float verticalInput = (Input.GetKey(KeyCode.Space) ? 1f : 0f) -
                              (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.C) ? 1f : 0f);

        // Move in the full 3D plane defined by the camera look direction (pitch + yaw).
        Quaternion lookRot = Quaternion.Euler(human.controls.cameraPitchAngle, human.controls.cameraYawAngle, 0f);
        Vector3 moveDir = lookRot * Vector3.forward * axes.y +
                          lookRot * Vector3.right * axes.x +
                          Vector3.up * verticalInput;

        if (moveDir.sqrMagnitude < 0.0001f)
            return;

        if (moveDir.sqrMagnitude > 1f)
            moveDir.Normalize();

        float speed = Mathf.Max(0.5f, Plugin.GodModeFlySpeed.Value);
        if (Input.GetKey(KeyCode.LeftShift))
            speed *= Mathf.Max(1f, Plugin.GodModeBoostMultiplier.Value);

        human.transform.position += moveDir * (speed * Time.unscaledDeltaTime);
    }

    internal static class Patches
    {
        [HarmonyPatch(typeof(Game), nameof(Game.Fall))]
        [HarmonyPrefix]
        private static bool PreventFallRespawn(HumanBase humanBase)
        {
            return !(Plugin.IsBypassActive && IsActiveFor(humanBase));
        }

        [HarmonyPatch(typeof(Game), nameof(Game.Drown))]
        [HarmonyPrefix]
        private static bool PreventDrowning(Human human)
        {
            return !(Plugin.IsBypassActive && IsActiveFor(human));
        }

        [HarmonyPatch(typeof(Game), nameof(Game.Respawn))]
        [HarmonyPrefix]
        private static void DeactivateBeforeRespawn(Human human)
        {
            if (IsActiveFor(human))
                DeactivateIfNeeded();
        }

        [HarmonyPatch(typeof(Game), nameof(Game.UnloadLevel))]
        [HarmonyPrefix]
        private static void DeactivateBeforeUnload()
        {
            DeactivateIfNeeded();
        }

        [HarmonyPatch(typeof(Game), nameof(Game.BeforeLoad))]
        [HarmonyPrefix]
        private static void DeactivateBeforeLoad()
        {
            DeactivateIfNeeded();
        }

        [HarmonyPatch(typeof(Human), nameof(Human.MakeUnconscious), new Type[0])]
        [HarmonyPrefix]
        private static bool PreventUnconsciousDefault(Human __instance)
        {
            return !(Plugin.IsBypassActive && IsActiveFor(__instance));
        }

        [HarmonyPatch(typeof(Human), nameof(Human.MakeUnconscious), new[] { typeof(float) })]
        [HarmonyPrefix]
        private static bool PreventUnconsciousTimed(Human __instance)
        {
            return !(Plugin.IsBypassActive && IsActiveFor(__instance));
        }

        [HarmonyPatch(typeof(HumanMotion2), nameof(HumanMotion2.OnFixedUpdate))]
        [HarmonyPrefix]
        private static bool SkipRagdollForcesInGodMode(HumanMotion2 __instance)
        {
            if (!Plugin.IsBypassActive)
                return true;

            var human = MotionHumanField?.GetValue(__instance) as Human;
            return !IsActiveFor(human);
        }

        [HarmonyPatch(typeof(Human), "FixedUpdate")]
        [HarmonyPrefix]
        private static void KeepGodModeClean(Human __instance)
        {
            if (!Plugin.IsBypassActive || !IsActiveFor(__instance))
                return;

            ClearHitAndFallState(__instance);
            __instance.skipLimiting = true;
        }
    }
}
