using System;
using System.Collections.Generic;

namespace AreaCut.Core;

/// <summary>アイテムの画像のローカル座標の点（px。画像の中心が原点、X は右・Y は下が正）。</summary>
public readonly record struct Pt(double X, double Y)
{
    public static Pt operator +(Pt a, Pt b) => new(a.X + b.X, a.Y + b.Y);
    public static Pt operator -(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);
    public static Pt operator *(Pt a, double s) => new(a.X * s, a.Y * s);
    public double Dot(Pt o) => X * o.X + Y * o.Y;
    public double LengthSquared => X * X + Y * Y;
    public double Length => Math.Sqrt(LengthSquared);
}

/// <summary>線の当たり判定の結果。Segment は「Segment 番目の点 → 次の点（最後は最初の点へ戻る）」の線。</summary>
public readonly record struct LineHit(int Segment, double T, Pt Point, double Distance)
{
    /// <summary>この位置に点を足すときの、点の一覧での番号（Segment の次）。</summary>
    public int InsertIndex => Segment + 1;
}

/// <summary>閉じた折れ線（領域）の計算。YMM4 に依存しない。</summary>
public static class Geometry
{
    /// <summary>面積がこれ以下の領域は「面積 0」として何もしない（px²）。</summary>
    public const double DegenerateArea = 1e-6;

    /// <summary>符号付き面積（Y が下向きの座標で、時計回りが正）。</summary>
    public static double SignedArea(IReadOnlyList<Pt> pts)
    {
        int n = pts.Count;
        if (n < 3) return 0;
        double s = 0;
        for (int i = 0; i < n; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % n];
            s += a.X * b.Y - b.X * a.Y;
        }
        return s / 2;
    }

    /// <summary>点が 3 つ未満、または面積が 0（点が一直線に並ぶ）の領域。描画では何もしない。</summary>
    public static bool IsDegenerate(IReadOnlyList<Pt> pts) => pts.Count < 3 || Math.Abs(SignedArea(pts)) <= DegenerateArea;

    /// <summary>
    /// 巻き数（winding number）。0 以外なら内側（Direct2D の FillMode.Winding と同じ）。
    /// 自分と交差した輪で、囲まれた所はすべて内側になる。
    /// </summary>
    public static int WindingNumber(IReadOnlyList<Pt> pts, double x, double y)
    {
        int n = pts.Count;
        if (n < 3) return 0;
        int wn = 0;
        for (int i = 0; i < n; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % n];
            if (a.Y <= y)
            {
                if (b.Y > y && Cross(a, b, x, y) > 0) wn++;
            }
            else
            {
                if (b.Y <= y && Cross(a, b, x, y) < 0) wn--;
            }
        }
        return wn;
    }

    static double Cross(Pt a, Pt b, double x, double y) => (b.X - a.X) * (y - a.Y) - (x - a.X) * (b.Y - a.Y);

    public static bool Contains(IReadOnlyList<Pt> pts, double x, double y) => WindingNumber(pts, x, y) != 0;

    /// <summary>どれか1つの領域の内側にあれば true（和）。面積 0 の領域は数えない。</summary>
    public static bool ContainsAny(IEnumerable<IReadOnlyList<Pt>> regions, double x, double y)
    {
        foreach (var r in regions)
            if (!IsDegenerate(r) && Contains(r, x, y)) return true;
        return false;
    }

    /// <summary>点 p から線分 ab への最短距離と、その位置（t は 0〜1）。</summary>
    public static (double Distance, double T, Pt Point) DistanceToSegment(Pt p, Pt a, Pt b)
    {
        var ab = b - a;
        double len2 = ab.LengthSquared;
        double t = len2 <= 0 ? 0 : Math.Clamp((p - a).Dot(ab) / len2, 0, 1);
        var q = a + ab * t;
        return ((p - q).Length, t, q);
    }

    /// <summary>
    /// 領域の線（最後の点から最初の点へ戻る線を含む）のうち、p から tolerance 以内で一番近いもの。
    /// 点が 2 つ未満なら null。tolerance はキャンバスの画面の px を画像の px に直した値を渡す。
    /// </summary>
    public static LineHit? HitLine(IReadOnlyList<Pt> pts, Pt p, double tolerance)
    {
        int n = pts.Count;
        if (n < 2) return null;
        LineHit? best = null;
        int segments = n == 2 ? 1 : n;
        for (int i = 0; i < segments; i++)
        {
            var (d, t, q) = DistanceToSegment(p, pts[i], pts[(i + 1) % n]);
            if (d <= tolerance && (best == null || d < best.Value.Distance))
                best = new LineHit(i, t, q, d);
        }
        return best;
    }

    /// <summary>p から tolerance 以内で一番近い点の番号。なければ -1。</summary>
    public static int HitPoint(IReadOnlyList<Pt> pts, Pt p, double tolerance)
    {
        int best = -1;
        double bestD = double.MaxValue;
        double tol2 = tolerance * tolerance;
        for (int i = 0; i < pts.Count; i++)
        {
            double d2 = (pts[i] - p).LengthSquared;
            if (d2 <= tol2 && d2 < bestD) { bestD = d2; best = i; }
        }
        return best;
    }

    /// <summary>点を囲む四角（MinX, MinY, MaxX, MaxY）。点がなければ全部 0。</summary>
    public static (double MinX, double MinY, double MaxX, double MaxY) Bounds(IReadOnlyList<Pt> pts)
    {
        if (pts.Count == 0) return (0, 0, 0, 0);
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var p in pts)
        {
            x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y);
            x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y);
        }
        return (x0, y0, x1, y1);
    }

    /// <summary>座標を 0.1px 単位に丸める（ドラッグ・クリックで置いた点）。</summary>
    public static double Round01(double v) => Math.Round(v * 10, MidpointRounding.AwayFromZero) / 10;

    public static Pt Round01(Pt p) => new(Round01(p.X), Round01(p.Y));
}
