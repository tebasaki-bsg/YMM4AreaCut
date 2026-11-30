# 第三者のソフトウェア・資料に関する表記

YMM4 領域切り抜きプラグイン（YMM4AreaCut）の配布物（`YMM4AreaCut.dll`）には、第三者のソフトウェアのコードやバイナリは含まれていません。
以下は、実行時に利用するもの、開発時に参考にしたものの一覧です。

## 実行時に利用するもの（配布物には含まれません）

以下はゆっくりMovieMaker4（YMM4）に同梱されているものを、YMM4 上で動作するときにそのまま利用します。本プラグインはこれらを再配布しません。

| 名称 | 提供元 | ライセンス |
|---|---|---|
| ゆっくりMovieMaker4 本体およびプラグインAPI（YukkuriMovieMaker.Plugin・YukkuriMovieMaker.Controls） | 饅頭遣い | YMM4 の利用規約に従います |
| Vortice.Windows（Vortice.Direct2D1 ほか） | Amer Koleci and contributors | MIT License |
| SharpGen.Runtime | SharpGenTools contributors | MIT License |
| Newtonsoft.Json | James Newton-King | MIT License |
| .NET（WPF を含む） | Microsoft | MIT License |

## 開発時に参考にしたもの（コードは含みません）

### 資料
- Microsoft Docs: Direct2D の組み込みエフェクト（Gaussian blur・Color matrix・Composite・Flood・Crop・2D affine transform）
- Microsoft Docs: Direct2D のジオメトリ（`ID2D1PathGeometry`、塗りつぶしの規則 `D2D1_FILL_MODE_WINDING`）
