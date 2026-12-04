# NacreCraft.ModApi

The mod API surface for [NacreCraft](https://github.com/NacreCraftDev/NacreCraft) — a from-scratch reimplementation of the Minecraft 26.2 kernel in C# / .NET 10.

`NacreCraft.ModApi` has two identities. It is the API surface other mods build against (event subscription, `Nc*` handles, command registration), and it is itself an ordinary mod: it ships an embedded `ncmod.json`, and the loader loads it like any other mod. This mirrors how `fabric-api` is a normal mod in the Fabric ecosystem.

## Layout

| Path | Contents |
|---|---|
| `Wrapper/` | `NcEvent<T>`, the `Nc*` facades and object handles — the public surface |
| `Capability/` | `NcBlockApiLookup` / `NcItemApiLookup` / `NcEntityApiLookup` — mod-to-mod service lookups |
| `Content/` | `NcContent` and `NcBlockSettings` — custom block and item registration |
| `Network/` | `NcNetworking` and `NcChannel` — custom payload channels |
| `Pack/` | `NcModPacks` — mod-provided data and resource packs |
| `Extension/` | `[Inject]` and `[Mixin]` attributes |
| `Internal/` | Probe types the loader injects; not part of the public surface |
| `Gui/` | Mods page injected into the server GUI (Avalonia) |

## Wrapper purity policy

Every kernel type that could show up on the public surface falls into one of three tiers:

| Tier | Rule | Types |
|---|---|---|
| Whitelisted | May appear on the public surface under a **stable promise**: if the kernel changes them, ModApi ships a compat shim instead of breaking mods | brigadier (`NacreCraft.Commands.*`), value types from `NacreCraft.Primitives` (`BlockPos`, `Vec3`, `Identifier`, `GameType`, `BlockState`), `ItemStack`, `GameProfile` |
| Wrapped | Kernel types with their own lifecycle or mutable state never appear on the public surface; mods reach them through `Nc*` facades and handles | everything else |
| Internal | Injection probes and plumbing; not an API | `Internal/*`, `Gui/*` |

The judgement rule behind the whitelist: value types and cross-mod data currencies are frozen by contract; service types that carry their own state are wrapped.

One deliberate exception lives in the wrapper layer: `NcAccess` unwraps a handle back to the kernel object and resolves members by name, so a mod can reach whatever the facades do not cover. It is an escape hatch rather than a promise — the names it uses are kernel implementation details, and a rename there breaks a mod relying on them.

Content registration v1 covers blocks and plain items: `NcContent.Register` fires after vanilla content and before the registries freeze, and `NcBlockSettings` builds a block from data. `BlockBehaviour` and `Item` are the deliberate extension-point exception to the purity policy, the same way Fabric mods subclass `Block` and `Item`. Block items are still blocked by the kernel: `BlockItem` is `sealed` and hardcodes the `minecraft:` namespace, and the placement path checks the concrete type.

Network channels v1 covers raw `byte[]` payloads: `NcNetworking.Register` creates a channel, `NcChannel.SendToPlayer` / `SendToAll` send from the server and `SendToServer` sends from the client. The kernel now registers `custom_payload` in the play clientbound protocol; the server probe covers the play phase and the client probe covers play and configuration. Typed codecs and connection lifecycle events are still missing.

Known debt, tracked for upcoming batches: `NcRecipes` (recipe types), `NcRegistries` (`Registry<T>` handles), and storage APIs. Event handler exceptions are isolated (logged, never propagated into the kernel), and cancellable events exist as a mechanism (`INcCancellable`), first used by `ServerEvents.PlayerBlockBreak`.

## Building

This project is configured by `NacreCraft.ModApi.ncproj`, not by a csproj, so `dotnet build` does not apply. Build it with `pit`, the NacreCraft mod development CLI:

```powershell
dotnet tool install -g NacreCraft.Pit
```

Then, from this directory:

```powershell
pit build       # check, compile and deploy, this is the one to run
pit restore     # fetch the declared packages into Build/packages without building
pit clean       # drop the build cache, --all drops the downloads as well
```

`pit build` syncs the kernel reference assemblies and the packages declared in the `.ncproj` under `Build`, compiles the project with Roslyn, and copies the built dll into `run/mods` right after a successful build, as `<Deploy>` says. The build is incremental: rerunning it with nothing changed reports `Up to date` and writes nothing.

To try a locally built ModApi from inside another mod's project, note that `pit build` re-syncs that project's `Build/kernel` from the kernel cache on every run, so a hand-copied `NacreCraft.ModApi.dll` placed there is replaced before the mod compiles. Restore the `csproj` that `pit upgrade` left behind as `.bak` and build that with `dotnet build` instead; that path does not touch `Build/kernel`.

## Documentation

- [Mod API reference](https://github.com/NacreCraftDev/NacreCraft/blob/main/docs/mod-api.md)
- [Modding guide](https://github.com/NacreCraftDev/NacreCraft/blob/main/docs/modding-guide.md)

## License

Apache-2.0 — see [LICENSE](./LICENSE).
