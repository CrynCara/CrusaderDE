# Raid Siege Rams

*Deutsch weiter unten.*

AI mod for **Stronghold Crusader: Definitive Edition**: AI **raid rams** drive to the enemy like raid troops and batter one
building after the other. In the unmodded game a ram from a raid tent never gets an order and stays at the tent.

Needs **Raid Tent Spawning Fix** (it makes the AI place raid tents at all and gives rams from them the raid role 21).
Only lords with **193** (ram tent) in `harrasment_machines` build raid rams.

## How it works

The mod only calls game functions; it patches nothing.

- **On the way:** the game keeps a distance map per player (walking distance to that player's buildings, only along walkable
  connections). Like raid troops (unit logic 0x1520D0) the ram uses the game's path search 0x0EF330 with growing radius
  (5 … 120 steps) to find the reachable tile with the lowest value and drives there (move 0x196280). Buildings behind closed
  walls have no value, so rams only go for what they can reach.
- **At the target** (distance value ≤ 15): the ram drives to a tile right next to the nearest enemy building (0x0DECE0) and
  attacks it with the same unit fields the game's attack order sets for rams. When the building falls, it takes the next.
- The game's group attack order only works for rams in a special state (+0xA0C = 4) that raid rams never have – this is why
  they used to stand still.

## Requirements, installation, settings

Game 2.8.0.2 (build 24816905), Script Extender 2.14+, APIShared 0.87.0+ (simulation tick), Raid Tent Spawning Fix.
Copy `xCara_RaidSiegeRamsDE` into `BepInEx\plugins`. Settings: `BepInEx\config\xcara.raidsiegeramsde.cfg`:
`[RaidRams] Enabled` = true, `[General] Log` = true.

Per AI lord in the `.lordjson` next to `"lord"` (overrides the cfg):
```json
"raid_rams": { "enabled": 1 }
```

## Tested (2026-12-08)

Rams drove up to 283 steps to the enemy; at the target they tore down buildings one after the other (12 attacks in one game,
a building destroyed about 6 seconds after the ram arrived). Some rams are lost to enemy towers on the way – as with troops.

---

## Deutsch

KI-Mod für **Stronghold Crusader: Definitive Edition**: **Raubzug-Rammen** der KI fahren wie Raubzug-Truppen zum Gegner und
reißen ein Gebäude nach dem anderen ein. Ohne die Mod bekommt eine Ramme aus dem Raubzug-Zelt nie einen Befehl und bleibt stehen.

Braucht **Raid Tent Spawning Fix** (die KI stellt damit überhaupt Raubzug-Zelte auf, Rammen daraus bekommen die Raubzug-Rolle 21).
Raubzug-Rammen baut nur, wer **193** (Rammenzelt) in `harrasment_machines` hat.

**Unterwegs** folgt die Ramme dem Entfernungsfeld des Spiels zum Gegner – nur über erreichbare Wege, genau wie die Truppen.
**Am Ziel** fährt sie direkt an das nächste Gebäude und greift es an, danach das nächste. Die Mod ruft nur Spielfunktionen auf
und verändert keinen Spielcode.

**Einstellungen:** `xcara.raidsiegeramsde.cfg` (`[RaidRams] Enabled`, `[General] Log`), lordjson-Block `"raid_rams"`.

## License / Lizenz

MIT, see [LICENSE](../LICENSE). / MIT, siehe [LICENSE](../LICENSE).
