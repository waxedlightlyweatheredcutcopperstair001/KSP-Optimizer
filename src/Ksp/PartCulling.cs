using System;
using System.Collections.Generic;
using KSPOptimizer.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace KSPOptimizer
{
    /// <summary>A part's own meshes and renderers (not its child parts', not cameras hung under it), and box maths.</summary>
    internal static class PartMeshes
    {
        public static void Collect(Part p, List<Renderer> renderers, List<Vector3> worldCorners)
        {
            renderers?.Clear();
            worldCorners?.Clear();
            if (p == null) return;
            Walk(p.transform, p, renderers, worldCorners);
        }

        static void Walk(Transform t, Part owner, List<Renderer> renderers, List<Vector3> corners)
        {
            if (t == null) return;
            var part = t.GetComponent<Part>();
            if (part != null && part != owner) return;                       // a child part: its own entry
            if (t.GetComponent<Camera>() != null || t.name == "main camera pivot") return;   // the flight camera hangs under the root part
            var r = t.GetComponent<Renderer>();
            if (r != null)
            {
                renderers?.Add(r);
                if (corners != null) AddCorners(t, r, corners);
            }
            for (int i = 0; i < t.childCount; i++) Walk(t.GetChild(i), owner, renderers, corners);
        }

        static void AddCorners(Transform t, Renderer r, List<Vector3> corners)
        {
            Bounds b;
            if (r is SkinnedMeshRenderer smr) b = smr.localBounds;
            else
            {
                var mf = t.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) return;
                b = mf.sharedMesh.bounds;
            }
            var c = b.center; var e = b.extents;
            for (int i = 0; i < 8; i++)
                corners.Add(t.TransformPoint(new Vector3(c.x + ((i & 1) == 0 ? -e.x : e.x), c.y + ((i & 2) == 0 ? -e.y : e.y), c.z + ((i & 4) == 0 ? -e.z : e.z))));
        }

        /// <summary>Box of world points in a transform's local frame (in metres when the transform isn't scaled).</summary>
        public static bool LocalBox(Transform frame, List<Vector3> world, out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            max = -min;
            if (world.Count == 0) return false;
            foreach (var w in world)
            {
                var l = frame.InverseTransformPoint(w);
                min = Vector3.Min(min, l); max = Vector3.Max(max, l);
            }
            return true;
        }
    }

    /// <summary>
    /// Enclosed parts: parts inside a closed cargo bay, service bay or fairing (stock ModuleCargoBay shields, closed and
    /// locked: doors exactly closed and not moving) are not drawn while the camera is outside the bay. A part is only
    /// hidden if every corner of its meshes is inside the bay's own mesh box (KSP's shielding test uses the part's
    /// centre: a long part sticking out of the doors stays visible). Uses Renderer.forceRenderingOff, which doesn't touch
    /// the enabled flag other mods use. Not in IVA. Engine shrouds (decoupler shields) are left alone.
    /// </summary>
    internal static class EnclosedParts
    {
        sealed class Check { public bool Contained; public float Next; }

        static readonly Dictionary<Part, List<Renderer>> hidden = new Dictionary<Part, List<Renderer>>();
        static readonly Dictionary<Part, Check> containment = new Dictionary<Part, Check>();     // keyed by the enclosed part (one bay)
        static readonly Dictionary<ModuleCargoBay, Box> bays = new Dictionary<ModuleCargoBay, Box>();
        static readonly HashSet<Part> keep = new HashSet<Part>();
        static readonly List<Part> drop = new List<Part>();
        static readonly List<Vector3> corners = new List<Vector3>();
        public static int Hidden => hidden.Count;

        sealed class Box { public Vector3 Min, Max; public float Next; public bool Valid; }

        /// <summary>Every frame.</summary>
        public static void Tick()
        {
            var s = Settings.Current;
            if (!s.HideEnclosed || !HighLogic.LoadedSceneIsFlight || FlightGlobals.VesselsLoaded == null || FlightCamera.fetch == null
                || CameraManager.Instance == null || CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.IVA
                || CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.Internal)
            {
                ShowAll();
                return;
            }
            var cam = FlightCamera.fetch.mainCamera != null ? FlightCamera.fetch.mainCamera.transform.position : FlightCamera.fetch.transform.position;
            float now = Time.realtimeSinceStartup;
            keep.Clear();
            foreach (var v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || v.parts == null) continue;
                foreach (var p in v.parts)
                {
                    if (p == null || p.airstreamShields == null || p.airstreamShields.Count == 0) continue;
                    if (ShouldHide(p, cam, now)) keep.Add(p);
                }
            }
            drop.Clear();
            foreach (var p in hidden.Keys) if (p == null || !keep.Contains(p)) drop.Add(p);
            foreach (var p in drop) Show(p);
            foreach (var p in keep) if (!hidden.ContainsKey(p)) Hide(p);
            if (now >= nextPrune) Prune(now);
        }

        static float nextPrune;
        static readonly List<ModuleCargoBay> dropBays = new List<ModuleCargoBay>();

        /// <summary>Every 10 s: forget destroyed parts and bays.</summary>
        static void Prune(float now)
        {
            nextPrune = now + 10f;
            drop.Clear();
            foreach (var p in containment.Keys) if (p == null) drop.Add(p);
            foreach (var p in drop) containment.Remove(p);
            dropBays.Clear();
            foreach (var b in bays.Keys) if (b == null) dropBays.Add(b);
            foreach (var b in dropBays) bays.Remove(b);
        }

        static bool ShouldHide(Part p, Vector3 cam, float now)
        {
            ModuleCargoBay bay = null;
            foreach (var sh in p.airstreamShields)
            {
                if (sh is ModuleCargoBay b && b != null && b.part != null && b.part != p) { bay = b; break; }
            }
            if (bay == null || !bay.ClosedAndLocked()) return false;
            var box = BoxOf(bay, now);
            if (!box.Valid) return false;
            // Camera outside the bay (with a margin).
            var lc = bay.part.partTransform.InverseTransformPoint(cam);
            double side = Mathf.Max(box.Max.x - box.Min.x, Mathf.Max(box.Max.y - box.Min.y, box.Max.z - box.Min.z));
            double m = PartCullRule.CameraMargin(side);
            if (PartCullRule.Inside(lc.x, lc.y, lc.z, box.Min.x - m, box.Min.y - m, box.Min.z - m, box.Max.x + m, box.Max.y + m, box.Max.z + m)) return false;
            // The part entirely inside the bay's box (rechecked twice a second).
            if (!containment.TryGetValue(p, out var c)) containment[p] = c = new Check();
            if (now >= c.Next)
            {
                c.Next = now + 0.5f;
                PartMeshes.Collect(p, null, corners);
                double tol = PartCullRule.Tolerance(side);
                c.Contained = corners.Count > 0;
                foreach (var w in corners)
                {
                    var l = bay.part.partTransform.InverseTransformPoint(w);
                    if (!PartCullRule.Inside(l.x, l.y, l.z, box.Min.x - tol, box.Min.y - tol, box.Min.z - tol, box.Max.x + tol, box.Max.y + tol, box.Max.z + tol))
                    { c.Contained = false; break; }
                }
            }
            return c.Contained;
        }

        static Box BoxOf(ModuleCargoBay bay, float now)
        {
            if (!bays.TryGetValue(bay, out var box)) bays[bay] = box = new Box();
            if (now >= box.Next)
            {
                box.Next = now + 1f;
                PartMeshes.Collect(bay.part, null, corners);
                box.Valid = PartMeshes.LocalBox(bay.part.partTransform, corners, out box.Min, out box.Max);
            }
            return box;
        }

        static void Hide(Part p)
        {
            var list = new List<Renderer>();
            PartMeshes.Collect(p, list, null);
            var mine = new List<Renderer>();
            foreach (var r in list)
                if (r != null && !r.forceRenderingOff) { r.forceRenderingOff = true; mine.Add(r); }
            hidden[p] = mine;
        }

        static void Show(Part p)
        {
            if (hidden.TryGetValue(p, out var list))
                foreach (var r in list) if (r != null) r.forceRenderingOff = false;
            hidden.Remove(p);
        }

        public static void ShowAll()
        {
            if (hidden.Count == 0) return;
            foreach (var kv in hidden)
                foreach (var r in kv.Value) if (r != null) r.forceRenderingOff = false;
            hidden.Clear();
        }

        /// <summary>Scene change: forget everything (the objects are going away).</summary>
        public static void Clear()
        {
            ShowAll();
            containment.Clear();
            bays.Clear();
        }
    }

    /// <summary>
    /// Small parts don't cast shadows (opt-in, changes the look a little): parts whose largest side is under the
    /// threshold (struts, lights, small antennas, RCS blocks, small panels) stop casting shadows, which saves a draw
    /// per renderer per shadow cascade. Their renderers' own shadow modes come back when turned off.
    /// </summary>
    internal static class SmallPartShadows
    {
        static readonly Dictionary<Part, List<KeyValuePair<Renderer, ShadowCastingMode>>> changed = new Dictionary<Part, List<KeyValuePair<Renderer, ShadowCastingMode>>>();
        static readonly HashSet<Part> seen = new HashSet<Part>();
        static readonly List<Renderer> renderers = new List<Renderer>();
        static readonly List<Vector3> corners = new List<Vector3>();
        static readonly List<Part> drop = new List<Part>();
        static float appliedThreshold = -1;
        public static int Parts => changed.Count;

        /// <summary>Every second or so: new parts are measured once.</summary>
        public static void Tick()
        {
            var s = Settings.Current;
            if (!s.SmallPartShadows || !HighLogic.LoadedSceneIsFlight || FlightGlobals.VesselsLoaded == null) { RestoreAll(); return; }
            if (s.SmallPartSize != appliedThreshold) { RestoreAll(); appliedThreshold = s.SmallPartSize; }
            foreach (var v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || v.parts == null) continue;
                foreach (var p in v.parts)
                {
                    if (p == null || !seen.Add(p)) continue;
                    PartMeshes.Collect(p, renderers, corners);
                    if (!PartMeshes.LocalBox(p.partTransform, corners, out var min, out var max)) continue;
                    var size = max - min;
                    if (!PartCullRule.IsSmall(Mathf.Max(size.x, Mathf.Max(size.y, size.z)), s.SmallPartSize)) continue;
                    var list = new List<KeyValuePair<Renderer, ShadowCastingMode>>();
                    foreach (var r in renderers)
                    {
                        if (r == null || r is ParticleSystemRenderer || r.shadowCastingMode == ShadowCastingMode.Off) continue;
                        list.Add(new KeyValuePair<Renderer, ShadowCastingMode>(r, r.shadowCastingMode));
                        r.shadowCastingMode = ShadowCastingMode.Off;
                    }
                    if (list.Count > 0) changed[p] = list;
                }
            }
            drop.Clear();
            foreach (var p in changed.Keys) if (p == null) drop.Add(p);
            foreach (var p in drop) changed.Remove(p);
            drop.Clear();
            foreach (var p in seen) if (p == null) drop.Add(p);
            foreach (var p in drop) seen.Remove(p);
        }

        public static void RestoreAll()
        {
            foreach (var kv in changed)
                foreach (var rm in kv.Value) if (rm.Key != null) rm.Key.shadowCastingMode = rm.Value;
            changed.Clear();
            seen.Clear();
        }
    }
}
