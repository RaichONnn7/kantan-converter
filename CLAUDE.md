# かんたんこんばーたん（KantanConverter）

ネット接続なしで動く、Windows 向けの軽量ファイル変換アプリ。
ファイルをドロップすると変換候補が出て、複数ファイルを一括で変換できる。
一般ユーザーへの配布を前提とする。

## 技術スタック（変更しないこと）
- C# / WPF / .NET 10（MVVM。CommunityToolkit.Mvvm 使用可）
- ターゲット: net10.0-windows10.0.19041.0（Windows.Data.Pdf を使うため）
- PDF の描画（プレビュー・PDF→画像）: Windows.Data.Pdf（Windows 標準）
- PDF の操作（結合・分割・回転・削除・ページ番号・透かし・画像→PDF・圧縮）: PDFsharp 6.x（MIT）
- 画像の変換（PNG/JPG/WebP/BMP/HEIC）: Magick.NET（Q8, x64）
- 動画・音声: FFmpeg の LGPL ビルドを tools/ffmpeg/ffmpeg.exe に置き、別プロセスで呼ぶ
- テスト: xUnit

## ライセンス方針（厳守）
- GPL / AGPL のライブラリやバイナリは使わない（Ghostscript、MuPDF、GPL 版 FFmpeg、x264 など）
- NuGet パッケージを追加する前に、ライセンスを報告して了承を得る
- 同梱するサードパーティのライセンス文は licenses/ にまとめる
- ffmpeg.exe はユーザーが手動で置く。Claude はダウンロードしない

## ソリューション構成
- src/KantanConverter.Core/ … 変換処理・形式判定・ジョブ管理（WPF に依存しない）
- src/KantanConverter.App/ … WPF の画面（MVVM）
- tests/KantanConverter.Tests/ … Core のテスト
- tools/ffmpeg/ … ffmpeg.exe（git の管理対象外）
- licenses/ … サードパーティのライセンス文

## 設計の要点
- 各変換は IConverter を実装する（入力の種類・出力形式・オプション・出力方式 Combine/Individual）
- ConverterRegistry が「入力の種類 → 使える変換の一覧」を返す。画面の候補はこれを引くだけにする
- 形式は拡張子ではなく、ファイル先頭のバイト列で判定する（Image/Pdf/Video/Audio/Unknown）
- ドロップされたファイルは種類ごとにグループ分けして候補を出す。画像と PDF が混ざっていれば「すべてを1つの PDF にまとめる」も出す
- 「まとめる」と「個別に」の違いを UI ではっきり見せる
- 画像→PDF とページ編成は、同じ PageList モデルと同じ画面で扱う（1ページの材料は画像か「PDF＋ページ番号」で、回転角を持つ）
- サムネイルは低解像度で、見えている分だけ描画する
- 一括処理：1件ごとのステータスと進捗、全体のキャンセル、失敗しても続行、最後に成功数・失敗数と失敗の理由を表示
- 同時に処理する数：画像はコア数に応じて並行、FFmpeg は最大2本

## 出力のルール（厳守）
- 元のファイルは絶対に上書きしない
- 既定の出力先は元と同じフォルダ。同じ名前があれば「名前 (1).ext」にする
- 設定は %AppData%\KantanConverter\settings.json に保存する

## 対応する変換
- 画像: PNG/JPG/WebP/BMP の相互変換、HEIC→JPG/PNG、GIF→PNG/JPG/WebP/BMP（アニメーション GIF は1コマ目のみ。その旨を表示）、PDF 化（まとめる/個別）
- PDF: 画像化、結合、分割、ページ削除、回転、並べ替え、圧縮、ページ番号、透かし
- 動画: mp3、m4a（再エンコードなし）、GIF
- アニメーション GIF→MP4（段階4。x264 は GPL のため使わない。LGPL ビルドで使える H.264 エンコーダー（h264_mf など）を段階4で確認する）
- 音声: mp3 / wav / m4a の相互変換

## 既定値（設定画面で変更可能にする）
- mp3 192kbps / JPG 品質 90 / PDF→画像 150dpi / 画像→PDF は画像の大きさのまま（A4 はオプション）/ GIF は幅 480px・10fps
- PDF 圧縮は埋め込み画像を縮小・再圧縮する方式（文字だけの PDF は効果が小さいと UI に明記する）

## UI
- 日本語表示。文字列は .resx にまとめ、英語を後から足せるようにする
- ホーム画面：大きなドロップエリア → 候補カード → 実行 → 進捗一覧
- シンプルで親しみやすく、ボタンは大きめにする

## コーディング規約
- nullable を有効にし、警告ゼロを保つ
- 時間のかかる処理は async にし、UI を止めない
- Core に WPF の型を持ち込まない
- 例外は握りつぶさず、分かりやすい日本語のメッセージにして返す
- 変換処理を追加したらテストも追加する（サンプルは tests/samples/）

## 作業の進め方
- 各段階では、実装の前に計画を示し、了承を得てから実装する
- 段階の終わりに dotnet build と dotnet test が通ることを確認し、短く報告する
- 決めごとを変えたいときは、勝手に変えずに相談する

## 段階
1. Core の土台：ソリューション作成、形式判定、IConverter/Registry、出力ファイル名の決定、Magick.NET による画像変換、各テスト
2. ホーム画面：ドロップ → 候補 → 一括処理 → 進捗一覧
3. ページ編成画面：画像→PDF、PDF の結合、回転・並べ替え・削除、プレビュー
4. FFmpeg 連携：mp3 / m4a / GIF / 音声の相互変換
5. 残りの機能：PDF の圧縮・ページ番号・透かし・分割、PDF→画像、設定画面
6. 配布の準備：自己完結型の publish、Inno Setup のインストーラー、ライセンス情報の画面
