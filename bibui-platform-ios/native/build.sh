#!/usr/bin/env bash
# Builds the FreeType and HarfBuzz static libraries that bibui's text needs on
# iOS, as xcframeworks for devices (arm64) and the simulator (arm64, x86_64),
# with Xcode's clang. On a Mac only:
#
#   bibui-platform-ios/native/build.sh
#
# Takes the releases pinned for the browser (bibui-platform-browser/native/
# versions.env), checks their SHA-256, and builds them with the same module
# list (its ftmodule.h). Writes lib/libfreetype.xcframework and
# lib/libharfbuzz.xcframework (git-ignored), which
# buildTransitive/Bibui.Platform.iOS.targets links into the app.
set -euo pipefail
if [[ $(uname) != Darwin ]]; then echo "native/build.sh builds for iOS with Xcode: run it on a Mac." >&2; exit 1; fi
here=$(cd "$(dirname "$0")" && pwd)
browser="$here/../../bibui-platform-browser/native"
. "$browser/versions.env"
min=15.0
src="$here/obj/src"; obj="$here/obj/o"; out="$here/lib"
mkdir -p "$here/obj/download" "$src" "$obj" "$out"
fetch() { # url sha256 -> path of the verified tarball
  local file="$here/obj/download/$(basename "$1")"
  if [[ ! -f $file ]] || ! echo "$2  $file" | shasum -a 256 -c --status; then
    curl -fsSL --retry 3 -o "$file.part" "$1"
    if ! echo "$2  $file.part" | shasum -a 256 -c --status; then
      echo "SHA-256 of $1 is $(shasum -a 256 "$file.part" | cut -d' ' -f1), not $2" >&2
      rm -f "$file.part"; exit 1
    fi
    mv "$file.part" "$file"
  fi
  echo "$file"
}
ft_tar=$(fetch "$FREETYPE_URL" "$FREETYPE_SHA256")
hb_tar=$(fetch "$HARFBUZZ_URL" "$HARFBUZZ_SHA256")
rm -rf "${src:?}"/*
tar -xJf "$ft_tar" -C "$src"
tar -xJf "$hb_tar" -C "$src"
ft="$src/freetype-$FREETYPE_VERSION"; hb="$src/harfbuzz-$HARFBUZZ_VERSION"

# FreeType with only what bibui's text uses, as the browser's: TrueType
# outlines, the autofitter, the smooth rasterizer, and the base with
# multiple-masters and gzip.
ftdefs=(-DFT2_BUILD_LIBRARY "-DFT_CONFIG_MODULES_H=<ftmodule.h>" -I"$browser" -I"$ft/include")
ftsrc=(base/ftsystem.c base/ftinit.c base/ftdebug.c base/ftbase.c base/ftbitmap.c base/ftglyph.c
       base/ftbbox.c base/ftmm.c gzip/ftgzip.c
       truetype/truetype.c sfnt/sfnt.c smooth/smooth.c autofit/autofit.c psnames/psnames.c)

# One slice: an SDK and an architecture, into obj/<sdk>-<arch>/lib{freetype,harfbuzz}.a.
slice() { # sdk arch version-flag
  local sdk=$1 arch=$2 vmin=$3 dir="$obj/$1-$2"
  rm -rf "$dir"; mkdir -p "$dir"
  local flags=(-arch "$arch" -isysroot "$(xcrun --sdk "$sdk" --show-sdk-path)" "$vmin" -O2 -fPIC
               "-ffile-prefix-map=$src=/_/src" "-ffile-prefix-map=$here=/_/native")
  for s in "${ftsrc[@]}"; do
    xcrun --sdk "$sdk" clang "${flags[@]}" "${ftdefs[@]}" -c "$ft/src/$s" -o "$dir/ft_$(basename "$s" .c).o"
  done
  # HarfBuzz as one translation unit, single-threaded, no C++ exceptions or RTTI.
  xcrun --sdk "$sdk" clang++ "${flags[@]}" -std=c++11 -fno-exceptions -fno-rtti -fno-threadsafe-statics -DHB_NO_MT \
    -c "$hb/src/harfbuzz.cc" -o "$dir/hb.o"
  (cd "$dir" && xcrun libtool -static -no_warning_for_no_symbols -o libfreetype.a ft_*.o \
             && xcrun libtool -static -no_warning_for_no_symbols -o libharfbuzz.a hb.o)
}
slice iphoneos arm64 "-miphoneos-version-min=$min"
slice iphonesimulator arm64 "-mios-simulator-version-min=$min"
slice iphonesimulator x86_64 "-mios-simulator-version-min=$min"

rm -rf "${out:?}"/*
for lib in libfreetype libharfbuzz; do
  mkdir -p "$obj/sim"
  lipo -create "$obj/iphonesimulator-arm64/$lib.a" "$obj/iphonesimulator-x86_64/$lib.a" -output "$obj/sim/$lib.a"
  xcodebuild -create-xcframework -library "$obj/iphoneos-arm64/$lib.a" -library "$obj/sim/$lib.a" \
    -output "$out/$lib.xcframework" >/dev/null
done
# The licences travel with the libraries.
cp "$ft/docs/FTL.TXT" "$out/FreeType-FTL.txt"
cp "$hb/COPYING" "$out/HarfBuzz-COPYING.txt"
echo "built $out/libfreetype.xcframework and $out/libharfbuzz.xcframework"
