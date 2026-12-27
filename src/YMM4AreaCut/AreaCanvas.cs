using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AreaCut.Core;
using YukkuriMovieMaker.Controls;
using Geometry = AreaCut.Core.Geometry;
using WGeometry = System.Windows.Media.Geometry;

namespace YMM4AreaCut;

/// <summary>
/// 編集キャンバス（仕様書 7章）。座標はすべてアイテムのローカル座標（画像の中心付近が原点）。
/// 選択・追加・削除は <see cref="AreaEditor"/> に任せ、ここでは表示と当たり判定とドラッグを受け持つ。
/// 表示・拡大縮小・移動・スクロールバーは部分輪郭ぼかしの SectionCanvas と同じ作り。
/// </summary>
internal sealed class AreaCanvas : FrameworkElement
{
    static readonly Color RedColor = Color.FromRgb(239, 68, 68);
    const double InactiveLineOpacity = 0.5;
    const double DisabledOpacity = 110 / 255.0;

    const double PointRadius = 4.5, HoverBonus = 2, RingGap = 3.5;
    const double MinZoom = 0.25, MaxZoom = 64, ZoomStep = 1.2; // 上限は「画像全体が入る大きさ」の 64 倍（試作3 で 16 倍から変更）
    const double DragThreshold = 2, PanThreshold = 3;
    public static double ScrollBarSize => SystemParameters.VerticalScrollBarWidth;

    static readonly Brush RedBrush = Frozen(new SolidColorBrush(RedColor));
    static readonly Brush EraseBrush = Frozen(new SolidColorBrush(Color.FromArgb(80, 239, 68, 68)));
    static readonly Brush GhostBrush = Frozen(new SolidColorBrush(Color.FromArgb(140, 239, 68, 68)));
    static readonly Pen WhitePen = Frozen(new Pen(Brushes.White, 1.5));
    static readonly Pen HaloPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(128, 0, 0, 0)), 3.5));
    static readonly Pen RedRingPen = Frozen(new Pen(new SolidColorBrush(RedColor), 2));
    static readonly Brush SelectedBrush = Frozen(new SolidColorBrush(Color.FromRgb(56, 189, 248))); // 「領域の選択」で選んだ領域の線（水色）

    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    enum HitKind { None, Point, Line, Region }

    readonly record struct Hit(HitKind Kind, AreaRegion? Region, AreaPoint? Point, LineHit Line);

    /// <summary>Content はスクロールできる範囲（余白込み）、RawContent は余白を足す前の範囲（画像と点を囲む四角）。</summary>
    readonly record struct View(double Scale, Point Origin, Rect Content, Rect RawContent, double ViewportW, double ViewportH,
        double ExtentW, double ExtentH, bool NeedH, bool NeedV)
    {
        public Point ToDisplay(double x, double y) => new(Origin.X + x * Scale, Origin.Y + y * Scale);
        public Point ToDisplay(Pt p) => ToDisplay(p.X, p.Y);
        public Point ToLocal(Point d) => new((d.X - Origin.X) / Scale, (d.Y - Origin.Y) / Scale);
        public double MaxX => Math.Max(0, ExtentW - ViewportW);
        public double MaxY => Math.Max(0, ExtentH - ViewportH);
    }

    readonly AreaEditor host;
    readonly CheckerBackground checker;
    CanvasImage? image;
    string? status = "画像を読み込んでいます…";

    double zoom = 1, offsetX, offsetY;
    bool resetPending = true;

    // 選んだ領域のドラッグ（「領域の選択」）
    List<(AreaPoint Point, Pt Original)>? regionDrag;
    Pt regionDragFrom;
    AreaRegion? collapseTo;   // 動かさずに離したら、この領域だけの選択にする

    // ドラッグ（左ボタン）
    AreaPoint? dragPoint;
    bool dragEditOpen;   // BeginEdit を出した（点を足したとき・動かし始めたとき）
    bool dragMoved;
    Point dragStart;
    Rect? frozenContent;

    // 移動（中ボタン）
    bool panning, panMoved;
    Point panLast;

    // ホバー
    Hit hover;

    // 描いている途中のカーソル（ローカル座標）
    Point? drawCursor;

    // 消える部分の図形（領域・消す側・画像の範囲が変わるまで使い回す）
    string eraseKey = "";
    WGeometry? eraseGeometry;

    bool viewChangedQueued;

    /// <summary>拡大率・表示位置・スクロールできる範囲が変わった（スクロールバーの更新用）。</summary>
    public event EventHandler? ViewChanged;

    public AreaCanvas(AreaEditor host)
    {
        this.host = host;
        checker = new CheckerBackground(this);
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        SnapsToDevicePixels = true;
    }

    public CanvasImage? Image => image;

    public void SetImage(CanvasImage? img, string? statusText)
    {
        bool sizeChanged = image == null || img == null || image.Bounds != img.Bounds;
        image = img;
        status = img == null ? statusText : null;
        if (sizeChanged) resetPending = true;
        Refresh();
    }

    public void SetStatus(string? text)
    {
        if (image != null) return;
        status = text;
        InvalidateVisual();
    }

    /// <summary>モデルが変わったときなどに呼ぶ（描き直してスクロールの範囲も更新する）。</summary>
    public void Refresh()
    {
        InvalidateVisual();
        if (viewChangedQueued) return;
        viewChangedQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            viewChangedQueued = false;
            ApplyPendingReset();
            ViewChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>描く状態に入った・やめた・点を置いた。</summary>
    public void DrawingChanged()
    {
        if (host.Drawer == null) drawCursor = null;
        Cursor = host.Drawer == null ? null : Cursors.Cross;
        if (regionDrag != null && !host.IsSelectMode) EndDrag();
        ClearHover();
        Refresh();
    }

    public void ResetView()
    {
        zoom = 1;
        resetPending = true;
        Refresh();
    }

    public void SetOffset(double? x, double? y)
    {
        if (x is double vx) offsetX = vx;
        if (y is double vy) offsetY = vy;
        InvalidateVisual();
    }

    /// <summary>スクロールバーに渡す値。</summary>
    public (double MaxX, double MaxY, double ViewportW, double ViewportH, double X, double Y, bool NeedH, bool NeedV) ScrollInfo()
    {
        if (GetView() is not View view) return (0, 0, 0, 0, 0, 0, false, false);
        return (view.MaxX, view.MaxY, view.ViewportW, view.ViewportH, offsetX, offsetY, view.NeedH, view.NeedV);
    }

    void ApplyPendingReset()
    {
        if (!resetPending) return;
        if (GetView() is not View v) return;
        resetPending = false;
        var img = ImageRect();
        double padX = Math.Max(0, (v.ViewportW - v.ExtentW) / 2), padY = Math.Max(0, (v.ViewportH - v.ExtentH) / 2);
        offsetX = Math.Clamp(padX + (img.X + img.Width / 2 - v.Content.Left) * v.Scale - v.ViewportW / 2, 0, v.MaxX);
        offsetY = Math.Clamp(padY + (img.Y + img.Height / 2 - v.Content.Top) * v.Scale - v.ViewportH / 2, 0, v.MaxY);
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Refresh();
    }

    // ───────────── 表示の範囲 ─────────────

    Rect ImageRect()
    {
        if (image != null && image.Bounds.Width > 0 && image.Bounds.Height > 0) return image.Bounds;
        return new Rect(-320, -180, 640, 360); // 画像が無いとき（読み込み中・失敗）の仮の範囲
    }

    Rect ContentRect()
    {
        if (frozenContent is Rect f) return f;
        var r = ImageRect();
        var eff = host.AreaEffect;
        if (eff != null)
            foreach (var reg in eff.Regions)
                foreach (var p in reg.Points) r.Union(new Point(p.X, p.Y));
        if (host.Drawer is { } d)
            foreach (var p in d.Points) r.Union(new Point(p.X, p.Y));
        return r;
    }

    View? GetView()
    {
        double w = ActualWidth, h = ActualHeight;
        if (!(w > 1) || !(h > 1)) return null;
        var img = ImageRect();
        double fit = Math.Min(w / img.Width, h / img.Height);
        if (!(fit > 0) || !double.IsFinite(fit)) return null;
        double s = fit * zoom;
        var content = ContentRect();
        double ew = content.Width * s, eh = content.Height * s;
        double sb = ScrollBarSize;
        bool needV = eh > h + 0.5, needH = ew > w + 0.5;
        if (needV && !needH) needH = ew > w - sb + 0.5;
        if (needH && !needV) needV = eh > h - sb + 0.5;
        double vw = w - (needV ? sb : 0), vh = h - (needH ? sb : 0);
        // 拡大してはみ出す向きだけ、表示範囲の半分の余白を足す（画像の端をキャンバスの真ん中まで動かせる。試作5、要確認 26 の B）。
        // はみ出していないとき（全体が見えている大きさ）は余白を足さないので、余白のためにバーが出ることはない。
        var raw = content;
        if (needH)
        {
            double m = vw / 2 / s;
            content = new Rect(content.X - m, content.Y, content.Width + 2 * m, content.Height);
            ew = content.Width * s;
        }
        if (needV)
        {
            double m = vh / 2 / s;
            content = new Rect(content.X, content.Y - m, content.Width, content.Height + 2 * m);
            eh = content.Height * s;
        }
        offsetX = Math.Clamp(offsetX, 0, Math.Max(0, ew - vw));
        offsetY = Math.Clamp(offsetY, 0, Math.Max(0, eh - vh));
        double padX = Math.Max(0, (vw - ew) / 2), padY = Math.Max(0, (vh - eh) / 2);
        var origin = new Point(padX - offsetX - content.Left * s, padY - offsetY - content.Top * s);
        return new View(s, origin, content, raw, vw, vh, ew, eh, needH, needV);
    }

    // ───────────── 図形 ─────────────

    static StreamGeometry Ring(IReadOnlyList<AreaPoint> pts)
    {
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(pts[0].X, pts[0].Y), true, true);
            var rest = new List<Point>(pts.Count - 1);
            for (int i = 1; i < pts.Count; i++) rest.Add(new Point(pts[i].X, pts[i].Y));
            ctx.PolyLineTo(rest, true, true);
        }
        g.Freeze();
        return g;
    }

    /// <summary>
    /// 消える部分（ローカル座標）：内側を消すなら有効な領域の和、外側を消すなら画像の範囲からその和を引いたもの。
    /// ぼかしは表さず、線の内外だけで塗る（仕様書 7.4）。
    /// </summary>
    WGeometry? EraseGeometry(AreaCutEffect eff)
    {
        var sb = new StringBuilder();
        var img = ImageRect();
        sb.Append(eff.Invert ? 1 : 0).Append('|').Append(img.ToString(CultureInfo.InvariantCulture));
        var rings = new List<AreaRegion>();
        foreach (var r in eff.Regions)
        {
            if (!r.IsEnabled || r.Points.Count < EditRules.MinPoints) continue;
            if (Geometry.IsDegenerate(r.ToCore())) continue;
            rings.Add(r);
            sb.Append('#');
            foreach (var p in r.Points) sb.Append(p.X.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(p.Y.ToString("R", CultureInfo.InvariantCulture)).Append(' ');
        }
        string key = sb.ToString();
        if (key == eraseKey) return eraseGeometry;
        eraseKey = key;
        eraseGeometry = null;
        if (rings.Count == 0) return null;
        try
        {
            WGeometry union = Ring(rings[0].Points);
            for (int i = 1; i < rings.Count; i++) union = WGeometry.Combine(union, Ring(rings[i].Points), GeometryCombineMode.Union, null);
            if (eff.Invert)
                union = WGeometry.Combine(new RectangleGeometry(img), union, GeometryCombineMode.Exclude, null);
            union.Freeze();
            eraseGeometry = union;
        }
        catch (Exception ex) { AreaCutLog.Error("消える部分の表示の計算に失敗しました", ex); }
        return eraseGeometry;
    }

    // ───────────── 描画 ─────────────

    protected override void OnRender(DrawingContext dc)
    {
        var all = new Rect(RenderSize);
        dc.DrawRectangle(checker.GetBrush(), null, all);
        if (GetView() is not View v) return;
        var eff = host.AreaEffect;

        var img = ImageRect();
        var toDisplay = new MatrixTransform(v.Scale, 0, 0, v.Scale, v.Origin.X, v.Origin.Y);
        toDisplay.Freeze();
        if (image != null)
            dc.DrawImage(image.Image, new Rect(v.ToDisplay(img.X, img.Y), new Size(img.Width * v.Scale, img.Height * v.Scale)));
        else
        {
            var frame = new Rect(v.ToDisplay(img.X, img.Y), new Size(img.Width * v.Scale, img.Height * v.Scale));
            dc.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(80, 128, 128, 128)), 1) { DashStyle = DashStyles.Dash }, frame);
            if (!string.IsNullOrEmpty(status)) DrawText(dc, status, all, center: true);
        }

        if (eff != null)
        {
            if (EraseGeometry(eff) is WGeometry erase)
            {
                dc.PushTransform(toDisplay);
                dc.DrawGeometry(EraseBrush, null, erase);
                dc.Pop();
            }
            if (host.IsSelectMode)
            {
                // 「領域の選択」：選んだ領域は水色の太線で、上に描く
                var chosen = host.SelectedRegions;
                foreach (var r in eff.Regions) if (!chosen.Contains(r)) DrawRegion(dc, v, r, false);
                foreach (var r in eff.Regions) if (chosen.Contains(r)) DrawRegion(dc, v, r, true);
            }
            else
            {
                var sel = host.Drawer == null ? host.Selection : null;
                // 選んだ領域を最後に（上に）描く
                foreach (var r in eff.Regions) if (sel == null || !ReferenceEquals(r, sel.Value.Region)) DrawRegion(dc, v, r, false);
                if (sel is { } s && eff.Regions.Contains(s.Region)) DrawRegion(dc, v, s.Region, true);
                DrawInsertGhost(dc, v);
            }
        }

        DrawDrawing(dc, v);
        if (host.Drawer != null) DrawText(dc, "クリックで点を置きます。最初の点のクリックかダブルクリックで閉じます（右クリック・Esc でやめる）", all, center: false);
    }

    void DrawRegion(DrawingContext dc, View v, AreaRegion r, bool selected)
    {
        var pts = r.Points;
        if (pts.Count == 0) return;
        bool dim = !r.IsEnabled;
        if (dim) dc.PushOpacity(DisabledOpacity);
        if (pts.Count >= 2)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(v.ToDisplay(pts[0].X, pts[0].Y), false, true);
                var rest = new List<Point>(pts.Count - 1);
                for (int i = 1; i < pts.Count; i++) rest.Add(v.ToDisplay(pts[i].X, pts[i].Y));
                ctx.PolyLineTo(rest, true, true);
            }
            g.Freeze();
            bool selecting = host.IsSelectMode;
            bool active = selecting || selected || host.Selection == null || host.Drawer != null;
            bool hovered = (hover.Kind == HitKind.Line || hover.Kind == HitKind.Region) && ReferenceEquals(hover.Region, r);
            if (!active) dc.PushOpacity(InactiveLineOpacity);
            double t = selecting && selected ? 4 : hovered ? 3 : 2;
            dc.DrawGeometry(null, new Pen(Brushes.White, t + 2) { LineJoin = PenLineJoin.Round }, g);
            dc.DrawGeometry(null, new Pen(selecting && selected ? SelectedBrush : RedBrush, t) { LineJoin = PenLineJoin.Round }, g);
            if (!active) dc.Pop();
        }
        foreach (var p in pts)
        {
            bool hov = hover.Kind == HitKind.Point && ReferenceEquals(hover.Point, p);
            bool isSel = selected && !host.IsSelectMode && host.Selection is { } s && ReferenceEquals(s.Point, p);
            DrawPoint(dc, v.ToDisplay(p.X, p.Y), host.IsSelectMode && selected ? SelectedBrush : RedBrush, hov || ReferenceEquals(dragPoint, p), isSel);
        }
        if (dim) dc.Pop();
    }

    static void DrawPoint(DrawingContext dc, Point c, Brush brush, bool hover, bool selected, double extra = 0)
    {
        double r = (hover ? PointRadius + HoverBonus : PointRadius) + extra;
        double q = r + RingGap + 1;
        if (selected) dc.DrawEllipse(null, RedRingPen, c, q, q);
        dc.DrawEllipse(null, HaloPen, c, r, r);
        dc.DrawEllipse(brush, WhitePen, c, r, r);
    }

    /// <summary>線にカーソルを合わせたとき、点が増える位置に薄い赤の丸。</summary>
    void DrawInsertGhost(DrawingContext dc, View v)
    {
        if (hover.Kind != HitKind.Line || host.Drawer != null || dragPoint != null) return;
        if (hover.Region != null && !EditRules.CanInsertPoint(hover.Region.Points.Count)) return;
        var c = v.ToDisplay(hover.Line.Point);
        dc.DrawEllipse(GhostBrush, null, c, PointRadius, PointRadius);
    }

    /// <summary>描いている途中の点と線、次の点までの線（半透明）。</summary>
    void DrawDrawing(DrawingContext dc, View v)
    {
        var d = host.Drawer;
        if (d == null || d.Points.Count == 0) return;
        var pts = d.Points;
        var pen = new Pen(RedBrush, 2) { LineJoin = PenLineJoin.Round };
        var white = new Pen(Brushes.White, 4) { LineJoin = PenLineJoin.Round };
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            var a = v.ToDisplay(pts[i]);
            var b = v.ToDisplay(pts[i + 1]);
            dc.DrawLine(white, a, b);
            dc.DrawLine(pen, a, b);
        }
        bool overFirst = false;
        if (drawCursor is Point cur)
        {
            var last = v.ToDisplay(pts[^1]);
            var cd = v.ToDisplay(cur.X, cur.Y);
            overFirst = pts.Count >= EditRules.MinPoints && (cd - v.ToDisplay(pts[0])).Length <= EditRules.PointHitRadiusScreen;
            var target = overFirst ? v.ToDisplay(pts[0]) : cd;
            dc.PushOpacity(0.6);
            dc.DrawLine(pen, last, target);
            if (!overFirst && pts.Count >= 2) dc.DrawLine(new Pen(RedBrush, 1) { DashStyle = DashStyles.Dash }, target, v.ToDisplay(pts[0]));
            dc.Pop();
        }
        for (int i = 0; i < pts.Count; i++)
            DrawPoint(dc, v.ToDisplay(pts[i]), RedBrush, false, false, i == 0 && overFirst ? 3 : 0);
    }

    void DrawText(DrawingContext dc, string text, Rect area, bool center)
    {
        var fg = GetValue(System.Windows.Documents.TextElement.ForegroundProperty) as Brush ?? Brushes.Gray;
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            12, center ? fg : Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        { MaxTextWidth = Math.Max(10, area.Width - (center ? 20 : 90)), TextAlignment = center ? TextAlignment.Center : TextAlignment.Left };
        if (center)
        {
            dc.PushOpacity(0.75);
            dc.DrawText(ft, new Point(area.X + 10, area.Y + (area.Height - ft.Height) / 2));
            dc.Pop();
            return;
        }
        var box = new Rect(area.X + 4, area.Y + 4, ft.WidthIncludingTrailingWhitespace + 12, ft.Height + 6);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), null, box, 3, 3);
        dc.DrawText(ft, new Point(box.X + 6, box.Y + 3));
    }

    // ───────────── 当たり判定 ─────────────

    /// <summary>領域を見る順（選んだ領域 → 後から作った領域）。</summary>
    List<AreaRegion> HitOrder(AreaCutEffect eff)
    {
        var order = new List<AreaRegion>(eff.Regions.Count);
        var sel = host.Selection?.Region;
        if (sel != null && eff.Regions.Contains(sel)) order.Add(sel);
        for (int i = eff.Regions.Count - 1; i >= 0; i--)
            if (!ReferenceEquals(eff.Regions[i], sel)) order.Add(eff.Regions[i]);
        return order;
    }

    /// <summary>点 ＞ 線（仕様書 7.2）。点の半径は画面で 10px、線は 6px。「領域の選択」では領域（内側か線の近く。上にある＝後に作ったもの）。</summary>
    Hit HitTest(Point d, View v)
    {
        var eff = host.AreaEffect;
        if (eff == null || host.Drawer != null) return default;
        var local = v.ToLocal(d);
        var lp = new Pt(local.X, local.Y);
        if (host.IsSelectMode)
        {
            var rings = eff.Regions.Select(r => (IReadOnlyList<Pt>)r.ToCore()).ToList();
            int idx = RegionSelection.HitRegion(rings, lp, EditRules.LineHitToleranceScreen / v.Scale);
            return idx >= 0 ? new Hit(HitKind.Region, eff.Regions[idx], null, default) : default;
        }
        var order = HitOrder(eff);

        foreach (var r in order)
        {
            int i = Geometry.HitPoint(r.ToCore(), lp, EditRules.PointHitRadiusScreen / v.Scale);
            if (i >= 0) return new Hit(HitKind.Point, r, r.Points[i], default);
        }
        foreach (var r in order)
        {
            if (r.Points.Count < 2) continue;
            if (Geometry.HitLine(r.ToCore(), lp, EditRules.LineHitToleranceScreen / v.Scale) is LineHit h)
                return new Hit(HitKind.Line, r, null, h);
        }
        return default;
    }

    // ───────────── キー ─────────────

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        // キャンバスにフォーカスがあるときだけ受ける。Delete・Ctrl+D は AreaEditor がキャンバスに割り当てている（YMM4 の割り当てより先に使われる）
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (dragPoint != null || regionDrag != null || panning) return;
            if (host.Drawer != null) host.CancelDrawing();
            else if (host.IsSelectMode) host.SetSelectedRegions(Array.Empty<AreaRegion>());
            else host.Select(null);
        }
    }

    // ───────────── マウス ─────────────

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        e.Handled = true;
        if (panning || dragPoint != null || regionDrag != null) return;
        Focus();
        if (GetView() is not View v || host.AreaEffect == null) return;
        var pos = e.GetPosition(this);

        if (host.IsSelectMode)
        {
            PressSelect(pos, v, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            return;
        }

        if (host.Drawer != null)
        {
            if (e.ClickCount >= 2) host.DrawDoubleClick();
            else
            {
                var local = v.ToLocal(pos);
                host.DrawClick(new Pt(local.X, local.Y), EditRules.PointHitRadiusScreen / v.Scale);
            }
            return;
        }

        var hit = HitTest(pos, v);
        ClearHover();
        switch (hit.Kind)
        {
            case HitKind.Point:
                host.Select(new AreaSelection(hit.Region!, hit.Point!));
                dragPoint = hit.Point;
                dragEditOpen = false;
                break;
            case HitKind.Line:
            {
                if (!EditRules.CanInsertPoint(hit.Region!.Points.Count)) return;
                // 点を足して、そのままドラッグできるようにする（足してから離すまでが「元に戻す」の1回分）
                host.RaiseBeginEdit();
                dragEditOpen = true;
                var p = host.InsertPoint(hit.Region, hit.Line.InsertIndex, Geometry.Round01(hit.Line.Point));
                if (p == null) { host.RaiseEndEdit(); dragEditOpen = false; return; }
                dragPoint = p;
                break;
            }
            default:
                host.Select(null);
                return;
        }
        dragStart = pos;
        dragMoved = false;
        CaptureMouse();
        Refresh();
    }

    /// <summary>「領域の選択」で左ボタンを押した（選択の変え方は RegionSelection.Press。動かせるのは選んでいる領域だけ）。</summary>
    void PressSelect(Point pos, View v, bool shift)
    {
        var eff = host.AreaEffect!;
        var hit = HitTest(pos, v);
        ClearHover();
        int hitIndex = hit.Kind == HitKind.Region ? eff.Regions.IndexOf(hit.Region!) : -1;
        var current = host.SelectedRegions.Select(r => eff.Regions.IndexOf(r)).Where(i => i >= 0).ToList();
        var press = RegionSelection.Press(current, hitIndex, shift);
        host.SetSelectedRegions(press.Selection.Select(i => eff.Regions[i]));
        if (!press.CanDrag) return;
        regionDrag = host.SelectedRegions.SelectMany(r => r.Points).Select(p => (p, new Pt(p.X, p.Y))).ToList();
        var local = v.ToLocal(pos);
        regionDragFrom = new Pt(local.X, local.Y);
        collapseTo = press.CollapseOnRelease ? hit.Region : null;
        dragStart = pos;
        dragMoved = false;
        dragEditOpen = false;
        CaptureMouse();
        Refresh();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pos = e.GetPosition(this);
        if (panning)
        {
            var d = pos - panLast;
            if (!panMoved && Math.Abs(pos.X - panLast.X) < PanThreshold && Math.Abs(pos.Y - panLast.Y) < PanThreshold) return;
            panMoved = true;
            offsetX -= d.X;
            offsetY -= d.Y;
            panLast = pos;
            InvalidateVisual();
            ViewChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (GetView() is not View v) return;
        if (regionDrag != null)
        {
            if (!dragMoved)
            {
                if ((pos - dragStart).Length < DragThreshold) return;
                dragMoved = true;
                frozenContent = v.RawContent;
                host.RaiseBeginEdit();
                dragEditOpen = true;
            }
            try
            {
                var local = v.ToLocal(pos);
                var now = new Pt(local.X, local.Y);
                foreach (var (p, orig) in regionDrag)
                {
                    var m = RegionSelection.Moved(orig, regionDragFrom, now);
                    if (p.X != m.X) p.X = m.X;
                    if (p.Y != m.Y) p.Y = m.Y;
                }
            }
            catch (Exception ex) { AreaCutLog.Error("領域の移動に失敗しました", ex); }
            return;
        }
        if (dragPoint != null)
        {
            if (!dragMoved)
            {
                if ((pos - dragStart).Length < DragThreshold) return;
                dragMoved = true;
                frozenContent = v.RawContent; // ドラッグ中は表示の範囲を変えない（点がマウスから離れないように。余白は GetView が足す）
                if (!dragEditOpen) { host.RaiseBeginEdit(); dragEditOpen = true; }
            }
            try
            {
                var local = v.ToLocal(pos);
                var p = dragPoint;
                double x = Geometry.Round01(local.X), y = Geometry.Round01(local.Y);
                if (p.X != x) p.X = x;
                if (p.Y != y) p.Y = y;
            }
            catch (Exception ex) { AreaCutLog.Error("ドラッグでの変更に失敗しました", ex); }
            return;
        }
        if (host.Drawer != null)
        {
            drawCursor = v.ToLocal(pos);
            InvalidateVisual();
            return;
        }
        UpdateHover(pos, v);
    }

    /// <summary>
    /// YMM4 は、ウィンドウの PreviewMouseUp で、テキスト欄など以外からフォーカスを取り上げてウィンドウの中身に移す
    /// （CommandBindingHelperBehavior.Window_PreviewMouseUp → FocusHelper.FocusWindowContent。v4.58.0.0 の IL で確認）。
    /// そのままだとキャンバスに割り当てた Delete・Ctrl+D が効かず、YMM4 のアイテムの削除などに回るので、
    /// ボタンを離したとき（ウィンドウの処理の後）にフォーカスを取り戻す。
    /// </summary>
    protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseUp(e);
        KeepFocus();
    }

    /// <summary>キャンバスにフォーカスを戻す（キャンバスの上で操作した直後だけ）。</summary>
    internal void KeepFocus()
    {
        if (!IsVisible || !IsEnabled) return;
        Focus();
        // YMM4 が後回しでフォーカスを移す場合に備えて、もう一度
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (IsVisible && IsEnabled && (IsMouseOver || IsMouseCaptured) && !IsKeyboardFocused) Focus();
        });
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (regionDrag != null)
        {
            e.Handled = true;
            bool moved = dragMoved;
            var only = collapseTo;
            ReleaseMouseCapture();
            EndDrag();
            if (!moved && only != null) host.SetSelectedRegions(new[] { only });
            return;
        }
        if (dragPoint != null)
        {
            e.Handled = true;
            ReleaseMouseCapture();
            EndDrag();
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndDrag();
        if (panning) { panning = false; panMoved = false; }
    }

    void EndDrag()
    {
        if (dragPoint == null && regionDrag == null) return;
        bool open = dragEditOpen;
        dragPoint = null;
        regionDrag = null;
        collapseTo = null;
        dragEditOpen = false;
        dragMoved = false;
        frozenContent = null;
        if (open) host.RaiseEndEdit();
        Refresh();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        e.Handled = true;
        if (dragPoint != null || regionDrag != null || panning) return;
        Focus();
        if (host.Drawer != null) { host.CancelDrawing(); return; }
        if (host.IsSelectMode) return;
        if (GetView() is not View v) return;
        var hit = HitTest(e.GetPosition(this), v);
        ClearHover();
        if (hit.Kind == HitKind.Point) host.RightClickPoint(hit.Region!, hit.Point!);
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton != MouseButton.Middle || dragPoint != null || regionDrag != null) return;
        panning = true;
        panMoved = false;
        panLast = e.GetPosition(this);
        Focus();
        CaptureMouse();
        ClearHover();
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton != MouseButton.Middle || !panning) return;
        panning = false;
        panMoved = false;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || e.Delta == 0) return; // Ctrl なしはプロパティ欄のスクロールに回す
        e.Handled = true;
        if (GetView() is not View v) return;
        var pos = e.GetPosition(this);
        var local = v.ToLocal(pos);
        double z = Math.Clamp(zoom * (e.Delta > 0 ? ZoomStep : 1 / ZoomStep), MinZoom, MaxZoom);
        if (z == zoom) return;
        zoom = z;
        if (GetView() is View v2)
        {
            var p = v2.ToDisplay(local.X, local.Y);
            offsetX += p.X - pos.X;
            offsetY += p.Y - pos.Y;
        }
        InvalidateVisual();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (dragPoint == null && regionDrag == null) ClearHover();
        if (host.Drawer != null && drawCursor != null) { drawCursor = null; InvalidateVisual(); }
    }

    void UpdateHover(Point pos, View v)
    {
        var hit = HitTest(pos, v);
        // 「領域の選択」：選んでいる領域の上では移動のカーソル（ドラッグで動かせる）
        if (host.Drawer == null)
        {
            var want = host.IsSelectMode && hit.Kind == HitKind.Region && host.SelectedRegions.Contains(hit.Region!) ? Cursors.SizeAll : null;
            if (!ReferenceEquals(Cursor, want)) Cursor = want;
        }
        if (hit.Kind == hover.Kind && ReferenceEquals(hit.Region, hover.Region) && ReferenceEquals(hit.Point, hover.Point)
            && (hit.Kind != HitKind.Line || (hit.Line.Point - hover.Line.Point).LengthSquared < 1e-6)) return;
        hover = hit;
        InvalidateVisual();
    }

    void ClearHover()
    {
        if (hover.Kind == HitKind.None) return;
        hover = default;
        InvalidateVisual();
    }
}
