using System.Runtime.CompilerServices;
using NacreCraft.Game.Network.Protocol.Game;
using NacreCraft.ModApi.Network;
using NacreCraft.Network.Protocol.Common;

namespace NacreCraft.ModApi.Internal;

//NetworkChannelProbe custom payload channel probe
//Both hooks sit on the common listener interface, so the call sites in the custom payload packets are the ones replaced
//The server probe replays the play handler first; the client handler only logs, so it is not replayed
//The kernel relies on the probe remaining object-typed: no client assembly is referenced from the server path
public static class NetworkChannelProbe
{
    //OnServerCustomPayload a play phase packet arrived; configuration traffic has no player and is ignored in v1
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnServerCustomPayload(object self, object packet)
    {
        if (self is not ServerGamePacketListenerImpl listener)
            return;

        var payload = (ServerboundCustomPayloadPacket)packet;
        listener.HandleCustomPayload(payload);
        NcNetworking.DispatchServerbound(listener, payload.Id, payload.Payload);
    }

    //OnClientCustomPayload a clientbound payload arrived; both play and configuration phases reach this
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnClientCustomPayload(object self, object packet)
    {
        var payload = (ClientboundCustomPayloadPacket)packet;
        NcNetworking.DispatchClientbound(self, payload.Id, payload.Payload);
    }
}
