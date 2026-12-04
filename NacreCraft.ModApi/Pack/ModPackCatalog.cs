using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NacreCraft.Logging;
using NacreCraft.Resources;

namespace NacreCraft.ModApi.Pack;

//ModPackCatalog turns registered mod packs into real pack folders and decides which of them take part in the selection
//Staging runs once, right before the kernel builds its PackRepository, because mods load before the server or client starts
//Config file: config/nacrecraft-modapi/mod_packs.json, keyed by pack id
internal static class ModPackCatalog
{
    //Every staged pack folder starts with this, which is also how its repository id is recognized later
    private const string FolderPrefix = "ncmod-";

    //Marker written into a staged folder so a later run can tell its own output from a hand-made pack
    private const string MarkerFile = ".ncmod-pack.json";

    private static readonly object Sync = new();
    private static readonly Dictionary<string, NcModPack> Active = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, PackSetting> Settings = new(StringComparer.Ordinal);
    private static bool _prepared;
    private static bool _firstArrange = true;

    //ConfigPath where enable state and priority are stored
    private static string ConfigPath => Path.Combine(AppPaths.BaseDirectory, "config", "nacrecraft-modapi",
        "mod_packs.json");

    //Prepare stages every registered pack for the given side and writes the config file
    //Idempotent; the first call after mod loading does the work
    internal static void Prepare(NcPackSide side)
    {
        lock (Sync)
        {
            if (_prepared) return;
            _prepared = true;

            var entries = NcModPacks.Registered;
            LoadSettings(entries);

            var root = side == NcPackSide.ServerData ? AppPaths.DatapacksDir : AppPaths.ResourcePacksDir;
            try
            {
                Directory.CreateDirectory(root);
            }
            catch (Exception ex)
            {
                Log.Warning($"[packs] cannot create {root}: {ex.Message}");
                return;
            }

            var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pack in entries)
            {
                if (pack.Side != NcPackSide.Both && pack.Side != side)
                    continue;

                var folder = FolderPrefix + SafeName(pack.Id);
                owned.Add(folder);
                var target = Path.Combine(root, folder);
                var setting = Settings[pack.Id];

                if (!setting.Enabled)
                {
                    DeleteDirectory(target);
                    Log.Info($"[packs] {pack.Id} disabled, not staged");
                    continue;
                }

                var stamp = ComputeStamp(pack);
                if (IsCurrent(target, pack.Id, stamp))
                {
                    Active[pack.Id] = pack;
                    continue;
                }

                try
                {
                    DeleteDirectory(target);
                    Directory.CreateDirectory(target);
                    Materialize(pack, target);
                    EnsureMetadata(pack, target, side);
                    WriteMarker(target, pack.Id, stamp);
                    Active[pack.Id] = pack;
                    Log.Info($"[packs] staged {pack.Id} into {target}");
                }
                catch (Exception ex)
                {
                    Log.Warning($"[packs] failed to stage {pack.Id}: {ex.Message}");
                    DeleteDirectory(target);
                }
            }

            RemoveStale(root, owned);
        }
    }

    //Arrange reorders and filters the ids a pack repository is about to select
    //Non mod packs keep their relative order; mod packs sit above vanilla but below user packs, ordered by priority
    internal static IReadOnlyList<string> Arrange(IReadOnlyList<string> requested)
    {
        lock (Sync)
        {
            var appendMissing = _firstArrange;
            _firstArrange = false;

            var others = new List<string>();
            var mods = new List<(string Id, int Priority)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var id in requested)
            {
                if (!seen.Add(id)) continue;
                if (!TryGetModId(id, out var packId))
                {
                    others.Add(id);
                    continue;
                }

                //A pack disabled in the config is dropped even when an older selection still names it
                if (!Active.ContainsKey(packId)) continue;
                mods.Add((id, PriorityOf(packId)));
            }

            if (appendMissing)
            {
                foreach (var packId in Active.Keys)
                {
                    var id = "file/" + FolderPrefix + SafeName(packId);
                    if (!seen.Contains(id)) mods.Add((id, PriorityOf(packId)));
                }
            }

            mods.Sort((left, right) =>
            {
                var byRank = left.Priority.CompareTo(right.Priority);
                return byRank != 0 ? byRank : string.CompareOrdinal(left.Id, right.Id);
            });

            var insertAt = others.FindIndex(id => id.StartsWith("file/", StringComparison.Ordinal));
            if (insertAt < 0) insertAt = others.Count;
            others.InsertRange(insertAt, mods.Select(entry => entry.Id));
            return others;
        }
    }

    //PriorityOf effective priority of a registered pack, zero when the config never named it
    private static int PriorityOf(string packId)
        => Settings.TryGetValue(packId, out var setting) ? setting.Priority : 0;

    //TryGetModId maps a repository id such as file/ncmod-x back to the registered pack id
    private static bool TryGetModId(string repositoryId, out string packId)
    {
        packId = string.Empty;
        if (!repositoryId.StartsWith("file/" + FolderPrefix, StringComparison.Ordinal))
            return false;
        packId = repositoryId[("file/" + FolderPrefix).Length..];
        return packId.Length > 0;
    }

    //LoadSettings reads the config and writes back any pack it has never seen
    //An id that is no longer registered stays in the file untouched, so removing a mod and adding it back keeps its state
    private static void LoadSettings(IReadOnlyList<NcModPack> entries)
    {
        var node = ReadConfig();
        var packs = node["packs"] as JsonObject;
        if (packs is null)
        {
            packs = new JsonObject();
            node["packs"] = packs;
        }

        var changed = false;
        foreach (var pack in entries)
        {
            if (packs[pack.Id] is not JsonObject entry)
            {
                entry = new JsonObject
                {
                    ["enabled"] = pack.EnabledByDefault,
                    ["priority"] = pack.Priority,
                };
                packs[pack.Id] = entry;
                changed = true;
            }

            var enabled = entry["enabled"]?.GetValue<bool>() ?? pack.EnabledByDefault;
            var priority = entry["priority"]?.GetValue<int>() ?? pack.Priority;
            Settings[pack.Id] = new PackSetting(enabled, priority);
        }

        if (!changed) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            File.WriteAllText(ConfigPath, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            Log.Warning($"[packs] cannot write {ConfigPath}: {ex.Message}");
        }
    }

    //ReadConfig parses the config, falling back to an empty document when it is missing or broken
    private static JsonObject ReadConfig()
    {
        try
        {
            if (!File.Exists(ConfigPath)) return new JsonObject();
            return JsonNode.Parse(File.ReadAllText(ConfigPath)) as JsonObject ?? new JsonObject();
        }
        catch (Exception ex)
        {
            Log.Warning($"[packs] cannot read {ConfigPath}: {ex.Message}");
            return new JsonObject();
        }
    }

    //Materialize copies or extracts the pack content into the staging folder
    private static void Materialize(NcModPack pack, string target)
    {
        switch (pack.Kind)
        {
            case NcPackKind.Embedded:
                MaterializeEmbedded(pack, target);
                return;
            case NcPackKind.Folder:
                CopyDirectory(pack.Path, target);
                return;
            case NcPackKind.Zip:
                ZipFile.ExtractToDirectory(pack.Path, target, overwriteFiles: true);
                FlattenSingleRoot(target);
                return;
        }
    }

    //MaterializeEmbedded writes the manifest resources that already follow the pack layout
    //Only data/, assets/, pack.mcmeta and pack.png are taken; the manifest itself and embedded libraries stay out
    private static void MaterializeEmbedded(NcModPack pack, string target)
    {
        var assembly = pack.Assembly!;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            var relative = name.Replace('\\', '/');
            if (!IsPackPath(relative))
                continue;

            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null) continue;

            var destination = Path.Combine(target, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using var file = File.Create(destination);
            stream.CopyTo(file);
        }
    }

    //IsPackPath whether an embedded resource name is pack content rather than mod metadata
    private static bool IsPackPath(string name)
        => name.StartsWith("data/", StringComparison.OrdinalIgnoreCase)
           || name.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, "pack.mcmeta", StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, "pack.png", StringComparison.OrdinalIgnoreCase);

    //CopyDirectory mirrors a folder pack into the staging folder
    private static void CopyDirectory(string source, string target)
    {
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            if (string.Equals(Path.GetFileName(file), MarkerFile, StringComparison.Ordinal)) continue;
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }
    }

    //FlattenSingleRoot drops one wrapping directory, which is what most zip tools produce
    private static void FlattenSingleRoot(string target)
    {
        if (File.Exists(Path.Combine(target, "pack.mcmeta"))) return;
        var directories = Directory.GetDirectories(target);
        var files = Directory.GetFiles(target);
        if (directories.Length != 1 || files.Length != 0) return;

        var root = directories[0];
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(file, destination, overwrite: true);
        }

        Directory.Delete(root, recursive: true);
    }

    //EnsureMetadata writes a pack.mcmeta when the pack did not ship one, using the running format so it is never rejected
    private static void EnsureMetadata(NcModPack pack, string target, NcPackSide side)
    {
        var path = Path.Combine(target, "pack.mcmeta");
        if (File.Exists(path)) return;

        var format = PackCompatibilityRules.GameFormat(
            side == NcPackSide.ClientResources ? PackType.ClientResources : PackType.ServerData);
        var text = new StringBuilder()
            .Append("{\n  \"pack\": {\n")
            .Append("    \"description\": ").Append(JsonSerializer.Serialize(pack.Id)).Append(",\n")
            .Append("    \"supported_formats\": [[")
            .Append(format.Major).Append(", ").Append(format.Minor).Append("], [")
            .Append(format.Major).Append(", ").Append(PackFormat.MaxMinor).Append("]]\n")
            .Append("  }\n}\n")
            .ToString();
        File.WriteAllText(path, text);
    }

    //ComputeStamp a cheap fingerprint of the source, used to skip staging when nothing changed
    private static string ComputeStamp(NcModPack pack)
    {
        switch (pack.Kind)
        {
            case NcPackKind.Embedded:
            {
                var assembly = pack.Assembly!;
                var stamp = assembly.GetName().Version?.ToString() ?? "0";
                //Mod assemblies load from a stream, so Location is empty; the deployed dll is the file that changes on rebuild
                var deployed = Path.Combine(AppPaths.BaseDirectory, "mods", assembly.GetName().Name + ".dll");
                if (File.Exists(deployed))
                    return stamp + "|" + new FileInfo(deployed).Length + "|" + File.GetLastWriteTimeUtc(deployed).Ticks;
                var location = assembly.Location;
                if (!string.IsNullOrEmpty(location) && File.Exists(location))
                    stamp += "|" + new FileInfo(location).Length + "|" + File.GetLastWriteTimeUtc(location).Ticks;
                return stamp;
            }
            case NcPackKind.Zip when File.Exists(pack.Path):
                return "zip|" + new FileInfo(pack.Path).Length + "|" + File.GetLastWriteTimeUtc(pack.Path).Ticks;
            case NcPackKind.Folder when Directory.Exists(pack.Path):
            {
                long newest = 0;
                long total = 0;
                var count = 0;
                foreach (var file in Directory.EnumerateFiles(pack.Path, "*", SearchOption.AllDirectories))
                {
                    var info = new FileInfo(file);
                    newest = Math.Max(newest, info.LastWriteTimeUtc.Ticks);
                    total += info.Length;
                    count++;
                }

                return $"dir|{count}|{total}|{newest}";
            }
            default:
                return "missing";
        }
    }

    //IsCurrent whether the staging folder already holds this exact source
    private static bool IsCurrent(string target, string packId, string stamp)
    {
        var marker = Path.Combine(target, MarkerFile);
        if (!File.Exists(marker) || !Directory.Exists(target)) return false;
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(marker)) as JsonObject;
            return node?["id"]?.GetValue<string>() == packId
                   && node?["stamp"]?.GetValue<string>() == stamp;
        }
        catch
        {
            return false;
        }
    }

    //WriteMarker records which pack the folder belongs to and which source produced it
    private static void WriteMarker(string target, string packId, string stamp)
        => File.WriteAllText(Path.Combine(target, MarkerFile), new JsonObject
        {
            ["id"] = packId,
            ["stamp"] = stamp,
        }.ToJsonString());

    //RemoveStale deletes staged folders whose mod is gone or was disabled
    private static void RemoveStale(string root, HashSet<string> owned)
    {
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(root, FolderPrefix + "*"))
            {
                if (owned.Contains(Path.GetFileName(directory))) continue;
                DeleteDirectory(directory);
                Log.Info($"[packs] removed stale staging {directory}");
            }
        }
        catch (Exception ex)
        {
            Log.Warning($"[packs] cannot clean {root}: {ex.Message}");
        }
    }

    //DeleteDirectory removes a staging folder, tolerating a missing one
    private static void DeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception ex)
        {
            Log.Warning($"[packs] cannot delete {path}: {ex.Message}");
        }
    }

    //SafeName turns a pack id into a folder-safe name; the id itself stays untouched everywhere else
    private static string SafeName(string id)
    {
        var builder = new StringBuilder(id.Length);
        foreach (var ch in id)
            builder.Append(char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' ? ch : '-');
        return builder.ToString().ToLowerInvariant();
    }

    //PackSetting effective enable state and priority for one pack
    private readonly record struct PackSetting(bool Enabled, int Priority);
}
