手作りのテスト用サンプルを置くフォルダ。
- *.heic: HEIC 変換のテストに使う（無ければそのテストは省略）
- media/: 動画・音声のテスト用（clip.mp4 = 320x240 mpeg4 + aac 2秒、clip-flac.mkv = 同じ映像 + flac、silent.mp4 = 音声なし 1秒、tone.wav = 440Hz 2秒、long.mp4 = 160x120 60秒）。アプリ同梱の ffmpeg は lavfi と mpeg4 エンコーダーを含まないため、フル版 ffmpeg の testsrc / sine で一度だけ作ってファイルで置いている
