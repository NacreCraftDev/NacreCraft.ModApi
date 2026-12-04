using NacreCraft.Logging;
using NacreCraft.ModApi.Extension;
using NacreCraft.ModApi.Wrapper;

namespace NacreCraft.ModApiTest;

//ModEntry client side
public sealed partial class ModEntry
{
    //One minute at 20 ticks per second; the headless client keeps running after a disconnect, so a test run stops itself
    private const long AutoStopTicks = 20 * 60;

    //InitClient client-side subscriptions
    static partial void InitClient()
    {
        var stopped = false;
        ClientEvents.Tick.Subscribe(args =>
        {
            //Log once every 100 ticks to avoid flooding; real code would keep and dispose the handle
            if (args.TickCount % 100 == 0)
                Log.Debug($"NacreCraft.ModApiTest client tick {args.TickCount}");

            //A headless client keeps ticking after a disconnect, so end the process once; this is a test harness, not a mod
            if (stopped || args.TickCount < AutoStopTicks) return;
            stopped = true;
            Log.Info($"NacreCraft.ModApiTest auto stop at tick {args.TickCount}");
            Environment.Exit(0);
        });

        //Entering a world; fired after the login packet has been applied
        ClientEvents.Join.Subscribe(args =>
            Log.Info($"NacreCraft.ModApiTest client joined entityId={args.EntityId} dimension={args.Dimension} gameType={args.GameType} hardcore={args.Hardcore} maxPlayers={args.MaxPlayers}"));

        //Any phase the server can terminate
        ClientEvents.Disconnect.Subscribe(args =>
            Log.Info($"NacreCraft.ModApiTest client disconnected phase={args.Phase} reason={args.Reason}"));
    }
}
