#!/bin/bash
# Makes the Noto Sans KR files of the apps and the web from the variable font of google/fonts:
# five weights, every modern Hangul syllable and the Jamo, no Hanja (which the system draws).
#   scripts/subset-noto.sh <NotoSansKR[wght].ttf> <output folder>      needs fonttools and brotli
set -euo pipefail
full="$1"; out="$2"; mkdir -p "$out"; tmp=$(mktemp -d); trap 'rm -rf -- "$tmp"' EXIT
unicodes='U+0020-007E,U+00A0-00FF,U+1100-11FF,U+2010-2027,U+2030,U+2032-2033,U+203B,U+20A9,U+2190-2193,U+3000-3003,U+3008-3011,U+3014-3015,U+3131-318E,U+A960-A97C,U+AC00-D7A3,U+D7B0-D7FB,U+FF01-FF5E'
for weight in 400:Regular 500:Medium 600:SemiBold 700:Bold 800:ExtraBold; do
  name=${weight#*:}
  fonttools varLib.instancer "$full" wght="${weight%%:*}" --update-name-table -q -o "$tmp/$name.ttf"
  pyftsubset "$tmp/$name.ttf" --unicodes="$unicodes" --layout-features='*' --name-IDs='*' --notdef-outline --output-file="$out/NotoSansKR-$name.ttf"
  pyftsubset "$tmp/$name.ttf" --unicodes="$unicodes" --layout-features='*' --name-IDs='*' --flavor=woff2 --output-file="$out/NotoSansKR-$name.woff2"
done
