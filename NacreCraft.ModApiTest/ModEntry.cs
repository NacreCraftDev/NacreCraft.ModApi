using NacreCraft.Game.World.Level.Block;
using NacreCraft.Logging;
using NacreCraft.ModApi.Content;
using NacreCraft.ModApi.Network;
using NacreCraft.ModApi.Pack;
using NacreCraft.ModApi.Wrapper;
using NacreCraft.Registry;
using NacreCraft.Registry.State;

namespace NacreCraft.ModApiTest;

//ModEntry mod entry point
//The loader finds this class through the entry field in ncmod.json and calls Init once at load time
//The class name is fixed and does not follow the project name - a project name may contain dots,
//which would not form a legal type name
//By the time Init runs the injection is done and the event routes are live, so all that is left
//is subscribing and registering
public sealed partial class ModEntry
{
    //ProbeSettingsBlock the settings-registered block, kept for the runtime placement check
    internal static BlockBehaviour? ProbeSettingsBlock { get; private set; }

    //ProbeChannel channel used to verify registration and receive dispatch
    internal static NcChannel? ProbeChannel { get; private set; }

    //Init called once when the mod loads
    //Each side keeps its subscriptions in its own partial method; the half that does not exist on
    //this side is never generated and the call is compiled away
    public Task Init()
    {
        Log.Info("NacreCraft.ModApiTest loaded");

        //Contributed data pack: one recipe, used to prove staging reaches the recipe loader
        NcModPacks.Register("nacrecraft-modapitest", NcPackSide.ServerData);

        //Zip variant, kept out of the way when the archive is not there; also exercises the single-root flatten
        var probeZip = Path.Combine(Environment.CurrentDirectory, "packs", "probe.zip");
        if (File.Exists(probeZip))
            NcModPacks.RegisterZip("nacrecraft-modapitest-zip", probeZip, NcPackSide.ServerData, priority: 5);

        //A custom payload channel registered on both sides; the id is the namespace:path in the packet
        ProbeChannel = NcNetworking.Register("nacrecraft-modapitest:probe");
        Log.Info($"NacreCraft.ModApiTest channel registered {ProbeChannel.Id}");
        ProbeChannel.Received.Subscribe(args =>
            Log.Info($"NacreCraft.ModApiTest channel payload bytes={args.Payload.Length} " +
                $"serverbound={args.IsServerbound} player={args.Player?.Name ?? "client"}"));

        //Content registration runs on both sides, after vanilla blocks/items and before the registry freeze
        NcContent.Register.Subscribe(args =>
        {
            var settingsBlock = args.RegisterBlock(
                Identifier.Parse("nacrecraft-modapitest:probe_block"),
                NcBlockSettings.Create()
                    .Strength(3f, 6f)
                    .LightLevel(7)
                    .Property(BlockStateProperties.Lit)
                    .DefaultState("lit", "true"));
            var directBlock = args.RegisterBlock(
                Identifier.Parse("nacrecraft-modapitest:probe_block_direct"), new ProbeBlock());
            var item = args.RegisterItem(
                Identifier.Parse("nacrecraft-modapitest:probe_item"), new ProbeItem());
            ProbeSettingsBlock = settingsBlock;
            Log.Info($"NacreCraft.ModApiTest registered content {settingsBlock.Id}, {directBlock.Id}, {item.Id}");
            Log.Info($"NacreCraft.ModApiTest settings block states={settingsBlock.AllStates.Count} " +
                $"lit={settingsBlock.DefaultBlockState.GetValue(BlockStateProperties.Lit)}");

            //The registry lookup must see the just registered content
            Log.Info($"NacreCraft.ModApiTest content visible: block=" +
                $"{NcRegistries.FindBlock(settingsBlock.Id.ToString()) is not null} " +
                $"item={NcRegistries.FindItem(item.Id.ToString()) is not null}");
        });

        InitServer();
        InitClient();
        return Task.CompletedTask;
    }

    //InitServer server-side subscriptions; implemented only when environment is both or server
    static partial void InitServer();

    //InitClient client-side subscriptions; implemented only when environment is both or client
    static partial void InitClient();
}
