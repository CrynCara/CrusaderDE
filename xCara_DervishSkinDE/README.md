# Dervish Skin

*Deutsch weiter unten.*

New look for the **Eunuch** in **Stronghold Crusader: Definitive Edition**: a lean wandering **Qalandar dervish** with a
shaved head, a felt tunic, iron rings and two straight swords. Only the graphics change (all 1592 images of `body_eunuch`:
walking, standing, fighting, digging, three deaths; team colour on the sash and a patch). Stats, name, sounds and icons
stay as they are. It applies to **every** Eunuch, yours and the AI's.

## Requirements, installation, settings

Game 2.8.0.2, BepInEx 5, Script Extender 2.14+, APIShared 0.85.0+.
Copy `xCara_DervishSkinDE.dll`, `info.json` and the folder `LordVariantPackages` to
`BepInEx\plugins\xCara_DervishSkinDE\`. Switch off in `BepInEx\config\xcara.derwischskin.cfg`:
`[General] Enabled` = false.

## Tested (2026-12-07, one map)

Automated game with 6 against 6 Eunuchs: the package loaded without warnings (APIShared 0.85 and 0.87), the new graphics
and both team colours appear in screenshots of standing and fighting units.
Repeated with this release build on 2026-12-08: passed.

**Not tested:** a systematic in-game check of every animation (digging, deaths), other team
colours than the two in the test, other graphics mods that replace the Eunuch, multiplayer.

## Credits and sources

- Body and skin texture: [MakeHuman / MPFB](https://static.makehumancommunity.org/mpfb.html) system assets, **CC0**.
- Animations: [Mixamo](https://www.mixamo.com) by Adobe, royalty free. Only rendered images are included, no Mixamo
  animation or character files.
- Clothing, gear, weapons: own modelling in Blender.
- No images from the game are included. Size, camera, shadow and mask layout follow the game's sprites; the green channel
  of the mask uses average values measured on the original masks.

---

## Deutsch

Neues Aussehen für den **Eunuchen** in **Stronghold Crusader: Definitive Edition**: ein hagerer **Wander-Derwisch
(Qalandar)** mit geschorenem Kopf, Filzkittel, Eisenringen und zwei geraden Schwertern. Es ändert sich nur die Grafik
(alle 1592 Bilder von `body_eunuch`, Teamfarbe an Schärpe und Flicken); Werte, Name, Töne und Symbole bleiben. Gilt für
**alle** Eunuchen, deine und die der KI.

**Voraussetzungen:** Spielversion 2.8.0.2, BepInEx 5, Script Extender ab 2.14, APIShared ab 0.85.0.
**Installation:** `xCara_DervishSkinDE.dll`, `info.json` und den Ordner `LordVariantPackages` nach
`BepInEx\plugins\xCara_DervishSkinDE\`. Abschalten: `xcara.derwischskin.cfg`, `[General] Enabled` = false.

**Getestet** (07.12.2026, eine Karte): automatisches Spiel 6 gegen 6 Eunuchen, Paket ohne Warnungen geladen, neue Grafik
und beide Teamfarben auf Bildern stehender und kämpfender Einheiten.
Mit dieser Release-Fassung am 08.12.2026 wiederholt: bestanden.
**Nicht getestet:** eine gezielte Prüfung aller Animationen im Spiel, weitere
Teamfarben, andere Grafik-Mods für den Eunuchen, Mehrspieler.

**Quellen:** Körper und Hauttextur aus MakeHuman/MPFB (**CC0**), Bewegungen von Mixamo (Adobe, lizenzfrei; nur gerenderte
Bilder, keine Mixamo-Dateien), Kleidung und Ausrüstung selbst modelliert. Keine Bilder aus dem Spiel enthalten; für den
Grünkanal der Maske wurden Mittelwerte der Original-Masken gemessen.

## License / Lizenz

**Code:** MIT, see [LICENSE](../LICENSE). **Images** (everything in `LordVariantPackages/`): © xCara, **not** MIT — you may
use them only as part of this mod. Author: xCara.

**Code:** MIT, siehe [LICENSE](../LICENSE). **Bilder** (alles in `LordVariantPackages/`): © xCara, **nicht** MIT – sie
dürfen nur als Teil dieses Mods genutzt werden. Autor: xCara.
