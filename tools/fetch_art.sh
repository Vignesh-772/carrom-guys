#!/usr/bin/env bash
# Downloads the CC0 source art the game ships, so every binary in
# unity/Assets/Carrom/Resources/Carrom/Art can be traced to its source and
# rebuilt. Licences were confirmed on each source page; see
# unity/Assets/Carrom/Art/CREDITS.md.
#
#   tools/fetch_art.sh            # wood maps + HDRI into Resources/Carrom/Art
#   tools/fetch_art.sh --sounds   # also the raw sound sources into $SRC (for tools/make_sounds.py)
#
# A neutral User-Agent, as Poly Haven's terms ask; nothing personal is sent.
set -euo pipefail
cd "$(dirname "$0")/.."
UA="carrom-guys-dev"
ART=unity/Assets/Carrom/Resources/Carrom/Art
SRC="${SRC:-build/art-src}"
mkdir -p "$ART/Wood" "$ART/Env" "$SRC"

get() { curl -sSfL -A "$UA" -o "$2" "$1"; echo "  $2"; }

echo "== Poly Haven wood maps (CC0, 2K)"
for id in white_maple_veneer dark_wood wood_table_worn; do
  for map in diff nor_gl rough; do
    get "https://dl.polyhaven.org/file/ph-assets/Textures/jpg/2k/$id/${id}_${map}_2k.jpg" "$ART/Wood/${id}_${map}_2k.jpg"
  done
done

echo "== Poly Haven HDRI wooden_lounge (CC0, 1K), clamped for mobile reflections"
get "https://dl.polyhaven.org/file/ph-assets/HDRIs/hdr/1k/wooden_lounge_1k.hdr" "$SRC/wooden_lounge_1k.hdr"
python3 tools/make_hdri.py "$SRC/wooden_lounge_1k.hdr" "$ART/Env/wooden_lounge_1k.hdr"

if [[ "${1:-}" == "--sounds" ]]; then
  echo "== Sound sources (CC0)"
  get https://cdn.freesound.org/previews/701/701280_1629501-hq.ogg "$SRC/fs_701280.ogg"
  get https://cdn.freesound.org/previews/822/822567_71257-hq.ogg "$SRC/fs_822567.ogg"
  get https://cdn.freesound.org/previews/822/822568_71257-hq.ogg "$SRC/fs_822568.ogg"
  get https://cdn.freesound.org/previews/441/441857_9109395-hq.ogg "$SRC/fs_441857.ogg"
  get https://cdn.freesound.org/previews/539/539854_12029332-hq.ogg "$SRC/fs_539854.ogg"
  get https://cdn.freesound.org/previews/755/755250_9616576-hq.ogg "$SRC/fs_755250.ogg"
  get https://cdn.freesound.org/previews/569/569788_2940947-hq.ogg "$SRC/fs_569788.ogg"
  get https://kenney.nl/media/pages/assets/interface-sounds/fa43c1dd4d-1677589452/kenney_interface-sounds.zip "$SRC/kenney_interface.zip"
  (cd "$SRC" && unzip -oq kenney_interface.zip -d kenney_interface)
  echo "now: python3 tools/make_sounds.py $SRC   (needs numpy, scipy, soundfile)"
fi
