using System;
using System.Collections.Generic;

namespace AreaCut.Core;

/// <summary>
/// CPU で同じ計算をする参照（仕様書 8.1）。テストと見本画像、GPU の結果との比べ合わせに使う。
/// 画素 (i, j) の中心は (left + i + 0.5, top + j + 0.5)。
/// </summary>
public static class ReferenceMask
{
    /// <summary>
    /// 領域の和の被覆率（0〜1）。1画素を ss×ss に分けて数える（アンチエイリアス）。
    /// 各領域は巻き数が 0 以外の所を内側とし、領域どうしは和をとる（向きが反対でも打ち消さない）。
    /// </summary>
    public static float[] Coverage(IEnumerable<IReadOnlyList<Pt>> regions, double left, double top, int w, int h, int ss = 4)
    {
        var list = new List<IReadOnlyList<Pt>>();
        foreach (var r in regions) if (!Geometry.IsDegenerate(r)) list.Add(r);
        var cov = new float[w * h];
        if (list.Count == 0 || w <= 0 || h <= 0) return cov;

        int sw = w * ss;
        var row = new bool[sw];
        var crossings = new List<(double X, int Dir)>();
        float unit = 1f / (ss * ss);
        for (int sy = 0; sy < h * ss; sy++)
        {
            double y = top + (sy + 0.5) / ss;
            Array.Clear(row);
            bool any = false;
            foreach (var pts in list)
            {
                crossings.Clear();
                int n = pts.Count;
                for (int i = 0; i < n; i++)
                {
                    var a = pts[i];
                    var b = pts[(i + 1) % n];
                    if (a.Y <= y && b.Y > y) crossings.Add((a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y), +1));
                    else if (b.Y <= y && a.Y > y) crossings.Add((a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y), -1));
                }
                if (crossings.Count < 2) continue;
                crossings.Sort((p, q) => p.X.CompareTo(q.X));
                int wn = 0;
                for (int k = 0; k < crossings.Count - 1; k++)
                {
                    wn += crossings[k].Dir;
                    if (wn == 0) continue;
                    // 中心 x_s = left + (sx + 0.5) / ss が [x0, x1) に入るサンプル
                    double x0 = crossings[k].X, x1 = crossings[k + 1].X;
                    int s0 = (int)Math.Ceiling((x0 - left) * ss - 0.5);
                    int s1 = (int)Math.Ceiling((x1 - left) * ss - 0.5) - 1;
                    s0 = Math.Max(s0, 0); s1 = Math.Min(s1, sw - 1);
                    for (int s = s0; s <= s1; s++) row[s] = true;
                    if (s0 <= s1) any = true;
                }
            }
            if (!any) continue;
            int py = sy / ss;
            int baseIdx = py * w;
            for (int s = 0; s < sw; s++)
                if (row[s]) cov[baseIdx + s / ss] += unit;
        }
        return cov;
    }

    /// <summary>ガウスのぼかし（縦横に分けて計算。範囲の外は 0 とみなす。Direct2D の BorderMode.Soft と同じ）。</summary>
    public static float[] GaussianBlur(float[] src, int w, int h, double sigma)
    {
        if (!(sigma > 0)) return (float[])src.Clone();
        int r = (int)Math.Ceiling(sigma * 3);
        var k = new float[2 * r + 1];
        double sum = 0;
        for (int i = -r; i <= r; i++) { double v = Math.Exp(-(i * i) / (2 * sigma * sigma)); k[i + r] = (float)v; sum += v; }
        for (int i = 0; i < k.Length; i++) k[i] = (float)(k[i] / sum);

        var tmp = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double acc = 0;
                for (int i = -r; i <= r; i++)
                {
                    int xx = x + i;
                    if ((uint)xx < (uint)w) acc += src[y * w + xx] * k[i + r];
                }
                tmp[y * w + x] = (float)acc;
            }
        var dst = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double acc = 0;
                for (int i = -r; i <= r; i++)
                {
                    int yy = y + i;
                    if ((uint)yy < (uint)h) acc += tmp[yy * w + x] * k[i + r];
                }
                dst[y * w + x] = (float)acc;
            }
        return dst;
    }

    /// <summary>
    /// 画像（left, top, w, h）の画素ごとの消す量 e（0〜1）。
    /// ぼかしの裾が画像の外の領域からも届くよう、3σ だけ広い範囲で被覆率を求めてからぼかす。
    /// 有効な領域（面積 0 でないもの）が1つもなければ、どの設定でも全部 0（何も消さない）。
    /// </summary>
    public static float[] EraseMask(IEnumerable<IReadOnlyList<Pt>> regions, EraseSide side, BlurPlacement placement,
        double width, double strength, double left, double top, int w, int h, int ss = 4)
    {
        var list = new List<IReadOnlyList<Pt>>();
        foreach (var r in regions) if (!Geometry.IsDegenerate(r)) list.Add(r);
        var e = new float[w * h];
        if (list.Count == 0 || !(strength > 0)) return e;

        double sigma = MaskShaping.Sigma(placement, width);
        var (scale, offset) = MaskShaping.Remap(placement, width);
        int m = sigma > 0 ? (int)Math.Ceiling(sigma * 3) + 1 : 0;
        int ew = w + 2 * m, eh = h + 2 * m;
        var cov = Coverage(list, left - m, top - m, ew, eh, ss);
        var blurred = GaussianBlur(cov, ew, eh, sigma);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double b = blurred[(y + m) * ew + (x + m)];
                double shaped = MaskShaping.Apply(b, scale, offset);
                e[y * w + x] = (float)MaskShaping.EraseAmount(side, shaped, strength);
            }
        return e;
    }

    /// <summary>事前乗算の RGBA（float、0〜1、4 チャンネル並び）に「× (1 − e)」を掛ける。色と不透明度を同じだけ薄くする。</summary>
    public static float[] Apply(float[] premultipliedRgba, float[] e)
    {
        var dst = new float[premultipliedRgba.Length];
        for (int i = 0; i < e.Length; i++)
        {
            float f = 1 - e[i];
            for (int c = 0; c < 4; c++) dst[i * 4 + c] = premultipliedRgba[i * 4 + c] * f;
        }
        return dst;
    }
}
