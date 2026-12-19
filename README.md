# かんたんこんばーたん

ネットにつながずに使える、Windows 用の軽量ファイル変換アプリです。
ファイルをドロップすると変換の候補が出て、複数のファイルをまとめて変換できます。

## ダウンロード

[Releases](https://github.com/RaichONnn7/kantan-converter/releases) に、インストーラー形式と zip 形式があります。どちらか一方をダウンロードしてください。

- **インストーラー形式**（`KantanConverter-Setup-<版>.exe`、約 23MB）
  実行するとインストールされ、スタートメニューから起動できます。管理者権限は不要です。
  このアプリに必要な .NET 10 デスクトップランタイムが入っていない PC では、Microsoft 公式のランタイム（約 60MB）を自動でダウンロードして入れます（このときだけ管理者の確認が出ます）。
- **zip 形式**（`KantanConverter_<版>_win-x64.zip`、約 90MB）
  好きな場所に展開して `KantanConverter.exe` を起動するだけで使えます。.NET も含まれているので、ほかに入れるものはありません。

- 対応 OS: Windows 10 (2004 以降) / Windows 11、64 ビット
- コード署名をしていないため、初回起動時に「Windows によって PC が保護されました」と出ることがあります。
  「詳細情報」→「実行」で起動できます。

## できること

| 種類 | 変換 |
|---|---|
| 画像 | PNG / JPG / WebP / BMP の相互変換、HEIC → JPG / PNG、GIF → 静止画、PDF にする（まとめる / 1枚ずつ。まとめるときは 1ページに 1・2・4・6・9 枚を並べられる） |
| PDF | 画像にする、結合、分割、ページの削除・回転・並べ替え、圧縮、ページ番号、透かし |
| 動画 | MP3 / M4A（音声の取り出し）、GIF アニメ |
| 音声 | MP3 / WAV / M4A の相互変換（FLAC / OGG も読み込み可） |
| GIF アニメ | MP4 |

- 元のファイルは上書きしません。同じ名前があれば「名前 (1)」のように別の名前で保存します。
- 形式が変わらない変換は、名前に `_comp`（圧縮）、`_pagenum`（ページ番号）、`_watermark`（透かし）、`_edit`（ページ編集）を付けます。
- 画質やビットレートなどの既定値は右上の「設定」で変えられます。変換ごとに、カードの下のオプションで今回だけ変えることもできます。
- 設定は `%AppData%\KantanConverter\settings.json` に保存されます。

## ビルド

.NET 10 SDK が必要です。

```
dotnet build
dotnet test
```

動画・音声の変換には FFmpeg の LGPL ビルドが必要です。GitHub Actions の「ffmpeg」ワークフロー（`tools/ffmpeg-build/build.sh`）で、このアプリが使う部品だけを入れた ffmpeg.exe（約23MB）を作れます。成果物 `ffmpeg-win64-lgpl` の中身を `tools\ffmpeg\` に置いてください（git には含めていません）。

配布用のフォルダは次で作れます（`artifacts\publish\win-x64` に出力）。

```
dotnet publish src\KantanConverter.App -p:PublishProfile=win-x64
```

Inno Setup 6 があれば、`tools\make_release.ps1` でインストーラーと zip を両方作れます。

## 使っているソフトウェア

FFmpeg（LGPL 3.0。LAME・dav1d・zlib を含む）、Magick.NET / ImageMagick（Apache 2.0 ほか）、PDFsharp（MIT）、CommunityToolkit.Mvvm（MIT）、.NET（MIT）。
ライセンスの全文は [licenses](licenses) フォルダと、アプリの「設定」→「このアプリについて」にあります。
