# More Siege Engines

*Deutsch weiter unten.*

AI mod for **Stronghold Crusader: Definitive Edition**: AI lords bring **more siege engines** to their attacks.

## What it changes

- **No engineer ramp.** The game recruits at most min(`siege_eng_amount`, 4 x previous attacks) engineers for an attack, so
  early attacks come with few or no engines. With the mod only `siege_eng_amount` counts.
- **Several passes.** The game builds each of the 8 slots of `siege_machines` once per attack. The mod runs this build step up
  to 3 times, as long as there are engineers left.

So `siege_eng_amount` decides how much a lord brings. Engineers per engine: catapult 2, trebuchet 3, siege tower 4,
ram 4, portable shield 1, fire ballista 2.

## Requirements, installation, settings

Game 2.8.0.2 (build 24816905), BepInEx 5, Script Extender 2.14+, APIShared 0.87.0+ (without it the mod has no effect).
Copy `xCara_MoreSiegeEnginesDE.dll` and `info.json` to `BepInEx\plugins\xCara_MoreSiegeEnginesDE\`.

Settings in `BepInEx\config\xcara.belagerungde.cfg`: `[Siege] NoEngineerRamp` = true, `Passes` = 3 (1 to 8),
`[General] Log` = true. Per AI lord in the `.lordjson` next to `"lord"` (overrides the cfg):
```json
"siege_engines": { "no_ramp": 1, "passes": 3 }
```

The mod patches two places in the game code (0x2CE73 and the call at 0x3C509) after checking the original bytes.

## Tested (2026-12-08, one map, custom AI lords, default settings)

- A lord on its second attack had 26 engineers (the game's limit would be 8) and 8 siege tents at once; the second pass
  built an additional trebuchet. Another lord had 16 engineers and up to 16 engines in the field.
- These runs used the private predecessor of this mod, which also contained ram code that now lives in
  [Raid Siege Rams](../xCara_RaidSiegeRamsDE).
- This release build (three custom AI lords and Saladin): up to 7 siege engines at once, up to 16 engineers, no errors.

**Not tested:** the first attack of a game, the `.lordjson` block, other values
for `Passes`, the game's own AI lords, saving and loading, multiplayer.

## Credits

Building the siege list repeatedly is also what **LargerSiegeForces** in
[AIC Tactics](https://github.com/Krarilotus/extension-aic-tactics) does for Crusader HD (UCP3). This mod is an independent
implementation for the Definitive Edition and contains no code from it.

---

## Deutsch

KI-Mod für **Stronghold Crusader: Definitive Edition**: KI-Gegner bringen **mehr Belagerungsgeräte** zum Angriff.

- **Ohne Anlauf-Grenze.** Das Spiel rekrutiert für einen Angriff höchstens min(`siege_eng_amount`, 4 x bisherige Angriffe)
  Ingenieure, frühe Angriffe kommen also mit wenigen oder keinen Geräten. Mit der Mod gilt nur `siege_eng_amount`.
- **Mehrere Durchläufe.** Das Spiel baut jeden der 8 Plätze von `siege_machines` einmal je Angriff. Die Mod wiederholt das
  bis zu 3-mal, solange Ingenieure übrig sind.

**Voraussetzungen:** Spielversion 2.8.0.2, BepInEx 5, Script Extender ab 2.14, APIShared ab 0.87.0 (ohne wirkungslos).
**Installation:** `xCara_MoreSiegeEnginesDE.dll` und `info.json` nach `BepInEx\plugins\xCara_MoreSiegeEnginesDE\`.
**Einstellungen:** `xcara.belagerungde.cfg` (`[Siege] NoEngineerRamp`, `Passes`) oder je KI der lordjson-Block
`"siege_engines"`.

**Getestet** (08.12.2026, eine Karte, eigene KI-Gegner, Standardwerte, mit dem privaten Vorgänger): beim zweiten Angriff
26 Ingenieure (Spielgrenze 8) und 8 Zelte gleichzeitig; bei einem anderen Gegner 16 Ingenieure und bis zu 16 Geräte.
Diese Release-Fassung (drei eigene KI-Gegner und Saladin): bis zu 7 Geräte gleichzeitig, bis zu 16 Ingenieure, keine Fehler.
**Nicht getestet:** der erste Angriff einer Partie, der lordjson-Block,
andere Werte für `Passes`, die KI-Gegner des Spiels, Speichern/Laden, Mehrspieler.

**Dank:** Dieselbe Idee setzt **LargerSiegeForces** in
[AIC Tactics](https://github.com/Krarilotus/extension-aic-tactics) für Crusader HD um. Diese Mod ist unabhängig neu
geschrieben und enthält keinen Code daraus.

## License / Lizenz

MIT, see [LICENSE](../LICENSE). Author: xCara. / MIT, siehe [LICENSE](../LICENSE). Autor: xCara.
