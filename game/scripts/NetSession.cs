using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Hexfront.Core;

namespace Hexfront;

/// <summary>
/// The network side of a game, running either as the server or as a client (never both).
///
/// The server owns the game (a <see cref="GameHost"/>). Clients send it commands as text; it validates each
/// one, and tells every client about the accepted ones in order. Clients replay that stream on their own copy,
/// so all copies stay identical. A client that joins late (or rejoins) is sent the whole log to catch up.
///
/// This node must have the same name and parent on the server and on every client, because that is how
/// Godot matches up RPC calls.
/// </summary>
public partial class NetSession : Node
{
    public const int DefaultPort = 7777;

    // ---- What the rest of the game listens to (client side) -----------------

    /// <summary>The server accepted us: our player id, the game config, and every command so far.</summary>
    public event Action<int, GameConfig, List<LogEntry>>? Joined;
    public event Action<LogEntry, uint>? CommandApplied;
    public event Action<string>? CommandRejected;
    public event Action<bool[]>? PresenceChanged;
    public event Action<string>? Failed;

    // ---- Server state ------------------------------------------------------

    private GameHost? _host;
    private string?[] _tokens = Array.Empty<string?>();
    private readonly Dictionary<long, int> _slotOfPeer = new();

    // ---- Client state ------------------------------------------------------

    private bool _joined;
    private string _token = "";

    public bool IsServer => _host is not null;

    // =======================================================================
    // Server
    // =======================================================================

    public Error StartServer(int port, GameConfig config)
    {
        _host = new GameHost(config);
        _tokens = new string?[config.PlayerCount];

        var peer = new ENetMultiplayerPeer();
        var error = peer.CreateServer(port, config.PlayerCount);
        if (error != Error.Ok) return error;

        Multiplayer.MultiplayerPeer = peer;
        Multiplayer.PeerDisconnected += OnPeerDisconnected;
        GD.Print($"[server] listening on port {port}: {config.PlayerCount} players, {config.MapType} map, seed {config.Seed}");
        return Error.Ok;
    }

    private void OnPeerDisconnected(long peerId)
    {
        if (_slotOfPeer.Remove(peerId, out int slot))
        {
            GD.Print($"[server] {GameConfig.PlayerNames[slot]} disconnected (slot kept for rejoining)");
            BroadcastPresence();
        }
    }

    private string PresenceMask()
    {
        var connected = new HashSet<int>(_slotOfPeer.Values);
        return string.Concat(Enumerable.Range(0, _host!.Config.PlayerCount).Select(i => connected.Contains(i) ? '1' : '0'));
    }

    private void BroadcastPresence()
    {
        foreach (long peer in _slotOfPeer.Keys) RpcId(peer, MethodName.Presence, PresenceMask());
    }

    /// <summary>First message from a new connection. The token lets a returning player get their old seat back.</summary>
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void Hello(string token)
    {
        if (_host is null) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (_slotOfPeer.ContainsKey(peer)) return;

        int slot = string.IsNullOrEmpty(token) ? -1 : Array.IndexOf(_tokens, token);
        if (slot < 0) slot = Array.IndexOf(_tokens, null);
        if (slot < 0)
        {
            GD.Print($"[server] refused peer {peer}: game is full");
            RpcId(peer, MethodName.Refused, "The game is full.");
            return;
        }

        // If the same player reconnects before we noticed the old connection dropped, the new one wins.
        foreach (var old in _slotOfPeer.Where(kv => kv.Value == slot).Select(kv => kv.Key).ToList())
        {
            _slotOfPeer.Remove(old);
            ((ENetMultiplayerPeer)Multiplayer.MultiplayerPeer).DisconnectPeer((int)old);
        }

        _tokens[slot] = string.IsNullOrEmpty(token) ? Guid.NewGuid().ToString("N") : token;
        _slotOfPeer[peer] = slot;
        GD.Print($"[server] {GameConfig.PlayerNames[slot]} joined (peer {peer}); catching them up on {_host.Log.Count} commands");

        string log = string.Join('\n', _host.Log.Select(CommandText.Format));
        RpcId(peer, MethodName.Welcome, slot, _host.Config.Encode(), log);
        BroadcastPresence();
    }

    /// <summary>A player's command. The server decides whether it's legal.</summary>
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void SubmitCommand(string text)
    {
        if (_host is null) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (!_slotOfPeer.TryGetValue(peer, out int slot)) return; // not seated; ignore

        var command = CommandText.Parse(text);
        if (command is null)
        {
            RpcId(peer, MethodName.Rejected, "The server couldn't understand that command.");
            return;
        }

        var result = _host.Submit(slot, command);
        if (!result.Ok)
        {
            RpcId(peer, MethodName.Rejected, result.Error ?? "Not allowed.");
            return;
        }

        uint checksum = _host.State.Checksum();
        foreach (long other in _slotOfPeer.Keys)
            RpcId(other, MethodName.ApplyCommand, slot, text, (int)checksum);

        GD.Print($"[server] #{_host.Log.Count} {GameConfig.PlayerNames[slot]}: {text}   (turn {_host.State.Turn})");
    }

    // =======================================================================
    // Client
    // =======================================================================

    public Error StartClient(string address, int port, string? tokenOverride = null)
    {
        _token = tokenOverride ?? LoadOrCreateToken();

        var peer = new ENetMultiplayerPeer();
        var error = peer.CreateClient(address, port);
        if (error != Error.Ok) return error;

        Multiplayer.MultiplayerPeer = peer;
        Multiplayer.ConnectedToServer += () => RpcId(1, MethodName.Hello, _token);
        Multiplayer.ConnectionFailed += () => Failed?.Invoke($"Couldn't reach {address}:{port}.");
        Multiplayer.ServerDisconnected += () => Failed?.Invoke("Lost connection to the server.");
        return Error.Ok;
    }

    public void Submit(GameCommand command) => RpcId(1, MethodName.SubmitCommand, CommandText.Format(command));

    [Rpc(TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void Welcome(int playerId, string config, string log)
    {
        var decoded = GameConfig.Decode(config);
        if (decoded is null)
        {
            Failed?.Invoke("The server sent a game setup this version doesn't understand.");
            return;
        }

        var entries = new List<LogEntry>();
        foreach (var line in log.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var entry = CommandText.ParseEntry(line);
            if (entry is null)
            {
                Failed?.Invoke("The server's game history was garbled.");
                return;
            }
            entries.Add(entry.Value);
        }

        _joined = true;
        Joined?.Invoke(playerId, decoded, entries);
    }

    [Rpc(TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void ApplyCommand(int playerId, string text, int checksum)
    {
        if (!_joined) return;
        var command = CommandText.Parse(text);
        if (command is null) return;
        CommandApplied?.Invoke(new LogEntry(playerId, command), (uint)checksum);
    }

    [Rpc(TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void Rejected(string reason) => CommandRejected?.Invoke(reason);

    [Rpc(TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void Refused(string reason) => Failed?.Invoke(reason);

    [Rpc(TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void Presence(string mask) => PresenceChanged?.Invoke(mask.Select(c => c == '1').ToArray());

    private static string LoadOrCreateToken()
    {
        const string path = "user://player_token.txt";
        if (FileAccess.FileExists(path))
        {
            using var read = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            string saved = read.GetAsText().Trim();
            if (saved.Length >= 8) return saved;
        }

        string token = Guid.NewGuid().ToString("N");
        using var write = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        write?.StoreString(token);
        return token;
    }
}
