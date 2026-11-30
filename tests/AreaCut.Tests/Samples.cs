using System;
using System.Collections.Generic;
using System.IO;
using AreaCut.Core;

namespace AreaCut.Tests;

/// <summary>見本画像（参照マスクの結果を市松模様に重ね、領域の線を細く描いたもの）を書き出す。</summary>
static class Samples
{
    const int W = 320, H = 240;
    const double Left = -W / 2.0, Top = -H / 2.0;

    public static void Make(string dir)
    {
        Directory.CreateDirectory(dir);
        var src = Source();
        var regions = new List<IReadOnlyList<Pt>>
        {
            new[] { new Pt(-130, -60), new Pt(-60, -90), new Pt(-20, -30), new Pt(-50, 40), new Pt(-110, 60), new Pt(-140, 0) },
            Pentagram(70, 0, 80),
        };
        Save(dir, "0_original", src, regions, null);
        var cases = new (string Name, EraseSide Side, BlurPlacement P, double Width, double Strength)[]
        {
            ("1_inside_sharp", EraseSide.Inside, BlurPlacement.Both, 0, 1),
            ("2_outside_sharp", EraseSide.Outside, BlurPlacement.Both, 0, 1),
            ("3_inside_both24", EraseSide.Inside, BlurPlacement.Both, 24, 1),
            ("4_inside_in24", EraseSide.Inside, BlurPlacement.Inside, 24, 1),
            ("5_inside_out24", EraseSide.Inside, BlurPlacement.Outside, 24, 1),
            ("6_outside_both24", EraseSide.Outside, BlurPlacement.Both, 24, 1),
            ("7_inside_strength50", EraseSide.Inside, BlurPlacement.Both, 0, 0.5),
        };
        foreach (var c in cases)
        {
            var e = ReferenceMask.EraseMask(regions, c.Side, c.P, c.Width, c.Strength, Left, Top, W, H);
            Save(dir, c.Name, ReferenceMask.Apply(src, e), regions, e);
        }
    }

    static Pt[] Pentagram(double cx, double cy, double r)
    {
        var p = new Pt[5];
        for (int i = 0; i < 5; i++)
        {
            double a = -Math.PI / 2 + i * 4 * Math.PI / 5;
            p[i] = new Pt(cx + r * Math.Cos(a), cy + r * Math.Sin(a));
        }
        return p;
    }

    /// <summary>不透明な元画像：横のグラデーション（青→橙）と、中央の白い円（事前乗算 RGBA）。</summary>
    static float[] Source()
    {
        var px = new float[W * H * 4];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                double t = x / (double)(W - 1);
                double r = 0.15 + 0.8 * t, g = 0.35 + 0.25 * t, b = 0.85 - 0.7 * t;
                double dx = x + 0.5 - W / 2.0, dy = y + 0.5 - H / 2.0;
                if (dx * dx + dy * dy < 50 * 50) { r = g = b = 0.95; }
                int i = (y * W + x) * 4;
                px[i] = (float)r; px[i + 1] = (float)g; px[i + 2] = (float)b; px[i + 3] = 1;
            }
        return px;
    }

    static void Save(string dir, string name, float[] premul, List<IReadOnlyList<Pt>> regions, float[]? e)
    {
        var rgba = new byte[W * H * 4];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int i = (y * W + x) * 4;
                bool dark = ((x / 8) + (y / 8)) % 2 == 0;
                double bg = dark ? 0x66 / 255.0 : 0x99 / 255.0;
                double a = premul[i + 3];
                double r = premul[i] + bg * (1 - a), g = premul[i + 1] + bg * (1 - a), b = premul[i + 2] + bg * (1 - a);
                // 領域の線（赤、細く）
                double cx = Left + x + 0.5, cy = Top + y + 0.5;
                double d = double.MaxValue;
                foreach (var pts in regions)
                    for (int k = 0; k < pts.Count; k++)
                        d = Math.Min(d, Geometry.DistanceToSegment(new Pt(cx, cy), pts[k], pts[(k + 1) % pts.Count]).Distance);
                double line = Math.Clamp(1.2 - d, 0, 1) * (e == null ? 1 : 0.6);
                r = r * (1 - line) + (239 / 255.0) * line; g = g * (1 - line) + (68 / 255.0) * line; b = b * (1 - line) + (68 / 255.0) * line;
                rgba[i] = (byte)Math.Round(Math.Clamp(r, 0, 1) * 255);
                rgba[i + 1] = (byte)Math.Round(Math.Clamp(g, 0, 1) * 255);
                rgba[i + 2] = (byte)Math.Round(Math.Clamp(b, 0, 1) * 255);
                rgba[i + 3] = 255;
            }
        Png.Write(Path.Combine(dir, name + ".png"), rgba, W, H);
    }
}
