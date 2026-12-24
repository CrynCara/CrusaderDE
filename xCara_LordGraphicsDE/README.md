# Lord Graphics

*Deutsch weiter unten.*

Graphics mod for **Stronghold Crusader: Definitive Edition**: lords, AI and your own, look different depending on where they come from.
Only graphics change; stats, behaviour, sounds and icons stay as they are.

| Who | What | Source |
|---|---|---|
| European lords: AI lords with lord graphics type 0 or 4 and, since 0.3.0, human players with a European lord | **Stronghold** buildings and units; low walls as a **wooden palisade** | built on your PC by the converter |
| Their land (since 0.2.0), also on the minimap (since 0.3.0) | **Stronghold land** in their territory: green fertile land, dry hay grassland, grey rocks and cliffs, Stronghold side faces, oak, pine, birch and shrubs instead of palms; a soft transition to the desert at the border | built on your PC by the converter |

Your own lord is the one chosen in the game options: Crusader (male, female), Scribe and Bessy count as European; Arabic and
Bedouin lords (male, female) keep the Crusader look.

**This download contains no artwork of Firefly Studios.** The Stronghold graphics are created from your own copies of
**Stronghold: Definitive Edition** and **Stronghold Crusader: Definitive Edition**. Without Stronghold DE the mod has no
effect. The only pictures in the download are 17 replacement plants for the cacti, made for this mod (see Credits).

## Requirements

- Stronghold Crusader: Definitive Edition 2.8.0.2 (build 24816905), BepInEx 5, Script Extender 2.14+, APIShared 0.102.6+
- Your own **Stronghold: Definitive Edition**, installed
- For the converter: Windows, **Python 3.11 or newer**, the packages in `Converter\requirements.txt`
  (UnityPy 1.25.4, Pillow, numpy)
- About **1 GB (2 GB with BC7)** of free disk space for the generated files; about **6 minutes (9 with BC7)** and up to 1.5 GB of memory to build them (measured on one PC)
- Optional, for BC7 textures: texconv from Microsoft DirectXTex (MIT licence). The converter downloads it on first use
  after asking (fixed release `may2026`, SHA-256 checked) into `Converter\tools`; nothing else is downloaded

## Installation

1. Copy the folder `xCara_LordGraphicsDE` to `BepInEx\plugins\`. It must contain `xCara_LordGraphicsDE.dll`,
   `info.json`, and `Converter\`.
2. Close the game and double click `Converter\convert.bat`. If Python packages are missing it asks before installing
   them with pip.
3. Start the game.

The converter finds both games through your Steam libraries. If it finds one of them nowhere, a double-clicked `convert.bat`
asks for the game folder (paste it, quotes are fine; Enter cancels). Otherwise, or from a command line:

```
convert.bat --crusader "<Crusader folder>" --stronghold "<Stronghold folder>" --output "<mod folder>\LordVariantPackages"
```

Options:

| Option | Meaning |
|---|---|
| `--only buildings units ground trees` | Build single parts only |
| `--bc7 ask\|yes\|no` | Also write BC7 textures `atlas.dds` next to the PNG files (default: ask). They need a quarter of the video memory. The plugin uses them for the ground and trees; APIShared uses them for the packages from its DDS support on (older APIShared versions keep using the PNG) |
| `--texconv <file>` | Use this `texconv.exe` instead of downloading it |
| `--cactus <folder>` | Other replacement pictures `0.png` … `16.png` for the cacti (default: `Converter\data\cactus`) |
| `--legacy-positions` | Place some unit and animation images like early private builds did (up to 32 px off); not needed |

The converter only reads the game files. It writes into the output folder (`LordVariantPackages`) and into the folders
`Ground` and `Trees` next to it; with `--bc7` also `Converter\tools`. Run it again after a game update. To remove a part,
delete its folder (`LordVariantPackages\Stronghold_Buildings`, `LordVariantPackages\Stronghold_Units`, `Ground`, `Trees`).
Version 0.1.x had the ground as the package `LordVariantPackages\Stronghold_Ground`; the converter deletes it when it
builds `Ground`, and the plugin ignores it as long as `Ground` is complete.

**Updating from 0.2.0 or 0.3.0 to 0.3.1:** run the converter once more, otherwise the thin dark lines between the ground tiles
stay. Ground and trees are enough: `convert.bat --only ground trees`.

Before the converter has run, the mod changes nothing and says so in the log.

## Settings

File `BepInEx\config\xcara.lordgraphics.cfg`:

| Section | Key | Default | Meaning |
|---|---|---|---|
| `General` | `Enabled` | `true` | Use the graphics of this mod |
| `Castle` | `LowWallsAsPalisade` | `true` | Low walls of European lords as a wooden palisade |
| `Castle` | `KeepUnitHeight` | `41` | Draw units on the wooden keep this many pixels higher (41 = wall height difference between the Stronghold and the Crusader keep; 0 = off) |
| `Castle` | `OwnWallLords` | (empty) | More custom lords with their own walls, names separated by commas (see "Own packages" below) |
| `Land` | `WholeMap` | `true` | Split the whole map by the nearest keep; the territories of European lords become Stronghold land, computed once per game. `false`: only the area around their buildings, following new buildings |
| `Land` | `SideFaces` | `true` | Side faces of raised tiles and cliffs in Stronghold look |
| `Land` | `Trees` | `true` | Stronghold trees and shrubs on their land |
| `Land` | `Minimap` | `true` | Show their land on the minimap in the colours of the Stronghold ground |

## Own packages: other castles for single lords

Every folder in `LordVariantPackages` with a `package.json` is registered with APIShared, not only the ones the converter
builds. You can add your own package (same layout: one folder per graphics group with `atlas.png`, `atlas.json`, optional
`atlas_m.png` / `atlas.dds`) that selects single lords, for example:

```json
{ "aiLords": ["SK_ABBOT"], "customLords": ["Bishop"], "ownerRadius": 10, "description": "Own castle for abbot and bishop" }
```

APIShared draws packages that select by `customLords` or `aiLords` before the Stronghold packages (`lordGraphicsTypes`), so
these lords get your graphics. If such a package has a `tile_walls` or `tile_castle` folder, the lords it names keep their
own walls: no palisade, no Stronghold corner caps, no raised units on the keep (they still get the Stronghold land). Lords
whose wall package is registered by another mod can be named in `[Castle] OwnWallLords`. The start log lists all exempt
lords. This mod ships no such package; it only provides the function.

## How it works

| File | Role |
|---|---|
| `src/Plugin.cs` | Settings; registers every package folder in `LordVariantPackages` with APIShared `LordGraphicVariants.TryRegisterPackageFolder`; drops the main-memory copy of readable package atlases (`Texture2D.Apply(false, true)`); starts the rules below |
| `src/Palisade.cs` | Wooden palisade on low walls: own APIShared `PaintEvents` registrations (tile graphic, chevron and `WallFillin` layer, order 90, before the lord packages at 100). Wall owner from the wall tile itself (tile owner number = player − 1); only number 0 falls back to keep territory, nearest building, nearest keep. Corner cap fallback: a second `WallFillin` registration at order 110 (after APIShared) gives still unclaimed corner caps `anim_castle` 44–83 the Stronghold image. Lords with their own wall package (read once at start from every `package.json` with a `tile_walls`/`tile_castle` folder: `customLords`, `aiLords`, `"*"`) are excluded |
| `src/Keep.cs` | Harmony prefix on `GameMap.addUpdateChimp` (parameters `_objectID`, `heightAboveGround`, `nexthi`; height in tiles = px / 32): a unit on a tile of a keep (`STRUCT_KEEP_ONE` … `STRUCT_KEEP_FIVE`, APIShared `UnitAccess`/`BuildingAccess`) whose owner has the Stronghold graphics is drawn `KeepUnitHeight` px higher. The Stronghold keep roof is higher than the Crusader one (wall pieces 224 instead of 183 px); game state and lines of sight are unchanged |
| `src/Ground.cs` | The land: a step 0–7 per tile, 21 lord variant packages, side faces, rebuild of the view |
| `src/Culture.cs` | Is a player's lord European? AI: graphics type of the lord file; human: look of the lord in the game (APIShared `LordSkins.TryGetForPlayer`) |
| `src/Minimap.cs` | Colours of the land on the minimap |
| `src/Trees.cs` | Trees and shrubs: own registration at the `Org` paint layer |
| `src/Textures.cs` | Loads `atlas.dds` (BC7, Script Extender `TextureExtensions.LoadDds`) when it is not older than `atlas.png`, else the PNG; reads `atlas.json` |
| `Converter/convert.py` | Finds the games, builds the packages; `surroundings.py` builds `Ground` and `Trees`; `texconv.py` the optional BC7 step |

**Steps.** Every tile gets a step: 0 = desert (unchanged), 1–6 = blend tiles, 7 = full Stronghold land. With `WholeMap` every
tile belongs to the nearest keep (`GamePlayerManagerAPI.GetPlayerKeepPosition`, only players with buildings). In a European
territory the step is `floor(4 + (tiles to the border + noise) / 3)`, so the change runs over about 20 tiles around the
midline between a European and another keep; between two European keeps there is no border. A fixed noise (±5 tiles, ±1 step
per tile) keeps step edges from showing. Since 0.3.0 this is computed once per game (about 45 ms for the 800 × 800 grid), only
from the places of the lords: later buildings and defeated players change nothing. Start and end of a game come from the
APIShared mission lifecycle. The lord of a human player appears a few seconds after the AI castles; the land waits up to 12 s
for him. Everything of his castle drawn before that has the Crusader look, so `Culture.cs` has the view rebuilt once if the land
has not done it. If you place your keep later by hand, the land is computed once more. With `WholeMap = false` the area around European
buildings is land (full up to about 7 tiles, desert from about 22) and follows new buildings: when at least 250 tiles change,
at most once a minute. After a change the view is rebuilt with `GameMap.setMapRotation(<same direction>, -1, -1, true)`, because
APIShared does not redraw tiles that are already drawn.

**Packages.** Each step is a `LordVariantPackage` (`Ground_1` … `Ground_7`, selector `lordGraphicsTypes [0, 4]`, `cultures [European]`, `includeHumans`) whose owner
resolver returns the player only on tiles of its step. Fertile tiles (tile type bits 0x10 oasis grass or 0x80 thick grass,
the bits of the game's farm rule) use `GroundF_1` … `GroundF_7` (strong green); thin grass (0x01) and tiles next to fertile
ones use `GroundM_1` … `GroundM_7` (patchy, half green, half hay); the rest of the grassland uses the plain steps (dry hay).
Images per step: `tile_land8` (GM 2), `tile_land_macros` (GM 55), `tile_chevrons` (GM 3); only step 7: `tile_land_and_stones`
(GM 60), `tile_land3` (GM 12), `tile_rocks8` (GM 56), `tile_cliffs` (GM 9). Rocks, cliffs and grass with stones cannot be
blended: from step 3 on they use the full-step images.

**Minimap.** The game's DLL paints the minimap tile by tile from fixed colour lists per kind of ground, again and again, and
uses no graphics. `Minimap.cs` changes it in memory at two places (RVA `0xf61b4`, `0xf67cc`; the original bytes are checked first, with
another build of the DLL nothing is changed): a short piece of machine code looks up one byte per tile, 0 = the game's colour,
else a row of shades taken from the mean colours of the ground. The table is filled once, when the land is computed. Water, rock,
ore, beach and player colours stay as in the game; trees, walls and the height shading are painted over it as before. Cost: about
0.05–0.1 ms per simulation step (measured with the private version, speed 60). No file of the game is changed.

**Side faces.** APIShared resolves no area owner for chevrons, so `Ground.cs` registers its own
`PaintEvents.TryRegisterChevron` (order 95, files 3 and 9) and replaces the side face by the image of the tile's step. The
game asks for a side face again only when its file or image changes, so before a rebuild `lastChevronFile` is reset on
every map tile.

**Trees.** Trees are draw-list objects (`GameMap.addUpdateOrg`), not tiles, and use the game's foliage material with a mask;
lord variant packages do not support them. `Trees.cs` registers at `PaintLayer.Org` (order 95) and swaps the sprite of the
object's renderer (`GameMap.orgs`, read by reflection) and gives it a copy of the foliage material with the converted mask
in `_TeamMask`. Per tree a fixed threshold 1–4 from its object id: in the outer transition a mixed wood, from step 4 on all
trees. Both games use the same groups: date palm → oak (`Tree_Oak`), fan palm → pine (`tree_pine`), olive → chestnut
(`Tree_Chestnut`), `tree_apple`, `tree_shrub1`, palm bush → reed (`tree_shrub2`); the coconut palm (`tree_birch`, 4 sizes)
becomes the birch (2 sizes). The cacti (`tree_cactii`) have no Stronghold counterpart and get the 17 replacement plants,
drawn without a mask like the cactus itself.

**Converter (ground).** For every tile picture it puts the Crusader and the Stronghold picture on the same foot point and
blends them with a fixed noise per picture (straw-coloured stalks in the transition). Stronghold grass is toned to dry hay;
Stronghold's straw-coloured slope tiles (`tile_land8` from about 151, some `tile_land_macros`) and side faces are pulled to
the meadow colour first. A Crusader tile that is mostly green (oasis grass) is not replaced in the plain steps, so farmland
stays the strongest green. Rocks without a Stronghold picture (and Stronghold's blue placeholder, `tile_cliffs` 32) are the
Crusader picture in grey. Nearly identical pictures (water, marsh) are left out. Before an atlas is saved, the colour of the
visible pixels is continued four pixels into the transparent area (alpha stays 0), because texture filtering samples those
pixels too; black ones show as dark lines along the tile edges.

## What was verified

0.3.1 in game (2026-12-24, game 2.8.0.2, public APIShared 0.102.6, one PC):

- The plugin compiles against APIShared 0.102.6 without warnings.
- Full converter run from the release zip with `--bc7 yes` (539 s, 246 BC7 atlases, no warnings).
- Skirmish on Hill Valley, human player as Crusader with Richard, Saladin and Sheriff: Stronghold buildings, units, palisade and green
  land for the European lords, Saladin stays Crusader; ground and trees from BC7 (68 DDS, 0 PNG); minimap recoloured.
- Saved, loaded the save in the same session: the same picture, no errors in the log.

0.3.1 converter (2026-12-16, one PC):

- Real run with `--only ground trees --bc7 yes` (226 s, 68 atlases, no warnings), compared image by image with the corrected land of
  the author's private version: 36365 images (with foliage masks), 0 differences, transparent edge pixels included.
- That corrected land in the game, private plugin version, skirmish on Kims_AI_2v2, old and new atlases with the same line-up: the lines
  are gone. The lines were not looked at in the game with this public plugin build; it compiles.

0.3.0 (2026-12-15, game 2.8.0.2, APIShared develop build, one PC), skirmish on Skalice with a human player and Sultan, Nomad, Frederick:

- Packages with the `package.json` of 0.2.0: the first start added the rule for human players to both, the second start left them alone.
- Player as Crusader: wooden keep, palisade, grey stone wall, Stronghold troops, green land, also on the minimap. Player as Arabic
  lord: everything stays Crusader. The land was computed once per game.
- `WholeMap = false` and a run without the `Ground` folder: the keep is Stronghold throughout (an earlier test build left parts drawn before
  the lord appeared in sandstone; the view is now rebuilt once after he appears).
- With the author's private version, same rules: Crusader female, Bedouin, Arabic female, Bedouin female; minimap compared with and
  without the change in the same game on Skalice and Lakeside Tetrarchy.
- Not tested: workshops of a human player, Scribe, Bessy, loading a save, a second game in the same session (simulated only), multiplayer,
  a keep placed by hand, a new run of the converter (only its package rule changed).

0.2.0 (2026-12-14, game 2.8.0.2, Script Extender 2.15.2, APIShared develop build, one PC):

- Converter end to end into a game copy with `--bc7 yes`: 497 s (BC7 step 170 s, 246 atlases), no warnings; 0.93 GB PNG
  plus 1.0 GB DDS. The texconv check: an existing `Converter\tools\texconv.exe` with the expected SHA-256 was accepted; the
  download itself was not run in this test.
- `Ground` and `Trees` compared image by image (name, size, pivot, pixels, foliage mask) with the land the author plays
  with: 35622 images, 0 differences.
- In game: spectator skirmish on Hill Valley (Richard, Saladin, Sheriff, Nomad with fixed castles and start positions),
  ground-only screenshot test, 39 screenshots each with this version and with the author's private version, same scene:
  the map rebuild changed 329488 tiles in both, mean pixel difference per screenshot 0.1–5 of 255; the rest is moving units
  and tree sway. Log: 7 of 7 steps, fertile packages (14), 3909 side faces, 8 tree groups with 760 images, 68 textures from
  BC7, no exception.
- Second run, converter with `--bc7 no` (302 s), full screenshot test with a custom lord "Bischof" and a local test
  package `{ "aiLords": ["SK_ABBOT"], "customLords": ["Bischof"] }` with walls (not part of this mod): log "Lords with their
  own walls: Bischof, SK_ABBOT", palisade 196 images, keep height +41 px active, 68 ground/tree textures from PNG,
  168 package atlases dropped from main memory (3057 MB). Screenshots: the bishop keeps the package's stone walls, the
  Sheriff's low walls are palisade. No exception.
- Third round, same setup, each case its own run:
  - Corner caps: with the custom lord "BadKnight" (diagonal walls) the fallback replaced 8 caps (image 63); the screenshot
    shows grey Stronghold stone, no yellow sandstone.
  - Keep: two runs with `KeepUnitHeight` 41 and 0, camera on the wooden keeps of Richard and the Sheriff. With 0 the lord
    stands knee-deep in the palisade and the soldiers on the roof are hidden under the planks; with 41 all stand on the planks.
  - `WholeMap = false`: only 12306 tiles around the buildings change (instead of about 350000); further out desert and palms.
  - Arabian lords only (Saladin, Caliph, Sultan, Nomad): no rebuild, no tree replaced, everything stays Crusader.
  - Human player (player 1, three AI lords): no exception; the human's keep and territory stay Crusader desert, the
    transition runs at the border, the Sheriff keeps his palisade.
  - Converter: the texconv download (answer "n" = no download, Enter = download with correct SHA-256, a valid file is not
    downloaded again, a changed file is replaced, without a console no question) and the pip question of `convert.bat`
    (answer N: nothing installed).
- Not tested: the pip installation itself (`Y`).
- Trees: the game counts tree pictures from 1 (`Tree_Oak-0` is picture 1). A test build of 0.2.0 looked them up from 0,
  so every 25th sway frame showed the next smaller size and the tree jumped. Fixed; checked in the game: all 25 sway
  frames of a size now show the same size (pine 308–312 px, chestnut 340–351 px, birch 222–251 px).

0.1.0 (2026-12-08):

- The converter output was compared image by image with the packages the author plays with (name, size, pivot, pixels,
  team colour mask): see the numbers in [CHANGELOG.md](CHANGELOG.md).
- The plugin compiles against APIShared 0.87.0.

- In game (this build): without conversion nothing is replaced; after conversion Stronghold buildings, units, ground and
  palisade appear.

**Not tested:** the converter on a second PC, on Linux/Proton or with another game version; long games; rotated view;
multiplayer. The earlier private version
of the plugin was only tried on single maps; not every building, unit and animation was checked in the game.

Known limits: the large gatehouse is cut off at the sides of its round towers; the land does not follow later castles across
the border; in a save in which a lord is already defeated his land belongs to the nearest remaining keep; a lord type changed in
the options during a game counts from the next game on; churches of Arabian and
Bedouin type, knights, the lord and peasants keep the Crusader look; seasonal grass and leaves of other mods are not
applied on the Stronghold land; trees in the outer transition are a mix of palms and Stronghold trees by design.

## Credits, rights

- Palisade log ends and walkway: drawn by the converter's own code.
- Replacement plants for the cacti (`Converter\data\cactus\0.png` … `16.png`: gorse, blackthorn, juniper, bracken,
  hawthorn, bramble, thistles, teasel, mullein): made for this mod by xCara with an image model; same licence as the code.
- texconv (optional, downloaded on demand, not part of this mod): Microsoft DirectXTex, MIT licence.
- The tables in `Converter\data` are numbers only (image numbers, offsets, positions).

This is a **fan project**. It is not affiliated with, endorsed by or supported by Firefly Studios. Stronghold and
Stronghold Crusader are trademarks of their owners. The files the converter generates contain Firefly Studios' artwork:
**use them privately only and do not redistribute them** (no uploads, no mod packs).

## License

**Code** (plugin and converter): MIT, see [LICENSE](../LICENSE). No images are included. Author: xCara.

---

## Deutsch

Grafik-Mod für **Stronghold Crusader: Definitive Edition**: Lords, KI und dein eigener, sehen je nach Herkunft anders aus. Es ändert sich
nur die Grafik; Werte, Verhalten, Töne und Symbole bleiben.

| Wer | Was | Quelle |
|---|---|---|
| europäische Lords: KI-Lords mit Lord-Grafiktyp 0 oder 4 und seit 0.3.0 menschliche Spieler mit europäischem Lord | **Stronghold**-Gebäude und -Einheiten; niedrige Wälle als **Holzpalisade** | erzeugt der Umwandler auf deinem PC |
| ihr Land (seit 0.2.0), auch auf der Minikarte (seit 0.3.0) | **Stronghold-Land** in ihrem Gebiet: grüner fruchtbarer Boden, Grasland als trockenes Heu, graue Felsen und Klippen, Stronghold-Seitenflächen, Eichen, Kiefern, Birken und Sträucher statt Palmen; weicher Übergang zur Wüste an der Grenze | erzeugt der Umwandler auf deinem PC |

Dein eigener Lord ist der aus den Spieloptionen: Kreuzritter (männlich, weiblich), Schreiber und Bessy gelten als europäisch;
Araber und Beduinen (männlich, weiblich) behalten die Crusader-Optik.

**Der Download enthält keine Grafik von Firefly Studios.** Die Stronghold-Grafik entsteht aus deinen eigenen
**Stronghold: Definitive Edition** und **Stronghold Crusader: Definitive Edition**. Ohne Stronghold DE hat der Mod keine
Wirkung. Einzige Bilder im Download: 17 Ersatzpflanzen für die Kakteen, für diesen Mod gemalt.

**Voraussetzungen:** Crusader DE 2.8.0.2 (Build 24816905), BepInEx 5, Script Extender ab 2.14, APIShared ab 0.102.6; dein installiertes Stronghold: Definitive Edition; für den Umwandler Windows, **Python 3.11 oder
neuer** und die Pakete aus `Converter\requirements.txt`; etwa **1 GB (mit BC7 2 GB)** freier Platz, Laufzeit etwa **6 Minuten (mit BC7 9)**,
bis 1,5 GB Arbeitsspeicher (auf einem PC gemessen). Für BC7-Texturen lädt der Umwandler beim ersten Mal nach Rückfrage
texconv von Microsoft DirectXTex (MIT-Lizenz, feste Version `may2026`, SHA-256 geprüft) nach `Converter\tools`.

**Installation:** Ordner `xCara_LordGraphicsDE` nach `BepInEx\plugins\` kopieren, Spiel schließen,
`Converter\convert.bat` doppelklicken (fehlende Python-Pakete installiert es erst nach Rückfrage), Spiel starten. Beide
Spiele werden über die Steam-Bibliotheken gefunden; findet er eines nicht, fragt ein per Doppelklick gestartetes `convert.bat`
nach dem Spielordner (einfügen, Anführungszeichen gehen; Enter bricht ab). Sonst `--crusader`, `--stronghold`, `--output` angeben. Der
Umwandler liest die Spieldateien nur und schreibt ausschließlich in den Zielordner. Nach einem Spiel-Update erneut
ausführen. Einen Teil entfernen: seinen Ordner löschen (`LordVariantPackages\Stronghold_Buildings`,
`LordVariantPackages\Stronghold_Units`, `Ground`, `Trees`). Das alte Bodenpaket `Stronghold_Ground` aus 0.1.x löscht der
Umwandler beim Bau von `Ground`.

**Update von 0.2.0 oder 0.3.0 auf 0.3.1:** den Umwandler einmal erneut ausführen, sonst bleiben die feinen dunklen Linien
zwischen den Bodenkacheln. Boden und Bäume genügen: `convert.bat --only ground trees`.

Optionen: `--only buildings units ground trees` (nur einzelne Teile), `--bc7 ask|yes|no` (BC7-Texturen `atlas.dds`, ein
Viertel des Grafikspeichers; Standard: fragen), `--texconv <Datei>`, `--cactus <Ordner>` (andere Ersatzbilder für die
Kakteen), `--legacy-positions` (einige Einheiten- und Animationsbilder wie frühe private Fassungen, bis 32 px daneben;
nicht nötig). Bevor der Umwandler gelaufen ist, ändert der Mod nichts und sagt das im Log.

**Einstellungen** (`BepInEx\config\xcara.lordgraphics.cfg`): `[General] Enabled`, `[Castle] LowWallsAsPalisade`,
`[Castle] KeepUnitHeight` (Einheiten auf dem Holz-Bergfried so viele Pixel höher, Standard 41, 0 = aus), `[Castle]
OwnWallLords` (weitere Custom-Lords mit eigenen Mauern), `[Land] WholeMap` (ganze Karte nach dem nächsten Bergfried aufteilen; aus = nur um die Gebäude), `[Land] SideFaces`
(Seitenflächen und Klippen), `[Land] Trees` (Bäume und Sträucher), `[Land] Minimap` (ihr Land auch auf der Minikarte in Stronghold-Farben). Das Land wird
seit 0.3.0 einmal je Spiel nach den Plätzen der Lords berechnet; spätere Gebäude und besiegte Spieler ändern nichts. Technik: siehe englischer Teil.

**Eigene Pakete:** Jeder Ordner mit `package.json` in `LordVariantPackages` wird bei APIShared angemeldet. Ein eigenes
Paket, das einzelne Lords über `customLords` oder `aiLords` wählt (z. B. Abt und ein eigener Bischof mit eigener Burg),
zeichnet APIShared vor den Stronghold-Paketen. Hat es einen Ordner `tile_walls` oder `tile_castle`, behalten diese Lords
ihre Mauern: keine Palisade, keine Stronghold-Eckabdeckungen, keine Anhebung auf dem Bergfried. Der Mod liefert kein
solches Paket mit, nur die Funktion.

**Geprüft 0.3.1 im Spiel (24.12.2026, öffentliches APIShared 0.102.6):** baut ohne Warnungen gegen 0.102.6; vollständiger
Umwandlerlauf aus der Release-ZIP mit BC7 (539 s, 246 Atlanten, ohne Warnungen); Gefecht auf Hill Valley mit menschlichem
Kreuzritter, Richard, Saladin und Sheriff: Stronghold-Optik, Palisade und grünes Land bei den Europäern, Saladin bleibt Crusader;
Boden und Bäume als BC7 (68 DDS, 0 PNG); Minikarte umgefärbt. Gespeichert und in derselben Sitzung geladen: gleiches Bild, keine
Fehler im Log.

**Geprüft 0.3.1 (16.12.2026):** Nur der Umwandler ist geändert. Echter Lauf mit `--only ground trees --bc7 yes` (226 s, ohne
Warnungen), Bild für Bild gleich dem korrigierten Boden der privaten Fassung (36365 Bilder samt Laubmasken, 0 Abweichungen). Mit
diesem Boden sind die Linien im Spiel weg (private Plugin-Fassung); mit diesem öffentlichen Bau nicht eigens im Spiel angesehen.

**Geprüft 0.3.0 (15.12.2026):** Gefechte auf Skalice mit menschlichem Spieler. Pakete von 0.2.0 wurden beim ersten Start ergänzt.
Als Kreuzritter: Holz-Bergfried, Palisade, graue Mauer, Stronghold-Truppen und grünes Land, auch auf der Minikarte; als Araber bleibt
alles Crusader. `WholeMap = false` und ein Lauf ohne Ordner `Ground`: Bergfried durchgehend Stronghold. Das Land wurde je Spiel
einmal berechnet. Nicht getestet: Wirtschaftsgebäude des Spielers, Schreiber, Bessy, Spielstand laden, zweites Spiel in derselben
Sitzung (nur nachgestellt), Mehrspieler, selbst gesetzter Bergfried, neuer Lauf des Umwandlers (nur seine Paketregel ist neu).

**Geprüft 0.2.0 (14.12.2026):** Umwandler vollständig in eine Spielkopie (497 s mit BC7, ohne Warnungen); `Ground` und
`Trees` Bild für Bild gleich den Dateien, mit denen der Autor spielt (35622 Bilder, 0 Abweichungen); Zuschauer-Gefecht
auf Hill Valley mit festen Burgen, je 39 Bildschirmfotos mit dieser und der privaten Fassung: gleiches Bild (mittlere
Abweichung 0,1–5 von 255, nur laufende Figuren und wiegende Bäume), keine Ausnahme. Nicht getestet: PNG ohne BC7 im
Spiel, `WholeMap = false`, die Rückfragen von `convert.bat`, Spiel mit menschlichem Spieler.
Zweiter Lauf ohne BC7 (PNG) mit eigenem Bischof und lokalem Testpaket mit Mauern: Bischof behält dessen Steinmauern, der
Sheriff bekommt die Palisade, Bergfried-Anhebung aktiv, 3057 MB Arbeitsspeicher frei. Dritte Runde: 8 Eckabdeckungen an
BadKnights diagonalen Mauern ersetzt (grauer Stein); Bergfried mit 0 gegen 41 px verglichen (bei 0 stecken Lord und
Soldaten im Holzturm, bei 41 stehen sie auf den Planken); `WholeMap = false` ändert nur das Land um die Gebäude; nur
arabische Lords: nichts ändert sich; menschlicher Spieler: seine Burg bleibt Crusader-Wüste, keine Ausnahme;
texconv-Download und die Rückfragen von `convert.bat` geprüft. Nicht geprüft: Mauern eines menschlichen Spielers, die
pip-Installation selbst. Bäume: Das Spiel zählt Baumbilder ab 1 (`Tree_Oak-0` ist Bild 1); ein Testbau von 0.2.0 suchte ab 0,
dadurch zeigte jedes 25. Wiegebild die nächstkleinere Größe und der Baum sprang. Behoben und im Spiel geprüft: alle 25
Wiegebilder einer Größe zeigen jetzt dieselbe Größe.

**Geprüft (08.12.2026):** Ausgabe des Umwandlers Bild für Bild mit den vom Autor gespielten Paketen verglichen (Zahlen
im [CHANGELOG.md](CHANGELOG.md)); das Plugin lässt sich gegen APIShared 0.87.0 bauen.
Im Spiel (diese Fassung): ohne Umwandeln wird nichts ersetzt; danach erscheinen Stronghold-Gebäude, -Einheiten, -Boden
und Palisade.
**Nicht getestet:** der Umwandler auf einem zweiten PC, unter Linux/Proton oder mit anderer Spielversion; lange Partien;
gedrehte Ansicht; Mehrspieler. Die
frühere private Fassung wurde nur auf einzelnen Karten ausprobiert, nicht jedes Gebäude, jede Einheit und Animation.

**Bekannte Grenzen:** großes Torhaus an den Seiten der Rundtürme abgeschnitten; das Land folgt neuen Gebäuden mit
Verzögerung (Neuaufbau höchstens einmal je Minute, erst ab 250 geänderten Kacheln); arabische und beduinische Kirchen, Ritter, Lord und Bauern bleiben
im Crusader-Aussehen.

Die Tabellen in `Converter\data` enthalten nur Zahlen. Die Ersatzpflanzen für die Kakteen (`Converter\data\cactus`)
hat xCara für diesen Mod mit einem Bildmodell erstellt; gleiche Lizenz wie der Code. texconv (optional, nicht Teil des
Mods): Microsoft DirectXTex, MIT-Lizenz.

**Fanprojekt**, weder mit Firefly Studios verbunden noch von Firefly unterstützt oder gebilligt. Die erzeugten Dateien
enthalten Grafik von Firefly Studios: **nur privat nutzen, nicht weitergeben** (keine Uploads, keine Modpakete).

**Lizenz:** Code MIT, siehe [LICENSE](../LICENSE). Es liegen keine Bilder bei. Autor: xCara.
