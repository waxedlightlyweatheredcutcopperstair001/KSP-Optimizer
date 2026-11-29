using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace KSPOptimizer.Core
{
    /// <summary>Memory size of a texture from its Unity format name, size and mip count.</summary>
    public static class TextureMath
    {
        /// <summary>Bits per pixel on the GPU. Unknown formats count as 32.</summary>
        public static int BitsPerPixel(string format)
        {
            switch (format ?? "")
            {
                case "DXT1": case "DXT1Crunched": case "BC4": case "ETC_RGB4": case "ETC2_RGB": case "EAC_R": case "PVRTC_RGB4": case "PVRTC_RGBA4":
                    return 4;
                case "DXT5": case "DXT5Crunched": case "BC5": case "BC6H": case "BC7": case "ETC2_RGBA8": case "EAC_RG":
                case "Alpha8": case "R8":
                    return 8;
                case "RGB565": case "ARGB4444": case "RGBA4444": case "R16": case "RHalf": case "RG16":
                    return 16;
                // D3D11 has no 24-bit format: Unity stores RGB24 as 32-bit on the GPU.
                case "RGB24": case "RGBA32": case "ARGB32": case "BGRA32": case "RFloat": case "RGHalf": case "RGB9e5Float":
                    return 32;
                case "RGBAHalf": case "RGFloat":
                    return 64;
                case "RGBAFloat":
                    return 128;
                default:
                    return 32;
            }
        }

        public static bool IsCompressed(string format)
        {
            if (string.IsNullOrEmpty(format)) return false;
            return format.StartsWith("DXT") || format.StartsWith("BC") || format.StartsWith("ETC") || format.StartsWith("EAC")
                || format.StartsWith("PVRTC") || format.StartsWith("ASTC");
        }

        /// <summary>Bytes for the whole mip chain. Block-compressed levels are at least one 4x4 block.</summary>
        public static long Bytes(string format, int width, int height, int mips)
        {
            if (width <= 0 || height <= 0) return 0;
            int bpp = BitsPerPixel(format);
            bool blocks = IsCompressed(format);
            long total = 0;
            int w = width, h = height;
            for (int i = 0; i < Math.Max(1, mips); i++)
            {
                long bw = blocks ? Math.Max(4, (w + 3) / 4 * 4) : w;
                long bh = blocks ? Math.Max(4, (h + 3) / 4 * 4) : h;
                total += bw * bh * bpp / 8;
                if (w == 1 && h == 1) break;
                w = Math.Max(1, w / 2); h = Math.Max(1, h / 2);
            }
            return total;
        }

        public static int FullMipCount(int width, int height)
        {
            int n = 1, m = Math.Max(width, height);
            while (m > 1) { m /= 2; n++; }
            return n;
        }

        public static bool PowerOfTwo(int v) => v > 0 && (v & (v - 1)) == 0;
    }

    [Flags]
    public enum TexFlag
    {
        None = 0,
        Uncompressed = 1,   // a large texture stored uncompressed (4-8x the memory of DXT)
        NoMips = 2,         // a large texture without mipmaps (shimmers at a distance, slow to sample)
        Readable = 4,       // a CPU copy is kept as well
        NonPowerOfTwo = 8,  // can't be DXT-compressed by most tools as it is
    }

    /// <summary>One texture loaded by KSP's GameDatabase.</summary>
    public sealed class TexEntry
    {
        public string Name = "";     // GameDatabase URL: Mod/Folder/file (no extension)
        public string Ext = "";      // source file extension, lower case, without the dot
        public string Format = "";
        public int Width, Height, Mips;
        public bool Readable;

        public string Mod => Name.Contains("/") ? Name.Substring(0, Name.IndexOf('/')) : Name;
        public long GpuBytes => TextureMath.Bytes(Format, Width, Height, Mips);
        public long CpuBytes => Readable ? GpuBytes : 0;

        public const int LargePixels = 512 * 512;

        public TexFlag Flags
        {
            get
            {
                var f = TexFlag.None;
                bool large = (long)Width * Height >= LargePixels;
                if (large && !TextureMath.IsCompressed(Format)) f |= TexFlag.Uncompressed;
                if (large && Mips <= 1) f |= TexFlag.NoMips;
                if (Readable) f |= TexFlag.Readable;
                if (!TextureMath.PowerOfTwo(Width) || !TextureMath.PowerOfTwo(Height)) f |= TexFlag.NonPowerOfTwo;
                return f;
            }
        }

        /// <summary>GPU bytes saved if this uncompressed texture were DXT5 with a full mip chain (0 if not flagged).</summary>
        public long SavingIfCompressed
        {
            get
            {
                if ((Flags & TexFlag.Uncompressed) == 0) return 0;
                long dxt = TextureMath.Bytes("DXT5", Width, Height, TextureMath.FullMipCount(Width, Height));
                return Math.Max(0, GpuBytes - dxt);
            }
        }
    }

    public sealed class ModTotals
    {
        public string Mod = "";
        public int Count, Uncompressed, NoMips, Readable;
        public long GpuBytes, CpuBytes, Saving;
        public long Total => GpuBytes + CpuBytes;
    }

    public static class TextureReport
    {
        public static List<ModTotals> ByMod(IEnumerable<TexEntry> entries)
        {
            var d = new Dictionary<string, ModTotals>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
            {
                if (!d.TryGetValue(e.Mod, out var t)) d[e.Mod] = t = new ModTotals { Mod = e.Mod };
                var f = e.Flags;
                t.Count++;
                t.GpuBytes += e.GpuBytes;
                t.CpuBytes += e.CpuBytes;
                t.Saving += e.SavingIfCompressed;
                if ((f & TexFlag.Uncompressed) != 0) t.Uncompressed++;
                if ((f & TexFlag.NoMips) != 0) t.NoMips++;
                if ((f & TexFlag.Readable) != 0) t.Readable++;
            }
            return d.Values.OrderByDescending(t => t.Total).ThenBy(t => t.Mod, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string Size(long bytes)
        {
            var c = CultureInfo.InvariantCulture;
            if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.00", c) + " GiB";
            if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0.0", c) + " MiB";
            return (bytes / 1024.0).ToString("0", c) + " KiB";
        }

        static string FlagText(TexFlag f)
        {
            var parts = new List<string>();
            if ((f & TexFlag.Uncompressed) != 0) parts.Add("uncompressed");
            if ((f & TexFlag.NoMips) != 0) parts.Add("no mipmaps");
            if ((f & TexFlag.Readable) != 0) parts.Add("CPU copy");
            if ((f & TexFlag.NonPowerOfTwo) != 0) parts.Add("not power of 2");
            return string.Join(", ", parts);
        }

        /// <summary>The text report: totals, a table per mod, then the biggest flagged textures.</summary>
        public static string Build(IList<TexEntry> entries, string header, int maxTextures = 300)
        {
            var c = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            var mods = ByMod(entries);
            long gpu = mods.Sum(m => m.GpuBytes), cpu = mods.Sum(m => m.CpuBytes), save = mods.Sum(m => m.Saving);
            sb.AppendLine(header);
            sb.AppendLine();
            sb.AppendLine($"Textures loaded by GameDatabase: {entries.Count}");
            sb.AppendLine($"Video memory (estimated from format, size and mipmaps): {Size(gpu)}");
            sb.AppendLine($"System memory for readable textures' CPU copies: {Size(cpu)}");
            sb.AppendLine($"Video memory saved if every large uncompressed texture were DXT5 with mipmaps: {Size(save)}");
            sb.AppendLine("Not counted: textures mods load themselves (Kopernicus, Parallax, EVE, Scatterer, KSPTextureLoader).");
            sb.AppendLine("\"Large\" = at least 512x512. Converting files changes other mods: do it only if you accept that.");
            sb.AppendLine();
            sb.AppendLine(string.Format(c, "{0,-40} {1,7} {2,11} {3,11} {4,11} {5,7} {6,7} {7,7}",
                "Mod", "Count", "Video mem", "CPU copies", "Could save", "Uncomp", "NoMips", "Readbl"));
            foreach (var m in mods)
                sb.AppendLine(string.Format(c, "{0,-40} {1,7} {2,11} {3,11} {4,11} {5,7} {6,7} {7,7}",
                    Trim(m.Mod, 40), m.Count, Size(m.GpuBytes), Size(m.CpuBytes), Size(m.Saving), m.Uncompressed, m.NoMips, m.Readable));
            sb.AppendLine();
            var flagged = entries.Where(e => (e.Flags & (TexFlag.Uncompressed | TexFlag.NoMips)) != 0)
                .OrderByDescending(e => e.GpuBytes + e.CpuBytes).ThenBy(e => e.Name, StringComparer.Ordinal).Take(maxTextures).ToList();
            sb.AppendLine($"Biggest flagged textures (uncompressed or without mipmaps; up to {maxTextures}):");
            foreach (var e in flagged)
                sb.AppendLine(string.Format(c, "{0,11}  {1}x{2} {3} mips:{4} .{5}  {6}  [{7}]",
                    Size(e.GpuBytes + e.CpuBytes), e.Width, e.Height, e.Format, e.Mips, string.IsNullOrEmpty(e.Ext) ? "?" : e.Ext,
                    e.Name, FlagText(e.Flags)));
            return sb.ToString();
        }

        static string Trim(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "~";
    }
}
