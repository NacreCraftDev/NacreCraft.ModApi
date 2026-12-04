using NacreCraft.Game.Network.Protocol.Game;
using NacreCraft.Logging;
using NacreCraft.ModApi.Extension;
using NacreCraft.ModApi.Internal;
using NacreCraft.ModApi.Network;
using NacreCraft.ModApi.Wrapper;
using NacreCraft.Network;
using NacreCraft.Network.Protocol;
using NacreCraft.Network.Protocol.Common;
using NacreCraft.Network.Protocol.Login;

namespace NacreCraft.ModApiTest;

//ModEntry server side
public sealed partial class ModEntry
{
    private static bool _contentProbeDone;
    private static bool _forceRequested;

    //InitServer server-side subscriptions and command registration
    //Subscribe returns an unsubscribe handle; ignore it when subscribing once at startup
    static partial void InitServer()
    {
        ServerEvents.Started.Subscribe(_ =>
        {
            Log.Info("NacreCraft.ModApiTest server started");

            //The kernel change is what makes server to client payloads decodable at all
            var visitor = new CustomPayloadVisitor();
            GameProtocols.ClientboundTemplate.Details.ListPackets(visitor);
            Log.Info($"NacreCraft.ModApiTest clientbound custom_payload registered={visitor.Found}");

            CheckChannelSemantics();
            DispatchLoopback();
        });

        //Wait until the spawn chunk is loaded, then place and read back the custom block
        ServerEvents.Tick.Subscribe(_ =>
        {
            if (_contentProbeDone || ModEntry.ProbeSettingsBlock is not { } block) return;
            if (!_forceRequested)
            {
                NcWorld.Overworld.ForceLoadChunk(0, 0);
                _forceRequested = true;
            }

            //A null state means the chunk is not in memory yet
            if (NcWorld.GetBlock(0, 100, 0) is null) return;
            _contentProbeDone = true;

            var changed = NcWorld.SetBlock(0, 100, 0, block.DefaultBlockState);
            var read = NcWorld.GetBlock(0, 100, 0);
            Log.Info($"NacreCraft.ModApiTest custom block set={changed} " +
                $"read={(read is { } state ? state.Owner.Id.ToString() : "null")}");
        });

        //Player joined; the join packet sequence has finished so player state is safe to read
        ServerEvents.PlayerJoin.Subscribe(args =>
            Log.Info($"NacreCraft.ModApiTest player joined {args.ProfileName}"));

        //The kernel took a snapshot right before writing to disk; keep this callback cheap and safe
        ServerEvents.ChunkSaved.Subscribe(args =>
            Log.Debug($"NacreCraft.ModApiTest chunk saved {args.X},{args.Z}"));

        //Command registration happens after every built-in command is in place
        ServerEvents.CommandRegister.Subscribe(args =>
            args.Register("nacrecraft-modapitest", "Example command from NacreCraft.ModApiTest", builder =>
                builder.Executes(context =>
                {
                    context.GetSource().SendSuccess("hello from NacreCraft.ModApiTest");
                    return 1;
                })));
    }

    //CheckChannelSemantics proves the duplicate/error paths before a real client exists
    private static void CheckChannelSemantics()
    {
        if (ModEntry.ProbeChannel is not { } channel) return;

        try
        {
            NcNetworking.Register(channel.Id);
            Log.Warning("NacreCraft.ModApiTest duplicate channel was accepted");
        }
        catch (InvalidOperationException)
        {
            Log.Info("NacreCraft.ModApiTest duplicate channel rejected");
        }

        try
        {
            channel.SendToServer(new byte[] { 1 });
            Log.Warning("NacreCraft.ModApiTest SendToServer was accepted on the server");
        }
        catch (InvalidOperationException)
        {
            Log.Info("NacreCraft.ModApiTest SendToServer rejected on the server");
        }

        //No players online; this must be a no-op rather than a null reference
        channel.SendToAll(new byte[] { 1, 2, 3 });
    }

    //DispatchLoopback feeds one synthetic serverbound payload through the probe and the channel event
    private static void DispatchLoopback()
    {
        if (ModEntry.ProbeChannel is not { } channel) return;

        var connection = new Connection(new MemoryStream(), new MemoryStream(), PacketFlow.Serverbound);
        var listener = new ServerGamePacketListenerImpl(connection, new GameProfile(Guid.NewGuid(), "probe"));
        NetworkChannelProbe.OnServerCustomPayload(
            listener, new ServerboundCustomPayloadPacket(channel.Id, new byte[] { 1, 2, 3 }));
    }

    //CustomPayloadVisitor looks for the common custom payload packet in the play clientbound table
    private sealed class CustomPayloadVisitor : ProtocolInfo<ClientGamePacketListener>.Details.PacketVisitor
    {
        public bool Found;

        public void Accept(PacketType<ClientGamePacketListener> type, int networkId)
        {
            if (networkId == CommonPacketTypes.ClientboundCustomPayload.Id) Found = true;
        }
    }
}
