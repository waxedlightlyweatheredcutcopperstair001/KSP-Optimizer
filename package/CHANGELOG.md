# KSP Optimizer changelog

## 1.1.0

- Z-fighting fix (on by default, editor and flight): overlapping same-plane surfaces of two parts no longer flicker.
  The part closer to the root wins, then the one placed earlier; the other is drawn a sub-pixel distance behind,
  only while each camera renders.

## 1.0.0

First full version. Fixes from a code review of everything up to 0.8.0:
- Save retry: a write that succeeded on a retry now reports success to the caller (it returned false).
- Window: turning on a feature with extra controls (shadow budget, distant objects, portraits, delta-V cap, small
  part shadows, Show debug) no longer makes IMGUI log a layout error on the click; the controls appear a frame later.
- Deferred icons: KSPCommunityFixes is no longer treated as a mod that reads part icons (it only does so while copying
  the built-in parts, before any part is compiled), so parts with its modules get deferred icons too; placeholder icons
  are no longer destroyed once replaced, so a mod that kept a reference gets an empty object instead of an error.
- Enclosed parts: destroyed parts and bays are forgotten every 10 s.
- Documentation: distant objects keep their orbits updated every step (only the vessel bookkeeping is throttled);
  enclosed parts use the bay's bounding box.

## 0.8.0

- Enclosed parts (on by default): parts entirely inside a closed cargo bay, service bay or fairing aren't drawn while
  the camera is outside it (no main or shadow draws). Checked against the bay's own meshes, so parts sticking out
  stay visible; drawn again as soon as the doors move. Not in IVA.
- Small part shadows off (off by default): parts under a chosen size (0.75 m) cast no shadows.

## 0.7.0

Ported from Hyperdrive 1.0.1 (Warnix, MIT), each with its own switch in a "From Hyperdrive" section:
- Part event lookups: part and module event/action delegates bound once per type (loading and every vessel load).
- Loading boost: High background loading priority, larger texture upload slices and no vsync or frame cap while KSP
  loads; restored at the main menu.
- Crash freezes: when parts break off, the vessel's resource sets are rebuilt once at the end, as when staging.
- Stock error fixes: engine sound fades after an engine exploded; KSC buildings under the mouse.
- Save retry: config writes blocked for a moment by another program are tried again.
- Idle highlighting: the part-highlight blur and composite skipped on frames with nothing highlighted.
- Calm heat cadence (off by default, experimental): heat integrated every 3rd physics step for calm vessels.
Not ported: what KSPCommunityFixes already does (its loader, aero and force shortcuts, localizer, leaks, editor list),
and Hyperdrive's background JIT compilation (it can crash the game on some mods).

## 0.6.2

- Fixed the shadow budget's "sun only" keeping shadows on the scaled-space sun (which lights only distant planets)
  and turning them off on the sun that lights your craft and the terrain (and the IVA sun). Now the brightest
  shadowed sun is kept for each set of layers it lights; only extra stars and lamps lose their shadows.
- Removed the part cache backup: `PartDatabase.cfg` goes missing because ModuleManager deletes it when its patches
  change, so drag cubes are redone for parts whose configs may have changed. Restoring it could have brought back
  stale drag cubes (it never did here: ModuleManager deleted it again). The old backup file is deleted.

## 0.6.1

- Fixed loading failing with deferred icons on ("Part compilation ... Procedural Battery"): Procedural Parts edits a
  part's icon while parts compile. At start-up the mods' code is now scanned for anything that reads or changes part
  icons (`AvailablePart.iconPrefab`), and parts using those mods (or mods depending on them) get their icon built
  normally. The log lists the mods found.

## 0.6.0

- Shadow budget (off by default): caps shadow distance and cascades in flight and at the space centre, and can
  keep shadows on the brightest sun only. Applied before each camera renders, after stock/Scatterer/Kopernicus.
- Deferred icons (on by default): part icons built at the main menu, in the background, instead of during loading;
  finished at once when you leave the main menu.
- Render census: light intensity, shadow strength and names, how many lights really render shadows, and the
  shadow distance/cascades history (also logged when they change).

## 0.5.0

- Distant objects: unloaded asteroids, unknown objects and debris far from your craft update 1 physics step in 10
  (adjustable), staggered, and at least every 10 s of game time. Measured cost with ~600 such objects: ~8 ms per
  frame. Never your craft, your target, or the map's focus.
- Part cache backup: a copy of `PartDatabase.cfg` is kept after each load and restored if the file is missing.
- Load timing (on by default): per-mod add-on start-up, per-part and per-module-type loading times in
  `PluginData/LoadTiming.txt`.
- Render census (debug): what the cameras draw by mod, the lights, the cameras' command buffers, and which mods
  change quality settings. The pixel light count is logged at start-up and whenever it changes.
- Scene summaries include the vessel count and how many distant objects are throttled.

## 0.4.0

- Removed the Unity profiler capture (the Unity Editor couldn't load its files; deep timing replaces it).
- Deep timing moved into a "Show debug" section at the bottom of the window, collapsed by default.

## 0.3.0

- Deep timing: a built-in profiler. For 10 s it times the Update, FixedUpdate, LateUpdate and OnGUI of every running
  script type, part modules' OnUpdate/OnFixedUpdate, and every camera's rendering, and writes a report (ms per frame
  per mod, the top methods, the cameras) to `PluginData/Profiles/`. Works on the normal KSP player. Uses its own
  Harmony ID and removes all its patches when done.

## 0.2.3

- The Profiler capture section is always shown. It says whether this KSP looks like Unity's development player,
  and after a capture whether a file was actually written and how big it is. The start-up line in KSP.log logs both
  development-player checks (the section stayed hidden on the user's machine).

## 0.2.2

- Fixed the mod not starting (no toolbar button) on Unity's development player: the settings path was read while
  Unity was still constructing the add-on, which a development player refuses.

## 0.2.1

- Fixed: every scene change switched the Unity profiler off on the development player, even when no capture was
  running (it cut live profiler sessions).
- More logging: each start-up step and the toolbar button say in KSP.log whether they worked.

## 0.2.0

- Profiler capture: with Unity's development player swapped in, a "Record 10 s" button writes a Unity Profiler
  capture to `PluginData/Profiles/` for the editor's profiler to load. The live editor connection went blank after
  the main menu; this doesn't use it.

## 0.1.0

First version.
- Frame-time readout: fps, slowest 1%, and the time per frame in physics, physics scripts, Update/LateUpdate
  scripts, UI canvases, rendering and present/GPU wait, measured in Unity's player loop. Each scene's averages go
  to KSP.log.
- Crew portraits redraw 4 times a second (stock 7-10), adjustable.
- Delta-V cap: in flight, non-structural delta-V reruns at most once a second; staging, docking and part changes
  still update straight away. Needs HarmonyKSP.
- Heap headroom: 1024 MB of free room in the managed heap from the main menu, adjustable.
- Reuse collisions (off by default, experimental): Physics.reuseCollisionCallbacks.
- Texture audit: memory per mod and a report of large uncompressed or mipmap-less textures.
- Diagnostics line in KSP.log at the main menu.
