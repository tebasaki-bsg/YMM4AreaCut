using System;

namespace AreaCut.Core;

/// <summary>
/// ぼかし方ごとのマスクの作り方（仕様書 8.1）。GPU（GaussianBlur ＋ ColorMatrix）と CPU の参照で同じ値を使う。
///   内側：clamp(2·blur(m, w/2) − 1)　外側：clamp(2·blur(m, w/2))　両側：blur(m, w/4)
/// </summary>
public static class MaskShaping
{
    /// <summary>ガウスのぼかしの標準偏差（px）。幅が 0 以下なら 0（ぼかさない）。</summary>
    public static double Sigma(BlurPlacement placement, double width)
    {
        if (!(width > 0)) return 0;
        return placement == BlurPlacement.Both ? width / 4 : width / 2;
    }

    /// <summary>ぼかした後に掛ける倍率と足す値（ColorMatrix の値。結果は 0〜1 に切り詰める）。</summary>
    public static (double Scale, double Offset) Remap(BlurPlacement placement, double width)
    {
        if (!(width > 0)) return (1, 0);
        return placement switch
        {
            BlurPlacement.Inside => (2, -1),
            BlurPlacement.Outside => (2, 0),
            _ => (1, 0),
        };
    }

    public static double Apply(double blurred, double scale, double offset) => Math.Clamp(blurred * scale + offset, 0, 1);

    /// <summary>消す量 e（0〜1）。m̃ は整えたマスク（領域の内側が 1）、strength は「強さ」（0〜1）。</summary>
    public static double EraseAmount(EraseSide side, double shapedMask, double strength)
    {
        strength = Math.Clamp(strength, 0, 1);
        return side == EraseSide.Inside ? strength * shapedMask : strength * (1 - shapedMask);
    }
}
