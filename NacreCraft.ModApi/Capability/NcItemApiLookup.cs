namespace NacreCraft.ModApi.Capability;

using System.Collections.Concurrent;
using Item = NacreCraft.Registry.Item;
using ItemStack = NacreCraft.Game.World.Items.ItemStack;

//NcItemApiProvider resolves a service from an item stack
//The nullable result means "this item does not expose the service"; it is not a failure
public delegate TApi? NcItemApiProvider<TApi, in TContext>(ItemStack stack, TContext context)
    where TApi : class;

//NcItemApiLookup mod-facing capability registry for items, the counterpart of Fabric's ItemApiLookup
//Providers are registered during mod init and queried at runtime; a lookup never touches kernel code
public sealed class NcItemApiLookup<TApi, TContext> where TApi : class
{
    private static readonly ConcurrentDictionary<string, NcItemApiLookup<TApi, TContext>> Lookups =
        new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<Item, NcItemApiProvider<TApi, TContext>> _items =
        new(ReferenceEqualityComparer.Instance);

    private volatile NcItemApiProvider<TApi, TContext>? _fallback;

    private NcItemApiLookup(string id) => Id = id;

    //Id lookup name, also what mods use to find the same registry from another assembly
    public string Id { get; }

    //Get returns the lookup registered under id, creating it on first use
    //The same id always yields the same instance for a given service and context type
    public static NcItemApiLookup<TApi, TContext> Get(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        return Lookups.GetOrAdd(id, static key => new NcItemApiLookup<TApi, TContext>(key));
    }

    //RegisterForItems binds a provider to specific item types
    //A duplicate registration throws: it is an init-time mistake and silent last-wins hides mod conflicts
    public void RegisterForItems(NcItemApiProvider<TApi, TContext> provider, params Item[] items)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(items);

        foreach (var item in items)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (!_items.TryAdd(item, provider))
            {
                throw new InvalidOperationException(
                    $"Item '{item.GetType().Name}' already has a provider in lookup '{Id}'.");
            }
        }
    }

    //RegisterFallback sets the provider used when no item-specific provider matched
    //Registering twice replaces the previous fallback
    public void RegisterFallback(NcItemApiProvider<TApi, TContext> provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _fallback = provider;
    }

    //Find resolves the service for an item stack
    //An empty stack never resolves, so callers do not have to guard against it
    public TApi? Find(ItemStack stack, TContext context)
    {
        ArgumentNullException.ThrowIfNull(stack);

        if (stack.IsEmpty())
        {
            return null;
        }

        if (_items.TryGetValue(stack.GetItem(), out var provider))
        {
            return provider(stack, context);
        }

        return _fallback?.Invoke(stack, context);
    }
}
