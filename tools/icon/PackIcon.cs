using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace PackIcon
{
    /// <summary>
    /// PNG logo source -> multi-size .ico (16/20/24/32/40/48/64/128/256).
    /// Each size is stored as a PNG entry, which Vista and later accept.
    /// Usage: PackIcon &lt;source.png&gt; &lt;out.ico&gt; [out-256.png]
    /// </summary>
    internal static class Program
    {
        private static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

        private static int Main(string[] args)
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("用法: PackIcon <logo-source.png> <app.ico> [logo-256.png]");
                return 2;
            }

            string source = Path.GetFullPath(args[0]);
            string icoOut = Path.GetFullPath(args[1]);
            string png256 = args.Length >= 3 ? Path.GetFullPath(args[2]) : null;

            if (!File.Exists(source))
            {
                Console.Error.WriteLine("[SKIP] 未找到素材: " + source);
                return 0;
            }

            var pngs = new List<byte[]>();

            using (var original = new Bitmap(source))
            {
                foreach (int size in Sizes)
                {
                    using (Bitmap scaled = Resize(original, size))
                    {
                        using (var ms = new MemoryStream())
                        {
                            scaled.Save(ms, ImageFormat.Png);
                            pngs.Add(ms.ToArray());
                        }
                    }
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(icoOut) ?? ".");
            WriteIco(icoOut, pngs);

            if (!string.IsNullOrEmpty(png256))
            {
                using (Bitmap big = Resize(Original(source), 256))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(png256) ?? ".");
                    big.Save(png256, ImageFormat.Png);
                }
            }

            Console.WriteLine("[OK] " + icoOut + " (" + Sizes.Length + " 档)");
            return 0;
        }

        private static Bitmap Original(string path)
        {
            return new Bitmap(path);
        }

        private static Bitmap Resize(Bitmap source, int size)
        {
            var target = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(target))
            {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(source, new Rectangle(0, 0, size, size), new Rectangle(0, 0, source.Width, source.Height), GraphicsUnit.Pixel);
            }
            return target;
        }

        private static void WriteIco(string path, List<byte[]> pngs)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(fs))
            {

            w.Write((ushort)0);              // reserved
            w.Write((ushort)1);              // type: icon
            w.Write((ushort)pngs.Count);     // image count

            const int headerSize = 6 + 16;
            int offset = headerSize * 0;     // placeholder, computed below
            offset = headerSize * 0;
            // Directory entries are 16 bytes each, so the pixel data starts after the table.
            int dataOffset = 6 + 16 * pngs.Count;

            for (int i = 0; i < pngs.Count; i++)
            {
                int size = Sizes[i];
                w.Write((byte)(size >= 256 ? 0 : size));   // width (0 = 256)
                w.Write((byte)(size >= 256 ? 0 : size));   // height
                w.Write((byte)0);                          // palette
                w.Write((byte)0);                          // reserved
                w.Write((ushort)1);                        // planes
                w.Write((ushort)32);                       // bpp
                w.Write((uint)pngs[i].Length);             // bytes
                w.Write((uint)dataOffset);
                dataOffset += pngs[i].Length;
            }

            foreach (byte[] png in pngs) w.Write(png);
            }
        }
    }
}