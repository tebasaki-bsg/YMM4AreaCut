using System.Collections.Generic;

namespace AreaCut.Core;

/// <summary>消す側（エフェクト全体で1つ）。保存される数値なので、足すときは末尾に。</summary>
public enum EraseSide
{
    Inside = 0,
    Outside = 1,
}

/// <summary>ぼかし方（ぼかしの帯を線のどちら側に付けるか。内側・外側は領域から見た向き）。保存される数値なので、足すときは末尾に。</summary>
public enum BlurPlacement
{
    Inside = 0,
    Outside = 1,
    Both = 2,
}

/// <summary>「−」や右クリックで点を消そうとしたときに行うこと。</summary>
public enum DeleteAction
{
    None,
    RemovePoint,
    RemoveRegion,
}

/// <summary>編集キャンバスの決まり（仕様書 5・7章）。</summary>
public static class EditRules
{
    public const int MaxRegions = 32;
    public const int MaxPoints = 256;
    public const int MinPoints = 3;

    /// <summary>点の当たり判定（画面上の px）。</summary>
    public const double PointHitRadiusScreen = 10;

    /// <summary>線のクリックで点を足す範囲（画面上の px）。</summary>
    public const double LineHitToleranceScreen = 6;

    public static bool CanAddRegion(int regionCount) => regionCount < MaxRegions;

    public static bool CanInsertPoint(int pointCount) => pointCount < MaxPoints;

    /// <summary>
    /// 点を選んで「−」：点が 3 つより多ければその点だけ、3 つ以下なら領域ごと消す
    /// （改パペット変形の切れ込みの始点・終点と同じ扱い。2026-11-27 決定）。
    /// </summary>
    public static DeleteAction OnMinus(int pointCount) => pointCount > MinPoints ? DeleteAction.RemovePoint : DeleteAction.RemoveRegion;

    /// <summary>点の右クリック：点が 3 つより多ければその点だけ消し、3 つ以下なら何もしない。</summary>
    public static DeleteAction OnRightClick(int pointCount) => pointCount > MinPoints ? DeleteAction.RemovePoint : DeleteAction.None;
}

/// <summary>「＋」のあと、クリックで点を置いて領域を作る途中の状態（仕様書 7.1）。</summary>
public sealed class RegionDrawer
{
    readonly List<Pt> points = new();

    public IReadOnlyList<Pt> Points => points;

    /// <summary>閉じて領域になった点の一覧（閉じるまでは null）。</summary>
    public IReadOnlyList<Pt>? Closed { get; private set; }

    public bool IsClosed => Closed != null;

    public enum Result { Added, Closed, Ignored }

    /// <summary>
    /// 1回のクリック。p は画像の px、firstPointTolerance は「最初の点を押した」とみなす距離（画像の px）。
    /// 点が 3 つ以上あって最初の点を押したら閉じる。256 点目を置いたら自動で閉じる。
    /// </summary>
    public Result Click(Pt p, double firstPointTolerance)
    {
        if (IsClosed) return Result.Ignored;
        p = Geometry.Round01(p);
        if (points.Count > 0 && (p - points[0]).Length <= firstPointTolerance)
        {
            if (points.Count >= EditRules.MinPoints) return Close();
            return Result.Ignored; // 3 点未満のうちは閉じない（最初の点に重ねて置くこともしない）
        }
        points.Add(p);
        if (points.Count >= EditRules.MaxPoints) return Close();
        return Result.Added;
    }

    /// <summary>
    /// ダブルクリック。WPF では1回目のクリックが先に届いて点が置かれているので、ここでは点を足さずに閉じるだけ。
    /// 2 回目のクリックで同じ位置に点が重なっていたら取り除く。
    /// </summary>
    public Result DoubleClick()
    {
        if (IsClosed) return Result.Ignored;
        while (points.Count >= 2 && (points[^1] - points[^2]).Length < 1e-9) points.RemoveAt(points.Count - 1);
        if (points.Count < EditRules.MinPoints) return Result.Ignored;
        return Close();
    }

    Result Close()
    {
        Closed = points.ToArray();
        return Result.Closed;
    }
}
