# Changelog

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
