# Lord Graphics

*Deutsch weiter unten.*

Graphics mod for **Stronghold Crusader: Definitive Edition**: AI lords look different depending on where they come from.
Only graphics change; stats, behaviour, sounds and icons stay as they are.

| Who | What | Source |
|---|---|---|
| European AI lords (lord graphics type 0, 4) | **Stronghold** buildings, units and ground around their castle; low walls as a **wooden palisade** | built on your PC by the converter |

**This download contains no artwork of Firefly Studios.** The Stronghold graphics are created from your own copy of
**Stronghold: Definitive Edition**. Without that game the mod has no effect.

## Requirements

- Stronghold Crusader: Definitive Edition 2.8.0.2 (build 24816905), BepInEx 5, Script Extender 2.14+, APIShared 0.87.0+
- Your own **Stronghold: Definitive Edition**, installed
- For the converter: Windows, **Python 3.11 or newer**, the packages in `Converter\requirements.txt`
  (UnityPy 1.25.4, Pillow, numpy)
- About **700 MB** of free disk space for the generated files; about **5 minutes** and up to 1.5 GB of memory to build them (measured on one PC)

## Installation

1. Copy the folder `xCara_LordGraphicsDE` to `BepInEx\plugins\`. It must contain `xCara_LordGraphicsDE.dll`,
   `info.json`, and `Converter\`.
2. Close the game and double click `Converter\convert.bat`. If Python packages are missing it asks before installing
   them with pip.
3. Start the game.

The converter finds both games through your Steam libraries. Otherwise, or from a command line:

```
convert.bat --crusader "<Crusader folder>" --stronghold "<Stronghold folder>" --output "<mod folder>\LordVariantPackages"
```

`--only buildings units ground` builds single parts. The converter only reads the game files and writes only into
the output folder. Run it again after a game update. To remove a part, delete its folder in `LordVariantPackages`
(`Stronghold_Buildings`, `Stronghold_Units`, `Stronghold_Ground`).

`--legacy-positions` places some unit and animation images like early private builds did (up to 32 px off); not needed.

Settings in `BepInEx\config\xcara.lordgraphics.cfg`: `[General] Enabled`, `[Castle] LowWallsAsPalisade`.

Before the converter has run, the mod changes nothing and says so in the log.

## What was verified (2026-12-08)

- The converter output was compared image by image with the packages the author plays with (name, size, pivot, pixels,
  team colour mask): see the numbers in [CHANGELOG.md](CHANGELOG.md).
- The plugin compiles against APIShared 0.87.0.

- In game (this build): without conversion nothing is replaced; after conversion Stronghold buildings, units, ground and
  palisade appear.

**Not tested:** the converter on a second PC, on Linux/Proton or with another game version; long games; rotated view;
multiplayer. The earlier private version
of the plugin was only tried on single maps; not every building, unit and animation was checked in the game.

Known limits: the large gatehouse is cut off at the sides of its round towers; ground changes with a hard edge and
follows new buildings with a delay (the view is rebuilt at most once a minute); churches of Arabian and Bedouin type,
knights, the lord and peasants keep the Crusader look.

## Credits, rights

- Palisade log ends and walkway: drawn by the converter's own code.
- The tables in `Converter\data` are numbers only (image numbers, offsets, positions).

This is a **fan project**. It is not affiliated with, endorsed by or supported by Firefly Studios. Stronghold and
Stronghold Crusader are trademarks of their owners. The files the converter generates contain Firefly Studios' artwork:
**use them privately only and do not redistribute them** (no uploads, no mod packs).

## License

**Code** (plugin and converter): MIT, see [LICENSE](../LICENSE). No images are included. Author: xCara.

---

## Deutsch

Grafik-Mod für **Stronghold Crusader: Definitive Edition**: KI-Lords sehen je nach Herkunft anders aus. Es ändert sich
nur die Grafik; Werte, Verhalten, Töne und Symbole bleiben.

| Wer | Was | Quelle |
|---|---|---|
| europäische KI-Lords (Lord-Grafiktyp 0, 4) | **Stronghold**-Gebäude, -Einheiten und -Boden um die Burg; niedrige Wälle als **Holzpalisade** | erzeugt der Umwandler auf deinem PC |

**Der Download enthält keine Grafik von Firefly Studios.** Die Stronghold-Grafik entsteht aus deinem eigenen
**Stronghold: Definitive Edition**. Ohne dieses Spiel hat der Mod keine Wirkung.

**Voraussetzungen:** Crusader DE 2.8.0.2 (Build 24816905), BepInEx 5, Script Extender ab 2.14, APIShared ab 0.87.0; dein installiertes Stronghold: Definitive Edition; für den Umwandler Windows, **Python 3.11 oder
neuer** und die Pakete aus `Converter\requirements.txt`; etwa **700 MB** freier Platz, Laufzeit etwa **5 Minuten**,
bis 1,5 GB Arbeitsspeicher (auf einem PC gemessen).

**Installation:** Ordner `xCara_LordGraphicsDE` nach `BepInEx\plugins\` kopieren, Spiel schließen,
`Converter\convert.bat` doppelklicken (fehlende Python-Pakete installiert es erst nach Rückfrage), Spiel starten. Beide
Spiele werden über die Steam-Bibliotheken gefunden, sonst `--crusader`, `--stronghold`, `--output` angeben. Der
Umwandler liest die Spieldateien nur und schreibt ausschließlich in den Zielordner. Nach einem Spiel-Update erneut
ausführen. Einen Teil entfernen: seinen Ordner in `LordVariantPackages` löschen.

`--legacy-positions` setzt einige Einheiten- und Animationsbilder wie frühe private Fassungen (bis 32 px daneben); nicht
nötig. Bevor der Umwandler gelaufen ist, ändert der Mod nichts und sagt das im Log.

**Geprüft (08.12.2026):** Ausgabe des Umwandlers Bild für Bild mit den vom Autor gespielten Paketen verglichen (Zahlen
im [CHANGELOG.md](CHANGELOG.md)); das Plugin lässt sich gegen APIShared 0.87.0 bauen.
Im Spiel (diese Fassung): ohne Umwandeln wird nichts ersetzt; danach erscheinen Stronghold-Gebäude, -Einheiten, -Boden
und Palisade.
**Nicht getestet:** der Umwandler auf einem zweiten PC, unter Linux/Proton oder mit anderer Spielversion; lange Partien;
gedrehte Ansicht; Mehrspieler. Die
frühere private Fassung wurde nur auf einzelnen Karten ausprobiert, nicht jedes Gebäude, jede Einheit und Animation.

**Bekannte Grenzen:** großes Torhaus an den Seiten der Rundtürme abgeschnitten; harter Rand beim Boden, neue Gebäude mit
Verzögerung (Neuaufbau höchstens einmal je Minute); arabische und beduinische Kirchen, Ritter, Lord und Bauern bleiben
im Crusader-Aussehen.

Die Tabellen in `Converter\data` enthalten nur Zahlen.

**Fanprojekt**, weder mit Firefly Studios verbunden noch von Firefly unterstützt oder gebilligt. Die erzeugten Dateien
enthalten Grafik von Firefly Studios: **nur privat nutzen, nicht weitergeben** (keine Uploads, keine Modpakete).

**Lizenz:** Code MIT, siehe [LICENSE](../LICENSE). Es liegen keine Bilder bei. Autor: xCara.
