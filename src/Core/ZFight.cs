using System;
using System.Collections.Generic;

namespace KSPOptimizer.Core
{
    /// <summary>A double-precision 3D vector (Core can't use Unity).</summary>
    public struct V3
    {
        public double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator *(V3 a, double s) => new V3(a.X * s, a.Y * s, a.Z * s);
        public static double Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static V3 Cross(V3 a, V3 b) => new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    }

    /// <summary>
    /// Z-fighting between two meshes: same-facing triangles lying in the same plane (within <see cref="PlaneTolerance"/>)
    /// whose areas overlap by more than a sliver. Opposite-facing ones don't flicker (one side is always culled).
    /// Triangles are packed 9 doubles each (x0 y0 z0 x1 ... z2), in world space.
    /// </summary>
    public static class ZFight
    {
        public const double PlaneTolerance = 0.001;   // 1 mm
        public const double MinNormalDot = 0.9995;    // ~1.8 degrees
        public const double MinOverlap = 0.0005;      // 0.5 mm of overlap on every separating axis (edge contact isn't a fight)

        static V3 P(double[] t, int i, int k) => new V3(t[i * 9 + k * 3], t[i * 9 + k * 3 + 1], t[i * 9 + k * 3 + 2]);

        public static bool Fight(V3 a0, V3 a1, V3 a2, V3 b0, V3 b1, V3 b2)
        {
            var na = V3.Cross(a1 - a0, a2 - a0); double la = na.Length;
            var nb = V3.Cross(b1 - b0, b2 - b0); double lb = nb.Length;
            if (la < 1e-12 || lb < 1e-12) return false;
            na = na * (1 / la); nb = nb * (1 / lb);
            if (V3.Dot(na, nb) < MinNormalDot) return false;
            double d = V3.Dot(na, a0);
            if (Math.Abs(V3.Dot(na, b0) - d) > PlaneTolerance || Math.Abs(V3.Dot(na, b1) - d) > PlaneTolerance
                || Math.Abs(V3.Dot(na, b2) - d) > PlaneTolerance) return false;
            // 2D in the plane: separating axes = the six edge normals.
            var u = V3.Cross(na, Math.Abs(na.X) < 0.9 ? new V3(1, 0, 0) : new V3(0, 1, 0));
            u = u * (1 / u.Length);
            var v = V3.Cross(na, u);
            var A = new[] { To2(a0, u, v), To2(a1, u, v), To2(a2, u, v) };
            var B = new[] { To2(b0, u, v), To2(b1, u, v), To2(b2, u, v) };
            return Overlap2(A, B, A) && Overlap2(A, B, B);
        }

        static double[] To2(V3 p, V3 u, V3 v) => new[] { V3.Dot(p, u), V3.Dot(p, v) };

        // For each edge of 'edges', the overlap of both triangles' projections on its normal must exceed MinOverlap.
        static bool Overlap2(double[][] A, double[][] B, double[][] edges)
        {
            for (int i = 0; i < 3; i++)
            {
                var p = edges[i]; var q = edges[(i + 1) % 3];
                double nx = -(q[1] - p[1]), ny = q[0] - p[0];
                double len = Math.Sqrt(nx * nx + ny * ny);
                if (len < 1e-12) return false;
                nx /= len; ny /= len;
                Interval(A, nx, ny, out double amin, out double amax);
                Interval(B, nx, ny, out double bmin, out double bmax);
                if (Math.Min(amax, bmax) - Math.Max(amin, bmin) <= MinOverlap) return false;
            }
            return true;
        }

        static void Interval(double[][] T, double nx, double ny, out double min, out double max)
        {
            min = double.MaxValue; max = double.MinValue;
            foreach (var p in T) { double s = p[0] * nx + p[1] * ny; if (s < min) min = s; if (s > max) max = s; }
        }

        /// <summary>
        /// Whether any triangle of A fights any triangle of B, looking only inside the box where they overlap. Uses a
        /// grid when there are many triangles. <paramref name="box"/> = minX minY minZ maxX maxY maxZ.
        /// </summary>
        public static bool AnyFight(double[] a, double[] b, double[] box)
        {
            var ia = Inside(a, box); var ib = Inside(b, box);
            if (ia.Count == 0 || ib.Count == 0) return false;
            if ((long)ia.Count * ib.Count <= 20000)
            {
                foreach (int i in ia)
                    foreach (int j in ib)
                        if (Fight(P(a, i, 0), P(a, i, 1), P(a, i, 2), P(b, j, 0), P(b, j, 1), P(b, j, 2))) return true;
                return false;
            }
            // Grid over the overlap box; B's triangles in every cell their bounds touch.
            double sx = box[3] - box[0], sy = box[4] - box[1], sz = box[5] - box[2];
            double cell = Math.Max(Math.Max(sx, Math.Max(sy, sz)) / 32, 0.02);
            int nx = Math.Max(1, (int)Math.Ceiling(sx / cell)), ny = Math.Max(1, (int)Math.Ceiling(sy / cell)), nz = Math.Max(1, (int)Math.Ceiling(sz / cell));
            var grid = new Dictionary<long, List<int>>();
            var big = new List<int>();
            foreach (int j in ib)
            {
                Cells(b, j, box, cell, nx, ny, nz, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1);
                if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > 64) { big.Add(j); continue; }
                for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++)
                {
                    long key = ((long)x * ny + y) * nz + z;
                    if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>();
                    list.Add(j);
                }
            }
            var stamp = new Dictionary<int, int>();
            int round = 0;
            foreach (int i in ia)
            {
                round++;
                V3 a0 = P(a, i, 0), a1 = P(a, i, 1), a2 = P(a, i, 2);
                foreach (int j in big)
                    if (Fight(a0, a1, a2, P(b, j, 0), P(b, j, 1), P(b, j, 2))) return true;
                Cells(a, i, box, cell, nx, ny, nz, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1);
                for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++)
                {
                    if (!grid.TryGetValue(((long)x * ny + y) * nz + z, out var list)) continue;
                    foreach (int j in list)
                    {
                        if (stamp.TryGetValue(j, out int r) && r == round) continue;
                        stamp[j] = round;
                        if (Fight(a0, a1, a2, P(b, j, 0), P(b, j, 1), P(b, j, 2))) return true;
                    }
                }
            }
            return false;
        }

        static List<int> Inside(double[] t, double[] box)
        {
            var list = new List<int>();
            int n = t.Length / 9;
            double e = PlaneTolerance;
            for (int i = 0; i < n; i++)
            {
                double minX = Math.Min(t[i * 9], Math.Min(t[i * 9 + 3], t[i * 9 + 6])), maxX = Math.Max(t[i * 9], Math.Max(t[i * 9 + 3], t[i * 9 + 6]));
                double minY = Math.Min(t[i * 9 + 1], Math.Min(t[i * 9 + 4], t[i * 9 + 7])), maxY = Math.Max(t[i * 9 + 1], Math.Max(t[i * 9 + 4], t[i * 9 + 7]));
                double minZ = Math.Min(t[i * 9 + 2], Math.Min(t[i * 9 + 5], t[i * 9 + 8])), maxZ = Math.Max(t[i * 9 + 2], Math.Max(t[i * 9 + 5], t[i * 9 + 8]));
                if (maxX < box[0] - e || minX > box[3] + e || maxY < box[1] - e || minY > box[4] + e || maxZ < box[2] - e || minZ > box[5] + e) continue;
                list.Add(i);
            }
            return list;
        }

        static void Cells(double[] t, int i, double[] box, double cell, int nx, int ny, int nz,
                          out int x0, out int y0, out int z0, out int x1, out int y1, out int z1)
        {
            double minX = Math.Min(t[i * 9], Math.Min(t[i * 9 + 3], t[i * 9 + 6])), maxX = Math.Max(t[i * 9], Math.Max(t[i * 9 + 3], t[i * 9 + 6]));
            double minY = Math.Min(t[i * 9 + 1], Math.Min(t[i * 9 + 4], t[i * 9 + 7])), maxY = Math.Max(t[i * 9 + 1], Math.Max(t[i * 9 + 4], t[i * 9 + 7]));
            double minZ = Math.Min(t[i * 9 + 2], Math.Min(t[i * 9 + 5], t[i * 9 + 8])), maxZ = Math.Max(t[i * 9 + 2], Math.Max(t[i * 9 + 5], t[i * 9 + 8]));
            double e = PlaneTolerance;
            x0 = Clamp((int)Math.Floor((minX - e - box[0]) / cell), nx); x1 = Clamp((int)Math.Floor((maxX + e - box[0]) / cell), nx);
            y0 = Clamp((int)Math.Floor((minY - e - box[1]) / cell), ny); y1 = Clamp((int)Math.Floor((maxY + e - box[1]) / cell), ny);
            z0 = Clamp((int)Math.Floor((minZ - e - box[2]) / cell), nz); z1 = Clamp((int)Math.Floor((maxZ + e - box[2]) / cell), nz);
        }

        static int Clamp(int v, int n) => v < 0 ? 0 : v >= n ? n - 1 : v;
    }

    /// <summary>Which fighting surface goes behind, and by how much.</summary>
    public static class ZOrder
    {
        /// <summary>A part's priority: smaller wins. Depth in the part tree first, then its place in the craft's part list.</summary>
        public static long Key(int depth, int index) => ((long)Math.Max(0, depth) << 24) | (uint)Math.Max(0, Math.Min(index, 0xFFFFFF));

        /// <summary>
        /// Levels from fight edges (winner, loser): every loser sits at least one level behind each surface it loses to;
        /// surfaces that never lose stay at 0. Edges must go from the smaller key to the larger (no cycles).
        /// </summary>
        public static int[] Levels(long[] keys, IList<int[]> edges)
        {
            int n = keys.Length;
            var level = new int[n];
            var outgoing = new List<int>[n];
            foreach (var e in edges)
            {
                if (e[0] < 0 || e[0] >= n || e[1] < 0 || e[1] >= n || keys[e[0]] >= keys[e[1]]) continue;
                (outgoing[e[0]] ?? (outgoing[e[0]] = new List<int>())).Add(e[1]);
            }
            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            Array.Sort(order, (x, y) => keys[x].CompareTo(keys[y]));
            foreach (int i in order)
                if (outgoing[i] != null)
                    foreach (int j in outgoing[i]) level[j] = Math.Max(level[j], level[i] + 1);
            return level;
        }

        /// <summary>
        /// How far (m) to push a surface at <paramref name="level"/> away from the camera at <paramref name="distance"/>:
        /// 4x the depth buffer's step there (24-bit: d^2 / (near * 2^24)), at least 0.2 mm, per level.
        /// </summary>
        public static double Nudge(int level, double distance, double near)
        {
            if (level <= 0) return 0;
            double step = Math.Max(0.0002, 4 * distance * distance / (Math.Max(near, 0.01) * 16777216.0));
            return level * step;
        }
    }
}
