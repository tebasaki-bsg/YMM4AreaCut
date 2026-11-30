using System;
using System.Collections.Generic;
using System.Numerics;
using AreaCut.Core;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.Mathematics;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Player.Video.Effects;

namespace YMM4AreaCut;

/// <summary>
/// 毎フレーム：値を読む → 領域のマスク m をコマンドリストに塗る（領域が変わったときだけ）
/// → ぼかし（GaussianBlur）と整形（ColorMatrix）→ 外側を消すときは反転 → 強さを掛けて e → 入力から e を引く（仕様書 8.2）。
/// 出力は AffineTransform2D に固定し、何もしないときは入力をそのままつなぐ。自作のシェーダーは使わない。
/// </summary>
internal sealed class AreaCutProcessor : VideoEffectProcessorBase
{
    readonly AreaCutEffect item;
    ID2D1DeviceContext? dc;

    GaussianBlur? blur;
    ColorMatrix? remap;       // ぼかした後の整形：clamp(a·scale + offset)
    Flood? flood;              // 外側を消すときの「1」
    Crop? floodCrop;           // その範囲を入力の範囲に
    Composite? invert;         // 1 − m̃（DestinationOut）
    ColorMatrix? strengthMul;  // ×強さ
    Composite? erase;          // 入力 × (1 − e)（DestinationOut）
    Crop? outCrop;             // 出力の大きさは入力のまま
    AffineTransform2D? selector;

    ID2D1Image? blurOut, remapOut, floodCropOut, invertOut, strengthOut, eraseOut, outCropOut;

    ID2D1CommandList? mask;
    float[] maskKey = Array.Empty<float>();

    bool active;
    bool loggedError;

    // 前回のつなぎ方・値（変わったときだけ入れ直す）
    ID2D1Image? wiredShaped, wiredE0;
    float lastSigma = -1, lastScale = float.NaN, lastOffset = float.NaN, lastStrength = -1;
    Vector4 lastBounds = new(float.NaN);

    public AreaCutProcessor(IGraphicsDevicesAndContext devices, AreaCutEffect item) : base(devices)
    {
        this.item = item;
    }

    protected override ID2D1Image? CreateEffect(IGraphicsDevicesAndContext devices)
    {
        dc = devices.DeviceContext;
        try
        {
            blur = new GaussianBlur(dc) { BorderMode = BorderMode.Soft, Optimization = GaussianBlurOptimization.Balanced, StandardDeviation = 1 };
            disposer.Collect(blur);
            remap = NewClampedColorMatrix(dc);
            disposer.Collect(remap);
            flood = new Flood(dc) { Color = new Vector4(1, 1, 1, 1) };
            disposer.Collect(flood);
            floodCrop = new Crop(dc);
            disposer.Collect(floodCrop);
            invert = new Composite(dc) { Mode = CompositeMode.DestinationOut };
            disposer.Collect(invert);
            strengthMul = NewClampedColorMatrix(dc);
            disposer.Collect(strengthMul);
            erase = new Composite(dc) { Mode = CompositeMode.DestinationOut };
            disposer.Collect(erase);
            outCrop = new Crop(dc);
            disposer.Collect(outCrop);
            selector = new AffineTransform2D(dc) { TransformMatrix = Matrix3x2.Identity };
            disposer.Collect(selector);

            // 固定のつなぎ
            blurOut = blur.Output; disposer.Collect(blurOut);
            remap.SetInput(0, blurOut, true);
            remapOut = remap.Output; disposer.Collect(remapOut);
            using (var fo = flood.Output) floodCrop.SetInput(0, fo, true);
            floodCropOut = floodCrop.Output; disposer.Collect(floodCropOut);
            invert.SetInput(0, floodCropOut, true);
            invertOut = invert.Output; disposer.Collect(invertOut);
            strengthOut = strengthMul.Output; disposer.Collect(strengthOut);
            erase.SetInput(1, strengthOut, true);
            eraseOut = erase.Output; disposer.Collect(eraseOut);
            outCrop.SetInput(0, eraseOut, true);
            outCropOut = outCrop.Output; disposer.Collect(outCropOut);

            var output = selector.Output;
            disposer.Collect(output);
            return output;
        }
        catch (Exception ex)
        {
            AreaCutLog.Error("エフェクトを作れませんでした（このエフェクトは何もしません）", ex);
            blur = null; remap = null; flood = null; floodCrop = null; invert = null; strengthMul = null; erase = null; outCrop = null; selector = null;
            return null;
        }
    }

    protected override void setInput(ID2D1Image? input)
    {
        erase?.SetInput(0, input, true);
        selector?.SetInput(0, input, true);
        active = false;
    }

    protected override void ClearEffectChain()
    {
        erase?.SetInput(0, null, true);
        selector?.SetInput(0, null, true);
        blur?.SetInput(0, null, true);
        invert?.SetInput(1, null, true);
        strengthMul?.SetInput(0, null, true);
        wiredShaped = wiredE0 = null;
        DisposeMask();
        active = false;
    }

    public override DrawDescription Update(EffectDescription desc)
    {
        if (IsPassThroughEffect || selector == null || dc == null || input == null) return desc.DrawDescription;
        try
        {
            UpdateCore(desc);
        }
        catch (Exception ex)
        {
            if (!loggedError) { AreaCutLog.Error("描画の準備に失敗しました（入力をそのまま出します）", ex); loggedError = true; }
            SetActive(false);
        }
        return desc.DrawDescription;
    }

    void UpdateCore(EffectDescription desc)
    {
        long frame = desc.ItemPosition.Frame, length = desc.ItemDuration.Frame;
        int fps = desc.FPS;

        double width = item.BlurWidth.GetValue(frame, length, fps);
        double strength = item.Strength.GetValue(frame, length, fps) / 100.0;
        if (!double.IsFinite(width) || width < 0) width = 0;
        if (!double.IsFinite(strength)) strength = 0;
        strength = Math.Clamp(strength, 0, 1);
        var side = AreaCutEffect.ToCore(item.Invert);
        var placement = AreaCutEffect.ToCore(item.Placement);

        // --- 有効な領域（面積 0 は除く）とキー ---
        var regions = new List<Pt[]>();
        var key = new List<float>();
        int count = 0;
        foreach (var r in item.Regions)
        {
            if (count++ >= EditRules.MaxRegions) break;
            if (!r.IsEnabled) continue;
            var pts = r.ToCore();
            if (pts.Length > EditRules.MaxPoints) Array.Resize(ref pts, EditRules.MaxPoints);
            if (Geometry.IsDegenerate(pts)) continue;
            regions.Add(pts);
            key.Add(pts.Length);
            foreach (var p in pts) { key.Add((float)p.X); key.Add((float)p.Y); }
        }
        if (regions.Count == 0 || strength <= 0) { SetActive(false); return; }

        // --- マスク（領域が変わったときだけ塗り直す） ---
        var keyArr = key.ToArray();
        if (mask == null || !keyArr.AsSpan().SequenceEqual(maskKey))
        {
            var newMask = BuildMask(regions);
            blur!.SetInput(0, newMask, true);
            if (ReferenceEquals(wiredShaped, mask)) wiredShaped = null; // 古いマスクを直接つないでいたら、つなぎ直す
            mask?.Dispose();
            mask = newMask;
            maskKey = keyArr;
        }

        // --- ぼかしと整形 ---
        float sigma = (float)MaskShaping.Sigma(placement, width);
        var (scale, offset) = MaskShaping.Remap(placement, width);
        ID2D1Image shaped;
        if (sigma > 0)
        {
            float s = Math.Min(sigma, 250f); // Direct2D の上限
            if (s != lastSigma) { blur!.StandardDeviation = s; lastSigma = s; }
            if ((float)scale != lastScale || (float)offset != lastOffset)
            {
                remap!.Matrix = AlphaMatrix((float)scale, (float)offset);
                lastScale = (float)scale; lastOffset = (float)offset;
            }
            shaped = remapOut!;
        }
        else shaped = mask!;

        // --- 外側を消すときは 1 − m̃（入力の範囲だけ） ---
        var b = dc!.GetImageLocalBounds(input!);
        var bounds = new Vector4(MathF.Floor(b.Left), MathF.Floor(b.Top), MathF.Ceiling(b.Right), MathF.Ceiling(b.Bottom));
        if (!(bounds.Z > bounds.X && bounds.W > bounds.Y) || !float.IsFinite(bounds.X) || !float.IsFinite(bounds.Z)) { SetActive(false); return; }
        if (bounds != lastBounds)
        {
            floodCrop!.Rectangle = bounds;
            outCrop!.Rectangle = bounds;
            lastBounds = bounds;
        }
        ID2D1Image e0;
        if (side == EraseSide.Outside)
        {
            if (!ReferenceEquals(wiredShaped, shaped)) { invert!.SetInput(1, shaped, true); wiredShaped = shaped; }
            e0 = invertOut!;
        }
        else
        {
            wiredShaped = null;
            e0 = shaped;
        }
        if (!ReferenceEquals(wiredE0, e0)) { strengthMul!.SetInput(0, e0, true); wiredE0 = e0; }

        // --- 強さ ---
        if ((float)strength != lastStrength)
        {
            strengthMul!.Matrix = AlphaMatrix((float)strength, 0);
            lastStrength = (float)strength;
        }
        SetActive(true);
    }

    /// <summary>不透明度だけを a·scale + offset にする色行列（色は事前乗算を外した値のまま）。</summary>
    static Matrix5x4 AlphaMatrix(float scale, float offset) => new()
    {
        M11 = 1, M22 = 1, M33 = 1,
        M44 = scale,
        M54 = offset,
    };

    /// <summary>結果を 0〜1 に切り詰める色行列（Vortice にプロパティがないので番号で設定する。D2D1_COLORMATRIX_PROP_CLAMP_OUTPUT）。</summary>
    static ColorMatrix NewClampedColorMatrix(ID2D1DeviceContext ctx)
    {
        var m = new ColorMatrix(ctx);
        m.SetValue((int)ColorMatrixProperties.ClampOutput, true);
        return m;
    }

    void SetActive(bool on)
    {
        if (on == active || selector == null) return;
        selector.SetInput(0, on ? outCropOut : input, true);
        active = on;
    }

    /// <summary>領域ごとに白で塗る（FillMode.Winding。領域どうしは重ね塗りなので和になる）。</summary>
    ID2D1CommandList BuildMask(List<Pt[]> regions)
    {
        var ctx = dc!;
        var cl = ctx.CreateCommandList();
        var oldTarget = ctx.Target;
        var oldTransform = ctx.Transform;
        var oldAa = ctx.AntialiasMode;
        try
        {
            ctx.Target = cl;
            ctx.Transform = Matrix3x2.Identity;
            ctx.AntialiasMode = AntialiasMode.PerPrimitive;
            ctx.BeginDraw();
            using var white = ctx.CreateSolidColorBrush(new Color4(1, 1, 1, 1), null);
            foreach (var pts in regions)
            {
                using var geom = ctx.Factory.CreatePathGeometry();
                using (var sink = geom.Open())
                {
                    sink.SetFillMode(FillMode.Winding);
                    sink.BeginFigure(new Vector2((float)pts[0].X, (float)pts[0].Y), FigureBegin.Filled);
                    var rest = new Vector2[pts.Length - 1];
                    for (int i = 1; i < pts.Length; i++) rest[i - 1] = new Vector2((float)pts[i].X, (float)pts[i].Y);
                    sink.AddLines(rest);
                    sink.EndFigure(FigureEnd.Closed);
                    sink.Close();
                }
                ctx.FillGeometry(geom, white);
            }
            ctx.EndDraw().CheckError();
        }
        finally
        {
            ctx.AntialiasMode = oldAa;
            ctx.Transform = oldTransform;
            ctx.Target = oldTarget;
            oldTarget?.Dispose();
        }
        cl.Close();
        return cl;
    }

    void DisposeMask()
    {
        mask?.Dispose();
        mask = null;
        maskKey = Array.Empty<float>();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposeMask();
            blur = null; remap = null; flood = null; floodCrop = null; invert = null; strengthMul = null; erase = null; outCrop = null; selector = null;
            blurOut = remapOut = floodCropOut = invertOut = strengthOut = eraseOut = outCropOut = null;
            dc = null;
        }
        base.Dispose(disposing);
    }
}
