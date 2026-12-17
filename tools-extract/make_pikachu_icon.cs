// Generates the PTCGL.ModManager icon: an original, hand-drawn-style Pikachu-inspired
// face rendered with vector shapes (not copied from the official game/logo assets).
// Build & run (Windows, .NET Framework csc):
//   csc /r:System.Drawing.dll /out:build\MakePikachuIcon.exe tools-extract\make_pikachu_icon.cs
//   build\MakePikachuIcon.exe tools\PTCGL.ModManager\app.ico build\pikachu_preview.png
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

internal static class MakePikachuIcon
{
    private static void Main(string[] args)
    {
        var outPath = args.Length > 0 ? args[0] : "app.ico";
        var previewPath = args.Length > 1 ? args[1] : null;
        int[] sizes = { 256, 128, 64, 48, 32, 24, 16 };
        var pngs = new byte[sizes.Length][];
        for (var i = 0; i < sizes.Length; i++)
        {
            pngs[i] = RenderPng(sizes[i]);
        }

        using (var fs = File.Create(outPath))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write((ushort)0);
            bw.Write((ushort)1);
            bw.Write((ushort)sizes.Length);
            var offset = 6 + sizes.Length * 16;
            for (var i = 0; i < sizes.Length; i++)
            {
                bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                bw.Write((byte)0);
                bw.Write((byte)0);
                bw.Write((ushort)1);
                bw.Write((ushort)32);
                bw.Write((uint)pngs[i].Length);
                bw.Write((uint)offset);
                offset += pngs[i].Length;
            }
            foreach (var png in pngs)
            {
                bw.Write(png);
            }
        }

        if (!string.IsNullOrEmpty(previewPath))
        {
            File.WriteAllBytes(previewPath, pngs[0]);
        }
        Console.WriteLine("Icon written: " + outPath + " (" + sizes.Length + " sizes)");
    }

    private static byte[] RenderPng(int size)
    {
        using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            var s = size / 256f;
            g.ScaleTransform(s, s);
            Draw(g);
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    private static void Draw(Graphics g)
    {
        var outline = Color.FromArgb(255, 62, 44, 16);
        var yellow = Color.FromArgb(255, 248, 212, 48);
        var earBlack = Color.FromArgb(255, 38, 34, 30);

        // Ears sit behind the head.
        DrawEar(g, true, yellow, outline, earBlack);
        DrawEar(g, false, yellow, outline, earBlack);

        // Head
        using (var head = new GraphicsPath())
        {
            head.AddEllipse(46, 84, 164, 140);
            using (var brush = new SolidBrush(yellow))
            {
                g.FillPath(brush, head);
            }
            using (var pen = new Pen(outline, 6f))
            {
                g.DrawPath(pen, head);
            }
        }

        // Eyes
        DrawEye(g, 94, 141);
        DrawEye(g, 162, 141);

        // Red cheeks
        using (var red = new SolidBrush(Color.FromArgb(255, 228, 72, 56)))
        {
            g.FillEllipse(red, 58, 160, 36, 31);
            g.FillEllipse(red, 162, 160, 36, 31);
        }

        // Nose
        using (var nose = new SolidBrush(outline))
        {
            g.FillEllipse(nose, 123, 150, 10, 6);
        }

        // Mouth: two small curves ("w" shaped Pikachu smile)
        using (var pen = new Pen(outline, 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            using (var p = new GraphicsPath())
            {
                p.AddBezier(new PointF(128, 158), new PointF(122, 173), new PointF(107, 174), new PointF(99, 164));
                g.DrawPath(pen, p);
            }
            using (var p = new GraphicsPath())
            {
                p.AddBezier(new PointF(128, 158), new PointF(134, 173), new PointF(149, 174), new PointF(157, 164));
                g.DrawPath(pen, p);
            }
        }
    }

    private static void DrawEar(Graphics g, bool left, Color yellow, Color outline, Color tipBlack)
    {
        Func<float, float> fx = x => left ? x : 256f - x;
        using (var ear = new GraphicsPath())
        {
            ear.AddBezier(new PointF(fx(82), 114), new PointF(fx(64), 82), new PointF(fx(50), 44), new PointF(fx(56), 12));
            ear.AddBezier(new PointF(fx(56), 12), new PointF(fx(82), 24), new PointF(fx(110), 56), new PointF(fx(122), 92));
            ear.CloseFigure();

            using (var brush = new SolidBrush(yellow))
            {
                g.FillPath(brush, ear);
            }

            var state = g.Save();
            g.SetClip(ear, CombineMode.Intersect);
            using (var tip = new SolidBrush(tipBlack))
            {
                g.FillRectangle(tip, 0, 0, 256, 54);
            }
            g.Restore(state);

            using (var pen = new Pen(outline, 6f) { LineJoin = LineJoin.Round })
            {
                g.DrawPath(pen, ear);
            }
        }
    }

    private static void DrawEye(Graphics g, float cx, float cy)
    {
        using (var black = new SolidBrush(Color.FromArgb(255, 34, 30, 26)))
        {
            g.FillEllipse(black, cx - 9, cy - 11, 18, 22);
        }
        using (var white = new SolidBrush(Color.White))
        {
            g.FillEllipse(white, cx - 5, cy - 7, 6.5f, 6.5f);
        }
    }
}
