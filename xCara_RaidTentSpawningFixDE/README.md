# Raid Tent Spawning Fix

*Deutsch weiter unten.*

Bug fix for **Stronghold Crusader: Definitive Edition**: AI lords place their **raid siege engines** again
(`harrasment_machines`: catapult, battering ram, fire ballista). Without it, AI lords practically never build them.

## The bug

To place the raid tent the AI looks for a free 5×5 cell (0x54CC0 → 0x58BE0). It uses the region of the tile
*(keepX/5·5, keepY/5·5)* as reference, and every candidate must be connected to that region.

- If that tile lies on a building (often the keep itself) its region is 0. Then **no** cell is connected and the AI never
  places a raid tent.
- Otherwise the game only accepts completely empty cells. Around a developed castle there are none, so the search runs far
  out, often to an enemy castle, where placing fails because of enemies or unwalkable ground.

## The fix

- The mod finds the spot itself: the nearest free cell (3×3 tiles for the tent) **around the AI's own keep**, in the main
  region around the castle, reachable from outside the castle and away from foreign units.
- Two small code caves in the raid routine 0x2ECD0:
  - instead of `call 0x54CC0` at 0x2EF28: returns the spot found, otherwise the original search runs;
  - instead of `call 0x6D580` at 0x2EF8A: records whether the tent was placed. A rejected spot is blocked and the next one used.
- **Rams:** catapults and fire ballistas leave the tent with raid role 21, rams with role 0. The mod gives rams from its tents
  role 21 and the raid target, so **Raid Siege Rams** can lead them to the enemy.
- Without a spot the game behaves as without the mod.

## Important for AI files (.lordjson)

- The AI only forms raids with siege engines from **500 gold** on.
- `max_harrasment_machines` must be greater than 0, and the **first** entry of `harrasment_machines` must not be 0.
- Valid values are tent numbers: **190** catapult, **193** battering ram, **358** fire ballista. Other numbers (e.g. 50 =
  fletcher) give no raid engine. At game start the mod logs per AI whether the list is usable.

## Requirements, installation, settings

Game 2.8.0.2 (build 24816905), Script Extender 2.14+, APIShared 0.87.0+ (simulation tick, native site registry).
Copy `xCara_RaidTentSpawningFixDE` into `BepInEx\plugins`. Settings: `BepInEx\config\xcara.raidtentspawningfixde.cfg`:

- `[RaidTents] Enabled` = true
- `[RaidTents] Radius` = 12 (cells of 5 tiles around the keep)
- `[RaidTents] EnemyDistance` = 8 (tiles)
- `[RaidTents] BlockTicks` = 3000 (game ticks a used or rejected spot stays blocked)
- `[RaidTents] MarkRams` = true
- `[General] Log` = true

Per AI lord in the `.lordjson` next to `"lord"` (overrides the cfg):
```json
"raid_tents": { "enabled": 1, "radius": 12, "enemy_distance": 8 }
```

## Tested (2026-12-08)

Without the mod no AI placed a single raid tent in five test games. With it: 12, 23 and 6+ tents in three games,
1–2 rejected spots per game replaced at once; raid catapults, fire ballistas and rams in the field.

---

## Deutsch

Fehlerbehebung für **Stronghold Crusader: Definitive Edition**: KI-Gegner stellen ihre **Raubzug-Belagerungsgeräte** wieder
auf (`harrasment_machines`: Katapult, Ramme, Feuerballiste). Ohne die Mod baut die KI sie praktisch nie.

**Der Fehler:** Für das Raubzug-Zelt sucht die KI eine freie 5×5-Zelle. Als Bezug nimmt sie die Region des Feldes
(Bergfried/5·5). Liegt dieses Feld auf einem Gebäude (oft dem Bergfried selbst), findet die Suche nie einen Platz. Sonst läuft sie
wegen der verbauten Burg weit hinaus, oft bis zu fremden Burgen, und das Aufstellen scheitert dort.

**Die Lösung:** Die Mod sucht den Platz selbst – die nächste freie Stelle am eigenen Bergfried, auf der Hauptregion der Burg, von
außerhalb der Burg erreichbar, mit Abstand zu fremden Einheiten – und gibt ihn dem Spiel. Abgelehnte Plätze werden gesperrt, dann
kommt der nächste. Rammen aus diesen Zelten bekommen die Raubzug-Rolle 21; **Raid Siege Rams** führt sie dann zum Gegner.

**Für die KI-Dateien:** Raubzüge mit Belagerungsgeräten erst ab **500 Gold**; `max_harrasment_machines` > 0; der **erste**
Eintrag von `harrasment_machines` nicht 0; gültige Werte **190** Katapult, **193** Ramme, **358** Feuerballiste (50 = Bognerei
stellt nichts). Beim Spielstart meldet die Mod je KI im Log, ob die Liste passt.

**Einstellungen:** siehe oben (`xcara.raidtentspawningfixde.cfg`, lordjson-Block `"raid_tents"`).

## License / Lizenz

MIT, see [LICENSE](../LICENSE). / MIT, siehe [LICENSE](../LICENSE).
