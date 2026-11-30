using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using AreaCut.Core;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Exo;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Plugin.Effects;
using Newtonsoft.Json;

namespace YMM4AreaCut;

/// <summary>消す側（試作3 まで。今は「領域反転」に置き換え、古い保存を読むときだけ使う）。</summary>
public enum AreaEraseSide
{
    [Display(Name = "内側を消す", Description = "囲んだ部分を透明にします")]
    Inside = 0,
    [Display(Name = "外側を消す", Description = "囲んだ部分だけを残し、ほかを透明にします")]
    Outside = 1,
}

/// <summary>ぼかし方。保存される値（0〜2）は変えないこと。足すときは末尾に。</summary>
public enum AreaBlurPlacement
{
    [Display(Name = "内側", Description = "線から領域の内側へ、幅だけかけて切り替えます")]
    Inside = 0,
    [Display(Name = "外側", Description = "線から領域の外側へ、幅だけかけて切り替えます")]
    Outside = 1,
    [Display(Name = "両側", Description = "線をはさんで、内と外に半分ずつかけて切り替えます")]
    Both = 2,
}

/// <summary>領域切り抜き（映像エフェクト）。</summary>
[PluginDetails(AuthorName = "Tebasaki", ContentId = "nc519032")]
[VideoEffect("領域切り抜き", new[] { "加工" }, new[] { "切り抜き", "消す", "マスク", "領域", "多角形", "折れ線", "mask", "cut" }, isEffectItemSupported: false, isAviUtlSupported: false)]
public sealed class AreaCutEffect : VideoEffectBase
{
    bool invert;
    AreaBlurPlacement placement = AreaBlurPlacement.Both;
    ImmutableList<AreaRegion> regions = ImmutableList<AreaRegion>.Empty;

    public override string Label => $"領域切り抜き - 領域: {Regions.Count}";

    [Display(GroupName = "領域切り抜き", Name = "領域反転", Description = "オフ：囲んだ部分を消します／オン：囲んだ部分だけを残し、外側を消します", Order = 1)]
    [ToggleSlider]
    public bool Invert { get => invert; set => Set(ref invert, value); }

    /// <summary>試作3 までの保存（"Side"：0＝内側を消す、1＝外側を消す）を読むだけ。書き出さない。</summary>
    [JsonProperty("Side")]
    AreaEraseSide LegacySide { set => invert = value == AreaEraseSide.Outside; }

    [Display(GroupName = "領域切り抜き", Name = "ぼかし方", Description = "ふちをぼかす帯を、線のどちら側に付けるか（内側・外側は領域から見た向き）", Order = 2)]
    [EnumComboBox]
    public AreaBlurPlacement Placement { get => placement; set => Set(ref placement, value); }

    [Display(GroupName = "領域切り抜き", Name = "ぼかしの幅", Description = "ふちをぼかす幅（px）。0 はくっきり切ります", Order = 3)]
    [AnimationSlider("F1", "px", 0, 64)]
    public Animation BlurWidth { get; } = new Animation(0, 0, 500);

    [Display(GroupName = "領域切り抜き", Name = "強さ", Description = "消す強さ。100% で完全に透明、50% なら半分の濃さになります", Order = 4)]
    [AnimationSlider("F0", "%", 0, 100)]
    public Animation Strength { get; } = new Animation(100, 0, 100);

    [Display(GroupName = "領域切り抜き", Name = "領域", Description = "消す（外側を消すときは残す）領域", Order = 10)]
    [AreaCanvasEditor]
    public ImmutableList<AreaRegion> Regions
    {
        get => regions;
        set { if (Set(ref regions, value ?? ImmutableList<AreaRegion>.Empty)) OnPropertyChanged(nameof(Label)); }
    }

    public override IEnumerable<string> CreateExoVideoFilters(int keyFrameIndex, ExoOutputDescription exoOutputDescription) => Array.Empty<string>();

    public override IVideoEffectProcessor CreateVideoEffect(IGraphicsDevicesAndContext devices) => new AreaCutProcessor(devices, this);

    protected override IEnumerable<IAnimatable> GetAnimatables()
    {
        yield return BlurWidth;
        yield return Strength;
        foreach (var r in Regions) yield return r;
    }

    internal static EraseSide ToCore(bool invert) => invert ? EraseSide.Outside : EraseSide.Inside;

    internal static BlurPlacement ToCore(AreaBlurPlacement p) => p switch
    {
        AreaBlurPlacement.Inside => BlurPlacement.Inside,
        AreaBlurPlacement.Outside => BlurPlacement.Outside,
        _ => BlurPlacement.Both,
    };
}

/// <summary>領域の点。値は固定値（画像の中心が原点の px）。</summary>
public sealed class AreaPoint : Animatable
{
    double x, y;

    [Display(Name = "X", Order = 1)]
    [TextBoxSlider("F1", "px", -500, 500)]
    [Range(-100000, 100000)]
    public double X { get => x; set => Set(ref x, Math.Clamp(value, -100000, 100000)); }

    [Display(Name = "Y", Order = 2)]
    [TextBoxSlider("F1", "px", -500, 500)]
    [Range(-100000, 100000)]
    public double Y { get => y; set => Set(ref y, Math.Clamp(value, -100000, 100000)); }

    public static AreaPoint Create(double x, double y) => new() { X = Geometry.Round01(x), Y = Geometry.Round01(y) };

    protected override IEnumerable<IAnimatable> GetAnimatables() => Array.Empty<IAnimatable>();
}

/// <summary>領域（仕様書 5.1）。点を順につなぎ、最後の点から最初の点へ戻る閉じた折れ線（3〜256 点）。</summary>
public sealed class AreaRegion : Animatable
{
    bool isEnabled = true;
    ImmutableList<AreaPoint> points = ImmutableList<AreaPoint>.Empty;

    [Display(GroupName = "領域", Name = "有効", Description = "オフにすると、無いものとして扱います", Order = 0)]
    [ToggleSlider]
    public bool IsEnabled { get => isEnabled; set => Set(ref isEnabled, value); }

    /// <summary>点の一覧（編集キャンバスで編集する）。</summary>
    public ImmutableList<AreaPoint> Points { get => points; set => Set(ref points, value ?? ImmutableList<AreaPoint>.Empty); }

    public static AreaRegion Create(IEnumerable<Pt> pts, bool enabled = true)
    {
        var b = ImmutableList.CreateBuilder<AreaPoint>();
        foreach (var p in pts) b.Add(AreaPoint.Create(p.X, p.Y));
        return new AreaRegion { IsEnabled = enabled, Points = b.ToImmutable() };
    }

    /// <summary>計算用の点の一覧。</summary>
    public Pt[] ToCore()
    {
        var list = points;
        var a = new Pt[list.Count];
        for (int i = 0; i < a.Length; i++) a[i] = new Pt(list[i].X, list[i].Y);
        return a;
    }

    protected override IEnumerable<IAnimatable> GetAnimatables() => points;
}
