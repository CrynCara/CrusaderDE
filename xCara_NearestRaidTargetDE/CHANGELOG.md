# Changelog

## 0.2.1 (2026-12)

- Needs only the public APIShared 0.84.1. Before, the mod asked for 0.87.0, which is not released, so the Script Extender showed a
  warning about missing dependencies at every start. No change in the game.

## 0.2.0 (2026-12)

- Only reachable targets: the nearest buildings are checked in order with the game's own reachability check (0x0DECE0, the same function the attack order uses for rams); the first reachable one wins. If none of the nearest `MaxChecks` is reachable, the game's target stays.
- The enemy is the owner of the building the game chose (0.1.0 used the attack target +0x2BD4, which can differ from the raid target).

## 0.1.0 (2026-12)

- First public release.
