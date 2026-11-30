using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using AreaCut.Core;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using WGeometry = System.Windows.Media.Geometry;

namespace YMM4AreaCut;

/// <summary>領域の編集（編集キャンバス。仕様書 7章）。</summary>
internal sealed class AreaCanvasEditorAttribute : PropertyEditorAttribute2
{
    public AreaCanvasEditorAttribute()
    {
        PropertyEditorSize = PropertyEditorSize.FullWidth;
        IsMultiEditing = false;
    }

    public override FrameworkElement Create() => new AreaEditor();

    public override void SetBindings(FrameworkElement control, ItemProperty[] itemProperties)
    {
        if (control is AreaEditor e) e.Bind(itemProperties.Length > 0 ? itemProperties[0] : null);
    }

    public override void ClearBindings(FrameworkElement control)
    {
        if (control is AreaEditor e) e.Bind(null);
    }
}

/// <summary>選んでいる点（とその領域）。</summary>
internal readonly record struct AreaSelection(AreaRegion Region, AreaPoint Point);

/// <summary>
/// 編集の画面：編集キャンバス → 案内と「−」→ 選んだ点の領域の「有効」と、その点の X・Y。
/// 選択・追加・削除はここで行い、キャンバスは表示と当たり判定とドラッグを受け持つ。
/// </summary>
internal sealed class AreaEditor : UserControl, IPropertyEditorControl2
{
    static double canvasHeight = 300;
    const double MinCanvasHeight = 120, MaxCanvasHeight = 1600;
    const int FrameRefreshDelayMs = 250;

    ItemProperty? prop;
    AreaCutEffect? effect;
    IEditorInfo? editorInfo;
    AreaSelection? selection;
    RegionDrawer? drawer;

    readonly AreaCanvas canvas;
    readonly Grid canvasArea;
    readonly ScrollBar hBar = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
    readonly ScrollBar vBar = new() { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Right, Visibility = Visibility.Collapsed };
    readonly StackPanel viewButtons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 4, 0) };
    readonly ToggleButton addButton;
    readonly Button resetViewButton, refreshButton;
    readonly TextBlock info = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 6, 0), Opacity = 0.8, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly Button removeButton;
    readonly PropertiesEditor regionProps = new();
    readonly TextBlock pointHeader = new() { Margin = new Thickness(2, 6, 0, 2), FontWeight = FontWeights.Bold };
    readonly PropertiesEditor pointProps = new();
    readonly StackPanel valuePanel = new();
    readonly StackPanel reserve = new() { Visibility = Visibility.Hidden, IsHitTestVisible = false, Focusable = false };
    readonly PropertiesEditor reserveRegion = new() { Focusable = false };
    readonly PropertiesEditor reservePoint = new() { Focusable = false };
    readonly List<INotifyPropertyChanged> watched = new();
    readonly DispatcherTimer frameTimer;
    bool syncingBars;

    bool imageRequested, loadRunning, loadPending;
    int lastFrame = int.MinValue;

    public event EventHandler? BeginEdit;
    public event EventHandler? EndEdit;

    internal AreaCutEffect? AreaEffect => effect;
    internal AreaSelection? Selection => selection;
    internal RegionDrawer? Drawer => drawer;

    public AreaEditor()
    {
        canvas = new AreaCanvas(this);
        addButton = IconToggle(Icons.Plus, "領域を追加（クリックで点を置き、最初の点のクリックかダブルクリックで閉じます）");
        removeButton = IconButton(Icons.Minus, "選んだ点を消します（点が 3 つの領域では、領域ごと消します）");
        resetViewButton = IconButton(Icons.ResetView, "表示を初期化");
        refreshButton = IconButton(Icons.Refresh, "表示する画像を更新");
        // 右上のボタン：「＋」を一番左に、その右に「−」（試作4 で下の欄から移した）
        viewButtons.Children.Add(addButton);
        viewButtons.Children.Add(removeButton);
        viewButtons.Children.Add(resetViewButton);
        viewButtons.Children.Add(refreshButton);

        canvasArea = new Grid { Height = canvasHeight, Margin = new Thickness(0, 2, 0, 0) };
        canvasArea.Children.Add(canvas);
        canvasArea.Children.Add(hBar);
        canvasArea.Children.Add(vBar);
        canvasArea.Children.Add(viewButtons);

        var resizeBorder = new FrameworkElementFactory(typeof(Border));
        resizeBorder.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var resize = new Thumb
        {
            Height = 6,
            Cursor = Cursors.SizeNS,
            Template = new ControlTemplate(typeof(Thumb)) { VisualTree = resizeBorder },
            ToolTip = "ドラッグで編集キャンバスの高さを変えます",
        };
        resize.DragDelta += (_, e) =>
        {
            canvasHeight = Math.Clamp(canvasArea.Height + e.VerticalChange, MinCanvasHeight, MaxCanvasHeight);
            canvasArea.Height = canvasHeight;
        };

        var buttons = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(info);

        // 値の欄：点を選んだときの高さを、見えない編集欄で確保しておく（キャンバスの位置が動かないように）
        valuePanel.Children.Add(regionProps);
        valuePanel.Children.Add(pointHeader);
        valuePanel.Children.Add(pointProps);
        reserve.Children.Add(reserveRegion);
        reserve.Children.Add(new TextBlock { Text = "点", Margin = pointHeader.Margin, FontWeight = FontWeights.Bold });
        reserve.Children.Add(reservePoint);
        reserveRegion.Target = new AreaRegion();
        reservePoint.Target = new AreaPoint();
        var values = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        values.Children.Add(reserve);
        values.Children.Add(valuePanel);

        var panel = new StackPanel();
        panel.Children.Add(canvasArea);
        panel.Children.Add(resize);
        panel.Children.Add(buttons);
        panel.Children.Add(values);
        Content = panel;

        addButton.Click += (_, _) => Safe(ToggleDrawing);
        resetViewButton.Click += (_, _) => canvas.ResetView();
        refreshButton.Click += (_, _) => RequestImage();
        removeButton.Click += (_, _) => Safe(DeleteSelected);
        regionProps.BeginEdit += (_, _) => BeginEdit?.Invoke(this, EventArgs.Empty);
        regionProps.EndEdit += (_, _) => EndEdit?.Invoke(this, EventArgs.Empty);
        pointProps.BeginEdit += (_, _) => BeginEdit?.Invoke(this, EventArgs.Empty);
        pointProps.EndEdit += (_, _) => EndEdit?.Invoke(this, EventArgs.Empty);

        canvas.ViewChanged += (_, _) => UpdateScrollBars();
        hBar.ValueChanged += (_, e) => { if (!syncingBars) canvas.SetOffset(e.NewValue, null); };
        vBar.ValueChanged += (_, e) => { if (!syncingBars) canvas.SetOffset(null, e.NewValue); };

        frameTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(FrameRefreshDelayMs) };
        frameTimer.Tick += (_, _) => { frameTimer.Stop(); RequestImage(); };
        Unloaded += (_, _) => frameTimer.Stop();

        UpdateUi();
    }

    static Path IconPath(string data)
    {
        var path = new Path
        {
            Data = WGeometry.Parse(data),
            Width = 16,
            Height = 16,
            StrokeThickness = 1.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Stretch = Stretch.None,
            SnapsToDevicePixels = false,
        };
        path.SetBinding(Shape.StrokeProperty, new Binding(nameof(Control.Foreground))
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ButtonBase), 1),
        });
        return path;
    }

    static Button IconButton(string data, string tooltip, double size = 26) => new()
    {
        Content = IconPath(data),
        Width = size,
        Height = size,
        Padding = new Thickness(0),
        Margin = new Thickness(2, 0, 0, 0),
        ToolTip = tooltip,
        Focusable = false,
    };

    static ToggleButton IconToggle(string data, string tooltip, double size = 26) => new()
    {
        Content = IconPath(data),
        Width = size,
        Height = size,
        Padding = new Thickness(0),
        Margin = new Thickness(2, 0, 0, 0),
        ToolTip = tooltip,
        Focusable = false,
    };

    static class Icons
    {
        public const string Plus = "M8,2.5 L8,13.5 M2.5,8 L13.5,8";
        public const string Minus = "M2.5,8 L13.5,8";
        public const string ResetView = "M8,1.5 L8,14.5 M1.5,8 L14.5,8 M6,3.5 L8,1.5 L10,3.5 M6,12.5 L8,14.5 L10,12.5 M3.5,6 L1.5,8 L3.5,10 M12.5,6 L14.5,8 L12.5,10";
        public const string Refresh = "M13.5,8 A5.5,5.5 0 1 1 11.9,4.1 M11.9,1.1 L11.9,4.1 L8.9,4.1";
    }

    // ───────────── YMM4 とのやり取り ─────────────

    public void SetEditorInfo(IEditorInfo? info)
    {
        editorInfo = info;
        regionProps.SetEditorInfo(info);
        pointProps.SetEditorInfo(info);
        reserveRegion.SetEditorInfo(info);
        reservePoint.SetEditorInfo(info);
        if (info == null) { frameTimer.Stop(); return; }
        int frame = info.ItemPosition.Frame;
        if (!imageRequested)
        {
            if (effect != null) RequestImage();
        }
        else if (frame != lastFrame)
        {
            // 再生位置が変わったら、少し待ってから画像を取り直す
            frameTimer.Stop();
            frameTimer.Start();
        }
        canvas.Refresh();
    }

    public void Bind(ItemProperty? p)
    {
        var old = effect;
        prop = p;
        effect = p?.PropertyOwner as AreaCutEffect;
        if (!ReferenceEquals(old, effect))
        {
            selection = null;
            drawer = null;
            canvas.DrawingChanged();
            canvas.SetImage(null, "画像を読み込んでいます…");
            imageRequested = false;
            if (effect != null && editorInfo != null) RequestImage();
        }
        Rewatch();
        UpdateUi();
    }

    /// <summary>値の変化を見張る：エフェクト、領域、点。</summary>
    void Rewatch()
    {
        foreach (var w in watched) w.PropertyChanged -= Model_PropertyChanged;
        watched.Clear();
        if (effect == null) return;
        Watch(effect);
        foreach (var r in effect.Regions)
        {
            Watch(r);
            foreach (var pt in r.Points) Watch(pt);
        }

        void Watch(INotifyPropertyChanged n)
        {
            n.PropertyChanged += Model_PropertyChanged;
            watched.Add(n);
        }
    }

    void Model_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if ((ReferenceEquals(sender, effect) && e.PropertyName == nameof(AreaCutEffect.Regions))
            || (sender is AreaRegion && e.PropertyName == nameof(AreaRegion.Points)))
        {
            // 領域・点が増えた・減った（元に戻すを含む）
            Rewatch();
            ValidateSelection();
            UpdateUi();
            return;
        }
        canvas.Refresh();
        if (sender is AreaRegion) UpdateInfo();
    }

    void ValidateSelection()
    {
        var eff = effect;
        if (eff == null) { selection = null; return; }
        if (selection is { } sel && (!eff.Regions.Contains(sel.Region) || !sel.Region.Points.Contains(sel.Point))) selection = null;
        if (drawer != null && eff.Regions.Count >= EditRules.MaxRegions) { drawer = null; canvas.DrawingChanged(); }
    }

    // ───────────── 画像 ─────────────

    async void RequestImage()
    {
        frameTimer.Stop();
        imageRequested = true;
        if (loadRunning) { loadPending = true; return; }
        loadRunning = true;
        try
        {
            do
            {
                loadPending = false;
                var info = editorInfo;
                var eff = effect;
                if (info == null || eff == null) break;
                lastFrame = info.ItemPosition.Frame;
                var result = await Task.Run(() => CanvasImageLoader.Load(info, eff));
                if (!ReferenceEquals(eff, effect)) continue;
                if (result != null) canvas.SetImage(result, null);
                else if (canvas.Image == null) canvas.SetStatus("画像を読み込めませんでした（右上の円形の矢印で読み直せます）");
            }
            while (loadPending);
        }
        catch (Exception ex)
        {
            AreaCutLog.Error("編集キャンバスの画像の読み込みに失敗しました", ex);
        }
        finally
        {
            loadRunning = false;
        }
    }

    // ───────────── 表示の更新 ─────────────

    void UpdateUi()
    {
        var eff = effect;
        bool has = eff != null;
        addButton.IsChecked = drawer != null;
        addButton.IsEnabled = has && (drawer != null || eff!.Regions.Count < EditRules.MaxRegions);
        removeButton.IsEnabled = has && (selection != null || drawer != null);
        var sel = drawer == null ? selection : null;
        if (!ReferenceEquals(regionProps.Target, sel?.Region)) regionProps.Target = sel?.Region;
        if (!ReferenceEquals(pointProps.Target, sel?.Point)) pointProps.Target = sel?.Point;
        valuePanel.Visibility = sel != null ? Visibility.Visible : Visibility.Collapsed;
        if (sel is { } s) pointHeader.Text = $"点 {s.Region.Points.IndexOf(s.Point) + 1}";
        UpdateInfo();
        canvas.Refresh();
    }

    void UpdateInfo()
    {
        var eff = effect;
        if (eff == null) { info.Text = ""; return; }
        if (drawer != null)
        {
            info.Text = $"領域を描いています（点 {drawer.Points.Count} 個）";
            return;
        }
        int n = eff.Regions.Count;
        if (selection is not { } sel || !eff.Regions.Contains(sel.Region))
        {
            info.Text = n == 0 ? "領域はありません（右上の「＋」で追加）" : $"領域 {n} 個（点をクリックで選択）";
            return;
        }
        string state = !sel.Region.IsEnabled ? "（無効）" : "";
        info.Text = $"領域 {eff.Regions.IndexOf(sel.Region) + 1} / {n}・点 {sel.Region.Points.IndexOf(sel.Point) + 1} / {sel.Region.Points.Count}{state}";
        pointHeader.Text = $"点 {sel.Region.Points.IndexOf(sel.Point) + 1}";
    }

    void UpdateScrollBars()
    {
        var s = canvas.ScrollInfo();
        double sb = AreaCanvas.ScrollBarSize;
        syncingBars = true;
        try
        {
            hBar.Visibility = s.NeedH ? Visibility.Visible : Visibility.Collapsed;
            vBar.Visibility = s.NeedV ? Visibility.Visible : Visibility.Collapsed;
            hBar.Height = sb;
            vBar.Width = sb;
            hBar.Margin = new Thickness(0, 0, s.NeedV ? sb : 0, 0);
            vBar.Margin = new Thickness(0, 0, 0, s.NeedH ? sb : 0);
            hBar.Minimum = 0; hBar.Maximum = s.MaxX; hBar.ViewportSize = s.ViewportW;
            hBar.SmallChange = 16; hBar.LargeChange = Math.Max(16, s.ViewportW * 0.9); hBar.Value = s.X;
            vBar.Minimum = 0; vBar.Maximum = s.MaxY; vBar.ViewportSize = s.ViewportH;
            vBar.SmallChange = 16; vBar.LargeChange = Math.Max(16, s.ViewportH * 0.9); vBar.Value = s.Y;
            viewButtons.Margin = new Thickness(0, 4, 4 + (s.NeedV ? sb : 0), 0);
        }
        finally { syncingBars = false; }
    }

    // ───────────── 編集（キャンバスとボタンから） ─────────────

    internal void RaiseBeginEdit() => BeginEdit?.Invoke(this, EventArgs.Empty);
    internal void RaiseEndEdit() => EndEdit?.Invoke(this, EventArgs.Empty);

    internal void Select(AreaSelection? s)
    {
        selection = s;
        UpdateUi();
    }

    void Commit(Action change)
    {
        BeginEdit?.Invoke(this, EventArgs.Empty);
        try { change(); }
        finally { EndEdit?.Invoke(this, EventArgs.Empty); }
    }

    void SetRegions(ImmutableList<AreaRegion> value)
    {
        if (prop == null) return;
        if (prop.PropertyInfo.Name == nameof(AreaCutEffect.Regions)) prop.SetValue(value);
        else prop.SetValue(typeof(AreaCutEffect).GetProperty(nameof(AreaCutEffect.Regions))!, value);
    }

    /// <summary>「＋」：領域を描く状態に入る（もう一度押すとやめる）。</summary>
    void ToggleDrawing()
    {
        var eff = effect;
        if (eff == null) return;
        if (drawer != null) { CancelDrawing(); return; }
        if (!EditRules.CanAddRegion(eff.Regions.Count)) return;
        drawer = new RegionDrawer();
        selection = null;
        canvas.DrawingChanged();
        canvas.Focus();
        UpdateUi();
    }

    /// <summary>右クリック・Esc：描いている途中の領域を捨てる。</summary>
    internal void CancelDrawing()
    {
        if (drawer == null) return;
        drawer = null;
        canvas.DrawingChanged();
        UpdateUi();
    }

    /// <summary>描いている途中のクリック（tolerance は「最初の点を押した」とみなす距離。画像の px）。</summary>
    internal void DrawClick(Pt local, double tolerance)
    {
        if (drawer == null) return;
        var r = drawer.Click(local, tolerance);
        if (r == RegionDrawer.Result.Closed) FinishDrawing();
        else { canvas.DrawingChanged(); UpdateInfo(); }
    }

    internal void DrawDoubleClick()
    {
        if (drawer == null) return;
        if (drawer.DoubleClick() == RegionDrawer.Result.Closed) FinishDrawing();
        else { canvas.DrawingChanged(); UpdateInfo(); }
    }

    void FinishDrawing()
    {
        var eff = effect;
        var pts = drawer?.Closed;
        drawer = null;
        canvas.DrawingChanged();
        if (eff == null || pts == null || !EditRules.CanAddRegion(eff.Regions.Count)) { UpdateUi(); return; }
        var region = AreaRegion.Create(pts);
        Commit(() => SetRegions(eff.Regions.Add(region)));
        selection = new AreaSelection(region, region.Points[^1]); // 最後に置いた点を選ぶ
        Rewatch();
        UpdateUi();
    }

    /// <summary>線のクリックで点を足す（キャンバスが BeginEdit を出した後に呼ぶ。そのままドラッグできる）。足せなければ null。</summary>
    internal AreaPoint? InsertPoint(AreaRegion region, int index, Pt at)
    {
        if (!EditRules.CanInsertPoint(region.Points.Count)) return null;
        index = Math.Clamp(index, 0, region.Points.Count);
        var p = AreaPoint.Create(at.X, at.Y);
        region.Points = region.Points.Insert(index, p);
        selection = new AreaSelection(region, p);
        Rewatch();
        UpdateUi();
        return p;
    }

    /// <summary>点の右クリック：点が 3 つより多ければその点だけ消す（3 つなら何もしない）。</summary>
    internal void RightClickPoint(AreaRegion region, AreaPoint point)
    {
        if (EditRules.OnRightClick(region.Points.Count) != DeleteAction.RemovePoint) return;
        RemovePoint(region, point);
    }

    void RemovePoint(AreaRegion region, AreaPoint point)
    {
        int idx = region.Points.IndexOf(point);
        if (idx < 0) return;
        bool wasSelected = selection is { } before && ReferenceEquals(before.Point, point);
        Commit(() => region.Points = region.Points.RemoveAt(idx)); // ここで選択が外れることがある（ValidateSelection）
        if (wasSelected)
        {
            // 消した点の前の点を選ぶ
            var pts = region.Points;
            selection = pts.Count > 0 ? new AreaSelection(region, pts[(idx - 1 + pts.Count) % pts.Count]) : null;
        }
        Rewatch();
        ValidateSelection();
        UpdateUi();
    }

    /// <summary>「−」：点を消す。点が 3 つの領域では領域ごと消す（仕様書 7.2）。描いている途中なら描くのをやめる。</summary>
    internal void DeleteSelected()
    {
        var eff = effect;
        if (eff == null) return;
        if (drawer != null) { CancelDrawing(); return; }
        if (selection is not { } sel || !eff.Regions.Contains(sel.Region)) return;
        switch (EditRules.OnMinus(sel.Region.Points.Count))
        {
            case DeleteAction.RemovePoint:
                RemovePoint(sel.Region, sel.Point);
                return;
            case DeleteAction.RemoveRegion:
                Commit(() => SetRegions(eff.Regions.Remove(sel.Region)));
                selection = null;
                Rewatch();
                UpdateUi();
                return;
        }
    }

    void Safe(Action a)
    {
        try { a(); }
        catch (Exception ex)
        {
            AreaCutLog.Error("編集に失敗しました", ex);
            MessageBox.Show(ex.Message, "領域切り抜き", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
