using System.Collections;
using System.Reflection;
using HarmonyLib;
using Lab42;
using Multiplayer;
using Sfm.FlatBridge.VR.Levels;
using Sfm.FlatBridge.VR.Steam;
using UnityEngine;

namespace Sfm.FlatBridge.VR.Crossplay;

internal static class CrossplayPatches
{
    private static readonly FieldInfo NetGameStateLockField =
        AccessTools.Field(typeof(NetGame), "stateLock");
    private static readonly MethodInfo SetMultiplayerLobbyIdMethod =
        AccessTools.Method(typeof(NetGame), "SetMultiplayerLobbyID", new[] { typeof(string) });
    private static readonly MethodInfo OnReceiveChatClientMethod =
        AccessTools.Method(typeof(NetGame), "OnReceiveChatClient", new[] { typeof(NetStream) });
    private static readonly MethodInfo AppEnterLobbyMethod =
        AccessTools.Method(typeof(App), "EnterLobby", new[] { typeof(bool), typeof(Action) });
    private static readonly MethodInfo AppExitLobbyMethod =
        AccessTools.Method(typeof(App), "ExitLobby", new[] { typeof(bool) });

    private static ulong? _pendingLobbySwitchId;
    private static int _lobbySwitchGeneration;
    private static bool _isSwitchingLobby;

    private static void CancelPendingLobbySwitch()
    {
        _pendingLobbySwitchId = null;
        _lobbySwitchGeneration++;
        _isSwitchingLobby = false;
    }

    internal static void ResetLocalLevelState()
    {
        CancelPendingLobbySwitch();
        NetStreamSafetyPatches.ResetFailureTracking();
        if (NetGame.instance != null && !App.InLoadingState)
            NetGame.instance.ignoreDeltasMask &= ~2u;
        FlatLevelPatches.ClearRepackedOfficialFlag();
        CrossplayMenuPatches.ReleaseRetainedLobbyThumb();
        FlatLevelLoader.ClearPendingScenePath();
        SteamWorkshopPatches.CancelActiveDownload(invokeNullCallback: false);
    }

    private static void SanitizeNativeVrLobbyState(bool resetFromFlatSession)
    {
        if (resetFromFlatSession)
            Game.multiplayerLobbyLevel = Options.multiplayerLobbyLevelStore;

        var invalidBuiltIn = Game.multiplayerLobbyLevel >= FlatLevelCatalog.VrBuiltInLobbyCount &&
                             Game.multiplayerLobbyLevel < FlatLevelCatalog.BuiltInLobbyMaxId;
        if (invalidBuiltIn || (resetFromFlatSession && Game.multiplayerLobbyLevel >= FlatLevelCatalog.BuiltInLobbyMaxId))
            Game.multiplayerLobbyLevel = 0UL;

        // VR always hosts its native default "Lobby" scene; never leak a Flat/seasonal/empty lobbyLevel.
        NetGame.lobbyLevel = "Lobby";
    }

    // --- Lifecycle resets: keep VR host & VR<->VR 100% native ---

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.HostGame))]
    [HarmonyPrefix]
    private static void ResetOnHostGame()
    {
        ResetLocalLevelState();
        CrossplaySession.Reset("HostGame");
        FlatLevelCatalog.ClearAllStaleFlatCatalogs(WorkshopRepository.instance);
        SanitizeNativeVrLobbyState(resetFromFlatSession: false);
    }

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.JoinGame))]
    [HarmonyPrefix]
    private static void ClearContextOnJoinGame()
    {
        ResetLocalLevelState();
        CrossplaySession.ClearDisconnectContext();
        FlatLevelCatalog.ClearAllStaleFlatCatalogs(WorkshopRepository.instance);
    }

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.DestroyEverything))]
    [HarmonyPostfix]
    private static void ResetOnDestroyEverything()
    {
        var wasFlat = CrossplaySession.IsFlat;
        ResetLocalLevelState();
        CrossplaySession.Reset("DestroyEverything", preserveDisconnectContext: true);
        if (wasFlat)
            SanitizeNativeVrLobbyState(resetFromFlatSession: true);
    }

    // --- 1. Helo auto-negotiation (netCode 18 -> VrNative, netCode 33 -> FlatVanilla / FlatWithVrHands) ---

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.OnHelo))]
    [HarmonyPrefix]
    private static bool NegotiateHelo(NetGame __instance, object serverConnection, NetStream stream)
    {
        if (!Plugin.Settings.CrossplayEnabled.Value)
            return true;

        try
        {
            var savedPos = stream.position;
            var serverNetCode = stream.ReadNetId();
            var serverVersion = stream.ReadString();
            var isServerFull = stream.ReadBool();

            if (isServerFull)
            {
                stream.Seek(savedPos);
                return true;
            }

            if (serverNetCode == VersionDisplay.netCode)
            {
                CrossplaySession.Reset($"VR server Helo netCode={serverNetCode}");
                stream.Seek(savedPos);
                return true;
            }

            if (serverNetCode != CrossplaySession.FlatNetCode)
            {
                Plugin.Log.LogWarning($"[FlatBridge.Crossplay] Unknown server netCode={serverNetCode} (version='{serverVersion}'); passing to vanilla OnHelo.");
                stream.Seek(savedPos);
                return true;
            }

            var serverSupportsVrHands = !string.IsNullOrEmpty(serverVersion)
                && serverVersion.IndexOf(CrossplaySession.VrHandsCapabilityTag, StringComparison.OrdinalIgnoreCase) >= 0;

            if (serverSupportsVrHands)
                CrossplaySession.EnterFlatWithVrHands(serverVersion);
            else
                CrossplaySession.EnterFlatVanilla(serverVersion);

            var stateLock = NetGameStateLockField.GetValue(null);
            lock (stateLock)
            {
                NetGame.isClient = true;
                NetGame.isNetStarted = true;
                NetGame.isNetStarting = false;
            }

            __instance.local = new NetHost(null, __instance.transport.GetMyName())
            {
                isLocal = true,
                isReady = false
            };
            __instance.allclients.Add(__instance.local);

            __instance.server = new NetHost(serverConnection, NetMsgId.Helo.ToString())
            {
                isLocal = false,
                hostId = 0u,
                isReady = false
            };

            __instance.local.hostId = stream.ReadNetId();
            __instance.server.name = stream.ReadString();
            var rawLobbyLevel = stream.ReadString();
            var multiplayerLobbyId = stream.ReadString();
            SetMultiplayerLobbyIdMethod.Invoke(__instance, new object[] { multiplayerLobbyId });
            // Flat keeps NetGame.lobbyLevel as legacy "Lobby" and resolves built-in lobbies from Game.multiplayerLobbyLevel.
            NetGame.lobbyLevel = ulong.TryParse(multiplayerLobbyId, out _)
                ? FlatLevelCatalog.ResolveAuthoritativeFlatLobbyName(rawLobbyLevel, Game.multiplayerLobbyLevel)
                : rawLobbyLevel;
            __instance.transport.LobbyConnectedFixup();

            Plugin.Log.LogInfo(
                $"[FlatBridge.Crossplay] Flat Helo accepted (mode={CrossplaySession.Mode}): " +
                $"server='{__instance.server.name}', lobby='{NetGame.lobbyLevel}' (raw='{rawLobbyLevel}', lobbyId='{multiplayerLobbyId}').");

            var replyVersion = serverSupportsVrHands
                ? VersionDisplay.fullVersion + CrossplaySession.VrHandsCapabilityTag
                : VersionDisplay.fullVersion;

            var reply = NetGame.BeginMessage(NetMsgId.Helo);
            try
            {
                reply.WriteNetId(CrossplaySession.FlatNetCode);
                reply.Write(replyVersion);
                reply.Write(__instance.local.name);
                __instance.SendReliableToServer(reply);
            }
            finally
            {
                reply?.Release();
            }

            HumanAnalytics.instance.BeginMultiplayer(host: false);
            __instance.StopLocalGame();
            __instance.AddLocalPlayer();
            if (__instance.transport.IsRelayed(__instance.server))
                App.instance.OnRelayConnection(__instance.server);

            return false;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[FlatBridge.Crossplay] Exception in NegotiateHelo: {ex}");
            throw;
        }
    }

    // --- 2. NetBody quantization range & bit width (Flat: 500f / 18 bits; VR: 255f / 17 bits) ---

    [HarmonyPatch(typeof(NetBody), nameof(NetBody.Start))]
    [HarmonyPrefix]
    private static void AlignNetBodyDefaultsForFlat(NetBody __instance, bool ___isStarted)
    {
        if (!CrossplaySession.IsFlat || ___isStarted)
            return;

        __instance.posRange = CrossplaySession.FlatNetBodyPosRange;
        __instance.posfull = CrossplaySession.FlatNetBodyPosFull;
    }

    // --- 3. Chat & Achievement wire framing ---

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.OnClientReceive))]
    [HarmonyPrefix]
    private static bool InterceptFlatPrefixedMessages(NetGame __instance, NetStream stream)
    {
        if (!CrossplaySession.IsFlat || !NetGame.isClient)
            return true;

        var savedPos = stream.position;
        var msgId = stream.ReadMsgId();
        switch (msgId)
        {
            case NetMsgId.Chat:
                OnReceiveChatClientMethod.Invoke(__instance, new object[] { stream });
                return false;
            case NetMsgId.Achievement:
                if (CrossplaySession.HasServerVrHands)
                {
                    stream.Seek(savedPos);
                    return true;
                }
                __instance.OnUnlockAchievementClient(stream);
                return false;
            default:
                stream.Seek(savedPos);
                return true;
        }
    }

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.SendVoice))]
    [HarmonyPrefix]
    private static bool SuppressVrVoiceToFlat()
    {
        return !CrossplaySession.IsFlat;
    }

    [HarmonyPatch(typeof(NetGame), nameof(NetGame.SendChatMessage))]
    [HarmonyPrefix]
    private static bool SendFlatChat(NetGame __instance, string msg)
    {
        if (!CrossplaySession.IsFlat || !NetGame.isClient)
            return true;

        FlatWireCodec.SendFlatChatMessage(__instance, msg);
        return false;
    }

    // --- 4. Skins ---

    [HarmonyPatch(typeof(NetGame), "OnAddPlayerClient")]
    [HarmonyPrefix]
    private static bool HandleFlatAddPlayerClient(NetGame __instance, NetStream stream)
    {
        if (!CrossplaySession.IsFlat)
            return true;

        try
        {
            for (var playerNetId = stream.ReadNetId(); playerNetId != 0; playerNetId = stream.ReadNetId())
            {
                var hostId = stream.ReadNetId();
                var localCoopIndex = stream.ReadNetId();
                var skinUserId = stream.ReadString();
                var skinCrc = stream.ReadArray(8);
                var netHost = __instance.FindAnyHost(hostId);
                if (netHost == null || !netHost.isReady)
                    continue;

                var isLocal = __instance.local != null && hostId == __instance.local.hostId;
                var netPlayer = NetPlayer.SpawnPlayer(playerNetId, netHost, isLocal, skinUserId, localCoopIndex, skinCrc);
                __instance.players.Add(netPlayer);
                netPlayer.StartNetwork();
                App.instance.OnClientCountChanged();

                Plugin.LogVerbose($"[FlatBridge.Crossplay] Spawned player netId={playerNetId}, hostId={hostId}, isLocal={isLocal}, skinUserId='{skinUserId}'.");

                if (netPlayer.skin == null)
                    FlatWireCodec.SendFlatRequestSkin(__instance, localCoopIndex, skinUserId);
            }

            return false;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[FlatBridge.Crossplay] Exception in HandleFlatAddPlayerClient: {ex}");
            throw;
        }
    }

    [HarmonyPatch(typeof(NetGame), "OnRequestSkinClient")]
    [HarmonyPrefix]
    private static bool HandleFlatRequestSkinClient(NetGame __instance, NetStream netStream)
    {
        if (!CrossplaySession.IsFlat)
            return true;

        var localCoopIndex = netStream.ReadNetId();
        FlatWireCodec.SendFlatLocalSkin(__instance, localCoopIndex);
        return false;
    }

    [HarmonyPatch(typeof(NetGame), "OnReceiveSkin")]
    [HarmonyPrefix]
    private static bool HandleFlatReceiveSkin(NetGame __instance, NetStream stream)
    {
        if (!CrossplaySession.IsFlat || !NetGame.isClient)
            return true;

        FlatWireCodec.HandleFlatReceiveSkin(__instance, stream);
        return false;
    }

    // --- 5. OnLoadLevel & ServerLoadLobby ---

    [HarmonyPatch(typeof(NetGame), "OnLoadLevel")]
    [HarmonyPrefix]
    private static bool HandleFlatLoadLevel(NetGame __instance, NetStream stream)
    {
        if (!NetGame.isClient || CrossplaySession.DisconnectPending)
            return false;

        if (!CrossplaySession.IsFlat)
            return true;

        try
        {
            var isLobbySwitch = stream.ReadBool();
            if (!isLobbySwitch)
            {
                __instance.currentLevel = stream.ReadUInt32(4, 32);
                __instance.currentLevelStarted = stream.ReadBool();
                __instance.currentLevelHash = stream.ReadUInt32(32);
                __instance.currentLevelType = (WorkshopItemSource)stream.ReadByte();
                NetGame.currentLevelInstanceID = (byte)stream.ReadUInt32(4);

                Plugin.LogVerbose($"[FlatBridge.Crossplay] Flat LoadLevel: level={__instance.currentLevel}, type={__instance.currentLevelType}, started={__instance.currentLevelStarted}, hash={__instance.currentLevelHash}.");

                if (__instance.currentLevelStarted)
                {
                    CancelPendingLobbySwitch();
                    if (!FlatLevelLoader.CanLoadFlatLevel(__instance.currentLevelType, __instance.currentLevel, out var missingReason))
                    {
                        FlatLevelPatches.DisconnectWithError("Crossplay Level Missing", missingReason);
                        return false;
                    }
                }
                else if (_isSwitchingLobby)
                {
                    // Host updated selected lobby level while we are mid-Empty transition into the new lobby;
                    // let the new lobby load finish and bind the updated level on MultiplayerLobbyMenu.OnGotFocus.
                    return false;
                }

                Physics.simulationMode = SimulationMode.Script;
                App.instance.OnRequestLoadLevel(__instance.currentLevel, __instance.currentLevelType, __instance.currentLevelStarted, __instance.currentLevelHash);
                if (!NetGame.isClient)
                    return false;

                var ack = NetGame.BeginMessage(NetMsgId.LoadLevel);
                try
                {
                    ack.Write((uint)__instance.currentLevel, 4, 32);
                    __instance.SendReliableToServer(ack);
                }
                finally
                {
                    ack?.Release();
                }
                return false;
            }

            var hi = (ulong)stream.ReadUInt32(4, 32);
            var lo = (ulong)stream.ReadUInt32(4, 32);
            _ = stream.ReadUInt32(32);
            var targetLobbyId = (hi << 32) | lo;
            ScheduleOrExecuteFlatLobbySwitch(targetLobbyId);
            return false;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[FlatBridge.Crossplay] Exception in HandleFlatLoadLevel: {ex}");
            throw;
        }
    }

    private static void ScheduleOrExecuteFlatLobbySwitch(ulong targetLobbyId)
    {
        var app = App.instance;
        if (app == null || AppEnterLobbyMethod == null)
        {
            FlatLevelPatches.DisconnectWithError(
                "Crossplay Lobby Error",
                "Internal error: App.EnterLobby is unavailable while switching Flat lobbies.");
            return;
        }

        var isWorkshopLobby = targetLobbyId >= FlatLevelCatalog.BuiltInLobbyMaxId;
        var resolvedLobby = isWorkshopLobby ? string.Empty : FlatLevelCatalog.ResolveFlatBuiltInLobbyName(targetLobbyId);
        if (!isWorkshopLobby && string.IsNullOrEmpty(resolvedLobby))
        {
            FlatLevelPatches.DisconnectWithError(
                "Crossplay Lobby Missing",
                FlatLevelLoader.FormatRepackHint($"Host switched to unsupported Flat lobby (#{targetLobbyId})."));
            return;
        }

        if (!FlatLevelLoader.CanLoadFlatLobby(resolvedLobby ?? string.Empty, targetLobbyId, out var missingLobbyReason))
        {
            FlatLevelPatches.DisconnectWithError("Crossplay Lobby Missing", missingLobbyReason);
            return;
        }

        if (_isSwitchingLobby)
        {
            // Already unloading into Empty; simply update the target lobby that SwitchFlatLobbyCoroutine will enter.
            Game.multiplayerLobbyLevel = targetLobbyId;
            NetGame.lobbyLevel = resolvedLobby ?? string.Empty;
            Plugin.LogVerbose($"[FlatBridge.Crossplay] Updated in-flight Flat lobby switch target to #{targetLobbyId} ('{NetGame.lobbyLevel}').");
            return;
        }

        if (App.state == AppSate.ClientLoadLobby || App.state == AppSate.ClientLoadLevel)
        {
            _pendingLobbySwitchId = targetLobbyId;
            Plugin.LogVerbose($"[FlatBridge.Crossplay] Deferring Flat ServerLoadLobby #{targetLobbyId} until {App.state} finishes.");
            // Avoid clobbering a pending disconnect/invite callback already queued on App.queueAfterLevelLoad.
            if (!FlatLevelPatches.HasAppQueueAfterLevelLoad(app))
            {
                FlatLevelPatches.TrySetAppQueueAfterLevelLoad(app, () =>
                {
                    if (App.instance != null)
                        App.instance.StartCoroutine(ExecuteDeferredLobbySwitchNextFrame());
                });
            }
            return;
        }

        ExecuteFlatLobbySwitch(app, targetLobbyId, resolvedLobby ?? string.Empty);
    }

    private static IEnumerator ExecuteDeferredLobbySwitchNextFrame()
    {
        yield return null;
        var pending = _pendingLobbySwitchId;
        _pendingLobbySwitchId = null;
        if (!pending.HasValue || !CrossplaySession.IsFlat || !NetGame.isClient || CrossplaySession.DisconnectPending)
            yield break;

        ScheduleOrExecuteFlatLobbySwitch(pending.Value);
    }

    private static void ExecuteFlatLobbySwitch(App app, ulong targetLobbyId, string resolvedLobby)
    {
        Game.multiplayerLobbyLevel = targetLobbyId;
        NetGame.lobbyLevel = resolvedLobby;
        var generation = ++_lobbySwitchGeneration;
        _isSwitchingLobby = true;
        Plugin.Log.LogInfo($"[FlatBridge.Crossplay] Switching to Flat lobby #{targetLobbyId} ('{resolvedLobby}').");

        // Suspend deltas and mark existing scene NetScopes exiting immediately so stale deltas from the
        // previous lobby cannot be applied to the incoming lobby's NetScene (which shares netId=0).
        app.SuspendDeltasForLoad();
        for (var i = 0; i < NetScope.all.Count; i++)
        {
            var scope = NetScope.all[i];
            if (scope != null && scope is not NetPlayer)
                scope.exitingLevel = true;
        }

        if (App.state == AppSate.ClientLobby)
            AppExitLobbyMethod?.Invoke(app, new object[] { false });
        else if (App.state == AppSate.ClientPlayLevel || App.state == AppSate.ClientWaitServerLoad)
            FlatLevelPatches.InvokeAppExitGame(app);

        app.StartCoroutine(SwitchFlatLobbyCoroutine(app, generation));
    }

    private static IEnumerator SwitchFlatLobbyCoroutine(App app, int generation)
    {
        // Fully unload the old lobby scene into Empty before mounting the next lobby AssetBundle.
        var emptyOp = SceneLoadHelper.LoadSceneAsync("Empty");
        if (emptyOp != null)
        {
            while (!emptyOp.isDone)
                yield return null;
        }
        yield return null;

        if (generation != _lobbySwitchGeneration ||
            !CrossplaySession.IsFlat ||
            !NetGame.isClient ||
            !App.isClient ||
            CrossplaySession.DisconnectPending ||
            app == null ||
            App.state == AppSate.ClientLoadLevel ||
            App.state == AppSate.ClientLoadLobby)
        {
            if (generation == _lobbySwitchGeneration)
            {
                _isSwitchingLobby = false;
                if (NetGame.instance != null && !App.InLoadingState)
                    NetGame.instance.ignoreDeltasMask &= ~2u;
            }
            yield break;
        }

        _isSwitchingLobby = false;
        Action onLobbySwitched = () =>
        {
            FlatLevelPatches.ClearLoadingCurtain(hideDialogOverlay: true);
            if (MenuCameraEffects.instance != null)
            {
                if (MenuSystem.instance != null && MenuSystem.instance.activeMenu is MultiplayerLobbyMenu)
                    MenuCameraEffects.FadeInLobby();
                else
                    MenuCameraEffects.FadeOut(0.5f);
            }
        };
        AppEnterLobbyMethod.Invoke(app, new object?[] { false, onLobbySwitched });
    }

    // --- 6. Movement input ---

    [HarmonyPatch(typeof(NetPlayer), nameof(NetPlayer.SendMove))]
    [HarmonyPrefix]
    private static bool SuppressVrSendMove()
    {
        return !CrossplaySession.IsFlatVanilla;
    }

    [HarmonyPatch(typeof(NetPlayer), nameof(NetPlayer.SendInput))]
    [HarmonyPrefix]
    private static bool SuppressVrSendInput()
    {
        return !CrossplaySession.IsFlatVanilla;
    }

    [HarmonyPatch(typeof(NetPlayer), nameof(NetPlayer.PreFixedUpdate))]
    [HarmonyPostfix]
    private static void SendFlatMoveOnFixedUpdate(NetPlayer __instance)
    {
        if (!CrossplaySession.IsFlatVanilla || !NetGame.isClient || !__instance.isLocalPlayer)
            return;

        FlatWireCodec.SendFlatMove(__instance);
        FlatWireCodec.ApproximateLocalHumanState(__instance);
    }
}
