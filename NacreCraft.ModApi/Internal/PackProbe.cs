using System.Runtime.CompilerServices;
using NacreCraft.ModApi.Pack;
using NacreCraft.Resources;
//The mod pack namespace and the kernel pack type share a name, so the kernel type gets a local alias
using ResourcePack = NacreCraft.Resources.Pack;

namespace NacreCraft.ModApi.Internal;

//PackProbe hooks pack discovery and selection so mod provided packs can join the repository
//Discovery runs before the repository is built, which is the only moment staged folders can still be added
//The selection hook then filters disabled packs and orders the mod packs by priority
public static class PackProbe
{
    //OnServerLoadPacks stages the server side packs, lets the source scan as usual, then scans datapacks/
    //The server ships only the built-in pack source, so an extra folder scan is what makes script and data packs visible at all
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnServerLoadPacks(object self, object consumer)
    {
        ModPackCatalog.Prepare(NcPackSide.ServerData);

        var source = (IRepositorySource)self;
        var callback = (Action<ResourcePack>)consumer;
        source.LoadPacks(callback);

        var staged = new FolderRepositorySource(AppPaths.DatapacksDir, PackType.ServerData, PackSource.Default);
        staged.LoadPacks(callback);
    }

    //OnClientLoadPacks stages the client side packs before the client's own resourcepacks source scans
    //The client already passes that source itself, so nothing has to be added here
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnClientLoadPacks(object self, object consumer)
    {
        ModPackCatalog.Prepare(NcPackSide.ClientResources);
        ((IRepositorySource)self).LoadPacks((Action<ResourcePack>)consumer);
    }

    //OnSetSelected filters and reorders the selection before the kernel stores it
    //Disabled mod packs are dropped even if an older config still named them, and mod packs are appended once on the first call
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void OnSetSelected(object self, object ids)
    {
        var repository = (PackRepository)self;
        var requested = ((IEnumerable<string>)ids).ToArray();
        repository.SetSelected(ModPackCatalog.Arrange(requested));
    }
}
