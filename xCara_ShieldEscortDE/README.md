# Shield Escort

*Deutsch weiter unten.*

AI mod for **Stronghold Crusader: Definitive Edition**: during an AI attack the **portable shields** walk in front of the
**archers and crossbowmen** instead of staying behind.

## How it works

- Active while an AI player is attacking (camp, assault, breach); checked every 20 game ticks.
- Ranged troops are collected by unit group (archers, crossbowmen, Arabian bowmen, slingers; at least 3 per group).
- The shields are spread over these groups. Each shield joins its group and gets a move order to a point 3 tiles in front
  of it, towards the enemy keep. If the game rejects that tile (wall, moat) it tries tiles closer to the archers.
- The mod only calls game functions; it patches no game code.

The AI must build shields at all (portable shield in its `siege_machines`).

## Requirements, installation, settings

Game 2.8.0.2 (build 24816905), BepInEx 5, Script Extender 2.14+, APIShared 0.87.0+ (without it the mod has no effect).
Copy `xCara_ShieldEscortDE.dll` and `info.json` to `BepInEx\plugins\xCara_ShieldEscortDE\`.

Settings in `BepInEx\config\xcara.schildgeleitde.cfg`: `[ShieldEscort] Enabled` = true, `LeadTiles` = 3,
`Tolerance` = 2, `Mode` = Both (Group / Move / Both), `RemoveFromGroup` = false, `RangedTypes` = 22,23,70,72;
`[General] Log` = true. Per AI lord in the `.lordjson` next to `"lord"`:
```json
"shield_escort": { "enabled": 1, "lead": 3 }
```

The escort starts once the Script Extender reports the lord's name. Only **custom AI lords** were tested; with the game's
own lords it probably does nothing.

## Tested (2026-12-08, one map, custom AI lords)

One attack with 4 shields: 15 of 15 move orders were accepted, a shield reached its target tile, and the distance to the
archers was 5 to 22 tiles instead of 33. `Group` alone and `Move` alone did not work well in earlier runs.
This release build moved shields in front of ranged troops in a match with three custom AI lords, without errors (a later
logging-only fix has not been run in game).

**Not tested:** whether the shields actually save troops, the `.lordjson` block,
`RemoveFromGroup`, saving and loading, multiplayer.

---

## Deutsch

KI-Mod für **Stronghold Crusader: Definitive Edition**: Beim Angriff der KI laufen die **tragbaren Schilde** vor den
**Bogen- und Armbrustschützen** her, statt hinten stehen zu bleiben.

Die Schilde werden auf die Schützengruppen verteilt, treten der Gruppe bei und laufen 3 Felder vor sie, in Richtung des
gegnerischen Bergfrieds. Die Mod ruft nur Spielfunktionen auf und verändert keinen Spielcode.

**Voraussetzungen:** Spielversion 2.8.0.2, BepInEx 5, Script Extender ab 2.14, APIShared ab 0.87.0.
**Installation:** `xCara_ShieldEscortDE.dll` und `info.json` nach `BepInEx\plugins\xCara_ShieldEscortDE\`.
**Einstellungen:** `xcara.schildgeleitde.cfg` oder je KI der lordjson-Block `"shield_escort"`.

Die Begleitung beginnt erst, wenn der Script Extender den Namen des Gegners meldet. Getestet sind nur **eigene
KI-Gegner**; bei den Gegnern des Spiels tut die Mod wahrscheinlich nichts.

**Getestet** (08.12.2026, eine Karte): ein Angriff mit 4 Schilden, 15 von 15 Bewegungen angenommen, ein Schild erreichte
sein Zielfeld, Abstand zu den Schützen 5 bis 22 statt 33 Felder. Diese Release-Fassung hat in einer Partie mit drei
eigenen Gegnern Schilde vor die Fernkämpfer geschickt, ohne Fehler (eine spätere reine Log-Korrektur lief noch nicht im Spiel).
**Nicht getestet:** ob die Schilde wirklich Truppen retten, der
lordjson-Block, `RemoveFromGroup`, Speichern/Laden, Mehrspieler.

## License / Lizenz

MIT, see [LICENSE](../LICENSE). Author: xCara. / MIT, siehe [LICENSE](../LICENSE). Autor: xCara.
