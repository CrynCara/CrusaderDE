# Changelog

## 0.3.1 (2026-12)

Needs APIShared 0.102.6 or newer. / Braucht APIShared 0.102.6 oder neuer.

Run the converter again after updating, ground and trees are enough: `convert.bat --only ground trees`. / Nach dem Update den
Umwandler erneut ausführen, Boden und Bäume genügen: `convert.bat --only ground trees`.

- No more thin dark lines along the tile edges of the mixed ground: the converter now continues the colour of the tiles into
  their transparent edge pixels, which were black. / Keine feinen dunklen Linien mehr an den Kachelkanten des Mischbodens: Der
  Umwandler setzt die Farbe der Kacheln jetzt in die durchsichtigen Randpixel fort, die bisher schwarz waren.
- The converter finds a game in a second Steam library even if an older library still lists it. If it finds no game, a
  double-clicked `convert.bat` asks for the game folder (Enter cancels) instead of only showing an error (#3, #9, by Ensrick). /
  Der Umwandler findet ein Spiel auch in einer zweiten Steam-Bibliothek, wenn eine ältere es noch aufführt. Findet er kein
  Spiel, fragt ein per Doppelklick gestartetes `convert.bat` nach dem Spielordner (Enter bricht ab), statt nur einen Fehler
  zu zeigen (#3, #9, von Ensrick).

## 0.3.0 (2026-12)

No need to run `convert.bat` again when updating from 0.2.0. / Beim Update von 0.2.0 muss `convert.bat` nicht erneut laufen.

- Your own lord counts too: with a European lord (Crusader male or female, Scribe, Bessy) your castle, units, walls and land
  get the Stronghold look; with an Arabic or Bedouin lord they stay Crusader. The plugin adds the rule to the two packages built
  by 0.2.0 at the first start. / Auch dein eigener Lord zählt: Mit einem europäischen Lord (Kreuzritter männlich oder weiblich,
  Schreiber, Bessy) bekommen deine Burg, Einheiten, Mauern und dein Land die Stronghold-Optik; mit einem arabischen oder
  beduinischen Lord bleiben sie Crusader. Das Plugin ergänzt die Regel beim ersten Start in den beiden Paketen von 0.2.0.
- Minimap: the land of European lords shows in the colours of the Stronghold ground (setting `[Land] Minimap`). / Minikarte:
  Das Land europäischer Lords erscheint in den Farben des Stronghold-Bodens (Einstellung `[Land] Minimap`).
- The land is computed once per game, only from the places of the lords. Buildings near the border and defeated players no
  longer change it, and there is no sand around buildings of other lords any more. `WholeMap = false` still follows new
  buildings. / Das Land wird einmal je Spiel berechnet, nur nach den Plätzen der Lords. Gebäude nahe der Grenze und besiegte
  Spieler ändern es nicht mehr, und um Gebäude anderer Lords bleibt kein Sand mehr. `WholeMap = false` folgt weiterhin neuen
  Gebäuden.

## 0.2.0 (2026-12)

Run `convert.bat` again after updating: the ground is built in a new way. / Nach dem Update `convert.bat` erneut
ausführen: Der Boden wird neu aufgebaut.

- Stronghold land: the whole map is split by the nearest keep, the territories of European AI lords become Stronghold land
  with a soft transition of seven steps at the border (setting `[Land] WholeMap`; off = only around their buildings). /
  Stronghold-Land: Die ganze Karte wird nach dem nächsten Bergfried aufgeteilt, die Gebiete europäischer KI-Lords werden
  Stronghold-Land mit weichem Übergang in sieben Stufen an der Grenze (Einstellung `[Land] WholeMap`; aus = nur um ihre Gebäude).
- Fertile land (oasis grass, thick grass) is strong green with a patchy edge, the rest of the grassland dry hay, so you can
  see where farms can be built. / Fruchtbarer Boden (Oasengras, dichtes Gras) ist kräftig grün mit fleckigem Rand, das übrige
  Grasland trockenes Heu: Man sieht, wo Höfe gebaut werden können.
- Side faces of raised tiles, cliffs and rocks in Stronghold look; Crusader rocks without a Stronghold counterpart are
  recoloured grey (setting `[Land] SideFaces`). / Seitenflächen erhöhter Kacheln, Klippen und Felsen in Stronghold-Optik;
  Crusader-Felsen ohne Stronghold-Gegenstück werden grau umgefärbt (Einstellung `[Land] SideFaces`).
- Trees: oak, pine, chestnut, apple, birch and shrubs instead of palms, mixed in the transition (setting `[Land] Trees`). /
  Bäume: Eiche, Kiefer, Kastanie, Apfel, Birke und Sträucher statt Palmen, im Übergang gemischt (Einstellung `[Land] Trees`).
- Units on the wooden keep stand on its roof instead of inside it: drawn 41 px higher (display only; setting
  `[Castle] KeepUnitHeight`, 0 = off). / Einheiten auf dem Holz-Bergfried stehen auf dem Dach statt darin: 41 px höher
  gezeichnet (nur Anzeige; Einstellung `[Castle] KeepUnitHeight`, 0 = aus).
- Corner caps of diagonal walls that APIShared leaves in Crusader sandstone (for example on high walls) get the Stronghold
  image. / Eckabdeckungen diagonaler Mauern, die APIShared in Crusader-Sandstein lässt (z. B. an hohen Mauern), bekommen
  das Stronghold-Bild.
- Lords with their own wall package keep their walls: a package in `LordVariantPackages` with a `tile_walls` or
  `tile_castle` folder exempts the lords in its `customLords` and `aiLords` from the palisade, the corner caps and the keep
  height; more names in `[Castle] OwnWallLords`. So you can give, for example, a custom bishop your own castle package. /
  Lords mit eigenem Mauerpaket behalten ihre Mauern: Ein Paket in `LordVariantPackages` mit Ordner `tile_walls` oder
  `tile_castle` nimmt die Lords aus `customLords` und `aiLords` von Palisade, Eckabdeckungen und Bergfried-Höhe aus;
  weitere Namen in `[Castle] OwnWallLords`. So kann man z. B. einem eigenen Bischof ein eigenes Burgpaket geben.
- Optional BC7 textures: the converter can write `atlas.dds` next to every atlas (a quarter of the video memory). It
  downloads texconv from Microsoft DirectXTex (MIT) on first use, after asking, and checks its SHA-256. / Optionale
  BC7-Texturen: Der Umwandler kann neben jeden Atlas ein `atlas.dds` legen (ein Viertel des Grafikspeichers). texconv von
  Microsoft DirectXTex (MIT) lädt er beim ersten Mal nach Rückfrage und prüft die SHA-256.
- Less main memory with PNG packages: their atlases are kept on the graphics card only (measured: 168 atlases, 3057 MB;
  with BC7 APIShared keeps no copy anyway). / Weniger Arbeitsspeicher mit PNG-Paketen: Ihre
  Atlanten liegen nur noch auf der Grafikkarte (gemessen: 168 Atlanten, 3057 MB; mit
  BC7 hält APIShared ohnehin keine Kopie).
- Includes 0.1.1 (palisade wall owner). / Enthält 0.1.1 (Besitzer der Palisadenwälle).
- The old ground package `Stronghold_Ground` is replaced by the folder `Ground`; the converter removes it. / Das alte
  Bodenpaket `Stronghold_Ground` ersetzt der Ordner `Ground`; der Umwandler entfernt es.

## 0.1.1 (2026-12)

- Fixed: a low wall far from any building (for example one closing a gap between rocks) stayed Crusader stone instead of
  becoming a palisade. The owner of a wall is now read from the wall itself; only walls without a clear owner fall back to the
  keep territory and the nearest building. / Behoben: Ein niedriger Wall weitab von Gebäuden (z. B. eine Sperre in einer
  Felslücke) blieb Crusader-Stein. Der Besitzer wird jetzt von der Mauer selbst gelesen; nur ohne eindeutigen Besitzer
  entscheiden Bergfried-Gebiet und nächstes Gebäude.

## 0.1.0 (corrected 2026-12-11 / korrigiert 11.12.2026)

- Fixed the wooden keep: its battlement cover sat about 60 px too low, so walls and roof looked doubled. Rebuild the graphics with `convert.bat`. / Holz-Bergfried behoben: Die Zinnen-Abdeckung saß etwa 60 px zu tief, Wände und Dach erschienen doppelt. Grafiken mit `convert.bat` neu erzeugen.

## 0.1.0

First release. / Erste Veröffentlichung.

- Converter for Stronghold buildings, units and ground from your own game files. / Umwandler für Stronghold-Gebäude,
  -Einheiten und -Boden aus den eigenen Spieldateien.
- Wooden palisade on the low walls of European AI lords. / Holzpalisade auf den niedrigen Wällen europäischer KI-Lords.

Converter check / Prüfung des Umwandlers (2026-12-08, game 2.8.0.2): compared with the author's packages / verglichen
mit den Paketen des Autors (with / mit `--legacy-positions`):

| Package / Paket | images / Bilder | identical / gleich | differing, missing, extra |
|---|---|---|---|
| Stronghold_Buildings | 9088 | 9088 | 0 |
| Stronghold_Units | 35400 | 35400 | 0 |
| Stronghold_Ground | 2866 | 2866 | 0 |

The default places 9191 unit and 488 animation images exactly (they differ from those packages by design). / Standardmäßig
sitzen 9191 Einheiten- und 488 Animationsbilder exakt (absichtlich anders als in diesen Paketen).
