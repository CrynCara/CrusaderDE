# Changelog

## 0.2.0 (2026-12)

- Only reachable targets: the nearest buildings are checked in order with the game's own reachability check (0x0DECE0, the same function the attack order uses for rams); the first reachable one wins. If none of the nearest `MaxChecks` is reachable, the game's target stays.
- The enemy is the owner of the building the game chose (0.1.0 used the attack target +0x2BD4, which can differ from the raid target).

## 0.1.0 (2026-12)

- First public release.
