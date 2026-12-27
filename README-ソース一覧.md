# 領域切り抜き（YMM4AreaCut）ソース一覧

- 版：**v1.2.0**（2026-12-24。領域の選択（ドラッグで移動・Ctrl+D で複製・Delete で削除・Shift＋クリックで複数）と「領域の編集」のボタン、「領域の編集」の Delete で点を消す。2回目（同日）：YMM4 がマウスを離したときにキャンバスからフォーカスを取り上げるため Delete・Ctrl+D が効かなかったのを直し、点線のアイコンが見えなかったのを直した。2026-12-28 に YMM4 v4.58.0.0 上で確認済み。v1.1.0 は 2026-12-23 に確認済み。残りは GitHub の Release）
- この `claude/source/YMM4AreaCut/` 以下は、いちばん新しい版のソースです。フォルダの形はリポジトリと同じです（ここがリポジトリの一番上）。
- 仕様書：Claude Docs「領域切り抜き（YMM4）仕様書（たたき台）」
- ビルド：`Directory.Build.props.sample` を `Directory.Build.props` にコピーして YMM4 のフォルダを書くか、`-p:YMM4DirPath=<フォルダ>/` を付けて `dotnet build src/YMM4AreaCut/YMM4AreaCut.csproj -c Release`（YMM4 のフォルダがなければエラー）。YMM4 v4.58.0.0（Lite）の DLL を参照し、.NET 11 SDK（11.0.100）でビルド。.NET の版は `build/Common.props` の `AreaCutDotNetVersion` 1か所（今は 11.0）。XAML なしなので Linux でも配布用の DLL まで作れる。
- テスト：`dotnet run --project tests/AreaCut.Tests -c Release`（24 件）。見本画像は `-- --samples <フォルダ>` のあと `tools/combine_samples.py <フォルダ> <出力.png>`。
- `.ymme`：Windows では `tools/pack.ps1`（`artifacts/YMM4AreaCut.ymme`）。zip の中に `YMM4AreaCut/` フォルダを1つ挟み、DLL・README.txt・LICENSE.txt・THIRD-PARTY-NOTICES.txt を入れる。
- 入れていないもの：各自の設定（`Directory.Build.props`・`nuget.config`。どちらも `.gitignore` で除外）、bin・obj・.ymme、YMM4 の DLL。
- `dist/README.txt` と `tools/pack.ps1` は UTF-8 BOM 付き・CRLF（プロジェクトの写しは BOM が外れることがあるので、下のハッシュは手元のファイルのもの）。
- GitHub：`tebasaki-bsg/YMM4AreaCut`（ユーザーの指定。2026-11-30）。作品ID：nc519032。

| ファイル | 大きさ（バイト） | SHA-256 の先頭12文字 |
|---|---:|---|
| `.gitattributes` | 385 | `cce86c73e52e` |
| `build/Common.props` | 516 | `25b14b5c0055` |
| `.gitignore` | 376 | `97d63121e731` |
| `Directory.Build.props.sample` | 474 | `3cc93b49aa18` |
| `LICENSE` | 1065 | `ef29adbac208` |
| `README.md` | 14525 | `5ead32541ae0` |
| `THIRD-PARTY-NOTICES.md` | 1462 | `249008b396cf` |
| `YMM4AreaCut.slnx` | 279 | `a4aa16d4f2b7` |
| `dist/README.txt` | 7937 | `51e8ce803fe0` |
| `src/AreaCut.Core/AreaCut.Core.csproj` | 582 | `73c215040cdf` |
| `src/AreaCut.Core/EditRules.cs` | 4103 | `f1454779d536` |
| `src/AreaCut.Core/Geometry.cs` | 5972 | `9e81682fbab3` |
| `src/AreaCut.Core/MaskShaping.cs` | 1631 | `79510b600bc0` |
| `src/AreaCut.Core/RegionSelection.cs` | 4100 | `375f4daf407f` |
| `src/AreaCut.Core/ReferenceMask.cs` | 6391 | `988d63229116` |
| `src/YMM4AreaCut/AreaCanvas.cs` | 33814 | `df801d618685` |
| `src/YMM4AreaCut/AreaCutEffect.cs` | 6777 | `8294456365cd` |
| `src/YMM4AreaCut/AreaCutLog.cs` | 814 | `e3652a131622` |
| `src/YMM4AreaCut/AreaCutProcessor.cs` | 12372 | `894d89b51c8c` |
| `src/YMM4AreaCut/AreaEditor.cs` | 29268 | `7d232d15b8d9` |
| `src/YMM4AreaCut/CanvasImageLoader.cs` | 5286 | `7846e80675a9` |
| `src/YMM4AreaCut/YMM4AreaCut.csproj` | 3567 | `8b468c1f2883` |
| `tests/AreaCut.Tests/AreaCut.Tests.csproj` | 549 | `81d2a80a4b84` |
| `tests/AreaCut.Tests/Png.cs` | 1900 | `cc5b1e442f8b` |
| `tests/AreaCut.Tests/Program.cs` | 19799 | `5130f9bd3ad7` |
| `tests/AreaCut.Tests/Samples.cs` | 4261 | `c1c69af9def7` |
| `tools/combine_samples.py` | 1303 | `24e299fc49d9` |
| `tools/pack.ps1` | 2136 | `4445db42f946` |
