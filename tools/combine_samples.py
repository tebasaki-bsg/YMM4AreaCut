# テストの見本画像（dotnet run --project tests/AreaCut.Tests -c Release -- --samples <フォルダ>）を1枚に並べる。
#   使い方: python tools/combine_samples.py <見本のフォルダ> <出力.png>  （Pillow と Noto Sans CJK が必要）
import sys, os
from PIL import Image, ImageDraw, ImageFont
d = sys.argv[1]; out = sys.argv[2]
items = [
 ("0_original", "元の画像と領域（赤の線）"),
 ("1_inside_sharp", "幅 0"),
 ("2_outside_sharp", "領域反転・幅 0"),
 ("7_inside_strength50", "幅 0・強さ 50%"),
 ("3_inside_both24", "両側 24px"),
 ("4_inside_in24", "内側 24px"),
 ("5_inside_out24", "外側 24px"),
 ("6_outside_both24", "領域反転・両側 24px"),
]
font = ImageFont.truetype("/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc", 18, index=0)
W, H, LH, PAD, COLS = 320, 240, 30, 12, 4
rows = (len(items) + COLS - 1) // COLS
img = Image.new("RGB", (COLS * (W + PAD) + PAD, rows * (H + LH + PAD) + PAD), (255, 255, 255))
dr = ImageDraw.Draw(img)
for k, (f, label) in enumerate(items):
    c, r = k % COLS, k // COLS
    x, y = PAD + c * (W + PAD), PAD + r * (H + LH + PAD)
    dr.text((x, y), label, fill=(30, 30, 30), font=font)
    img.paste(Image.open(os.path.join(d, f + ".png")).convert("RGB"), (x, y + LH))
img.save(out)
print(img.size)
