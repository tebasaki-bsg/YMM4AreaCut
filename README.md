# プラグイン情報

[![Release](https://img.shields.io/github/v/release/tebasaki-bsg/YMM4AreaCut)](https://github.com/tebasaki-bsg/YMM4AreaCut/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/tebasaki-bsg/YMM4AreaCut/total)](https://github.com/tebasaki-bsg/YMM4AreaCut/releases)
[![License](https://img.shields.io/github/license/tebasaki-bsg/YMM4AreaCut)](LICENSE)
[![Last Commit](https://img.shields.io/github/last-commit/tebasaki-bsg/YMM4AreaCut)](https://github.com/tebasaki-bsg/YMM4AreaCut/commits)

# 領域切り抜き（YMM4AreaCut）

製作者：Tebasaki
配布場所：https://github.com/tebasaki-bsg/YMM4AreaCut/releases
作品ID（ニコニコの親作品登録）：nc519032

## 概要

ゆっくりMovieMaker4（YMM4）の映像エフェクトに「領域切り抜き」を追加するプラグインです。
アイテムの画像の上に、点をつないだ閉じた折れ線（領域）を置き、囲んだ部分を透明にして消します。「領域反転」をオンにすると、囲んだ部分だけを残して外側を消します。

| 機能 | 内容 |
|---|---|
| 折れ線の領域 | クリックで点を置いて囲みます。1つの領域に 256 点まで、1つのエフェクトに 32 個まで置けます。重なった領域は、まとめて1つの形として扱います |
| 画像の上で編集 | エフェクトの設定の編集キャンバスに、エフェクトをかける前のアイテムの画像を出し、その上で点を置く・動かす・足す・消すことができます。消える部分は赤の半透明で表示します |
| 領域反転 | オフで囲んだ部分を消し、オンで囲んだ部分だけを残します |
| ふちのぼかし | ぼかしの幅を、線の内側・外側・両側のどこに付けるかを選べます。幅は中間点で動かせます |
| 強さ | 消す強さを 0〜100% で変えられます（中間点で動かせます） |
| 軽い処理 | YMM4 に入っている Direct2D のエフェクトだけで描くので、GPU で処理します |

## インストール方法

1. [Releases](https://github.com/tebasaki-bsg/YMM4AreaCut/releases) から `YMM4AreaCut.ymme` をダウンロードする。
2. YMM4 を終了してから、`YMM4AreaCut.ymme` をダブルクリックし、表示される画面に従ってインストールする。

## 使用方法

1. YMM4 を起動し、アイテムに映像エフェクト「領域切り抜き」（「加工」の中）を追加する。追加したときは、領域はありません。
2. エフェクトの設定にある編集キャンバスで、領域を作る。
   - キャンバス右上の「＋」を押し、画像の上をクリックして点を置いていきます。
   - 最初の点をクリックするか、ダブルクリックすると閉じて領域になります（3 点から。256 点目を置くと自動で閉じます）。
   - 描いている途中で右クリックか Esc を押すと、やめます。
3. 作った領域を直す。
   - 点はドラッグで動かせます。
   - 線をクリックすると、その位置に点が増えます。
   - 点を右クリックすると、その点を消します。点を選んで右上の「－」でも消せます。
   - 点が 3 つの領域では、「－」で領域ごと消えます（右クリックでは何もしません）。
   - 選んだ点の X・Y と、その領域の「有効」は、キャンバスの下の欄で変えられます。
4. 「領域反転」「ぼかし方」「ぼかしの幅」「強さ」で、消し方を決める。

### 編集キャンバスの操作

| 操作 | 内容 |
|---|---|
| 「＋」のボタン | 領域を描き始める（もう一度押すとやめる） |
| 「－」のボタン | 選んだ点を消す（点が 3 つの領域では領域ごと消す） |
| 十字のボタン | 表示を初期化 |
| 円形の矢印のボタン | 表示する画像を読み直す（再生位置を動かしたときは自動で読み直します） |
| Ctrl＋ホイール | 拡大縮小（画像全体が入る大きさの 64 倍まで） |
| 中ボタンドラッグ・スクロールバー | 表示位置の移動（拡大したときは、画像の端をキャンバスの真ん中まで動かせます） |
| キャンバスの下端のドラッグ | キャンバスの高さを変える |

### エフェクトの設定

| 設定 | 初期値 | 内容 |
|---|---|---|
| 領域反転 | オフ | オフ：囲んだ部分を消す／オン：囲んだ部分だけを残し、外側を消す |
| ぼかし方 | 両側 | ふちをぼかす帯を、線の内側・外側・両側（内と外に半分ずつ）のどこに付けるか |
| ぼかしの幅 | 0 px | ふちをぼかす幅（0〜500px）。0 はくっきり切ります |
| 強さ | 100% | 消す強さ。100% で完全に透明、50% なら半分の濃さになります |
| 領域 | なし | 編集キャンバス |

- 領域ごとの値は「有効」と、各点の X・Y です。点の位置は固定で、中間点では動かせません。
- 点の座標は、アイテムの画像の中心を原点にした px です（アイテムの拡大・回転などをかける前の画像の座標）。画像の外にも点を置けます。

## アンインストール方法

1. YMM4 を起動して `ヘルプ(H)` > `その他` > `プラグインフォルダを開く` をクリックする。
2. YMM4 を終了する。
3. `YMM4AreaCut` という名前のフォルダを削除する。

## 注意点

OS：Windows 10 / 11（64bit）
ゆっくりMovieMaker4：v4.57.0.1（Lite）
にて動作確認をしています。

### 本プラグインが作るファイル

ありません。領域と設定はプロジェクトに保存されます。
エラーは YMM4 本体のログ（`YMM4のフォルダ\user\log`）に「領域切り抜き：」で始まる行として書かれます。

### 制限事項

- YMM4 のプレビュー画面の上には領域を表示せず、そこでは編集もできません（編集はエフェクトの設定の編集キャンバスで行います）。
- グループ制御は「画像を合成」がオンのときだけ対応します。
- エフェクトアイテムには対応していません。
- AviUtl 向けの出力（exo）には対応していません。
- 出力の画像の大きさは、入力と同じです（ぼかしで画像の外に広がることはありません）。

### 運用上の注意

- 本プラグインは個人が作成した非公式のプラグインです。本プラグインについて、YMM4 の作者（饅頭遣い様）へのお問い合わせはご遠慮ください。
- 使用する素材の利用規約は、各素材の配布元の規約に従ってください。

_免責事項：作者は、本プラグインの使用または使用不能に起因するいかなる損害についても、一切の責任を負いません。_

## 不具合報告

不具合の報告・ご連絡は、X（旧Twitter）でお願いします。

X：[@TebaTech_bsg](https://x.com/TebaTech_bsg)

報告していただくときは、YMM4 のログ（`YMM4のフォルダ\user\log`）のうち「領域切り抜き：」で始まる行と、再現する手順を添えていただけると助かります。

## アップデート内容

v1.0.0  
公開版。ニコニコの親作品登録用の作品ID（nc519032）を付けた。使用素材一覧と親作品一覧に、作者名と作品IDが出るようになった

v0.1.0  
最初の版（公開前の試作）

## ライセンス

本プロジェクトは MIT License のもと公開しています。

[MIT License](LICENSE)

第三者のソフトウェア・資料については [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) をご覧ください。

---

## 開発者向け

### フォルダ構成

```
src/AreaCut.Core/      YMM4に依存しない計算部分（点と線の当たり判定、編集の決まり、ぼかしの式、CPU の参照用マスク）
src/YMM4AreaCut/       プラグイン本体（AreaCut.Core のソースも取り込んで1つのDLLにする）
tests/AreaCut.Tests/   計算部分のテスト（見本画像の作成も）
tools/                 配布用ファイルの作成（pack.ps1）、見本画像を並べる補助（combine_samples.py）
dist/                  配布物（.ymme）に入れる README.txt
```

- 消す量は、領域の形（1つずつ `FillMode.Winding` で塗った白のマスク。重なりは和）を GaussianBlur でぼかし、ColorMatrix で付け直して作ります（内側：clamp(2·blur(m, w/2) − 1)、外側：clamp(2·blur(m, w/2))、両側：blur(m, w/4)。w はぼかしの幅）。
- 領域反転は Flood を入力の範囲で切り取り、マスクを `DestinationOut` で抜いて 1 − m にします。最後に強さを掛け、入力から `DestinationOut` で抜きます。自作のシェーダーは使っていません。
- 計算部分の式は `src/AreaCut.Core/MaskShaping.cs`、CPU で同じ処理をする参照用は `ReferenceMask.cs` です。

### ビルド方法

1. `Directory.Build.props.sample` を `Directory.Build.props` にコピーし、YMM4 のフォルダを書きます（末尾の `\` を忘れずに）。`-p:YMM4DirPath="C:\YMM4\"` で渡しても構いません。
2. ビルドします。

   ```
   dotnet build src/YMM4AreaCut/YMM4AreaCut.csproj -c Release
   ```

3. `src/YMM4AreaCut/bin/Release/net10.0-windows/YMM4AreaCut.dll` ができます。

画面は XAML ファイルを使わずコードで作っており、WPF の DLL は YMM4 のフォルダから直接参照しています。そのため Windows 以外（Linux など）でも配布用の DLL を作れます（必要なのは .NET 10 SDK と YMM4 のフォルダの DLL だけです）。NuGet のパッケージは使っていません。

### テスト

```
dotnet run --project tests/AreaCut.Tests -c Release
```

YMM4 に依存しない計算部分（`AreaCut.Core`）のテストです。`-- --samples <出力フォルダ>` で、消し方ごとの見本画像（PNG）を作ります。`tools/combine_samples.py`（Python と Pillow が必要）で1枚に並べられます。

### 配布用ファイルの作り方

Windows の PowerShell で、リポジトリのトップから実行します。

```
powershell -ExecutionPolicy Bypass -File tools\pack.ps1
```

`artifacts/YMM4AreaCut.ymme` ができます。中身は `YMM4AreaCut/` フォルダに、`YMM4AreaCut.dll`・`README.txt`（`dist/README.txt`）・`LICENSE.txt`（`LICENSE`）・`THIRD-PARTY-NOTICES.txt`（`THIRD-PARTY-NOTICES.md`）を入れたものです。ファイル名にバージョンを入れないでください（インストール先のフォルダ名になります）。
