# Art and sound credits

Every shipped binary asset, where it came from and under what licence. Each
licence was read on the source page before the file was added (October 2026).
CC0 needs no attribution; we credit the authors anyway.

`tools/fetch_art.sh` downloads all of them again (with a neutral
User-Agent); `tools/make_hdri.py` and `tools/make_sounds.py` rebuild the
processed files from the originals.

## Wood (Poly Haven, CC0 1.0)

Licence: https://polyhaven.com/license ("Our assets are all licensed as CC0").
2K JPG maps: `diff`, `nor_gl`, `rough`, in `Resources/Carrom/Art/Wood/`.

| Asset | Use | Source | Author |
|---|---|---|---|
| white_maple_veneer (1.0 m tile) | playing surface (markings painted on top from `Params`) | https://polyhaven.com/a/white_maple_veneer | Jenelle van Heerden |
| dark_wood (2.0 m tile) | frame; and the table under the board, cut into planks (each a different stretch of the scan, let out to a 2.3 m tile) | https://polyhaven.com/a/dark_wood | Dimitrios Savva (photography), Rico Cilliers (tiling), Dario Barresi (baking) |
| wood_table_worn (0.55 m tile) | the rustic frame option (`FrameWood.Worn`) | https://polyhaven.com/a/wood_table_worn | Dimitrios Savva (photography), Rico Cilliers (processing) |

Files: `https://dl.polyhaven.org/file/ph-assets/Textures/jpg/2k/<id>/<id>_<map>_2k.jpg`.
The `rough` maps are turned into URP metallic/smoothness maps at import
(`Editor/ArtImportRules.cs`); the JPGs themselves are unmodified.

## Environment (Poly Haven, CC0 1.0)

| Asset | Use | Source | Author |
|---|---|---|---|
| wooden_lounge (1K HDR) | reflections on lacquer, coins and strikers | https://polyhaven.com/a/wooden_lounge | Greg Zaal |

File: https://dl.polyhaven.org/file/ph-assets/HDRIs/hdr/1k/wooden_lounge_1k.hdr,
with its luminance clamped to 24 by `tools/make_hdri.py` (the ceiling
downlights otherwise sparkle on every coin) and saved as
`Resources/Carrom/Art/Env/wooden_lounge_1k.hdr`.

## Sound (CC0 1.0)

One-shots cut, high-passed and normalised by `tools/make_sounds.py` into
`Resources/Carrom/Audio/`. Freesound files are the public HQ previews of the
CC0 originals.

| Clip(s) | Source | Author | Licence |
|---|---|---|---|
| coin_hit_1, coin_hit_2 | "wooden crokinole disc piece sliding and clashing", https://freesound.org/people/5ro4/sounds/701280/ | 5ro4 | CC0 1.0 |
| coin_hit_3, coin_hit_4, striker_hit_2 | "Chess Pieces Drop", https://freesound.org/people/IENBA/sounds/755250/ | IENBA | CC0 1.0 |
| striker_hit_1 | "billiard ball clack", https://freesound.org/people/Za-Games/sounds/539854/ | Za-Games | CC0 1.0 |
| cushion_1, cushion_2 | "Board game taps and clatter", https://freesound.org/people/taure/sounds/569788/ | taure | CC0 1.0 |
| pocket | "B_1 pool ball falling", https://freesound.org/people/Yarmonics/sounds/441857/ | Yarmonics | CC0 1.0 |
| tap | "User Interface Elegant Wooden Confirmation Sound", https://freesound.org/people/qubodup/sounds/822568/ | qubodup | CC0 1.0 |
| turn | `select_001.ogg` from Interface Sounds, https://kenney.nl/assets/interface-sounds | Kenney | CC0 1.0 (License.txt in the pack) |

The queen's chime, the foul and the win jingle are synthesised in
`Game/Services/SoundBank.cs`, which also synthesises a fallback for any
clip that is missing.

## Generated in code (no licence needed)

Board markings, coin and striker faces (albedo, normal and gloss maps),
pocket floors, the table vignette and every effect sprite are painted at
run time by `Game/Art/ProceduralTextures.cs`; meshes (frame, pockets,
pieces, table planks) by `Game/Art/ProceduralMeshes.cs`.
