using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Linq;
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
/// 編集の画面：編集キャンバス → 案内 → 選んだ点の領域の「有効」と、その点の X・Y。
/// 右上のボタンは「＋」（領域を描く）・「－」・「領域の選択」・「領域の編集」・表示を初期化・画像を読み直す。
/// 「＋」「領域の選択」「領域の編集」は、どれか1つだけがオンになる（v1.2.0）。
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
    bool selectMode;                                   // 「領域の選択」（オフなら「領域の編集」。描いている間も覚えておく）
    readonly List<AreaRegion> selectedRegions = new(); // 「領域の選択」で選んでいる領域

    readonly AreaCanvas canvas;
    readonly Grid canvasArea;
    readonly ScrollBar hBar = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
    readonly ScrollBar vBar = new() { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Right, Visibility = Visibility.Collapsed };
    readonly StackPanel viewButtons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 4, 0) };
    readonly ToggleButton addButton, selectButton, editButton;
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
    internal bool IsSelectMode => selectMode && drawer == null;
    internal IReadOnlyList<AreaRegion> SelectedRegions => selectedRegions;

    public AreaEditor()
    {
        canvas = new AreaCanvas(this);
        addButton = IconToggle(Icons.Plus, "領域を追加（クリックで点を置き、最初の点のクリックかダブルクリックで閉じます）");
        removeButton = IconButton(Icons.Minus, RemovePointTip);
        selectButton = IconToggle(Icons.Select, "領域の選択", dotted: true);
        editButton = IconToggle(Icons.Pencil, "領域の編集");
        resetViewButton = IconButton(Icons.ResetView, "表示を初期化");
        refreshButton = IconButton(Icons.Refresh, "表示する画像を更新");
        // 右上のボタン：「＋」を一番左に、その右に「−」（試作4 で下の欄から移した）、その右に「領域の選択」「領域の編集」（v1.2.0）
        viewButtons.Children.Add(addButton);
        viewButtons.Children.Add(removeButton);
        viewButtons.Children.Add(selectButton);
        viewButtons.Children.Add(editButton);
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

        addButton.Click += (_, _) => Safe(StartDrawing);
        selectButton.Click += (_, _) => Safe(() => SetMode(true));
        editButton.Click += (_, _) => Safe(() => SetMode(false));
        // Delete・Ctrl+D はキャンバスに割り当てる。YMM4 はキーを押したとき、フォーカスのある部品から上へ順に割り当てを探して
        // 最初に見つかったものを実行する（CommandBindingHelperBehavior。v4.58.0.0 の IL で確認）ので、YMM4 の Delete（アイテムの削除）より先に使われる。
        canvas.InputBindings.Add(new KeyBinding(new KeyCommand(() => Safe(DeleteSelected), () => effect != null), Key.Delete, ModifierKeys.None));
        canvas.InputBindings.Add(new KeyBinding(new KeyCommand(() => Safe(DuplicateSelected), () => effect != null && IsSelectMode), Key.D, ModifierKeys.Control));
        resetViewButton.Click += (_, _) => { canvas.ResetView(); canvas.KeepFocus(); };
        refreshButton.Click += (_, _) => { RequestImage(); canvas.KeepFocus(); };
        removeButton.Click += (_, _) => { Safe(DeleteSelected); canvas.KeepFocus(); };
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

    const string RemovePointTip = "選んだ点を消します（点が 3 つの領域では、領域ごと消します）";
    const string RemoveRegionTip = "選んだ領域を消します";

    static Path IconPath(string data, bool dotted = false)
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
        if (dotted)
        {
            // 長さほぼ 0 の線を丸い端で描いて点に見せる（点の端は StrokeDashCap。Start・EndLineCap では丸くならず、見えなかった）。
            // 点の間隔は 2.5px（線の太さ 1.4 の倍数で指定）にして、辺の長さ 10px をちょうど4つに分け、4つの角にも点が来るようにする
            // （2.1×1.4≒2.95px だと割り切れず、右上の角の点が欠けて見えた）。
            const double period = 2.5 / 1.4, dot = 0.01;
            path.StrokeDashArray = new DoubleCollection { dot, period - dot };
            path.StrokeDashCap = PenLineCap.Round;
        }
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

    static ToggleButton IconToggle(string data, string tooltip, double size = 26, bool dotted = false) => new()
    {
        Content = IconPath(data, dotted),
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
        public const string Select = "M3,3 L13,3 L13,13 L3,13 Z";
        public const string Pencil = "M3.5,12.5 L4.2,9.7 L10.7,3.2 L12.8,5.3 L6.3,11.8 Z M9.4,4.5 L11.5,6.6";
    }

    /// <summary>キーの割り当て用。CanExecute が false のときは、YMM4 の割り当てに回る。</summary>
    sealed class KeyCommand(Action execute, Func<bool> canExecute) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => canExecute();
        public void Execute(object? parameter) => execute();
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
            selectedRegions.Clear();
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
        selectedRegions.RemoveAll(r => !eff.Regions.Contains(r));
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
        bool selecting = IsSelectMode;
        addButton.IsChecked = drawer != null;
        selectButton.IsChecked = selecting;
        editButton.IsChecked = drawer == null && !selectMode;
        addButton.IsEnabled = has && (drawer != null || eff!.Regions.Count < EditRules.MaxRegions);
        selectButton.IsEnabled = has;
        editButton.IsEnabled = has;
        removeButton.IsEnabled = has && (drawer != null || (selecting ? selectedRegions.Count > 0 : selection != null));
        removeButton.ToolTip = selecting ? RemoveRegionTip : RemovePointTip;
        // 値の欄：「領域の編集」では選んだ点の領域と点、「領域の選択」では1つだけ選んだときにその領域の「有効」
        var sel = drawer == null && !selectMode ? selection : null;
        AreaRegion? region = sel?.Region ?? (selecting && selectedRegions.Count == 1 ? selectedRegions[0] : null);
        if (!ReferenceEquals(regionProps.Target, region)) regionProps.Target = region;
        if (!ReferenceEquals(pointProps.Target, sel?.Point)) pointProps.Target = sel?.Point;
        valuePanel.Visibility = region != null ? Visibility.Visible : Visibility.Collapsed;
        pointHeader.Visibility = pointProps.Visibility = sel != null ? Visibility.Visible : Visibility.Collapsed;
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
        if (selectMode)
        {
            if (n == 0) info.Text = "領域はありません（右上の「＋」で追加）";
            else if (selectedRegions.Count == 0) info.Text = $"領域 {n} 個（クリックで選択、Shift＋クリックで追加）";
            else if (selectedRegions.Count == 1)
                info.Text = $"領域 {eff.Regions.IndexOf(selectedRegions[0]) + 1} / {n} を選択中{(selectedRegions[0].IsEnabled ? "" : "（無効）")}";
            else info.Text = $"{selectedRegions.Count} 個の領域を選択中（全部で {n} 個）";
            return;
        }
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

    /// <summary>「＋」：領域を描く状態に入る（オンのときに押してもそのまま。やめるのは右クリック・Esc か、ほかのボタン）。</summary>
    void StartDrawing()
    {
        var eff = effect;
        canvas.KeepFocus();
        if (eff == null || drawer != null || !EditRules.CanAddRegion(eff.Regions.Count)) { UpdateUi(); return; }
        drawer = new RegionDrawer();
        selection = null;
        selectedRegions.Clear();
        canvas.DrawingChanged();
        UpdateUi();
    }

    /// <summary>「領域の選択」（true）・「領域の編集」（false）に切り替える。描いている途中なら描くのをやめる。</summary>
    void SetMode(bool select)
    {
        canvas.KeepFocus();
        if (drawer != null) { drawer = null; canvas.DrawingChanged(); }
        if (select != selectMode)
        {
            selectMode = select;
            if (select)
            {
                // 選んでいた点の領域を、そのまま選んだ状態にする
                selectedRegions.Clear();
                if (selection is { } sel && effect != null && effect.Regions.Contains(sel.Region)) selectedRegions.Add(sel.Region);
                selection = null;
            }
            else selectedRegions.Clear();
            canvas.DrawingChanged();
        }
        UpdateUi();
    }

    /// <summary>「領域の選択」で選ぶ領域を変える（キャンバスから）。</summary>
    internal void SetSelectedRegions(IEnumerable<AreaRegion> regions)
    {
        selectedRegions.Clear();
        selectedRegions.AddRange(regions);
        UpdateUi();
    }

    /// <summary>「領域の選択」の Delete・「－」：選んでいる領域を消す（Ctrl+Z の1回分）。</summary>
    void DeleteSelectedRegions()
    {
        var eff = effect;
        if (eff == null || selectedRegions.Count == 0) return;
        var remove = selectedRegions.ToHashSet();
        Commit(() => SetRegions(eff.Regions.RemoveAll(remove.Contains)));
        selectedRegions.Clear();
        Rewatch();
        ValidateSelection();
        UpdateUi();
    }

    /// <summary>「領域の選択」の Ctrl+D：選んでいる領域を右下へ 20px ずらして複製し、複製したものを選ぶ（32 個を超える分は作らない）。</summary>
    void DuplicateSelected()
    {
        var eff = effect;
        if (eff == null || !IsSelectMode || selectedRegions.Count == 0) return;
        int n = RegionSelection.DuplicateCount(eff.Regions.Count, selectedRegions.Count);
        if (n <= 0) return;
        var copies = eff.Regions.Where(selectedRegions.Contains).Take(n)
            .Select(r => AreaRegion.Create(r.ToCore().Select(RegionSelection.Duplicated), r.IsEnabled)).ToList();
        Commit(() => SetRegions(eff.Regions.AddRange(copies)));
        selectedRegions.Clear();
        selectedRegions.AddRange(copies);
        Rewatch();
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
        if (selectMode) { selectedRegions.Clear(); selectedRegions.Add(region); } // 「領域の選択」から描いたら、その領域を選ぶ
        else selection = new AreaSelection(region, region.Points[^1]); // 最後に置いた点を選ぶ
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

    /// <summary>
    /// 「−」・Delete：点を消す。点が 3 つの領域では領域ごと消す（仕様書 7.2）。描いている途中なら描くのをやめる。
    /// 「領域の選択」では、選んでいる領域を消す。
    /// </summary>
    internal void DeleteSelected()
    {
        var eff = effect;
        if (eff == null) return;
        if (drawer != null) { CancelDrawing(); return; }
        if (selectMode) { DeleteSelectedRegions(); return; }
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
