#!/usr/bin/env bash
# Builds a small LGPL ffmpeg.exe for KantanConverter (Windows x64), cross-compiled on Ubuntu with mingw-w64.
# Run by .github/workflows/ffmpeg.yml. Output: out/ffmpeg.exe, out/BUILDINFO.txt, out/*LICENSE.txt
#
# What the app needs from ffmpeg:
#   read:  any audio / video (all built-in decoders and demuxers, plus dav1d for AV1)
#   write: mp3 (libmp3lame), m4a (aac or stream copy, ipod muxer), wav (pcm_s16le), gif, mp4 (h264_mf)
#   filters used by the app: fps, scale, split, palettegen, paletteuse, format
# Everything else (other encoders/muxers, network, devices, hw decoding, ffplay/ffprobe) is left out.
# No GPL or nonfree parts: x264/x265 and --enable-gpl / --enable-nonfree are never used.
set -euo pipefail

FFMPEG_TAG=n9.1
LAME_VERSION=3.100
LAME_SHA256=ddfe36cab873794038ae2c1210557ad34857a4b6bdc515785d1da9e175b1da1e
DAV1D_TAG=1.5.5
ZLIB_TAG=v1.3.2

HOST=x86_64-w64-mingw32
ROOT=$(pwd)
SRC=$ROOT/src
PREFIX=$ROOT/prefix
OUT=$ROOT/out
JOBS=$(nproc)
mkdir -p "$SRC" "$PREFIX" "$OUT"
export PKG_CONFIG_PATH=$PREFIX/lib/pkgconfig
export PKG_CONFIG_LIBDIR=$PREFIX/lib/pkgconfig

# ---- zlib (zlib license): compressed data inside mov/mp4/png ----
git clone --depth 1 --branch "$ZLIB_TAG" https://github.com/madler/zlib "$SRC/zlib"
make -C "$SRC/zlib" -f win32/Makefile.gcc PREFIX=$HOST- -j"$JOBS" libz.a
make -C "$SRC/zlib" -f win32/Makefile.gcc PREFIX=$HOST- \
  BINARY_PATH="$PREFIX/bin" INCLUDE_PATH="$PREFIX/include" LIBRARY_PATH="$PREFIX/lib" SHARED_MODE=0 install

# ---- LAME (LGPL): mp3 encoder ----
curl -fL --retry 5 -o "$SRC/lame.tar.gz" \
  "https://downloads.sourceforge.net/project/lame/lame/$LAME_VERSION/lame-$LAME_VERSION.tar.gz"
echo "$LAME_SHA256  $SRC/lame.tar.gz" | sha256sum -c -
tar -xzf "$SRC/lame.tar.gz" -C "$SRC"
( cd "$SRC/lame-$LAME_VERSION"
  ./configure --host=$HOST --prefix="$PREFIX" --disable-shared --enable-static --disable-frontend --disable-decoder
  make -j"$JOBS" && make install )

# ---- dav1d (BSD-2): AV1 decoder (ffmpeg's own AV1 decoder needs hardware) ----
git clone --depth 1 --branch "$DAV1D_TAG" https://code.videolan.org/videolan/dav1d.git "$SRC/dav1d"
( cd "$SRC/dav1d"
  meson setup build --cross-file package/crossfiles/x86_64-w64-mingw32.meson --prefix="$PREFIX" --libdir=lib \
    --buildtype=release --default-library=static -Denable_tools=false -Denable_tests=false
  ninja -C build install )

# ---- FFmpeg (LGPL v3 build) ----
git clone --depth 1 --branch "$FFMPEG_TAG" https://github.com/FFmpeg/FFmpeg "$SRC/ffmpeg"
cd "$SRC/ffmpeg"
CONFIGURE=(
  --prefix="$PREFIX/ffmpeg"
  --target-os=mingw32 --arch=x86_64 --cross-prefix=$HOST- --enable-cross-compile
  --pkg-config=pkg-config --pkg-config-flags=--static
  --extra-cflags="-I$PREFIX/include" --extra-ldflags="-L$PREFIX/lib -static"
  --extra-version=kantan
  --enable-version3 --enable-static --disable-shared
  --disable-autodetect --enable-w32threads
  --disable-debug --disable-doc --disable-ffplay --disable-ffprobe
  --disable-network --disable-devices --disable-hwaccels
  --disable-encoders --enable-encoder=libmp3lame,aac,pcm_s16le,gif,h264_mf
  --disable-muxers --enable-muxer=mp3,ipod,wav,gif,mp4
  --disable-filters
  --enable-filter=fps,scale,split,palettegen,paletteuse,format,aformat,aresample,anull,null,hflip,vflip,transpose,trim,atrim
  --disable-protocols --enable-protocol=file,pipe
  --enable-zlib --enable-libmp3lame --enable-libdav1d --enable-mediafoundation
)
./configure "${CONFIGURE[@]}" || { tail -n 80 ffbuild/config.log; exit 1; }
make -j"$JOBS"
$HOST-strip -o "$OUT/ffmpeg.exe" ffmpeg.exe
cp COPYING.LGPLv3 "$OUT/LICENSE.txt"
# licenses of the libraries linked into ffmpeg.exe
cp "$SRC/lame-$LAME_VERSION/COPYING" "$OUT/LAME-LICENSE.txt"
cp "$SRC/dav1d/COPYING" "$OUT/dav1d-LICENSE.txt"
cp "$SRC/zlib/LICENSE" "$OUT/zlib-LICENSE.txt"

# the app refuses GPL / nonfree builds: make sure this one says so
grep -q -- '--enable-gpl\|--enable-nonfree' <<<"$(grep FFMPEG_CONFIGURATION config.h)" && { echo "GPL/nonfree in build!"; exit 1; }

{
  echo "KantanConverter ffmpeg build"
  echo "built:   $(date -u +%Y-%m-%dT%H:%MZ) on GitHub Actions (${GITHUB_REPOSITORY:-local}, run ${GITHUB_RUN_ID:-none})"
  echo "script:  tools/ffmpeg-build/build.sh"
  echo
  echo "sources:"
  echo "  FFmpeg $FFMPEG_TAG  https://github.com/FFmpeg/FFmpeg (commit $(git rev-parse HEAD))"
  echo "  LAME $LAME_VERSION  https://sourceforge.net/projects/lame/  sha256 $LAME_SHA256"
  echo "  dav1d $DAV1D_TAG  https://code.videolan.org/videolan/dav1d"
  echo "  zlib $ZLIB_TAG  https://github.com/madler/zlib"
  echo
  echo "configure: ${CONFIGURE[*]}"
  echo
  echo "sha256: $(sha256sum "$OUT/ffmpeg.exe" | cut -d' ' -f1)"
  echo "size:   $(stat -c %s "$OUT/ffmpeg.exe") bytes"
} > "$OUT/BUILDINFO.txt"
cat "$OUT/BUILDINFO.txt"
