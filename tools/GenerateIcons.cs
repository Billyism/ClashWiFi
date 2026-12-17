using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace ClashWifi.IconGen
{
    internal static class Program
    {
        private static void Main(string[] args)
        {
            string outDir = args.Length > 0 ? args[0] : "assets";
            string previewDir = args.Length > 1 ? args[1] : null;
            Directory.CreateDirectory(outDir);

            WriteIco(Path.Combine(outDir, "app.ico"), new int[] { 16, 20, 24, 32, 48, 64, 128, 256 }, DrawAppIcon);
            WriteIco(Path.Combine(outDir, "tray_normal.ico"), new int[] { 16, 20, 24, 32 }, delegate(int s) { return DrawTrayIcon(s, true); });
            WriteIco(Path.Combine(outDir, "tray_work.ico"), new int[] { 16, 20, 24, 32 }, delegate(int s) { return DrawTrayIcon(s, false); });

            if (!string.IsNullOrEmpty(previewDir))
            {
                Directory.CreateDirectory(previewDir);
                SavePreview(previewDir, "app-256.png", DrawAppIcon(256));
                SavePreview(previewDir, "app-32.png", DrawAppIcon(32));
                SavePreview(previewDir, "app-16.png", DrawAppIcon(16));
                SavePreview(previewDir, "tray-normal-32.png", DrawTrayIcon(32, true));
                SavePreview(previewDir, "tray-work-32.png", DrawTrayIcon(32, false));
            }
            Console.WriteLine("Icons generated in " + Path.GetFullPath(outDir));
        }

        private static void SavePreview(string dir, string name, Bitmap bmp)
        {
            using (bmp) bmp.Save(Path.Combine(dir, name), ImageFormat.Png);
        }

        private static Bitmap DrawAppIcon(int size)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                float margin = size * 0.055f;
                float radius = size * 0.235f;
                using (GraphicsPath bgPath = RoundedRect(margin, margin, size - margin * 2, size - margin * 2, radius))
                using (LinearGradientBrush bg = new LinearGradientBrush(
                    new PointF(0, 0), new PointF(size, size),
                    Color.FromArgb(0x12, 0xB8, 0xA6), Color.FromArgb(0x1D, 0x63, 0xE9)))
                {
                    g.FillPath(bg, bgPath);
                }

                // White Wi-Fi arcs + dot.
                float cx = size * 0.44f;
                float cy = size * 0.62f;
                float penW = size * 0.064f;
                if (size <= 20) penW = size * 0.080f;
                using (Pen pen = new Pen(Color.White, penW))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    float[] radii = new float[] { size * 0.31f, size * 0.21f, size * 0.115f };
                    foreach (float r in radii)
                    {
                        g.DrawArc(pen, cx - r, cy - r, r * 2, r * 2, 225f, 90f);
                    }
                }
                float dotR = size * 0.058f;
                using (Brush white = new SolidBrush(Color.White))
                {
                    g.FillEllipse(white, cx - dotR, cy - dotR, dotR * 2, dotR * 2);
                }

                // Brand "C" badge on the lower-right for larger sizes.
                if (size >= 24)
                {
                    float br = size * 0.175f;
                    float bx = size * 0.72f;
                    float by = size * 0.72f;
                    using (Brush badge = new SolidBrush(Color.White))
                    {
                        g.FillEllipse(badge, bx - br, by - br, br * 2, br * 2);
                    }
                    float fontSize = size * 0.22f;
                    using (FontFamily ff = new FontFamily("Segoe UI"))
                    using (GraphicsPath textPath = new GraphicsPath())
                    {
                        textPath.AddString("C", ff, (int)FontStyle.Bold, fontSize, new PointF(0, 0), StringFormat.GenericTypographic);
                        RectangleF bounds = textPath.GetBounds();
                        float tx = bx - bounds.Width / 2 - bounds.X;
                        float ty = by - bounds.Height / 2 - bounds.Y;
                        using (Matrix m = new Matrix())
                        using (Brush letter = new SolidBrush(Color.FromArgb(0x14, 0x66, 0xCF)))
                        {
                            m.Translate(tx, ty);
                            textPath.Transform(m);
                            g.FillPath(letter, textPath);
                        }
                    }
                }
            }
            return bmp;
        }

        private static Bitmap DrawTrayIcon(int size, bool normal)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                float m = Math.Max(0.5f, size * 0.045f);
                float outerW = size - m * 2;
                Color top = normal ? Color.FromArgb(0x34, 0xC7, 0x5B) : Color.FromArgb(0xF2, 0x8C, 0x2E);
                Color bottom = normal ? Color.FromArgb(0x1E, 0x9E, 0x4A) : Color.FromArgb(0xD9, 0x6A, 0x14);
                using (LinearGradientBrush bg = new LinearGradientBrush(
                    new PointF(0, 0), new PointF(0, size),
                    top, bottom))
                {
                    g.FillEllipse(bg, m, m, outerW, outerW);
                }
                // Thin darker edge for contrast on both light and dark taskbars.
                using (Pen edge = new Pen(normal ? Color.FromArgb(0x16, 0x7D, 0x3A) : Color.FromArgb(0xAE, 0x53, 0x0D), Math.Max(0.8f, size * 0.045f)))
                {
                    g.DrawEllipse(edge, m, m, outerW, outerW);
                }

                string letter = normal ? "C" : "工";
                float fontSize = normal ? size * 0.62f : size * 0.52f;
                string familyName = normal ? "Segoe UI" : "Microsoft YaHei UI";
                using (FontFamily ff = new FontFamily(familyName))
                using (GraphicsPath textPath = new GraphicsPath())
                {
                    textPath.AddString(letter, ff, (int)FontStyle.Bold, fontSize, new PointF(0, 0), StringFormat.GenericTypographic);
                    RectangleF bounds = textPath.GetBounds();
                    float tx = size / 2f - bounds.Width / 2f - bounds.X;
                    float ty = size / 2f - bounds.Height / 2f - bounds.Y;
                    using (Matrix matrix = new Matrix())
                    using (Brush white = new SolidBrush(Color.White))
                    {
                        matrix.Translate(tx, ty);
                        textPath.Transform(matrix);
                        g.FillPath(white, textPath);
                    }
                }
            }
            return bmp;
        }

        private static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
        {
            GraphicsPath path = new GraphicsPath();
            float d = r * 2;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void WriteIco(string path, int[] sizes, Func<int, Bitmap> renderer)
        {
            List<byte[]> images = new List<byte[]>();
            foreach (int s in sizes)
            {
                using (Bitmap bmp = renderer(s))
                using (MemoryStream ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    images.Add(ms.ToArray());
                }
            }
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0);
                bw.Write((ushort)1);
                bw.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte dim = sizes[i] >= 256 ? (byte)0 : (byte)sizes[i];
                    bw.Write(dim);
                    bw.Write(dim);
                    bw.Write((byte)0);
                    bw.Write((byte)0);
                    bw.Write((ushort)1);
                    bw.Write((ushort)32);
                    bw.Write((uint)images[i].Length);
                    bw.Write((uint)offset);
                    offset += images[i].Length;
                }
                for (int i = 0; i < images.Count; i++) bw.Write(images[i]);
            }
        }
    }
}