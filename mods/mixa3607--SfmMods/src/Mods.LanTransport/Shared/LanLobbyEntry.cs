using System;
using System.Net;
using Multiplayer;

namespace Sfm.Mods.LanTransport;

internal sealed class LanLobbyEntry : NetTransport.ILobbyEntry
{
    private readonly string _displayName;
    private readonly string _endpointKey;
    private NetTransport.LobbyDisplayInfo _info;

    public IPEndPoint? EndPoint { get; }
    public string Host { get; }
    public int Port { get; }

    public LanLobbyEntry(string host, int port, string displayName, NetTransport.LobbyDisplayInfo info, IPEndPoint? endPoint = null)
    {
        Host = host;
        Port = port;
        EndPoint = endPoint;
        _displayName = displayName;
        _endpointKey = $"{host}:{port}";
        _info = info;
    }

    public string name() => _displayName;

    public object lobbyId() => _endpointKey;

    public bool isSameLobbyID(object lobbyID)
    {
        if (lobbyID is string s)
            return string.Equals(s, _endpointKey, StringComparison.OrdinalIgnoreCase);

        if (lobbyID is IPEndPoint ep && EndPoint != null)
            return ep.Equals(EndPoint);

        return false;
    }

    public bool getDisplayInfo(out NetTransport.LobbyDisplayInfo info)
    {
        info = _info;
        return true;
    }

    public void setDisplayInfo(ref NetTransport.LobbyDisplayInfo info)
    {
        _info = info;
    }
}
