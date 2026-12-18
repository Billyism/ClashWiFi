using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;

namespace ClashWifi
{
    internal sealed class TrayIconPalette
    {
        public Color Top;
        public Color Bottom;
        public Color Edge;
        public bool WasAdjusted;

        public TrayIconPalette(Color top, Color bottom, Color edge, bool wasAdjusted)
        {
            Top = top;
            Bottom = bottom;
            Edge = edge;
            WasAdjusted = wasAdjusted;
        }
    }

    internal static class TrayIconRenderer
    {
        public static readonly TrayIconPalette DefaultWorkPalette = new TrayIconPalette(
            Color.FromArgb(0xF2, 0x8C, 0x2E),
            Color.FromArgb(0xD9, 0x6A, 0x14),
            Color.FromArgb(0xAE, 0x53, 0x0D),
            false);

        private const double MaxTopLuminance = 0.38;

        public static bool TryParseHexColor(string text, out Color color, out string normalizedHex)
        {
            color = Color.Empty;
            normalizedHex = "";
            if (text == null) return false;
            string s = text.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length != 6) return false;
            int r, g, b;
            if (!int.TryParse(s.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)) return false;
            if (!int.TryParse(s.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)) return false;
            if (!int.TryParse(s.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b)) return false;
            color = Color.FromArgb(r, g, b);
            normalizedHex = "#" + s.ToUpperInvariant();
            return true;
        }

        /// <summary>
        /// Builds a fixed gradient/edge palette from one user-selected top color.
        /// Very light colors are darkened in fixed steps so the white "工" stays legible.
        /// </summary>
        public static TrayIconPalette BuildWorkPalette(Color selected)
        {
            Color top = selected;
            int guard = 0;
            while (RelativeLuminance(top) > MaxTopLuminance && guard < 40)
            {
                top = Color.FromArgb(
                    ScaleChannel(top.R, 0.94),
                    ScaleChannel(top.G, 0.94),
                    ScaleChannel(top.B, 0.94));
                guard++;
            }

            double h, s, l;
            ColorToHsl(top, out h, out s, out l);
            double bottomL = Math.Max(0.10, Math.Min(0.90, l - 0.12));
            double edgeL = Math.Max(0.06, Math.Min(0.85, l - 0.20));
            Color bottom = HslToColor(h, Clamp01(s * 0.86), bottomL);
            Color edge = HslToColor(h, Clamp01(s * 0.80), edgeL);
            bool adjusted = top.ToArgb() != selected.ToArgb();
            return new TrayIconPalette(top, bottom, edge, adjusted);
        }

        public static Bitmap RenderWorkBitmap(int size, TrayIconPalette palette)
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
                using (LinearGradientBrush bg = new LinearGradientBrush(
                    new PointF(0, 0), new PointF(0, size),
                    palette.Top, palette.Bottom))
                {
                    g.FillEllipse(bg, m, m, outerW, outerW);
                }
                using (Pen edge = new Pen(palette.Edge, Math.Max(0.8f, size * 0.045f)))
                {
                    g.DrawEllipse(edge, m, m, outerW, outerW);
                }

                using (FontFamily ff = new FontFamily("Microsoft YaHei UI"))
                using (GraphicsPath textPath = new GraphicsPath())
                {
                    textPath.AddString("工", ff, (int)FontStyle.Bold, size * 0.52f, new PointF(0, 0), StringFormat.GenericTypographic);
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

        public static Icon CreateWorkIcon(TrayIconPalette palette)
        {
            byte[] bytes = BuildIcoBytes(new int[] { 16, 20, 24, 32 }, palette);
            using (MemoryStream ms = new MemoryStream(bytes))
            using (Icon loaded = new Icon(ms))
            {
                return (Icon)loaded.Clone();
            }
        }

        private static byte[] BuildIcoBytes(int[] sizes, TrayIconPalette palette)
        {
            List<byte[]> images = new List<byte[]>();
            for (int i = 0; i < sizes.Length; i++)
            {
                using (Bitmap bmp = RenderWorkBitmap(sizes[i], palette))
                using (MemoryStream ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    images.Add(ms.ToArray());
                }
            }
            using (MemoryStream outMs = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(outMs))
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
                bw.Flush();
                return outMs.ToArray();
            }
        }

        private static byte ScaleChannel(byte channel, double factor)
        {
            int v = (int)Math.Round(channel * factor);
            if (v < 0) v = 0;
            if (v > 255) v = 255;
            return (byte)v;
        }

        private static double Clamp01(double v)
        {
            if (v < 0) return 0;
            if (v > 1) return 1;
            return v;
        }

        private static double SrgbToLinear(byte channel)
        {
            double v = channel / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        private static double RelativeLuminance(Color c)
        {
            return 0.2126 * SrgbToLinear(c.R) + 0.7152 * SrgbToLinear(c.G) + 0.0722 * SrgbToLinear(c.B);
        }

        private static void ColorToHsl(Color c, out double h, out double s, out double l)
        {
            double r = c.R / 255.0;
            double g = c.G / 255.0;
            double b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2.0;
            double delta = max - min;
            if (delta <= 0.000001)
            {
                h = 0;
                s = 0;
                return;
            }
            s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);
            if (max == r) h = (g - b) / delta + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / delta + 2;
            else h = (r - g) / delta + 4;
            h *= 60.0;
        }

        private static Color HslToColor(double h, double s, double l)
        {
            h = ((h % 360.0) + 360.0) % 360.0;
            s = Clamp01(s);
            l = Clamp01(l);
            double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = l - c / 2.0;
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return Color.FromArgb(
                (byte)Math.Round(Clamp01(r + m) * 255.0),
                (byte)Math.Round(Clamp01(g + m) * 255.0),
                (byte)Math.Round(Clamp01(b + m) * 255.0));
        }
    }
}