using System.Runtime.CompilerServices;
using NacreCraft.Game.Network.Protocol.Game;
using NacreCraft.ModApi.Wrapper;
using NacreCraft.Network.Chat;
using NacreCraft.Network.Protocol.Common;
using NacreCraft.Network.Protocol.Login;

namespace NacreCraft.ModApi.Internal;

//ClientProbe client connection event probe
//All three anchors sit on interface dispatch, which is how the packets actually reach the listener
//Every probe replays the original call first so kernel behaviour is unchanged, then publishes the event
//Reference parameters are typed object on purpose: a kernel type in the signature would be resolved
//during assembly scanning, before any rewrite happened, and would load the unpatched kernel
public static class ClientProbe
{
    //OnLogin client applied the login packet and is about to enter the world
    //Fired after the original call, so the world screen has already been switched at this point
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnLogin(object self, object packet)
    {
        var handler = (ClientGamePacketListener)self;
        var login = (ClientboundLoginPacket)packet;

        handler.HandleLogin(login);

        var spawn = login.CommonPlayerSpawnInfo;
        ClientEvents.Join.Publish(new ClientJoinArgs
        {
            EntityId = login.PlayerId,
            Dimension = spawn.Dimension.Identifier.ToString(),
            GameType = spawn.GameType.Name,
            Hardcore = login.Hardcore,
            MaxPlayers = login.MaxPlayers,
            ChunkRadius = login.ChunkRadius,
            SimulationDistance = login.SimulationDistance,
            IsFlat = spawn.IsFlat,
            Seed = spawn.Seed,
        });
    }

    //OnPlayDisconnect server closed the connection during the configuration or play phase
    //The same interface method serves both phases, so the listener type tells them apart
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnPlayDisconnect(object self, object packet)
    {
        var handler = (ClientCommonPacketListener)self;
        var disconnect = (ClientboundDisconnectPacket)packet;

        handler.HandleDisconnect(disconnect);

        ClientEvents.Disconnect.Publish(new ClientDisconnectArgs
        {
            Phase = self is ClientGamePacketListener ? "play" : "configuration",
            Reason = disconnect.Reason.GetString(),
        });
    }

    //OnLoginDisconnect server rejected the connection during the login phase
    //This packet carries a plain string reason instead of a component
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnLoginDisconnect(object self, object packet)
    {
        var handler = (ClientLoginPacketListener)self;
        var disconnect = (ClientboundLoginDisconnectPacket)packet;

        handler.HandleDisconnect(disconnect);

        ClientEvents.Disconnect.Publish(new ClientDisconnectArgs
        {
            Phase = "login",
            Reason = disconnect.Reason,
        });
    }
}
