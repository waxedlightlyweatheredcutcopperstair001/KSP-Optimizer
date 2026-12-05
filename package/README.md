# KSP Optimizer 1.1.0

A frame-time readout and a few low-risk performance fixes for KSP 1.12.5. It's built to sit next to
KSPCommunityFixes (which already fixes most of the well-known stock problems) without redoing or fighting it, and
it changes nothing other mods rely on unless you turn on the one experimental option.

**Needs**: KSP 1.12.5. HarmonyKSP for the delta-V cap (KSPCommunityFixes already needs it); everything else works
without it.

## The window (toolbar button)

- **Frame time**: fps, the slowest 1% of frames, and where each frame's time goes: physics (PhysX), physics
  scripts (parts, modules, mods' FixedUpdate), Update and LateUpdate scripts, UI canvases, rendering, present/GPU
  wait. When a scene ends, its averages are written to `KSP.log` (lines starting `[KSPO] Scene`).
- **Memory**: managed heap and garbage collections per minute.
- **Fixes**:
  - *Crew portraits*: stock redraws each portrait 7–10 times a second; default 4.
  - *Delta-V cap*: in flight, stock delta-V reruns at most once a second (default). Staging, docking and part
    changes still update straight away; the editor is unchanged.
  - *Heap headroom*: keeps free room in the managed heap (default 1024 MB), so garbage collection runs less often.
    Applied once at the main menu.
  - *Distant objects*: for unloaded asteroids, unknown objects and debris far from your craft (over 4x their load
    range, at least 500 km), KSP's per-step and per-frame vessel bookkeeping (position from the orbit, physics stats,
    kill and load checks) runs 1 step in 10 instead of every step, staggered, and at least every 10 s of game time.
    Their orbits (and sphere-of-influence changes) are still updated every step. Never your craft, your target or
    what the map is focused on.
  - *Shadow budget* (off by default; changes how shadows look): in flight and at the space centre, caps the shadow
    distance (default 10 km; Scatterer sets 50 km) and cascades (default 2; stock sets 4), and optionally leaves
    shadows only on the main sun for each part of the scene (your surroundings, the distant planets, the IVA):
    other stars' and lamps' shadows off. Applied just before each camera
    renders, because stock, Scatterer and Kopernicus set these themselves.
  - *Z-fighting fix* (on by default; editor and flight): where surfaces of two parts lie in the same plane and
    flicker, the part closer to the root in the part tree wins, then the one earlier in the craft's part list (placed
    earlier); the other is drawn a few depth-buffer steps behind (well under a pixel). Found by comparing the parts'
    meshes after each change, a few milliseconds per frame. Skinned meshes, meshes Unity can't read, and meshes
    sharing their object with a collider or child objects are left as they are. Flicker within a single part isn't
    covered.
  - *Enclosed parts* (on by default): parts entirely inside a closed cargo bay, service bay or fairing aren't drawn
    (nor their shadows) while the camera is outside it. "Entirely" is checked against the bay's own meshes, so a part
    sticking out of the doors stays visible; the moment the doors start to open, everything is drawn again. The
    check uses the bay's bounding box, so a part clipped through a curved hull (Mk2/Mk3, fairings) can be hidden
    where stock would show the clipped piece.
  - *Small part shadows off* (off by default; changes the look a little): parts smaller than a size you set (default
    0.75 m) cast no shadows, which saves a draw per renderer per shadow cascade.
  - *Deferred icons* (on by default): part icons are built at the main menu instead of during loading (~7 s);
    whatever is left is finished when you leave the main menu, before any icon is shown. Parts with icon-only
    geometry, and parts using a mod whose code reads or changes part icons (found by scanning the mods' code at
    start-up, e.g. Procedural Parts), are built as usual.
  - *Reuse collisions* (off by default, experimental): Unity reuses one collision object instead of allocating one
    per contact per physics step. A mod that keeps collision data after the event could misbehave.
  - *Frame timer*: the readout itself (about 25 timer reads per frame).
- **From Hyperdrive** (ported from Warnix's Hyperdrive, MIT; the parts KSPCommunityFixes already covers left out):
  part event lookups cached (loading and vessel loads), loading boost (background loading priority and no vsync
  while KSP loads), crash freezes (resource sets rebuilt once per crash, not once per broken-off piece), two stock
  error floods stopped, save retry (writes blocked by an antivirus tried again), idle highlighting (the part-highlight
  passes skipped when nothing is highlighted), and, off by default, a calm heat cadence (heat every 3rd physics step
  when nothing is heating up). Don't run Hyperdrive itself as well.
- **Textures**: an audit of every texture KSP loaded, with its estimated memory, flagging large ones that are
  uncompressed or have no mipmaps. Full list: `PluginData/TextureReport.txt`. Read only: it changes no files.

- **Debug** ("Show debug" at the bottom): *Deep timing* (needs HarmonyKSP). For 10 s it times every running
  script's Update, FixedUpdate, LateUpdate and OnGUI (and part modules' OnUpdate/OnFixedUpdate) and every camera,
  then writes a text report per mod, method and camera to `PluginData/Profiles/DeepTiming-*.txt`. The game pauses a
  few seconds as it starts and ends; nothing is left patched afterwards.
  *Render census*: what the cameras draw, grouped by mod (renderers, materials, shadow casters, vertices), the
  cameras and their command buffers, the lights (with intensity and which really render shadows), the history of
  the shadow and pixel-light settings, and which mods' code changes quality settings. *Load timing* (on by default): times each mod's add-ons, every part and every part-module type while
  KSP loads; report in `PluginData/LoadTiming.txt`.

Settings are saved in `PluginData/settings.cfg`.

## What it logs

At the main menu, one `[KSPO] Diagnostics` line with the settings that matter for performance (GPU, vsync, GC,
physics timestep, shadows, lights). Include it, and the `[KSPO] Scene` lines, when reporting a problem.

Code: MIT.
