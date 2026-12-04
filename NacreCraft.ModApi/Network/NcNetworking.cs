using NacreCraft.Game.Network.Protocol.Game;
using NacreCraft.Game.Server;
using NacreCraft.Logging;
using NacreCraft.ModApi.Wrapper;
using NacreCraft.Network;
using NacreCraft.Network.Protocol.Common;
using NacreCraft.Registry;

namespace NacreCraft.ModApi.Network;

//NcChannelMessageArgs one payload received on a channel
//Player is the sender on the server and null on the client; Payload must not be mutated
public sealed class NcChannelMessageArgs
{
    //Player the player that sent the payload, null on the client and when the listener has no player yet
    public NcPlayer? Player { get; init; }

    //Payload the raw bytes the sender wrote
    public required byte[] Payload { get; init; }

    //IsServerbound true when the server received it, false when the client did
    public required bool IsServerbound { get; init; }
}

//NcChannel one registered custom payload channel
//The id is the namespace:path written into the packet; both sides register the same id
public sealed class NcChannel
{
    private readonly Identifier _id;

    internal NcChannel(Identifier id) => _id = id;

    //Id channel id, the identifier carried by every packet
    public Identifier Id => _id;

    //Received fired when a payload arrives on this channel
    public NcEvent<NcChannelMessageArgs> Received { get; } = new();

    //SendToPlayer sends one payload to a player; server side only
    public void SendToPlayer(NcPlayer player, byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(payload);
        if (!NcServer.IsAvailable)
            throw new InvalidOperationException("NcChannel.SendToPlayer is server side only");
        CheckLength(payload, ClientboundCustomPayloadPacket.MaxPayloadLength);
        player.Inner.Connection.Send(new ClientboundCustomPayloadPacket(_id, payload));
    }

    //SendToAll sends one payload to every online player; server side only
    public void SendToAll(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (!NcServer.IsAvailable)
            throw new InvalidOperationException("NcChannel.SendToAll is server side only");
        CheckLength(payload, ClientboundCustomPayloadPacket.MaxPayloadLength);
        foreach (var player in NcPlayers.All)
            player.Inner.Connection.Send(new ClientboundCustomPayloadPacket(_id, payload));
    }

    //SendToServer sends one payload to the server; client side only
    public void SendToServer(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var connection = NcNetworking.ClientConnection
            ?? throw new InvalidOperationException("NcChannel.SendToServer requires an active client connection");
        CheckLength(payload, ServerboundCustomPayloadPacket.MaxPayloadLength);
        connection.Send(new ServerboundCustomPayloadPacket(_id, payload));
    }

    //CheckLength rejects a payload the kernel codec would reject anyway, with a clearer error
    private static void CheckLength(byte[] payload, int max)
    {
        if (payload.Length > max)
            throw new ArgumentOutOfRangeException(nameof(payload), payload.Length, $"payload exceeds {max} bytes");
    }
}

//NcNetworking custom payload channel registry
//Register channels in Init; the same id must be registered on both sides, and a duplicate registration throws
public static class NcNetworking
{
    private static readonly Dictionary<Identifier, NcChannel> Channels = new();
    private static readonly object Sync = new();
    private static Connection? _capturedClientConnection;

    static NcNetworking()
    {
        //A disconnect invalidates the connection captured from the packet listener
        ClientEvents.Disconnect.Subscribe(_ => _capturedClientConnection = null);
    }

    //Register creates a channel; call once per id from Init
    public static NcChannel Register(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        return Register(Identifier.Parse(id));
    }

    //Register creates a channel; call once per id from Init
    public static NcChannel Register(Identifier id)
    {
        lock (Sync)
        {
            if (Channels.ContainsKey(id))
                throw new InvalidOperationException($"Channel {id} is already registered");
            var channel = new NcChannel(id);
            Channels[id] = channel;
            return channel;
        }
    }

    //Find returns a registered channel, or null when the id was never registered
    public static NcChannel? Find(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        return Find(Identifier.Parse(id));
    }

    //Find returns a registered channel, or null when the id was never registered
    public static NcChannel? Find(Identifier id)
    {
        lock (Sync) return Channels.GetValueOrDefault(id);
    }

    //RegisteredChannels every channel registered so far, in registration order
    public static IReadOnlyList<NcChannel> RegisteredChannels
    {
        get { lock (Sync) return Channels.Values.ToArray(); }
    }

    //ClientConnection the current client connection, null on the server
    internal static Connection? ClientConnection => FindClientConnection() ?? _capturedClientConnection;

    //DispatchServerbound called by the probe after the play listener handled the packet
    internal static void DispatchServerbound(ServerGamePacketListenerImpl listener, Identifier id, byte[] payload)
    {
        //Fabric and legacy clients announce their channels through minecraft:register / minecraft:unregister.
        //NC dispatches NcChannel payloads instead, so these carry nothing for the server; they are normal
        //traffic from a real client, not a mod-author mistake.
        if (id.Namespace == "minecraft" && id.Path is "register" or "unregister")
        {
            Log.Debug($"NacreCraft-ModApi ignored legacy channel registration {id}");
            return;
        }

        var channel = Find(id);
        if (channel is null)
        {
            Log.Warning($"NacreCraft-ModApi dropped serverbound payload on unregistered channel {id}");
            return;
        }

        var player = listener.Player;
        channel.Received.Publish(new NcChannelMessageArgs
        {
            Player = player is null ? null : NcPlayer.Get(player),
            Payload = payload,
            IsServerbound = true,
        });
    }

    //DispatchClientbound called by the probe; the client handler has no behavior to replay
    internal static void DispatchClientbound(object listener, Identifier id, byte[] payload)
    {
        _capturedClientConnection ??= TryGetListenerConnection(listener);

        var channel = Find(id);
        if (channel is null)
        {
            Log.Warning($"NacreCraft-ModApi dropped clientbound payload on unregistered channel {id}");
            return;
        }

        channel.Received.Publish(new NcChannelMessageArgs
        {
            Player = null,
            Payload = payload,
            IsServerbound = false,
        });
    }

    //FindClientConnection reads MinecraftClient.Current.Connection without a compile reference to the client assembly
    //The server never loads the client assembly, so this returns null there
    private static Connection? FindClientConnection()
    {
        var clientType = NcAccess.FindType("NacreCraft.Client.MinecraftClient");
        if (clientType is null) return null;

        var current = NcAccess.Property(clientType, "Current")?.Get(null);
        if (current is null) return null;

        return NcAccess.Property(clientType, "Connection")?.Get(current) as Connection;
    }

    //TryGetListenerConnection reads the private _connection field of a client packet listener
    //Used as a fallback for hosts that do not expose MinecraftClient.Current
    private static Connection? TryGetListenerConnection(object listener)
        => NcAccess.Field(listener.GetType(), "_connection")?.Get(listener) as Connection;
}
