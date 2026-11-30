#!/usr/bin/env bash
# Build the x86 Mono runtime (libmono-2.0-x86.dll) of the pinned Wine Mono
# 11.3.0 with wine/wine-mono-iinspectable.patch, as Wine Mono's own build does
# (mono.make), for scripts/package-wine-clr.py. See docs/wine-clr.md.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
output=${1:-"$root/build/wine-clr"}
mkdir -p "$output"
output=$(cd "$output" && pwd)
version=11.3.0
source_sha=9f4f03285fbeed484980efbb1eba1c19069244aea401d2ff1585e3990782edf7
# The toolchain Wine Mono 11.3.0 pins (llvm.make), in its macOS build.
mingw_version=20260616
mingw_sha=2cab02a2e964bd4aae981150a45985d07c657cfa8d244959eb9e2dcc5eedd7b1
work="$root/local/wine-mono-build"
downloads="$root/local/wine-mono"
mkdir -p "$work" "$downloads"
if command -v sha256sum > /dev/null; then sum=(sha256sum); else sum=(shasum -a 256); fi
fetch() {
  local url=$1 file=$2 sha=$3
  if [[ ! -f "$file" ]]; then
    curl -fL -o "$file.part" "$url"
    mv "$file.part" "$file"
  fi
  echo "$sha  $file" | "${sum[@]}" -c -
}
archive="$downloads/wine-mono-$version-src.tar.xz"
fetch "https://dl.winehq.org/wine/wine-mono/$version/wine-mono-$version-src.tar.xz" "$archive" "$source_sha"
case $(uname) in
  Darwin) mingw_name="llvm-mingw-$mingw_version-ucrt-macos-universal" ;;
  *) mingw_name="llvm-mingw-$mingw_version-ucrt-ubuntu-22.04-$(uname -m)"
     mingw_sha= ;;
esac
mingw_archive="$downloads/$mingw_name.tar.xz"
mingw_url="https://github.com/mstorsjo/llvm-mingw/releases/download/$mingw_version/$mingw_name.tar.xz"
if [[ -n $mingw_sha ]]; then
  fetch "$mingw_url" "$mingw_archive" "$mingw_sha"
elif [[ ! -f "$mingw_archive" ]]; then
  # Off macOS the source archive bundles this toolchain; extract it from there.
  tar -xJf "$archive" -C "$work" "wine-mono-$version/$mingw_name"
fi
source="$work/wine-mono-$version"
rm -rf "$source" "$work/build-x86"
# The runtime needs only Mono's own sources and Wine Mono's build files.
tar -xJf "$archive" -C "$work" \
  --exclude="wine-mono-$version/mono/external/*" --exclude="wine-mono-$version/mono/mcs/*" \
  --exclude="wine-mono-$version/llvm-mingw-*" --exclude="wine-mono-$version/wpf/*" \
  --exclude="wine-mono-$version/winforms*" --exclude="wine-mono-$version/SDL3/*" \
  --exclude="wine-mono-$version/FNA/*" --exclude="wine-mono-$version/monolite/*"
patch -d "$source" -p1 < "$root/wine/wine-mono-iinspectable.patch"
if [[ -f "$mingw_archive" && ! -d "$work/$mingw_name" ]]; then tar -xJf "$mingw_archive" -C "$work"; fi
toolchain="$work/$mingw_name/bin"
[[ -d $toolchain ]] || toolchain="$work/wine-mono-$version/$mingw_name/bin"
if [[ $(uname) == Darwin ]]; then
  export PATH="$(brew --prefix libtool)/libexec/gnubin:$PATH"
fi
export PATH="$toolchain:$PATH"
(cd "$source/mono" && NOCONFIGURE=1 ./autogen.sh > "$work/autogen.log" 2>&1 || true)
[[ -x "$source/mono/configure" ]] || { cat "$work/autogen.log"; exit 1; }
build="$work/build-x86"
mkdir -p "$build"
(cd "$build" && CFLAGS="-g -O2" CXXFLAGS="-g -O2" "$source/mono/configure" --prefix="$build/install" \
  --build="$("$source/mono/config.guess")" --target=i686-w64-mingw32 --host=i686-w64-mingw32 \
  --with-tls=none --disable-mcs-build --enable-win32-dllmain=yes --with-libgc-threads=win32 \
  PKG_CONFIG=false mono_cv_clang=no --disable-boehm mono_feature_disable_cleanup=yes > "$work/configure.log" 2>&1) ||
  { tail -40 "$work/configure.log"; exit 1; }
sed -i.orig -e 's/-lgcc_s//' "$build/libtool"
jobs=$(getconf _NPROCESSORS_ONLN 2>/dev/null || echo 4)
for dir in eglib utils sgen culture zlib metadata; do
  WINEPREFIX=/dev/null make -C "$build/mono/$dir" -j"$jobs"
done
WINEPREFIX=/dev/null make -C "$build/mono/mini" built_sources -j"$jobs"
WINEPREFIX=/dev/null make -C "$build/mono/mini" libmonosgen-2.0.la -j"$jobs"
target="$output/libmono-2.0-x86.dll"
cp "$build/mono/mini/.libs/libmonosgen-2.0.dll" "$target"
i686-w64-mingw32-strip "$target"
sh "$source/tools/mark-wine-builtin.sh" "$target"
cp "$root/wine/wine-mono-iinspectable.patch" "$output/wine-mono-iinspectable.patch"
echo "$source_sha" > "$output/wine-mono-source.sha256"
"${sum[@]}" "$target"
