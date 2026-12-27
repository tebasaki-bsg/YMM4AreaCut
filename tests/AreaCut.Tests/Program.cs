using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using AreaCut.Core;

namespace AreaCut.Tests;

static class Program
{
    static int passed, failed;

    static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--samples")
        {
            Samples.Make(args[1]);
            return 0;
        }

        Run("四角の内外", InsideSquare);
        Run("自分と交差した輪（星形）の中心も内側", SelfIntersectingStar);
        Run("向きが反対の領域の重なりも消す（和）", OppositeOrientationUnion);
        Run("面積 0・点が 3 つ未満の領域は何もしない", Degenerate);
        Run("線の当たり判定（戻る線を含む）と点を足す位置", LineHitAndInsert);
        Run("点の当たり判定（半径内で一番近い点）", PointHit);
        Run("点・領域を消す決まり（3 点のとき）", DeleteRules);
        Run("上限（領域 32・点 256）", Limits);
        Run("クリックで描く：3 点未満は閉じない、最初の点で閉じる", DrawerCloseOnFirstPoint);
        Run("クリックで描く：ダブルクリックで閉じる", DrawerDoubleClick);
        Run("クリックで描く：256 点で自動で閉じる", DrawerAutoClose);
        Run("0.1px に丸める", Rounding);
        Run("領域の選択：一番上の領域を選ぶ（内側・線の近く）", SelectHitTopmost);
        Run("領域の選択：押したときの選択の変わり方", SelectPressRules);
        Run("領域の選択：複製の数とずらし方、移動の丸め", SelectDuplicateMove);
        Run("被覆率とアンチエイリアス", CoverageAntialias);
        Run("内側を消す・くっきり", EraseInsideSharp);
        Run("外側を消す・くっきり", EraseOutsideSharp);
        Run("強さ 50%", StrengthHalf);
        Run("有効な領域がないときは、外側を消すでも何もしない", NoRegionOutside);
        Run("ぼかし方 3 つの帯の位置（まっすぐな線）", BlurPlacements);
        Run("色味が変わらない（事前乗算で同じだけ薄くする）", ColorPreserved);
        Run("出力の大きさは入力と同じ", SameSize);
        Run("速さ（512×512、256 点の領域 32 個、幅 24px）", Speed);

        Console.WriteLine($"\n{passed} 件成功, {failed} 件失敗");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action t)
    {
        try { t(); passed++; Console.WriteLine($"[ok] {name}"); }
        catch (Exception ex) { failed++; Console.WriteLine($"[NG] {name}: {ex.Message}"); }
    }

    static void Assert(bool c, string msg) { if (!c) throw new Exception(msg); }
    static void Near(double a, double b, double tol, string msg) { if (Math.Abs(a - b) > tol) throw new Exception($"{msg}: {a} と {b} の差が {tol} を超えた"); }

    static Pt[] Square(double x0, double y0, double x1, double y1) => new[] { new Pt(x0, y0), new Pt(x1, y0), new Pt(x1, y1), new Pt(x0, y1) };

    static Pt[] Pentagram(double cx, double cy, double r)
    {
        var p = new Pt[5];
        for (int i = 0; i < 5; i++)
        {
            double a = -Math.PI / 2 + i * 2 * (2 * Math.PI / 5); // 1つ飛ばしで結ぶ
            p[i] = new Pt(cx + r * Math.Cos(a), cy + r * Math.Sin(a));
        }
        return p;
    }

    // --- 幾何 ---

    static void InsideSquare()
    {
        var sq = Square(-10, -10, 10, 10);
        Assert(Geometry.Contains(sq, 0, 0), "中心が内側でない");
        Assert(!Geometry.Contains(sq, 11, 0), "外が内側になった");
        Assert(Geometry.SignedArea(sq) > 0, "時計回り（Y 下向き）で正にならない");
        Near(Math.Abs(Geometry.SignedArea(sq)), 400, 1e-9, "面積");
    }

    static void SelfIntersectingStar()
    {
        var star = Pentagram(0, 0, 50);
        Assert(Math.Abs(Geometry.WindingNumber(star, 0, 0)) == 2, "星の中心の巻き数が 2 でない");
        Assert(Geometry.Contains(star, 0, 0), "星の中心が内側でない（偶奇ではなく巻き数で判定する）");
        Assert(Geometry.Contains(star, 0, -40), "星の先が内側でない");
        Assert(!Geometry.Contains(star, 49, 49), "星の外が内側になった");
        var cov = ReferenceMask.Coverage(new[] { star }, -1, -1, 2, 2);
        Assert(cov[0] > 0.99f && cov[3] > 0.99f, "参照マスクで星の中心が塗られていない");
    }

    static void OppositeOrientationUnion()
    {
        var a = Square(-10, -10, 10, 10);
        var b = Square(0, 0, 20, 20); Array.Reverse(b);
        Assert(Geometry.SignedArea(a) * Geometry.SignedArea(b) < 0, "向きが反対になっていない");
        Assert(Geometry.ContainsAny(new[] { a, b }, 5, 5), "重なりが内側でない");
        var cov = ReferenceMask.Coverage(new[] { (IReadOnlyList<Pt>)a, b }, 4, 4, 2, 2);
        foreach (var c in cov) Assert(c > 0.99f, "参照マスクで重なりが打ち消された");
    }

    static void Degenerate()
    {
        var line = new[] { new Pt(0, 0), new Pt(10, 10), new Pt(20, 20) };
        Assert(Geometry.IsDegenerate(line), "一直線が面積 0 にならない");
        Assert(Geometry.IsDegenerate(new[] { new Pt(0, 0), new Pt(5, 5) }), "2 点が面積 0 にならない");
        var e = ReferenceMask.EraseMask(new[] { line }, EraseSide.Outside, BlurPlacement.Both, 10, 1, -5, -5, 30, 30);
        foreach (var v in e) Assert(v == 0, "面積 0 の領域で消えた");
    }

    static void LineHitAndInsert()
    {
        var sq = Square(0, 0, 100, 100); // 0:(0,0) 1:(100,0) 2:(100,100) 3:(0,100)
        var h = Geometry.HitLine(sq, new Pt(50, 3), 6);
        Assert(h is { Segment: 0 }, "上の辺に当たらない");
        Assert(h!.Value.InsertIndex == 1, "点を足す位置が 1 でない");
        Near(h.Value.Point.X, 50, 1e-9, "足す位置の X"); Near(h.Value.Point.Y, 0, 1e-9, "足す位置の Y");
        var back = Geometry.HitLine(sq, new Pt(-4, 50), 6);
        Assert(back is { Segment: 3 }, "最後の点から最初の点へ戻る線に当たらない");
        Assert(back!.Value.InsertIndex == 4, "戻る線に足す位置が末尾でない");
        Assert(Geometry.HitLine(sq, new Pt(50, 7), 6) == null, "6px を超えても当たった");
        Assert(Geometry.HitLine(sq, new Pt(50, 6), 6) != null, "ちょうど 6px で当たらない");
    }

    static void PointHit()
    {
        var sq = Square(0, 0, 100, 100);
        Assert(Geometry.HitPoint(sq, new Pt(3, 4), 10) == 0, "近くの点に当たらない");
        Assert(Geometry.HitPoint(sq, new Pt(50, 50), 10) == -1, "遠いのに当たった");
        var close = new[] { new Pt(0, 0), new Pt(6, 0), new Pt(3, 10) };
        Assert(Geometry.HitPoint(close, new Pt(4.5, 0), 10) == 1, "一番近い点を選ばない");
    }

    static void DeleteRules()
    {
        Assert(EditRules.OnMinus(4) == DeleteAction.RemovePoint, "4 点で「−」が点の削除にならない");
        Assert(EditRules.OnMinus(3) == DeleteAction.RemoveRegion, "3 点で「−」が領域の削除にならない");
        Assert(EditRules.OnRightClick(4) == DeleteAction.RemovePoint, "4 点で右クリックが点の削除にならない");
        Assert(EditRules.OnRightClick(3) == DeleteAction.None, "3 点で右クリックが何かした");
    }

    static void Limits()
    {
        Assert(EditRules.CanAddRegion(31) && !EditRules.CanAddRegion(32), "領域の上限が 32 でない");
        Assert(EditRules.CanInsertPoint(255) && !EditRules.CanInsertPoint(256), "点の上限が 256 でない");
    }

    static void SelectHitTopmost()
    {
        var a = new[] { new Pt(0, 0), new Pt(100, 0), new Pt(100, 100), new Pt(0, 100) };
        var b = new[] { new Pt(50, 50), new Pt(150, 50), new Pt(150, 150), new Pt(50, 150) };
        var regions = new IReadOnlyList<Pt>[] { a, b };
        Assert(RegionSelection.HitRegion(regions, new Pt(25, 25), 2) == 0, "a だけの所で a が選ばれない");
        Assert(RegionSelection.HitRegion(regions, new Pt(75, 75), 2) == 1, "重なった所で後に作った b が選ばれない");
        Assert(RegionSelection.HitRegion(regions, new Pt(125, 125), 2) == 1, "b だけの所で b が選ばれない");
        Assert(RegionSelection.HitRegion(regions, new Pt(200, 200), 2) == -1, "何もない所で当たった");
        Assert(RegionSelection.HitRegion(regions, new Pt(-1.5, 25), 2) == 0, "線の外側の近く（2px 以内）で当たらない");
        Assert(RegionSelection.HitRegion(regions, new Pt(-3, 25), 2) == -1, "線から 3px 離れて当たった");
        // 点が 2 つしかない（閉じていない）領域は線だけで判定する
        var line = new[] { new Pt(0, 300), new Pt(100, 300) };
        Assert(RegionSelection.HitRegion(new IReadOnlyList<Pt>[] { line }, new Pt(50, 301), 2) == 0, "線だけの領域で線の上が当たらない");
    }

    static void SelectPressRules()
    {
        static string S(IReadOnlyList<int> l) => string.Join(",", l);
        var none = Array.Empty<int>();
        var r = RegionSelection.Press(none, 2, false);
        Assert(S(r.Selection) == "2" && !r.CanDrag, "選んでいない領域を押したら、それだけ選び、動かさない");
        r = RegionSelection.Press(new[] { 2 }, 2, false);
        Assert(S(r.Selection) == "2" && r.CanDrag && !r.CollapseOnRelease, "選んでいる領域を押したら動かせる");
        r = RegionSelection.Press(new[] { 3, 1 }, 3, false);
        Assert(S(r.Selection) == "1,3" && r.CanDrag && r.CollapseOnRelease, "複数選んでいるうちの1つを押したら全部動かせ、離したらそれだけに");
        r = RegionSelection.Press(new[] { 1 }, 3, true);
        Assert(S(r.Selection) == "1,3" && !r.CanDrag, "Shift＋クリックで足せない");
        r = RegionSelection.Press(new[] { 1, 3 }, 1, true);
        Assert(S(r.Selection) == "3" && !r.CanDrag, "Shift＋クリックで外せない");
        r = RegionSelection.Press(new[] { 1, 3 }, -1, false);
        Assert(r.Selection.Count == 0, "何もない所で選択が外れない");
        r = RegionSelection.Press(new[] { 3, 1 }, -1, true);
        Assert(S(r.Selection) == "1,3", "Shift で何もない所を押したら選択が変わった");
        r = RegionSelection.Press(new[] { 1 }, 2, false);
        Assert(S(r.Selection) == "2" && !r.CanDrag, "別の領域を押したらそれだけにならない");
    }

    static void SelectDuplicateMove()
    {
        Assert(RegionSelection.DuplicateCount(5, 3) == 3, "余裕があるのに全部複製しない");
        Assert(RegionSelection.DuplicateCount(30, 3) == 2, "32 個を超える分を作る");
        Assert(RegionSelection.DuplicateCount(32, 1) == 0, "32 個あるのに複製する");
        var d = RegionSelection.Duplicated(new Pt(10.04, -5));
        Assert(d == new Pt(30, 15), $"複製のずらし方が違う: {d}");
        var m = RegionSelection.Moved(new Pt(10, 10), new Pt(0, 0), new Pt(3.333, -1.26));
        Assert(m == new Pt(13.3, 8.7), $"移動の丸めが違う: {m}");
    }

    static void DrawerCloseOnFirstPoint()
    {
        var d = new RegionDrawer();
        Assert(d.Click(new Pt(0, 0), 5) == RegionDrawer.Result.Added, "1 点目");
        Assert(d.Click(new Pt(50, 0), 5) == RegionDrawer.Result.Added, "2 点目");
        Assert(d.Click(new Pt(1, 1), 5) == RegionDrawer.Result.Ignored, "2 点で閉じた");
        Assert(d.Points.Count == 2, "2 点のときに最初の点を押して点が増えた");
        Assert(d.Click(new Pt(50, 50), 5) == RegionDrawer.Result.Added, "3 点目");
        Assert(d.Click(new Pt(2, -2), 5) == RegionDrawer.Result.Closed, "最初の点で閉じない");
        Assert(d.Closed!.Count == 3, "閉じた領域の点が 3 つでない");
        Assert(d.Click(new Pt(9, 9), 5) == RegionDrawer.Result.Ignored, "閉じた後に点が増えた");
    }

    static void DrawerDoubleClick()
    {
        var d = new RegionDrawer();
        d.Click(new Pt(0, 0), 5); d.Click(new Pt(50, 0), 5);
        d.Click(new Pt(50, 50), 5); // ダブルクリックの1回目
        Assert(d.DoubleClick() == RegionDrawer.Result.Closed, "ダブルクリックで閉じない");
        Assert(d.Closed!.Count == 3, "ダブルクリックで点が増えた");
        var d2 = new RegionDrawer();
        d2.Click(new Pt(0, 0), 5); d2.Click(new Pt(50, 0), 5);
        Assert(d2.DoubleClick() == RegionDrawer.Result.Ignored, "2 点でダブルクリックが閉じた");
    }

    static void DrawerAutoClose()
    {
        var d = new RegionDrawer();
        RegionDrawer.Result last = RegionDrawer.Result.Ignored;
        for (int i = 0; i < EditRules.MaxPoints; i++)
        {
            double a = i * 2 * Math.PI / EditRules.MaxPoints;
            last = d.Click(new Pt(500 * Math.Cos(a), 500 * Math.Sin(a)), 1);
        }
        Assert(last == RegionDrawer.Result.Closed, "256 点で閉じない");
        Assert(d.Closed!.Count == 256, "点が 256 でない");
    }

    static void Rounding()
    {
        Assert(Geometry.Round01(1.24) == 1.2 && Geometry.Round01(1.25) == 1.3 && Geometry.Round01(-1.25) == -1.3, "0.1px の丸め");
        var d = new RegionDrawer();
        d.Click(new Pt(3.14159, -2.71828), 1);
        Assert(d.Points[0] == new Pt(3.1, -2.7), "置いた点が丸められない");
    }

    // --- マスク ---

    static void CoverageAntialias()
    {
        // 画素の左半分だけを覆う四角
        var cov = ReferenceMask.Coverage(new[] { Square(-10, -10, 0.5, 10) }, 0, 0, 1, 1);
        Near(cov[0], 0.5, 1e-6, "半分覆う画素の被覆率");
        var full = ReferenceMask.Coverage(new[] { Square(-10, -10, 10, 10) }, -2, -2, 4, 4);
        foreach (var c in full) Near(c, 1, 1e-6, "中の画素の被覆率");
    }

    static float[] Solid(int w, int h, float r, float g, float b, float a)
    {
        var px = new float[w * h * 4];
        for (int i = 0; i < w * h; i++) { px[i * 4] = r * a; px[i * 4 + 1] = g * a; px[i * 4 + 2] = b * a; px[i * 4 + 3] = a; }
        return px;
    }

    static void EraseInsideSharp()
    {
        var region = Square(-10, -10, 10, 10);
        var e = ReferenceMask.EraseMask(new[] { region }, EraseSide.Inside, BlurPlacement.Both, 0, 1, -32, -32, 64, 64);
        var outPx = ReferenceMask.Apply(Solid(64, 64, 1, 0.5f, 0.25f, 1), e);
        Assert(outPx[(32 * 64 + 32) * 4 + 3] == 0, "内側が消えていない");
        Assert(outPx[(2 * 64 + 2) * 4 + 3] == 1, "外側が消えた");
    }

    static void EraseOutsideSharp()
    {
        var region = Square(-10, -10, 10, 10);
        var e = ReferenceMask.EraseMask(new[] { region }, EraseSide.Outside, BlurPlacement.Both, 0, 1, -32, -32, 64, 64);
        var outPx = ReferenceMask.Apply(Solid(64, 64, 1, 0.5f, 0.25f, 1), e);
        Assert(outPx[(32 * 64 + 32) * 4 + 3] == 1, "内側が残っていない");
        Assert(outPx[(2 * 64 + 2) * 4 + 3] == 0, "外側が消えていない");
    }

    static void StrengthHalf()
    {
        var region = Square(-10, -10, 10, 10);
        var e = ReferenceMask.EraseMask(new[] { region }, EraseSide.Inside, BlurPlacement.Both, 0, 0.5, -32, -32, 64, 64);
        var outPx = ReferenceMask.Apply(Solid(64, 64, 1, 1, 1, 1), e);
        Near(outPx[(32 * 64 + 32) * 4 + 3], 0.5, 1e-6, "強さ 50% の内側の不透明度");
        var zero = ReferenceMask.EraseMask(new[] { region }, EraseSide.Inside, BlurPlacement.Both, 8, 0, -32, -32, 64, 64);
        foreach (var v in zero) Assert(v == 0, "強さ 0 で消えた");
    }

    static void NoRegionOutside()
    {
        var e = ReferenceMask.EraseMask(Array.Empty<IReadOnlyList<Pt>>(), EraseSide.Outside, BlurPlacement.Both, 0, 1, -8, -8, 16, 16);
        foreach (var v in e) Assert(v == 0, "領域がないのに消えた");
    }

    static void BlurPlacements()
    {
        // x < 0 が領域の内側（大きな四角の右の辺が x = 0）。行 y = 0 の画素で、x の位置ごとの m̃ を見る。
        const double w = 24;
        var region = Square(-1000, -1000, 0, 1000);
        double Shaped(BlurPlacement p, double x)
        {
            // 画素の中心が x になるよう left を決め、1×1 の画像で計算する（e = 1·m̃）
            var e = ReferenceMask.EraseMask(new[] { region }, EraseSide.Inside, p, w, 1, x - 0.5, -0.5, 1, 1, 8);
            return e[0];
        }
        // 線の上（画素の中心がちょうど線の上）
        Near(Shaped(BlurPlacement.Both, 0), 0.5, 0.02, "両側：線の上は半分");
        Assert(Shaped(BlurPlacement.Inside, 0) < 0.02, "内側：線の上はほぼ 0（消えない）");
        Assert(Shaped(BlurPlacement.Outside, 0) > 0.98, "外側：線の上はほぼ 1（消える）");
        // 帯の端
        Assert(Shaped(BlurPlacement.Inside, -w) > 0.95, "内側：内へ幅だけ進むとほぼ消える");
        Assert(Shaped(BlurPlacement.Inside, +w) == 0, "内側：外は消えない");
        Assert(Shaped(BlurPlacement.Outside, +w) < 0.05, "外側：外へ幅だけ進むとほぼ消えない");
        Assert(Shaped(BlurPlacement.Outside, -w) == 1, "外側：内は全部消える");
        Assert(Shaped(BlurPlacement.Both, -w / 2) > 0.97 && Shaped(BlurPlacement.Both, w / 2) < 0.03, "両側：±幅/2 でほぼ切り替わる");
        // 外側を消すときは、同じ帯で消える側が入れ替わる
        var eo = ReferenceMask.EraseMask(new[] { region }, EraseSide.Outside, BlurPlacement.Inside, w, 1, -0.5, -0.5, 1, 1, 8);
        Assert(eo[0] > 0.98, "外側を消す・内側にぼかす：線の上は消える");
    }

    static void ColorPreserved()
    {
        var region = Square(-10, -10, 10, 10);
        var e = ReferenceMask.EraseMask(new[] { region }, EraseSide.Inside, BlurPlacement.Both, 12, 1, -32, -32, 64, 64);
        var src = Solid(64, 64, 0.8f, 0.4f, 0.2f, 0.9f);
        var o = ReferenceMask.Apply(src, e);
        for (int i = 0; i < 64 * 64; i++)
        {
            float a = o[i * 4 + 3];
            if (a < 1e-4f) continue;
            Near(o[i * 4] / a, 0.8, 1e-4, "赤（ストレート）が変わった");
            Near(o[i * 4 + 1] / a, 0.4, 1e-4, "緑（ストレート）が変わった");
            Near(o[i * 4 + 2] / a, 0.2, 1e-4, "青（ストレート）が変わった");
        }
    }

    static void SameSize()
    {
        var e = ReferenceMask.EraseMask(new[] { Square(-100, -100, 100, 100) }, EraseSide.Outside, BlurPlacement.Outside, 40, 1, -16, -12, 32, 24);
        Assert(e.Length == 32 * 24, "マスクの大きさが入力と違う");
    }

    static void Speed()
    {
        var regions = new List<IReadOnlyList<Pt>>();
        var rnd = new Random(1);
        for (int k = 0; k < EditRules.MaxRegions; k++)
        {
            var pts = new Pt[EditRules.MaxPoints];
            double cx = rnd.Next(-200, 200), cy = rnd.Next(-200, 200), r = rnd.Next(20, 80);
            for (int i = 0; i < pts.Length; i++)
            {
                double a = i * 2 * Math.PI / pts.Length;
                double rr = r * (1 + 0.2 * Math.Sin(a * 7));
                pts[i] = new Pt(cx + rr * Math.Cos(a), cy + rr * Math.Sin(a));
            }
            regions.Add(pts);
        }
        var sw = Stopwatch.StartNew();
        var e = ReferenceMask.EraseMask(regions, EraseSide.Inside, BlurPlacement.Both, 24, 1, -256, -256, 512, 512);
        sw.Stop();
        Console.WriteLine($"      参照マスク（CPU）: {sw.ElapsedMilliseconds} ms（参考。実際の描画は GPU）");
        Assert(e.Length == 512 * 512, "大きさ");
    }
}
