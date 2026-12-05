using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using KSPOptimizer.Core;
using UnityEngine;

namespace KSPOptimizer
{
    /// <summary>
    /// Z-fighting between parts: surfaces of two parts lying in the same plane flicker as the depth test picks one or
    /// the other. After the craft changes (editor) or a vessel loads or changes (flight), the parts' meshes are compared
    /// (in the background, a few ms per frame): renderers of different parts whose same-facing triangles overlap in the
    /// same plane (Core/ZFight) fight. The part closer to the root in the part tree wins; on a tie, the one earlier in
    /// the craft's part list (placed earlier). Just before each camera renders, each losing renderer is moved a few depth
    /// steps away from that camera (Core/ZOrder.Nudge: sub-pixel) and put back after. Only renderers on their own
    /// object with no collider, no rigidbody and no child objects are moved (physics never sees it); skinned and
    /// unreadable meshes are skipped.
    /// </summary>
    internal static class ZFightFix
    {
        sealed class Nudge { public Renderer R; public Transform T; public int Level; public Vector3 Saved; public bool Moved; }

        static List<Nudge> nudges = new List<Nudge>();
        static bool installed, applied;
        static bool pending;
        static float rescanAt;
        static IEnumerator scan;
        static readonly Stopwatch budget = new Stopwatch();
        public static int Fights, Nudged, Skipped;
        public static string Status = "";

        public static void Install()
        {
            if (installed) return;
            installed = true;
            Camera.onPreCull += Pre;
            Camera.onPostRender += Post;
            GameEvents.onEditorShipModified.Add(_ => Request(0.5f));
            GameEvents.onEditorLoad.Add((_, __) => Request(0.5f));
            GameEvents.onVesselWasModified.Add(_ => Request(0.5f));
            GameEvents.onVesselGoOffRails.Add(_ => Request(0.5f));
            GameEvents.onVesselLoaded.Add(_ => Request(0.5f));
            GameEvents.onFlightReady.Add(() => Request(1f));
            GameEvents.onLevelWasLoadedGUIReady.Add(_ => { Clear(); Request(1f); });
        }

        public static void Request(float delay)
        {
            pending = true;
            rescanAt = Time.realtimeSinceStartup + delay;
        }

        /// <summary>Every frame.</summary>
        public static void Tick()
        {
            if (applied) Restore();   // a camera that didn't finish rendering
            if (!Settings.Current.ZFightFix || !(HighLogic.LoadedSceneIsFlight || HighLogic.LoadedSceneIsEditor)) { Clear(); return; }
            if (pending && scan == null && Time.realtimeSinceStartup >= rescanAt) { pending = false; scan = Scan(); }
            if (scan == null) return;
            budget.Reset(); budget.Start();
            try
            {
                while (budget.Elapsed.TotalMilliseconds < 3)
                    if (!scan.MoveNext()) { scan = null; break; }
            }
            catch (Exception e) { scan = null; Log.Warn("Z-fighting scan failed: " + e.Message); }
        }

        public static void Clear()
        {
            if (applied) Restore();
            nudges = new List<Nudge>();
            scan = null;
            Fights = Nudged = Skipped = 0;
        }

        // ---------------- Finding fights ----------------

        sealed class Item
        {
            public Renderer R; public Part P; public long Key; public Bounds B; public double[] Tris; public bool Tried;
        }

        static IEnumerator Scan()
        {
            var sw = Stopwatch.StartNew();
            var groups = new List<List<Part>>();
            if (HighLogic.LoadedSceneIsEditor)
            {
                if (EditorLogic.fetch != null && EditorLogic.fetch.ship != null) groups.Add(new List<Part>(EditorLogic.fetch.ship.parts));
            }
            else if (FlightGlobals.VesselsLoaded != null)
                foreach (var v in FlightGlobals.VesselsLoaded) if (v != null && v.parts != null) groups.Add(new List<Part>(v.parts));

            var items = new List<Item>();
            var edges = new List<int[]>();
            var renderers = new List<Renderer>();
            foreach (var parts in groups)
            {
                int first = items.Count;
                for (int i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    if (p == null) continue;
                    int depth = 0;
                    for (var q = p.parent; q != null && depth < 10000; q = q.parent) depth++;
                    long key = ZOrder.Key(depth, i);
                    PartMeshes.Collect(p, renderers, null);
                    foreach (var r in renderers)
                    {
                        if (!(r is MeshRenderer) || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                        var mf = r.GetComponent<MeshFilter>();
                        if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                        items.Add(new Item { R = r, P = p, Key = key, B = r.bounds });
                    }
                }
                yield return null;
                // Candidate pairs: different parts, bounds overlapping (sweep along x).
                int last = items.Count;
                var order = new List<int>();
                for (int i = first; i < last; i++) order.Add(i);
                order.Sort((x, y) => items[x].B.min.x.CompareTo(items[y].B.min.x));
                for (int oi = 0; oi < order.Count; oi++)
                {
                    var a = items[order[oi]];
                    for (int oj = oi + 1; oj < order.Count; oj++)
                    {
                        var b = items[order[oj]];
                        if (b.B.min.x > a.B.max.x + ZFight.PlaneTolerance) break;
                        if (a.P == b.P || a.R == null || b.R == null) continue;
                        if (!Overlap(a.B, b.B, out var box)) continue;
                        if (Fight(a, b, box))
                            edges.Add(a.Key < b.Key ? new[] { order[oi], order[oj] } : new[] { order[oj], order[oi] });
                        yield return null;
                    }
                }
            }
            // Levels and the new nudge list.
            var keys = new long[items.Count];
            for (int i = 0; i < items.Count; i++) keys[i] = items[i].Key;
            var levels = ZOrder.Levels(keys, edges);
            var next = new List<Nudge>();
            int skipped = 0;
            for (int i = 0; i < items.Count; i++)
            {
                if (levels[i] <= 0 || items[i].R == null) continue;
                var t = items[i].R.transform;
                if (t.childCount > 0 || t.GetComponent<Collider>() != null || t.GetComponent<Rigidbody>() != null) { skipped++; continue; }
                next.Add(new Nudge { R = items[i].R, T = t, Level = levels[i] });
            }
            if (applied) Restore();
            nudges = next;
            Fights = edges.Count; Nudged = next.Count; Skipped = skipped;
            Status = $"{Fights} fighting surface pairs, {Nudged} surfaces moved back" + (skipped > 0 ? $", {skipped} not movable (collider or children)" : "") + ".";
            Log.Info($"Z-fighting: {items.Count} renderers checked in {sw.ElapsedMilliseconds} ms (spread over frames): {Status}");
        }

        static bool Overlap(Bounds a, Bounds b, out double[] box)
        {
            double e = ZFight.PlaneTolerance;
            box = new double[]
            {
                Math.Max(a.min.x, b.min.x) - e, Math.Max(a.min.y, b.min.y) - e, Math.Max(a.min.z, b.min.z) - e,
                Math.Min(a.max.x, b.max.x) + e, Math.Min(a.max.y, b.max.y) + e, Math.Min(a.max.z, b.max.z) + e,
            };
            return box[0] <= box[3] && box[1] <= box[4] && box[2] <= box[5];
        }

        static bool Fight(Item a, Item b, double[] box)
        {
            if (!Tris(a) || !Tris(b)) return false;
            return ZFight.AnyFight(a.Tris, b.Tris, box);
        }

        const int MaxTriangles = 60000;

        /// <summary>The renderer's triangles in world space (once per scan).</summary>
        static bool Tris(Item it)
        {
            if (it.Tried) return it.Tris != null;
            it.Tried = true;
            var mf = it.R != null ? it.R.GetComponent<MeshFilter>() : null;
            var mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null || !mesh.isReadable) return false;
            var tris = mesh.triangles;
            if (tris.Length / 3 > MaxTriangles) return false;
            var verts = mesh.vertices;
            var m = it.R.transform.localToWorldMatrix;
            var world = new Vector3[verts.Length];
            for (int i = 0; i < verts.Length; i++) world[i] = m.MultiplyPoint3x4(verts[i]);
            var t = new double[tris.Length * 3];
            for (int i = 0; i < tris.Length; i++)
            {
                var w = world[tris[i]];
                t[i * 3] = w.x; t[i * 3 + 1] = w.y; t[i * 3 + 2] = w.z;
            }
            it.Tris = t;
            return true;
        }

        // ---------------- Nudging ----------------

        static void Pre(Camera cam)
        {
            if (applied) Restore();   // a camera rendered inside another's render
            if (nudges.Count == 0 || cam == null || !Settings.Current.ZFightFix) return;
            var cp = cam.transform.position;
            float near = cam.nearClipPlane;
            int mask = cam.cullingMask;
            foreach (var n in nudges)
            {
                if (n.R == null || n.T == null || (mask & (1 << n.R.gameObject.layer)) == 0) continue;
                var pos = n.T.position;
                var dir = pos - cp;
                float d = dir.magnitude;
                if (d < 1e-4f) continue;
                n.Saved = n.T.localPosition;
                n.Moved = true;
                n.T.position = pos + dir * (float)(ZOrder.Nudge(n.Level, d, near) / d);
                applied = true;
            }
        }

        static void Post(Camera cam)
        {
            if (applied) Restore();
        }

        static void Restore()
        {
            foreach (var n in nudges)
                if (n.Moved) { if (n.T != null) n.T.localPosition = n.Saved; n.Moved = false; }
            applied = false;
        }
    }
}
