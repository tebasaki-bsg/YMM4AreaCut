using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.DXGI;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Player.Video;
using BitmapOptions = Vortice.Direct2D1.BitmapOptions;
using BitmapProperties1 = Vortice.Direct2D1.BitmapProperties1;
using MapOptions = Vortice.Direct2D1.MapOptions;

namespace YMM4AreaCut;

/// <summary>編集キャンバスに出す入力画像（このエフェクトの手前まで）。Bounds はアイテムのローカル座標。</summary>
internal sealed record CanvasImage(BitmapSource Image, Rect Bounds);

/// <summary>入力画像を読む。UI スレッド以外から呼んでよい（部分輪郭ぼかしの CanvasImageLoader と同じ方法）。</summary>
internal static class CanvasImageLoader
{
    public static CanvasImage? Load(IEditorInfo info, AreaCutEffect effect)
    {
        try
        {
            using var src = info.CreateItemVideoSource(new ItemVideoSourceCreationParameter(VideoEffectSelection.UpTo(effect)) { ApplyItemTransform = false });
            if (src == null) return null;
            var time = info.ItemPosition.Time;
            if (time < TimeSpan.Zero) time = TimeSpan.Zero;
            else if (info.ItemDuration.Frame > 0 && info.ItemDuration.Time <= time) time = info.VideoInfo.GetTimeFrom(info.ItemDuration.Frame - 1);
            var usage = Enum.TryParse<TimelineSourceUsage>("Paused", out var u) ? u : default;
            src.Update(time, usage);

            // まず GPU の画像をそのまま読む（透明度が残る）。だめなら RenderBitmapSource（図形アイテムなどで透明度が失われることがある）
            try
            {
                if (RenderViaD2D(src) is { } r) return new CanvasImage(r.Image, r.Bounds);
            }
            catch (Exception ex) { AreaCutLog.Error("編集キャンバスの画像を GPU から読めませんでした（別の方法で読みます）", ex); }

            var bs = src.RenderBitmapSource(out var b);
            if (bs == null || bs.PixelWidth <= 0 || bs.PixelHeight <= 0) return null;
            if (bs.CanFreeze) bs.Freeze();
            return new CanvasImage(bs, ToRect(b.Left, b.Top, b.Right, b.Bottom, bs.PixelWidth, bs.PixelHeight));
        }
        catch (Exception ex)
        {
            AreaCutLog.Error("編集キャンバスの画像の読み込みに失敗しました", ex);
            return null;
        }
    }

    static Rect ToRect(double l, double t, double r, double b, int pixelW, int pixelH)
    {
        double w = r - l, h = b - t;
        if (!(w > 0) || !double.IsFinite(w)) w = pixelW;
        if (!(h > 0) || !double.IsFinite(h)) h = pixelH;
        if (!double.IsFinite(l)) l = -w / 2;
        if (!double.IsFinite(t)) t = -h / 2;
        return new Rect(l, t, w, h);
    }

    /// <summary>GPU の画像（ID2D1Bitmap1）を CPU に写し、WPF の Pbgra32 にする。対応しない形式なら null。</summary>
    static unsafe (BitmapSource Image, Rect Bounds)? RenderViaD2D(ITimelineSourceAndDevices src)
    {
        var dc = src.Devices.DeviceContext;
        using var bmp = src.RenderD2D1Bitmap(out var rb);
        if (bmp == null) return null;
        var size = bmp.PixelSize;
        if (size.Width <= 0 || size.Height <= 0) return null;
        var pf = bmp.PixelFormat;
        bool bgra = pf.Format is Format.B8G8R8A8_UNorm or Format.B8G8R8A8_UNorm_SRgb;
        bool rgba = pf.Format is Format.R8G8B8A8_UNorm or Format.R8G8B8A8_UNorm_SRgb;
        if (!bgra && !rgba)
        {
            AreaCutLog.Error($"編集キャンバス：GPU の画像の形式 {pf.Format} には対応していません（別の方法で読みます）", null);
            return null;
        }
        int w = size.Width, h = size.Height;
        var props = new BitmapProperties1(new Vortice.DCommon.PixelFormat(pf.Format, pf.AlphaMode), 96, 96, BitmapOptions.CannotDraw | BitmapOptions.CpuRead);
        using var cpu = dc.CreateBitmap(size, IntPtr.Zero, 0, props);
        cpu.CopyFromBitmap(bmp);
        var px = new byte[checked(w * h * 4)];
        var map = cpu.Map(MapOptions.Read);
        try
        {
            byte* bits = (byte*)map.Bits;
            fixed (byte* dst = px)
                for (int y = 0; y < h; y++)
                    Buffer.MemoryCopy(bits + (long)y * map.Pitch, dst + (long)y * w * 4, (long)w * 4, (long)w * 4);
        }
        finally { cpu.Unmap(); }
        bool straight = pf.AlphaMode == Vortice.DCommon.AlphaMode.Straight;
        bool ignore = pf.AlphaMode == Vortice.DCommon.AlphaMode.Ignore;
        for (int i = 0; i < px.Length; i += 4)
        {
            if (rgba) (px[i], px[i + 2]) = (px[i + 2], px[i]);
            if (ignore) px[i + 3] = 255;
            else if (straight)
            {
                int a = px[i + 3];
                px[i] = (byte)((px[i] * a + 127) / 255);
                px[i + 1] = (byte)((px[i + 1] * a + 127) / 255);
                px[i + 2] = (byte)((px[i + 2] * a + 127) / 255);
            }
        }
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
        image.Freeze();
        return (image, ToRect(rb.Left, rb.Top, rb.Right, rb.Bottom, w, h));
    }
}
