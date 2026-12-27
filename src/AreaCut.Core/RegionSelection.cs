using System;
using System.Collections.Generic;

namespace AreaCut.Core;

/// <summary>「領域の選択」でクリックを押したときの結果（v1.2.0。仕様書の要確認 33〜37）。</summary>
/// <param name="Selection">押した後の選択（領域の番号。小さい順）。</param>
/// <param name="CanDrag">このままドラッグすると、選んでいる領域を動かす。</param>
/// <param name="CollapseOnRelease">動かさずに離したら、押した領域だけの選択にする（複数を選んでいて、その1つを押したとき）。</param>
public readonly record struct SelectPress(IReadOnlyList<int> Selection, bool CanDrag, bool CollapseOnRelease);

/// <summary>「領域の選択」の決まり（v1.2.0、2026-12-24 決定）。</summary>
public static class RegionSelection
{
    /// <summary>Ctrl+D で複製した領域をずらす量（画像の px。右下へ）。</summary>
    public const double DuplicateOffset = 20;

    /// <summary>
    /// クリックした位置にある一番上の領域の番号（なければ -1）。
    /// 領域の内側（Winding）か、線から lineTolerance（画像の px）以内なら当たり。後に作った領域（番号が大きいほう）が上。
    /// </summary>
    public static int HitRegion(IReadOnlyList<IReadOnlyList<Pt>> regions, Pt p, double lineTolerance)
    {
        for (int i = regions.Count - 1; i >= 0; i--)
        {
            var pts = regions[i];
            if (pts.Count >= 2 && Geometry.HitLine(pts, p, lineTolerance) != null) return i;
            if (pts.Count >= EditRules.MinPoints && Geometry.Contains(pts, p.X, p.Y)) return i;
        }
        return -1;
    }

    /// <summary>
    /// 左ボタンを押したときの選択の変わり方。
    /// ・何もない所：選択を外す（Shift を押していればそのまま）。
    /// ・Shift＋クリック：その領域を選択に足す・外す（動かさない）。
    /// ・選んでいない領域：その領域だけを選ぶ（動かさない。動かせるのは選んでいる領域だけ）。
    /// ・選んでいる領域：選択はそのままで、ドラッグすると選んでいる全部を動かす。
    /// </summary>
    public static SelectPress Press(IReadOnlyList<int> selected, int hit, bool shift)
    {
        if (hit < 0) return new SelectPress(shift ? Sorted(selected) : Array.Empty<int>(), false, false);
        bool has = Contains(selected, hit);
        if (shift)
        {
            var list = new List<int>(selected.Count + 1);
            foreach (int i in selected) if (i != hit) list.Add(i);
            if (!has) list.Add(hit);
            list.Sort();
            return new SelectPress(list, false, false);
        }
        if (has) return new SelectPress(Sorted(selected), true, selected.Count > 1);
        return new SelectPress(new[] { hit }, false, false);
    }

    /// <summary>複製できる数（全部で <see cref="EditRules.MaxRegions"/> 個を超える分は作らない）。</summary>
    public static int DuplicateCount(int regionCount, int selectedCount) =>
        Math.Max(0, Math.Min(selectedCount, EditRules.MaxRegions - regionCount));

    /// <summary>複製した点の位置（右下へずらし、0.1px に丸める）。</summary>
    public static Pt Duplicated(Pt p) => Geometry.Round01(new Pt(p.X + DuplicateOffset, p.Y + DuplicateOffset));

    /// <summary>ドラッグで動かした点の位置（押した位置からの移動量を足し、0.1px に丸める）。</summary>
    public static Pt Moved(Pt original, Pt pressAt, Pt now) =>
        Geometry.Round01(new Pt(original.X + (now.X - pressAt.X), original.Y + (now.Y - pressAt.Y)));

    static bool Contains(IReadOnlyList<int> list, int v)
    {
        foreach (int i in list) if (i == v) return true;
        return false;
    }

    static int[] Sorted(IReadOnlyList<int> list)
    {
        var a = new int[list.Count];
        for (int i = 0; i < a.Length; i++) a[i] = list[i];
        Array.Sort(a);
        return a;
    }
}
