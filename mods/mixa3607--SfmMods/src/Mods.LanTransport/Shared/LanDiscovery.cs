using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using BepInEx.Logging;
using LiteNetLib;
using LiteNetLib.Utils;
using Multiplayer;
using UnityEngine;

namespace Sfm.Mods.LanTransport;

internal sealed class LanDiscovery
{
    private const string DiscoveryRequestMagic = "HFF_LAN_REQ_V1";
    private const string DiscoveryResponseMagic = "HFF_LAN_RSP_V1";

    private readonly Dictionary<string, LanLobbyEntry> _discoveredLobbies = new Dictionary<string, LanLobbyEntry>(StringComparer.OrdinalIgnoreCase);
    private readonly NetDataWriter _writer = new NetDataWriter();
    private readonly Func<NetManager> _createManager;
    private readonly Func<uint> _getSupportedLobbyData;

    private NetManager? _discoveryManager;
    private Action<List<NetTransport.ILobbyEntry>>? _pendingListCallback;
    private float _discoveryDeadline;

    private ManualLogSource Log => Plugin.Log;
    private LanTransportConfig Cfg => Plugin.Settings;

    public LanDiscovery(Func<NetManager> createManager, Func<uint> getSupportedLobbyData)
    {
        _createManager = createManager;
        _getSupportedLobbyData = getSupportedLobbyData;
    }

    public void StartListLobbies(Action<List<NetTransport.ILobbyEntry>> onListLobbies)
    {
        Stop();
        _discoveredLobbies.Clear();
        _pendingListCallback = onListLobbies;

        var timeout = Mathf.Clamp(Cfg.DiscoveryTimeoutSeconds.Value, 0.05f, 3.0f);
        _discoveryDeadline = Time.realtimeSinceStartup + timeout;

        _discoveryManager = _createManager();
        if (!_discoveryManager.Start())
        {
            Log.LogWarning("[LanTransport] Failed to start discovery UDP socket; returning direct entry only.");
            _discoveryManager = null;
            CompleteDiscovery();
            return;
        }

        _writer.Reset();
        _writer.Put(DiscoveryRequestMagic);
        _writer.Put(VersionDisplay.netCode);

        var targetPort = Cfg.ConnectPort.Value;
        try
        {
            _discoveryManager.SendDiscoveryRequest(_writer, targetPort);
        }
        catch (Exception ex)
        {
            Log.LogWarning($"[LanTransport] LAN broadcast probe failed: {ex.Message}");
        }

        // Direct unicast probe so localhost (127.0.0.1) discovery works reliably.
        if (TryCreateEndPoint(Cfg.ConnectHost.Value, targetPort, out var directEp) && directEp != null)
        {
            try
            {
                _discoveryManager.SendUnconnectedMessage(_writer, directEp);
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[LanTransport] Direct probe to {directEp} failed: {ex.Message}");
            }
        }
    }

    public void Poll()
    {
        if (_discoveryManager == null)
            return;

        _discoveryManager.PollEvents();
        if (_pendingListCallback != null && Time.realtimeSinceStartup >= _discoveryDeadline)
            CompleteDiscovery();
    }

    public void HandleUnconnected(
        IPEndPoint remoteEndPoint,
        NetPacketReader reader,
        bool isServer,
        NetManager? serverManager,
        string hostName,
        string lobbyTitle,
        bool isJoinable,
        bool hasStarted,
        ulong serverLevelId,
        WorkshopItemSource serverLevelType)
    {
        try
        {
            if (reader.AvailableBytes < 4)
                return;

            var magic = reader.GetString();
            if (magic == DiscoveryRequestMagic && isServer && serverManager != null)
            {
                SendDiscoveryResponse(
                    serverManager,
                    remoteEndPoint,
                    hostName,
                    lobbyTitle,
                    isJoinable,
                    hasStarted,
                    serverLevelId,
                    serverLevelType);
            }
            else if (magic == DiscoveryResponseMagic && _pendingListCallback != null)
            {
                HandleDiscoveryResponse(remoteEndPoint, reader);
            }
        }
        catch (Exception ex)
        {
            if (Cfg.VerboseLogging.Value)
                Log.LogDebug($"[LanTransport] Ignoring malformed unconnected packet from {remoteEndPoint}: {ex.Message}");
        }
        finally
        {
            reader.Recycle();
        }
    }

    public void Stop()
    {
        if (_discoveryManager == null)
            return;

        try
        {
            _discoveryManager.Stop();
        }
        catch (Exception ex)
        {
            Log.LogDebug($"[LanTransport] Ignoring discovery socket shutdown error: {ex.Message}");
        }
        _discoveryManager = null;
    }

    private void SendDiscoveryResponse(
        NetManager serverManager,
        IPEndPoint remoteEndPoint,
        string hostName,
        string lobbyTitle,
        bool isJoinable,
        bool hasStarted,
        ulong serverLevelId,
        WorkshopItemSource serverLevelType)
    {
        var playerCount = (uint)Math.Max(1, NetGame.instance != null ? NetGame.instance.players.Count : 1);
        var maxPlayers = (uint)Math.Max(1, Options.lobbyMaxPlayers);
        uint flags = 0;
        if (isJoinable)
            flags |= (uint)NetTransport.LobbyInfoFlags.kCanJoin | (uint)NetTransport.LobbyInfoFlags.kJoinGameInProgress;
        if (hasStarted)
            flags |= (uint)NetTransport.LobbyInfoFlags.kStarted;
        if (playerCount >= maxPlayers)
            flags |= (uint)NetTransport.LobbyInfoFlags.kFull;

        _writer.Reset();
        _writer.Put(DiscoveryResponseMagic);
        _writer.Put(VersionDisplay.netCode);
        _writer.Put(hostName);
        _writer.Put(lobbyTitle);
        _writer.Put(Cfg.BindPort.Value);
        _writer.Put(playerCount);
        _writer.Put(maxPlayers);
        _writer.Put(serverLevelId);
        _writer.Put((byte)serverLevelType);
        _writer.Put(flags);

        serverManager.SendUnconnectedMessage(_writer, remoteEndPoint);
    }

    private void HandleDiscoveryResponse(IPEndPoint remoteEndPoint, NetPacketReader reader)
    {
        var remoteNetCode = reader.GetUInt();
        var hostName = reader.GetString();
        var title = reader.GetString();
        var port = reader.GetInt();
        var playerCount = reader.GetUInt();
        var maxPlayers = reader.GetUInt();
        var levelId = reader.GetULong();
        var levelType = (WorkshopItemSource)reader.GetByte();
        var flags = reader.GetUInt();

        var host = remoteEndPoint.Address.ToString();
        var key = $"{host}:{port}";
        var info = new NetTransport.LobbyDisplayInfo();
        info.InitBlank();
        info.FeaturesMask = _getSupportedLobbyData();
        info.NumPlayersForDisplay = playerCount;
        info.MaxPlayers = maxPlayers;
        info.LevelID = levelId;
        info.LevelType = levelType;
        info.LobbyTitle = string.IsNullOrEmpty(title) ? $"{hostName} [net={remoteNetCode}]" : $"{title} [net={remoteNetCode}]";
        info.Flags = flags;

        _discoveredLobbies[key] = new LanLobbyEntry(host, port, info.LobbyTitle, info, new IPEndPoint(remoteEndPoint.Address, port));
    }

    private void CompleteDiscovery()
    {
        var callback = _pendingListCallback;
        _pendingListCallback = null;
        Stop();

        var entries = new List<NetTransport.ILobbyEntry>(_discoveredLobbies.Count + 1);
        foreach (var entry in _discoveredLobbies.Values)
            entries.Add(entry);

        if (Cfg.AlwaysShowDirectEntry.Value)
        {
            var directHost = Cfg.ConnectHost.Value.Trim();
            var directPort = Cfg.ConnectPort.Value;
            var directKey = $"{directHost}:{directPort}";
            if (!_discoveredLobbies.ContainsKey(directKey))
            {
                var info = new NetTransport.LobbyDisplayInfo();
                info.InitBlank();
                info.FeaturesMask = _getSupportedLobbyData();
                info.NumPlayersForDisplay = 1;
                info.MaxPlayers = 8;
                info.LevelID = 0;
                info.LevelType = WorkshopItemSource.BuiltIn;
                info.LobbyTitle = $"[Direct] {directKey}";
                info.Flags = (uint)(NetTransport.LobbyInfoFlags.kCanJoin | NetTransport.LobbyInfoFlags.kJoinGameInProgress);
                entries.Add(new LanLobbyEntry(directHost, directPort, info.LobbyTitle, info));
            }
        }

        Log.LogInfo($"[LanTransport] ListLobbies completed: {entries.Count} entry(ies).");
        callback?.Invoke(entries);
    }

    internal static bool TryCreateEndPoint(string host, int port, out IPEndPoint? endPoint)
    {
        endPoint = null;
        if (string.IsNullOrWhiteSpace(host) || port <= 0 || port > 65535)
            return false;

        if (IPAddress.TryParse(host.Trim(), out var ip))
        {
            endPoint = new IPEndPoint(ip, port);
            return true;
        }

        try
        {
            var addrs = Dns.GetHostAddresses(host.Trim());
            for (var i = 0; i < addrs.Length; i++)
            {
                if (addrs[i].AddressFamily == AddressFamily.InterNetwork)
                {
                    endPoint = new IPEndPoint(addrs[i], port);
                    return true;
                }
            }
        }
        catch (SocketException)
        {
            // Ignore DNS failure for discovery probe.
        }

        return false;
    }
}
