using System.Reflection;

namespace NacreCraft.ModApi.Pack;

//NcPackSide which resource roots a contributed pack is staged into
//Both is the usual choice; the server process only ever stages ServerData and the client only ClientResources
public enum NcPackSide
{
    Both,
    ServerData,
    ClientResources,
}

//NcPackKind where a pack's bytes come from
public enum NcPackKind
{
    //Resources embedded in the mod assembly under data/ and assets/
    Embedded,
    //A directory holding data/ or assets/ plus, optionally, pack.mcmeta
    Folder,
    //A .zip holding the same layout
    Zip,
}

//NcModPack one data/resource pack contributed by a mod
//Register during Init; staging happens later, once the pack repository is built, so files are never written before every mod had its say
public sealed class NcModPack
{
    internal NcModPack(string id, NcPackKind kind, string path, Assembly? assembly, NcPackSide side, int priority,
        bool enabledByDefault)
    {
        Id = id;
        Kind = kind;
        Path = path;
        Assembly = assembly;
        Side = side;
        Priority = priority;
        EnabledByDefault = enabledByDefault;
    }

    //Id stable identifier, also the name key in the config file
    public string Id { get; }

    //Kind where the bytes come from
    public NcPackKind Kind { get; }

    //Path folder or zip path for the folder and zip kinds, empty for embedded
    public string Path { get; }

    //Assembly the mod assembly holding the embedded resources, null for the other kinds
    public Assembly? Assembly { get; }

    //Side which roots this pack may be staged into
    public NcPackSide Side { get; }

    //Priority higher wins when two mod packs provide the same resource
    public int Priority { get; }

    //EnabledByDefault value written into the config the first time this pack is seen
    public bool EnabledByDefault { get; }
}

//NcModPacks registration entry point for mod provided data and resource packs
//A registered pack is copied into datapacks/ or resourcepacks/ as a folder named ncmod-<id> before the pack repository scans them
//Enable state and priority live in config/nacrecraft-modapi/mod_packs.json, so a server owner can turn a pack off without rebuilding the mod
public static class NcModPacks
{
    private static readonly List<NcModPack> Entries = new();
    private static readonly Dictionary<string, NcModPack> ById = new(StringComparer.Ordinal);
    private static readonly object Sync = new();

    //Registered every pack registered so far, in registration order
    public static IReadOnlyList<NcModPack> Registered
    {
        get
        {
            lock (Sync)
            {
                return Entries.ToArray();
            }
        }
    }

    //Register a pack whose content is embedded in the calling mod assembly
    //Resources named data/... and assets/... are taken as pack content, together with pack.mcmeta and pack.png when present
    public static NcModPack Register(string id, NcPackSide side = NcPackSide.Both, int priority = 0,
        bool enabledByDefault = true)
        => Register(id, Assembly.GetCallingAssembly(), side, priority, enabledByDefault);

    //Register an embedded pack for an explicit assembly, for wrappers that call this on a mod's behalf
    public static NcModPack Register(string id, Assembly assembly, NcPackSide side = NcPackSide.Both, int priority = 0,
        bool enabledByDefault = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentNullException.ThrowIfNull(assembly);
        return Add(new NcModPack(id, NcPackKind.Embedded, string.Empty, assembly, side, priority, enabledByDefault));
    }

    //RegisterFolder a pack kept in a directory, which may be edited between runs
    public static NcModPack RegisterFolder(string id, string path, NcPackSide side = NcPackSide.Both, int priority = 0,
        bool enabledByDefault = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Add(new NcModPack(id, NcPackKind.Folder, path, null, side, priority, enabledByDefault));
    }

    //RegisterZip a pack kept in a .zip, extracted into the staging folder on first use
    public static NcModPack RegisterZip(string id, string path, NcPackSide side = NcPackSide.Both, int priority = 0,
        bool enabledByDefault = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Add(new NcModPack(id, NcPackKind.Zip, path, null, side, priority, enabledByDefault));
    }

    //Add rejects a duplicate id: two registrations fighting over one staging folder is an init-time mistake
    private static NcModPack Add(NcModPack pack)
    {
        lock (Sync)
        {
            if (ById.ContainsKey(pack.Id))
                throw new InvalidOperationException($"A mod pack with id '{pack.Id}' is already registered.");
            ById[pack.Id] = pack;
            Entries.Add(pack);
            return pack;
        }
    }
}
