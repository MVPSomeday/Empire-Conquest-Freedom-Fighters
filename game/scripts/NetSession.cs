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

    private string _savePath = "";
    private ulong? _lastManualSaveMs;

    /// <summary>Manual saves (F5) are limited to one per minute, shared by all players.</summary>
    public const ulong ManualSaveCooldownMs = 60_000;

    /// <summary>The server saves whenever a turn completes (every turn by default). Players can also save with F5.</summary>
    public const int AutosaveEveryTurns = 1;

    /// <summary>A seated player asked for a save (F5). Limited to one a minute so it can't be spammed.</summary>
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void RequestSave()
    {
        if (_host is null) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (!_slotOfPeer.ContainsKey(peer)) return;

        ulong now = Time.GetTicksMsec();
        if (_lastManualSaveMs is { } last && now - last < ManualSaveCooldownMs)
        {
            int wait = (int)Math.Ceiling((ManualSaveCooldownMs - (now - last)) / 1000.0);
            RpcId(peer, MethodName.Notice, $"Already saved recently. You can save again in {wait}s.");
            return;
        }
        _lastManualSaveMs = now;

        Autosave();
        foreach (long other in _slotOfPeer.Keys)
            RpcId(other, MethodName.Notice, $"{GameConfig.PlayerNames[_slotOfPeer[peer]]} saved the game (turn {_host.State.Turn})");
    }

    [Rpc(TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void Notice(string message) => NoticeReceived?.Invoke(message);

    public event Action<string>? NoticeReceived;

    public void RequestSaveFromServer() => RpcId(1, MethodName.RequestSave);

    /// <summary>
    /// Starts serving. The game is saved to <paramref name="savePath"/> whenever a turn completes (and on request),
    /// so a crash loses at most the current turn. Pass <paramref name="restore"/> to continue a saved game instead of starting fresh.
    /// </summary>
    public Error StartServer(int port, string savePath, GameConfig? newGame = null, SaveData? restore = null)
    {
        _savePath = savePath;
        GameConfig config;
        if (restore is not null)
        {
            _host = SaveFile.Restore(restore, out var restoreError);
            if (_host is null)
            {
                GD.PrintErr($"[server] couldn't restore the save: {restoreError}");
                return Error.InvalidData;
            }
            config = restore.Config;
            _tokens = new string?[config.PlayerCount];
            for (int i = 0; i < Math.Min(restore.SeatTokens.Count, _tokens.Length); i++) _tokens[i] = restore.SeatTokens[i];
        }
        else
        {
            config = newGame ?? throw new ArgumentNullException(nameof(newGame));
            _host = new GameHost(config);
            _tokens = new string?[config.PlayerCount];
        }

        var peer = new ENetMultiplayerPeer();
        var error = peer.CreateServer(port, config.PlayerCount);
        if (error != Error.Ok) return error;

        Multiplayer.MultiplayerPeer = peer;
        Multiplayer.PeerDisconnected += OnPeerDisconnected;
        GD.Print($"[server] listening on port {port}: {config.PlayerCount} players, {config.MapType} map, seed {config.Seed}"
                 + (restore is not null ? $", resumed at turn {_host.State.Turn} ({_host.Log.Count} commands)" : ""));
        Autosave();
        return Error.Ok;
    }

    private void Autosave()
    {
        if (_host is null) return;
        if (!SaveStore.Write(_savePath, new SaveData(_host.Config, _host.Log, _tokens), out var error))
            GD.PrintErr($"[server] autosave failed: {error}");
    }

    /// <summary>Tokens go into the save file, so only accept plain letters and digits.</summary>
    private static bool IsValidToken(string token) =>
        token.Length is >= 8 and <= 64 && token.All(char.IsAsciiLetterOrDigit);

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

        if (!IsValidToken(token)) token = ""; // treat a malformed token as a brand-new player
        int slot = token.Length == 0 ? -1 : Array.IndexOf(_tokens, token);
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

        string seatToken = token.Length == 0 ? Guid.NewGuid().ToString("N") : token;
        bool seatChanged = _tokens[slot] != seatToken;
        _tokens[slot] = seatToken;
        _slotOfPeer[peer] = slot;
        if (seatChanged) Autosave(); // remember who sits where; a player simply reconnecting doesn't cause a write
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

        int turnBefore = _host.State.Turn;
        var result = _host.Submit(slot, command);
        if (!result.Ok)
        {
            RpcId(peer, MethodName.Rejected, result.Error ?? "Not allowed.");
            return;
        }

        // Saving on every command would be wasteful; a finished turn is the natural checkpoint.
        if (_host.State.Turn != turnBefore && _host.State.Turn % AutosaveEveryTurns == 0) Autosave();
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
