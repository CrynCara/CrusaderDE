# Changelog

## 1.0.0 (2026-12)

- First release as a separate package, split from the private prototype BienenstockDE 0.21.0 (same game behaviour).
- English names for folders, config keys, save entries and log prefixes; visible texts in German and English.
- Single player and editor only.
- Fix: the weaver walks back to the nearest side of his workshop (a blocked tile on the right side kept him from ever delivering).
- The worker line of the weaver panel shows what the weaver is doing (walking to the herd, shearing, weaving …) instead of the tanner's "Waiting for cows"; real tanners keep their text.
- Wider build button: the weaver now fills its place in the build menu.
- Own building art (Crusader style): weaver and sheepfold no longer look like tanner and hunter's hut; only marked buildings change, also the AI's.
- Stronghold style for weaver, sheepfold and wool stacks (xCara Core Graphics.BuildingStyle; Stockpile.WoolStackRoof = auto follows it).
- The weaver carries the woollen goods to the stockpile sector and books them there, then walks back (no goods sprite yet). Stockpile full: he waits with them, nothing is lost.
