# KSP Optimizer 0.3.0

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
  - *Reuse collisions* (off by default, experimental): Unity reuses one collision object instead of allocating one
    per contact per physics step. A mod that keeps collision data after the event could misbehave.
  - *Frame timer*: the readout itself (about 25 timer reads per frame).
- **Profiling**:
  - *Deep timing* (needs HarmonyKSP): for 10 s, times every running script's Update, FixedUpdate, LateUpdate and
    OnGUI (and part modules' OnUpdate/OnFixedUpdate) and every camera, then writes a text report per mod, method and
    camera to `PluginData/Profiles/DeepTiming-*.txt`. The game pauses a few seconds as it starts and ends; nothing is
    left patched afterwards.
  - *Unity capture* (only with Unity's development player swapped in): records 10 s of Unity Profiler data to
    `PluginData/Profiles/*.raw` for the Unity Editor's profiler.
- **Textures**: an audit of every texture KSP loaded, with its estimated memory, flagging large ones that are
  uncompressed or have no mipmaps. Full list: `PluginData/TextureReport.txt`. Read only: it changes no files.

Settings are saved in `PluginData/settings.cfg`.

## What it logs

At the main menu, one `[KSPO] Diagnostics` line with the settings that matter for performance (GPU, vsync, GC,
physics timestep, shadows, lights). Include it, and the `[KSPO] Scene` lines, when reporting a problem.

Code: MIT.
