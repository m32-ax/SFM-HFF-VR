using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using BepInEx.Logging;
using LiteNetLib;
using Multiplayer;
using UnityEngine;

namespace Sfm.Mods.LanTransport;

internal sealed class NetTransportLiteNet : NetTransport, INetEventListener
{
    private readonly List<OnLobbyDataUpdateDelegate2> _lobbyDataCallbacks = new List<OnLobbyDataUpdateDelegate2>();
    private readonly ulong _instanceBaseId = 76561198000000000UL + ((ulong)(uint)Guid.NewGuid().GetHashCode() << 4);
    private readonly string _instanceUserId;
    private readonly LanDiscovery _discovery;

    private NetManager? _netManager;
    private NetPeer? _serverPeer;
    private bool _isServer;
    private bool _stopping;
    private bool _isJoinable = true;
    private bool _hasStarted;
    private ulong _serverLevelId;
    private WorkshopItemSource _serverLevelType = WorkshopItemSource.BuiltIn;
    private string _lobbyTitle = string.Empty;
    private OnJoinGameDelegate? _pendingJoinCallback;

    private ManualLogSource Log => Plugin.Log;
    private LanTransportConfig Cfg => Plugin.Settings;

    public NetTransportLiteNet()
    {
        _instanceUserId = _instanceBaseId.ToString(CultureInfo.InvariantCulture);
        _discovery = new LanDiscovery(CreateNetManager, GetSupportedLobbyData);
    }

    [Obsolete]
    public override string userId => _instanceUserId;

    public override void Init()
    {
        Log.LogInfo($"[LanTransport] Initialized (target={PluginInfo.TargetLabel}, userId={_instanceUserId}, name={GetMyName()})");
    }

    public override void StartThread()
    {
        // LiteNetLib manages its own socket thread; events are pumped on Unity main thread in OnUpdate().
    }

    public override void StopThread()
    {
    }

    public override void StartServer(OnStartHostDelegate callback, object? sessionArgs = null)
    {
        StopSockets();
        Application.runInBackground = true;

        _isServer = true;
        _isJoinable = true;
        _hasStarted = false;
        _serverPeer = null;
        if (App.instance != null && string.IsNullOrEmpty(App.instance.GetLobbyTitle()) && WorkshopRepository.instance != null)
            WorkshopRepository.instance.SetLobbyTitle(Game.multiplayerLobbyLevel);
        _lobbyTitle = ResolveLobbyTitle();

        _netManager = CreateNetManager();
        var port = Cfg.BindPort.Value;
        if (!_netManager.Start(port))
        {
            Log.LogError($"[LanTransport] Failed to bind UDP port {port}.");
            _netManager = null;
            _isServer = false;
            callback?.Invoke($"Failed to bind UDP port {port}");
            return;
        }

        Log.LogInfo($"[LanTransport] Server listening on UDP 0.0.0.0:{port} (key={Cfg.ConnectionKey.Value}, netCode={VersionDisplay.netCode})");
        callback?.Invoke(null);
    }

    public override void StopServer()
    {
        if (_isServer)
            Log.LogInfo("[LanTransport] Stopping server.");

        _isServer = false;
        StopSockets();
    }

    public override void JoinGame(object serverAddress, OnJoinGameDelegate callback)
    {
        StopSockets();
        Application.runInBackground = true;

        _isServer = false;
        _serverPeer = null;
        _pendingJoinCallback = callback;

        if (!TryResolveAddress(serverAddress, out var host, out var port))
        {
            var err = $"Invalid LAN server address: {serverAddress}";
            Log.LogError($"[LanTransport] {err}");
            _pendingJoinCallback = null;
            callback?.Invoke(null, err);
            return;
        }

        _netManager = CreateNetManager();
        if (!_netManager.Start())
        {
            const string err = "Failed to start client UDP socket";
            Log.LogError($"[LanTransport] {err}");
            _netManager = null;
            _pendingJoinCallback = null;
            callback?.Invoke(null, err);
            return;
        }

        Log.LogInfo($"[LanTransport] Connecting to {host}:{port} (key={Cfg.ConnectionKey.Value}, netCode={VersionDisplay.netCode})");
        _serverPeer = _netManager.Connect(host, port, Cfg.ConnectionKey.Value);
        if (_serverPeer == null)
        {
            var err = $"Failed to resolve or connect to {host}:{port}";
            Log.LogError($"[LanTransport] {err}");
            StopSockets();
            _pendingJoinCallback = null;
            callback?.Invoke(null, err);
        }
    }

    public override void LeaveGame()
    {
        if (!_isServer && _netManager != null)
            Log.LogInfo("[LanTransport] Leaving game.");

        _pendingJoinCallback = null;
        StopSockets();
    }

    public override void SendReliable(NetHost host, byte[] data, int len)
    {
        var peer = ResolvePeer(host);
        if (peer == null || peer.ConnectionState != ConnectionState.Connected)
            return;

        if (Cfg.VerboseLogging.Value)
            Log.LogDebug($"[LanTransport] TX Reliable -> peer {peer.Id} ({len} B)");

        peer.Send(data, 0, len, DeliveryMethod.ReliableOrdered);
    }

#if HFF_VR
    public override void SendReliableBroadcast(List<NetHost> netHosts, byte[] data, int len)
    {
        if (netHosts == null)
            return;

        for (var i = 0; i < netHosts.Count; i++)
            SendReliable(netHosts[i], data, len);
    }

    public override void SendUnreliable(NetHost host, byte[] data, int len, bool cacheSends = true)
#else
    public override void SendUnreliable(NetHost host, byte[] data, int len)
#endif
    {
        var peer = ResolvePeer(host);
        if (peer == null || peer.ConnectionState != ConnectionState.Connected)
            return;

        var method = len <= peer.GetMaxSinglePacketSize(DeliveryMethod.Unreliable)
            ? DeliveryMethod.Unreliable
            : DeliveryMethod.ReliableUnordered;

        if (Cfg.VerboseLogging.Value)
            Log.LogDebug($"[LanTransport] TX {method} -> peer {peer.Id} ({len} B)");

        peer.Send(data, 0, len, method);
    }

    public override void OnUpdate()
    {
        if (_netManager != null)
        {
            _netManager.PollEvents();
            if (NetGame.instance != null && (NetGame.isServer || NetGame.isClient))
                NetGame.instance.Flush();
        }

        _discovery.Poll();
    }

    public override bool ConnectionEquals(object connection, NetHost host)
    {
        if (host == null || connection == null || host.connection == null)
            return false;

        if (connection is NetPeer peerA && host.connection is NetPeer peerB)
            return peerA.Id == peerB.Id;

        return Equals(connection, host.connection);
    }

    public override string GetMyName()
    {
        var configured = Cfg.PlayerName.Value;
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();

        var user = string.IsNullOrWhiteSpace(Environment.UserName) ? "Player" : Environment.UserName;
        return $"{user}-{PluginInfo.TargetLabel}";
    }

    public override string getUserId(int localPlayerIndex) =>
        (_instanceBaseId + (ulong)Math.Max(0, localPlayerIndex)).ToString(CultureInfo.InvariantCulture);

    public override uint GetSupportedLobbyData() =>
        (uint)(LobbyInfoAttrs.kNumPlayersField
               | LobbyInfoAttrs.kMaxPlayersField
               | LobbyInfoAttrs.kLevelIDField
               | LobbyInfoAttrs.kLevelTypeField
               | LobbyInfoAttrs.kLobbyTitleField);

    public override void RegisterForLobbyData(OnLobbyDataUpdateDelegate2 callback)
    {
        if (callback != null && !_lobbyDataCallbacks.Contains(callback))
            _lobbyDataCallbacks.Add(callback);
    }

    public override void UnregisterForLobbyData(OnLobbyDataUpdateDelegate2 callback)
    {
        if (callback != null)
            _lobbyDataCallbacks.Remove(callback);
    }

    public override void RequestLobbyDataRefresh(ILobbyEntry lobbyEntry, bool inSession)
    {
        if (lobbyEntry == null || !lobbyEntry.getDisplayInfo(out var info))
            return;

        var id = lobbyEntry.lobbyId();
        var snapshot = _lobbyDataCallbacks.ToArray();
        for (var i = 0; i < snapshot.Length; i++)
            snapshot[i]?.Invoke(id, info, false);
    }

    public override void ListLobbies(Action<List<ILobbyEntry>> onListLobbies)
    {
        _discovery.StartListLobbies(onListLobbies);
    }

    public override void UpdateServerLevel(ulong levelID, WorkshopItemSource levelType)
    {
        _serverLevelId = levelID;
        _serverLevelType = levelType;
    }

    public override void UpdateLobbyTitle()
    {
        _lobbyTitle = ResolveLobbyTitle();
    }

    public override void SetJoinable(bool joinable, bool haveStarted)
    {
        _isJoinable = joinable;
        _hasStarted = haveStarted;
    }

#if HFF_VR
    public override void CleanUpOnShutdown()
    {
        StopSockets();
        _discovery.Stop();
    }

    public override void KickPlayer(NetHost host)
    {
        ResolvePeer(host)?.Disconnect();
    }

    public override bool DecodeIdString(ref string playerDisplayName, ref ulong playerId, string userIdString)
    {
        if (string.IsNullOrEmpty(userIdString))
            return false;

        playerDisplayName = userIdString;
        unchecked
        {
            var hash = 14695981039346656037UL;
            for (var i = 0; i < userIdString.Length; i++)
            {
                hash ^= userIdString[i];
                hash *= 1099511628211UL;
            }
            playerId = hash;
        }
        return true;
    }
#endif

    private void OnDestroy()
    {
        StopSockets();
        _discovery.Stop();
    }

    // --- INetEventListener ---

    public void OnConnectionRequest(ConnectionRequest request)
    {
        if (!_isServer || !_isJoinable)
        {
            request.Reject();
            return;
        }

        var maxPeers = Math.Max(1, Options.lobbyMaxPlayers - 1);
        if (_netManager != null && _netManager.PeersCount >= maxPeers)
        {
            Log.LogWarning($"[LanTransport] Rejecting {request.RemoteEndPoint}: server full ({maxPeers}).");
            request.Reject();
            return;
        }

        var peer = request.AcceptIfKey(Cfg.ConnectionKey.Value);
        if (peer == null)
            Log.LogWarning($"[LanTransport] Rejected {request.RemoteEndPoint}: key mismatch.");
    }

    public void OnPeerConnected(NetPeer peer)
    {
        if (_isServer)
        {
            Log.LogInfo($"[LanTransport] Client connected: peer={peer.Id} ({peer.EndPoint})");
            NetGame.instance?.OnConnect(peer);
            return;
        }

        Log.LogInfo($"[LanTransport] Connected to server: peer={peer.Id} ({peer.EndPoint})");
        _serverPeer = peer;
        var cb = _pendingJoinCallback;
        _pendingJoinCallback = null;
        cb?.Invoke(peer, null);
    }

    public void OnPeerDisconnected(NetPeer peer, DisconnectInfo disconnectInfo)
    {
        if (_stopping)
            return;

        Log.LogInfo($"[LanTransport] Peer disconnected: peer={peer.Id} ({peer.EndPoint}), reason={disconnectInfo.Reason}");

        if (_isServer)
        {
            NetGame.instance?.OnDisconnect(peer);
            return;
        }

        if (_serverPeer != null && _serverPeer.Id == peer.Id)
            _serverPeer = null;

        if (_pendingJoinCallback != null)
        {
            var cb = _pendingJoinCallback;
            _pendingJoinCallback = null;
            cb.Invoke(null, $"LAN connect failed: {disconnectInfo.Reason}");
            return;
        }

        NetGame.instance?.OnDisconnect(peer);
    }

    public void OnNetworkError(IPEndPoint endPoint, SocketError socketError)
    {
        Log.LogWarning($"[LanTransport] Socket error from {endPoint}: {socketError}");
    }

    public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, DeliveryMethod deliveryMethod)
    {
        var len = reader.AvailableBytes;
        if (len <= 0)
        {
            reader.Recycle();
            return;
        }

        var tier = NetStream.CalculateTierForSize(len);
        var buffer = NetStream.AllocateBuffer(tier);
        try
        {
            reader.GetBytes(buffer, len);
        }
        finally
        {
            reader.Recycle();
        }

        if (Cfg.VerboseLogging.Value)
            Log.LogDebug($"[LanTransport] RX {deliveryMethod} <- peer {peer.Id} ({len} B, tier={tier})");

        try
        {
            NetGame.instance?.OnData(peer, buffer, tier, len);
        }
        finally
        {
            NetStream.ReleaseBuffer(tier, buffer);
        }
    }

    public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType)
    {
        _discovery.HandleUnconnected(
            remoteEndPoint,
            reader,
            _isServer,
            _netManager,
            GetMyName(),
            _lobbyTitle,
            _isJoinable,
            _hasStarted,
            _serverLevelId,
            _serverLevelType);
    }

    public void OnNetworkLatencyUpdate(NetPeer peer, int latency)
    {
    }

    // --- Helpers ---

    private NetManager CreateNetManager()
    {
        return new NetManager(this)
        {
            AutoRecycle = false,
            UnconnectedMessagesEnabled = true,
            DiscoveryEnabled = true,
            DisconnectTimeout = 10000,
            UpdateTime = 5
        };
    }

    private string ResolveLobbyTitle()
    {
        var title = NetGame.instance != null ? NetGame.instance.lobbyTitle : null;
        return string.IsNullOrEmpty(title) ? $"{GetMyName()} (LAN)" : title!;
    }

    private NetPeer? ResolvePeer(NetHost? host)
    {
        if (host == null)
            return null;

        if (host.connection is NetPeer peer)
            return peer;

        if (!_isServer && NetGame.instance != null && ReferenceEquals(host, NetGame.instance.server))
            return _serverPeer;

        return null;
    }

    private bool TryResolveAddress(object? serverAddress, out string host, out int port)
    {
        host = Cfg.ConnectHost.Value.Trim();
        port = Cfg.ConnectPort.Value;

        if (serverAddress == null)
            return !string.IsNullOrEmpty(host) && port > 0 && port <= 65535;

        if (serverAddress is IPEndPoint ep)
        {
            host = ep.Address.ToString();
            port = ep.Port;
            return true;
        }

        if (serverAddress is string raw && !string.IsNullOrWhiteSpace(raw))
        {
            var trimmed = raw.Trim();
            var colon = trimmed.LastIndexOf(':');
            if (colon > 0 && colon < trimmed.Length - 1 && int.TryParse(trimmed.Substring(colon + 1), out var parsedPort))
            {
                host = trimmed.Substring(0, colon);
                port = parsedPort;
            }
            else
            {
                host = trimmed;
            }
            return !string.IsNullOrEmpty(host) && port > 0 && port <= 65535;
        }

        return !string.IsNullOrEmpty(host) && port > 0 && port <= 65535;
    }

    private void StopSockets()
    {
        if (_netManager != null)
        {
            _stopping = true;
            try
            {
                _netManager.Stop();
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[LanTransport] Error stopping NetManager: {ex.Message}");
            }
            finally
            {
                _stopping = false;
            }
            _netManager = null;
        }
        _serverPeer = null;
    }
}
