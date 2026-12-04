namespace NacreCraft.ModApi.Capability;

using System.Collections.Concurrent;
using Entity = NacreCraft.Registry.Entity;
using EntityType = NacreCraft.Registry.EntityType<object>;

//NcEntityApiProvider resolves a service from an entity instance
//The nullable result means "this entity does not expose the service"; it is not a failure
public delegate TApi? NcEntityApiProvider<TApi, in TContext>(Entity entity, TContext context)
    where TApi : class;

//NcEntityApiLookup mod-facing capability registry for entities, the counterpart of Fabric's EntityApiLookup
//Providers are registered during mod init and queried at runtime; a lookup never touches kernel code
public sealed class NcEntityApiLookup<TApi, TContext> where TApi : class
{
    private static readonly ConcurrentDictionary<string, NcEntityApiLookup<TApi, TContext>> Lookups =
        new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<EntityType, NcEntityApiProvider<TApi, TContext>> _types =
        new(ReferenceEqualityComparer.Instance);

    private volatile NcEntityApiProvider<TApi, TContext>? _fallback;

    private NcEntityApiLookup(string id) => Id = id;

    //Id lookup name, also what mods use to find the same registry from another assembly
    public string Id { get; }

    //Get returns the lookup registered under id, creating it on first use
    //The same id always yields the same instance for a given service and context type
    public static NcEntityApiLookup<TApi, TContext> Get(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        return Lookups.GetOrAdd(id, static key => new NcEntityApiLookup<TApi, TContext>(key));
    }

    //RegisterForTypes binds a provider to specific entity types
    //A duplicate registration throws: it is an init-time mistake and silent last-wins hides mod conflicts
    public void RegisterForTypes(NcEntityApiProvider<TApi, TContext> provider, params EntityType[] types)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(types);

        foreach (var type in types)
        {
            ArgumentNullException.ThrowIfNull(type);
            if (!_types.TryAdd(type, provider))
            {
                throw new InvalidOperationException(
                    $"Entity type '{type.Id}' already has a provider in lookup '{Id}'.");
            }
        }
    }

    //RegisterFallback sets the provider used when no type-specific provider matched
    //Registering twice replaces the previous fallback
    public void RegisterFallback(NcEntityApiProvider<TApi, TContext> provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _fallback = provider;
    }

    //Find resolves the service for an entity
    //Entities without a resolved type fall through to the fallback provider
    public TApi? Find(Entity entity, TContext context)
    {
        ArgumentNullException.ThrowIfNull(entity);

        var type = entity.Type;
        if (type is not null && _types.TryGetValue(type, out var provider))
        {
            return provider(entity, context);
        }

        return _fallback?.Invoke(entity, context);
    }
}
