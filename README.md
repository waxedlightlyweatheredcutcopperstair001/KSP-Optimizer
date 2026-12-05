# KSP Optimizer

Frame-time readout and low-risk performance fixes for KSP 1.12.5 (Windows, DirectX 11), made to work alongside
KSPCommunityFixes. Player docs: `package/README.md`. Research behind it (what was found, rated, and why some
items were dropped): `../Performance Findings.md` next to this repository.

| Path | What |
|---|---|
| `src/Core/` | Pure logic, unit-tested: `FrameStats` (rolling and per-scene frame statistics), `RateGate` (delta-V cap decision), `HeapPlan`, `DeepReport` (deep-timing report), `Phase2` (throttle rules, load and render reports), `TextureMath`/`TextureReport` (texture memory and the audit report) |
| `src/Ksp/Optimizer.cs` | The add-on: start-up at the first main menu, toolbar button, once-a-second work, per-scene summary |
| `src/Ksp/FrameTimer.cs` | Begin/end markers inserted round Unity player-loop systems (`PlayerLoop.SetPlayerLoop`); removes only its own |
| `src/Ksp/Fixes.cs` | `Portraits` (Kerbal.updIntervalYield), `DeltaVCap` (Harmony prefix on VesselDeltaV.CheckDirtyAndRun), `CollisionReuse`, `HeapReserve` |
| `src/Ksp/DeepTiming.cs` | Built-in profiler: Harmony prefix + finalizer (own ID `KSPOptimizer.DeepTiming`, all removed after) on live MonoBehaviours' Update/FixedUpdate/LateUpdate/OnGUI and PartModules' OnUpdate/OnFixedUpdate, exclusive time via a call stack, cameras via `Camera.onPreCull`/`onPostRender`; report from `Core/DeepReport` |
| `src/Ksp/DistantThrottle.cs` | Harmony prefixes on `VesselPrecalculate.FixedUpdate` and `Vessel.Update`: unloaded SpaceObject/Debris/Unknown vessels beyond 4x load range (min 500 km) run 1 call in N, staggered, always after 10 s game time (orbits still update every step: `OrbitDriver.FixedUpdate` does it when `MainPhysics` didn't queue it); rules in `Core/Phase2.cs` `ThrottleRule` |
| `src/Ksp/LoadTiming.cs` | `LoadTiming` (own Harmony ID; `AddonLoader.StartAddon`, `PartLoader.ParsePart`/`CreatePartIcon`, `Part.AddModule`, `PartModule.Load`; started in `Optimizer.Awake` at Instantly, removed at the main menu) |
| `src/Ksp/RenderCensus.cs` | Visible renderers by mod, cameras, lights, and an IL scan for `QualitySettings` setters |
| `src/Ksp/ShadowBudget.cs` | Opt-in caps on `QualitySettings.shadowDistance`/`shadowCascades` in `Camera.onPreCull` (flight, space centre); shadows off on directional lights a brighter one already covers (per culling mask: local, scaled, IVA suns kept; `ShadowRule.KeepByCoverage`), and on lamps (restored on off/scene change) |
| `src/Ksp/LazyIcons.cs` | Prefix on `PartLoader.CreatePartIcon` during loading returns an `IconPlaceholder`; real icons built at the main menu within 8 ms/frame and all at once on leaving it; fixes `APFinderByIcon` and `AvailablePart._iconRenderers` |
| `src/Ksp/Ported/Hyperdrive.cs` | Features ported from Hyperdrive (MIT, notice in LICENSE), compiled against `lib/0Harmony.dll` (reference only); each with its own Harmony ID `KSPOptimizer.<Name>`. Only reached through `NoInlining` methods guarded by `HarmonyBridge.Present` |
| `src/Core/ZFight.cs`, `src/Ksp/ZFightFix.cs` | Z-fighting: same-facing triangles of two parts coplanar within 1 mm and overlapping (`ZFight.AnyFight`, grid search); winner = smaller `ZOrder.Key(depth, index in parts list)`; losers get levels and are moved `ZOrder.Nudge` m away from each camera in `Camera.onPreCull`, restored in `onPostRender` (only leaf renderer objects without collider/rigidbody); rescans debounced on editor/vessel events, 3 ms per frame |
| `src/Ksp/PartCulling.cs` | `EnclosedParts` (stock `ModuleCargoBay` shields that are `ClosedAndLocked()`, every mesh corner inside the bay's own mesh box in its frame, camera outside the box + margin; `Renderer.forceRenderingOff`) and `SmallPartShadows` (`shadowCastingMode` Off under a size, originals restored); `PartMeshes` walks a part's own transforms, skipping child parts and cameras |
| `src/Ksp/Diagnostics.cs` | `TextureAuditor` and the diagnostics line |
| `src/Ksp/MainWindow.cs`, `Style.cs`, `Settings.cs`, `HarmonyBridge.cs`, `Log.cs` | Window (shared dark/orange theme), settings, Harmony by reflection, `[KSPO]` log tag |
| `tests/` | Console tests for `src/Core` |
| `tools/` | `build.py`, `package.py` (`--deploy`), `make.py`, `release.py`, `localconfig.py` |

## Build

`config.local.json` (copy `config.example.json`): `kspRoot` = a KSP folder with `KSP_x64_Data/Managed` (on Linux,
`../KSPRoot`, which links to the Managed DLLs).

- Linux: `python3 tools/build.py`, then
  `DOTNET_ROLL_FORWARD=Major ~/.dotnet/dotnet run --project tests/KSPOptimizer.Tests.csproj -c Release`, then
  `python3 tools/package.py`.
- Windows: `py tools\make.py --deploy` (plugin, tests, package, install; KSP must be closed; keeps `PluginData`).

The older features bind Harmony by reflection (`HarmonyBridge`); the Hyperdrive ports compile against `lib/0Harmony.dll`
(2.2.1, as HarmonyKSP; not packaged). Without HarmonyKSP every Harmony-based feature is off and the rest works.

## Rules

- IMGUI: controls that depend on a toggle follow its state from before the click (`MainWindow.Toggle`), or the
  layout pass and the event pass see different control counts and Unity throws.

- `PartDatabase.cfg` going missing after a mod change is ModuleManager's doing (it deletes it when patches change):
  never restore it (0.5.0-0.6.1 did; removed).

- Check KSPCommunityFixes' source (`../upstream/KSPCommunityFixes-upstream`) before adding a fix: don't redo or
  fight its patches.
- Anything that could change another mod's behaviour ships off by default.
- Nothing runs during loading; everything starts at the first main menu.

Version in `src/AssemblyInfo.cs` (informational + `X.Y.Z.0` + `KSPAssembly("KSPOptimizer", X, Y)`); player notes in
`package/`. Log tag `[KSPO]`. MIT.
