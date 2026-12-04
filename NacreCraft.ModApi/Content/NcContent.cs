using NacreCraft.Game.World.Level.Block;
using NacreCraft.Logging;
using NacreCraft.ModApi.Wrapper;
using NacreCraft.Registry;
using NacreCraft.Storage.Paletted;

namespace NacreCraft.ModApi.Content;

//ContentRegisterArgs the content registration window
//Only valid inside the NcContent.Register callback; a registration made later is rejected
public sealed class ContentRegisterArgs
{
    //RegisterBlock registers a block built from settings
    public BlockBehaviour RegisterBlock(Identifier id, NcBlockSettings settings)
        => NcContent.AddBlock(id, new SettingsBlock(id, settings));

    //RegisterBlock registers a BlockBehaviour subclass when custom behavior is needed
    public BlockBehaviour RegisterBlock(Identifier id, BlockBehaviour block)
        => NcContent.AddBlock(id, block);

    //RegisterItem registers an Item subclass
    public Item RegisterItem(Identifier id, Item item) => NcContent.AddItem(id, item);
}

//NcContent content registration entry point
//Register fires once after vanilla blocks and items are in place and before the registries freeze
//Subscribe in Init; the callback runs on both the server and the client
public static class NcContent
{
    //Register the content registration window
    public static readonly NcEvent<ContentRegisterArgs> Register = new();

    private static readonly object Sync = new();
    private static readonly List<BlockBehaviour> Blocks = new();
    private static readonly List<Item> Items = new();
    private static readonly HashSet<Identifier> BlockIds = new();
    private static readonly HashSet<Identifier> ItemIds = new();
    private static bool _open;
    private static bool _fired;

    //IsOpen whether the registration window is open
    public static bool IsOpen
    {
        get { lock (Sync) return _open; }
    }

    //RegisteredBlocks blocks registered through the window
    public static IReadOnlyList<BlockBehaviour> RegisteredBlocks
    {
        get { lock (Sync) return Blocks.ToArray(); }
    }

    //RegisteredItems items registered through the window
    public static IReadOnlyList<Item> RegisteredItems
    {
        get { lock (Sync) return Items.ToArray(); }
    }

    //Fire opens the window once and dispatches the event
    internal static void Fire()
    {
        lock (Sync)
        {
            if (_fired) return;
            _fired = true;
            _open = true;
        }

        try
        {
            Register.Publish(new ContentRegisterArgs());
        }
        finally
        {
            lock (Sync) _open = false;
        }
    }

    //AddBlock registers one block and every one of its states
    internal static BlockBehaviour AddBlock(Identifier id, BlockBehaviour block)
    {
        ArgumentNullException.ThrowIfNull(block);
        lock (Sync)
        {
            if (!_open)
                throw new InvalidOperationException(
                    "Content registration window is closed; subscribe to NcContent.Register in Init.");
            if (!block.Id.Equals(id))
                throw new InvalidOperationException($"Block id mismatch: key={id} block={block.Id}");
            if (BlockIds.Contains(id) || BuiltInRegistries.BLOCK.ContainsKey(id))
                throw new InvalidOperationException($"Block {id} is already registered");
            BlockIds.Add(id);
        }

        //Build the state definition first so the palette registration sees every state with its global id
        _ = block.DefaultBlockState;
        Registry<Block>.Register(BuiltInRegistries.BLOCK, id, block);
        PalettedContainerFactory.Default.RegisterBlock(block);
        lock (Sync) Blocks.Add(block);
        Log.Info($"NacreCraft-ModApi registered block {id}");
        return block;
    }

    //AddItem registers one item
    internal static Item AddItem(Identifier id, Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        lock (Sync)
        {
            if (!_open)
                throw new InvalidOperationException(
                    "Content registration window is closed; subscribe to NcContent.Register in Init.");
            if (!item.Id.Equals(id))
                throw new InvalidOperationException($"Item id mismatch: key={id} item={item.Id}");
            if (ItemIds.Contains(id) || BuiltInRegistries.ITEM.ContainsKey(id))
                throw new InvalidOperationException($"Item {id} is already registered");
            ItemIds.Add(id);
        }

        Registry<Item>.Register(BuiltInRegistries.ITEM, id, item);
        lock (Sync) Items.Add(item);
        Log.Info($"NacreCraft-ModApi registered item {id}");
        return item;
    }
}
