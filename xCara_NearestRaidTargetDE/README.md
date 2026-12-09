# Nearest Raid Target

*Deutsch weiter unten.*

AI mod for **Stronghold Crusader: Definitive Edition**: AI raid squads attack the **nearest** building instead of the
first one in the enemy's building list.

## Why

For cavalry and melee raid squads the game rolls a priority by building type and then takes the **first** building of that
type in the enemy's list (order of construction). Distance plays no role, so raids keep walking to the same old building.

## What it does

- Patches no game code. Twice a second it looks at the target of every raid squad.
- When the game sets a new target, the mod picks the building of the **same type** nearest to the squad and gives the same
  attack order the game gives.
- **Only reachable targets (0.2.0):** the candidates are checked nearest first with the game's own reachability check
  (0x0DECE0, the function the attack order uses for rams: a tile next to the building whose region the squad can reach, gates
  included). The first reachable building wins; if none of the nearest `MaxChecks` is reachable, the game's target stays.
- Unchanged: ranged and slave raid squads (they pick a random building).

## Requirements, installation, settings

Game 2.8.0.2 (build 24816905), BepInEx 5, Script Extender 2.14+, APIShared 0.87.0+ (without it the mod has no effect).
Copy `xCara_NearestRaidTargetDE.dll` and `info.json` to `BepInEx\plugins\xCara_NearestRaidTargetDE\`.

Settings in `BepInEx\config\xcara.raubzielde.cfg`, section `[General]`:

| Key | Default | Meaning |
|---|---|---|
| Enabled | true | mod on/off (restart needed) |
| Mode | SameType | `SameType`: keeps the AI's building type preference. `All`: nearest building of any type. |
| OnlyFor | empty | empty = all AI lords; otherwise custom lord names separated by `;` |
| MaxChecks | 12 | this many of the nearest buildings are checked for reachability |
| Log | true | write redirections to the log |

## Tested (2026-12-07/08, one map)

Two long games: 11 and 15 redirections (for example distance 104 to 91, 91 to 71); in 38 and 28 cases the game's target was
already the nearest. The runs used default settings and had another, unpublished AI attack mod of mine installed as well.
This release build: 14 redirections in one match, no errors.
0.2.0 (one long game, 90 game minutes): 19 redirections to reachable buildings, 147 times already the nearest reachable one,
22 times no reachable building of that type – the game's target stayed; no errors.

**Not tested:** the mod on its own, `Mode = All`, `OnlyFor`, saving and loading,
multiplayer.

---

## Deutsch

KI-Mod für **Stronghold Crusader: Definitive Edition**: Raubtrupps der KI greifen das **nächstgelegene** Gebäude an statt
des ersten in der Gebäudeliste des Gegners.

Das Spiel würfelt für Reiter und Nahkämpfer eine Vorliebe nach Gebäudetyp und nimmt dann das **älteste** Gebäude dieses
Typs, egal wo es steht. Die Mod lenkt den Trupp auf das nächste **erreichbare** Gebäude desselben Typs (Prüfung mit der
Spielfunktion 0x0DECE0; ist keins erreichbar, bleibt das Ziel des Spiels). Sie verändert keinen Spielcode.
Fernkämpfer- und Sklaventrupps bleiben unverändert.

**Voraussetzungen:** Spielversion 2.8.0.2, BepInEx 5, Script Extender ab 2.14, APIShared ab 0.87.0.
**Installation:** `xCara_NearestRaidTargetDE.dll` und `info.json` nach `BepInEx\plugins\xCara_NearestRaidTargetDE\`.
**Einstellungen:** `xcara.raubzielde.cfg` (`Enabled`, `Mode` = SameType/All, `OnlyFor`, `MaxChecks`, `Log`).

**Getestet** (07./08.12.2026, eine Karte): zwei lange Partien mit 11 und 15 Umlenkungen, zusammen mit einer weiteren,
unveröffentlichten Angriffs-Mod. Diese Release-Fassung: 14 Umlenkungen in einer Partie, keine Fehler.
0.2.0 (eine lange Partie): 19 Umlenkungen auf erreichbare Gebäude, 22-mal kein erreichbares Gebäude des Typs (Spielziel blieb), keine Fehler.
**Nicht getestet:** die Mod allein,
`Mode = All`, `OnlyFor`, Speichern/Laden, Mehrspieler.

## License / Lizenz

MIT, see [LICENSE](../LICENSE). Author: xCara. / MIT, siehe [LICENSE](../LICENSE). Autor: xCara.
