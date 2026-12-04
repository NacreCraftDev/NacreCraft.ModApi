namespace NacreCraft.ModApi.Capability;

using System.Collections.Concurrent;
using NacreCraft.ModApi.Wrapper;
using NacreCraft.Primitives;
using Block = NacreCraft.Registry.Block;
using BlockEntity = NacreCraft.Game.World.Level.Block.BlockEntity;
using BlockEntityType = NacreCraft.Game.World.Level.Block.BlockEntityType;
using BlockState = NacreCraft.Registry.State.BlockState;

//NcBlockApiProvider resolves a service from a block state and, when present, its block entity
//The nullable result means "this block does not expose the service"; it is not a failure
public delegate TApi? NcBlockApiProvider<TApi, in TContext>(BlockState state, BlockEntity? blockEntity, TContext context)
    where TApi : class;

//NcBlockEntityApiProvider resolves a service from a block entity alone
//Use it when the service lives in the block entity's mutable state, not in the block type
public delegate TApi? NcBlockEntityApiProvider<TApi, in TContext>(BlockEntity blockEntity, TContext context)
    where TApi : class;

//NcBlockApiLookup mod-facing capability registry, the counterpart of Fabric's BlockApiLookup
//Providers are registered during mod init and queried at runtime; a lookup never touches kernel code
public sealed class NcBlockApiLookup<TApi, TContext> where TApi : class
{
    private static readonly ConcurrentDictionary<string, NcBlockApiLookup<TApi, TContext>> Lookups =
        new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<Block, NcBlockApiProvider<TApi, TContext>> _blocks =
        new(ReferenceEqualityComparer.Instance);

    private readonly ConcurrentDictionary<BlockEntityType, NcBlockEntityApiProvider<TApi, TContext>> _blockEntities =
        new(ReferenceEqualityComparer.Instance);

    private volatile NcBlockApiProvider<TApi, TContext>? _fallback;

    private NcBlockApiLookup(string id) => Id = id;

    //Id lookup name, also what mods use to find the same registry from another assembly
    public string Id { get; }

    //Get returns the lookup registered under id, creating it on first use
    //The same id always yields the same instance for a given service and context type
    public static NcBlockApiLookup<TApi, TContext> Get(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        return Lookups.GetOrAdd(id, static key => new NcBlockApiLookup<TApi, TContext>(key));
    }

    //RegisterForBlocks binds a provider to specific block types
    //A duplicate registration throws: it is an init-time mistake and silent last-wins hides mod conflicts
    public void RegisterForBlocks(NcBlockApiProvider<TApi, TContext> provider, params Block[] blocks)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(blocks);

        foreach (var block in blocks)
        {
            ArgumentNullException.ThrowIfNull(block);
            if (!_blocks.TryAdd(block, provider))
            {
                throw new InvalidOperationException(
                    $"Block '{block.Id}' already has a provider in lookup '{Id}'.");
            }
        }
    }

    //RegisterForBlockEntities binds a provider to block entity types
    //Block entity providers are consulted before block providers
    public void RegisterForBlockEntities(NcBlockEntityApiProvider<TApi, TContext> provider, params BlockEntityType[] types)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(types);

        foreach (var type in types)
        {
            ArgumentNullException.ThrowIfNull(type);
            if (!_blockEntities.TryAdd(type, provider))
            {
                throw new InvalidOperationException(
                    $"Block entity type '{type.Id}' already has a provider in lookup '{Id}'.");
            }
        }
    }

    //RegisterFallback sets the provider used when no type-specific provider matched
    //Registering twice replaces the previous fallback
    public void RegisterFallback(NcBlockApiProvider<TApi, TContext> provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _fallback = provider;
    }

    //Find resolves the service for a block state, preferring the block entity provider when one exists
    public TApi? Find(BlockState state, BlockEntity? blockEntity, TContext context)
    {
        if (blockEntity is not null && _blockEntities.TryGetValue(blockEntity.Type, out var entityProvider))
        {
            return entityProvider(blockEntity, context);
        }

        if (_blocks.TryGetValue(state.Owner, out var blockProvider))
        {
            return blockProvider(state, blockEntity, context);
        }

        return _fallback?.Invoke(state, blockEntity, context);
    }

    //Find resolves the service at a world position
    //Returns null when the chunk is not loaded, matching the caller's view that there is no block there
    public TApi? Find(NcLevel level, BlockPos pos, TContext context)
    {
        ArgumentNullException.ThrowIfNull(level);

        var state = level.Inner.GetBlockState(pos);
        if (state is null)
        {
            return null;
        }

        var blockEntity = level.Inner.GetBlockEntity<BlockEntity>(pos);
        return Find(state.Value, blockEntity, context);
    }
}
