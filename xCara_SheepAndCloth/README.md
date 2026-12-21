# Sheep & Cloth

> **Requires APIShared 0.87.0 or newer. The current public APIShared release is 0.84.1, so this mod does not load yet. It will work as soon as APIShared 0.87 is published.**
>
> **Benötigt APIShared 0.87.0 oder neuer. Die aktuelle öffentliche APIShared-Version ist 0.84.1, deshalb lädt diese Mod noch nicht. Sie funktioniert, sobald APIShared 0.87 veröffentlicht ist.**

*Deutsch weiter unten.*

Economy mod for **Stronghold Crusader: Definitive Edition**: sheepfold with a herd, weaver and woollen goods.
Needs **xCara Core**. Works alone or together with **Honey & Candles**. Single player and editor only.

![Sheep & Cloth](docs/sheep_and_cloth.png)

## The chain

1. **Sheepfold** (farm page, own button): a hunter's hut on grass whose hunter becomes a shepherd. He does not hunt and keeps a herd
   (2 animals at start, up to 12) on the pasture around the hut. If the shepherd falls, the herd turns wild.
   Foreign hunters never hunt a kept herd; your own hunters only animals above the breeding stock (6).
2. **Weaver** (weapons page, own button): a tanner who fetches no cows but goes to the herd of your sheepfold, shears an animal and
   weaves **2 woollen goods**. The wool grows back in 180 s.
3. **Woollen goods** are a stockpile good with own stack graphics (palm or straw roof), shown in the stockpile panel, tradable in the
   market and handed out by the **bazaar** of xCara Core.

**AI:** value `7` in the AIC farm list builds a sheepfold like a farm (does not count against max_farms); AIV mappers `174`
(sheepfold) and `188` (weaver). AI players with a market sell surplus woollen goods.

## Requirements and installation

Game 2.8.0.2 (build 24816905), Script Extender 2.14+, APIShared 0.87.0+ with stockpile goods and wildlife herds, **xCara Core 1.0.0**.
Copy `xCara_Core` and `xCara_SheepAndCloth` into `BepInEx\plugins`. Settings: `BepInEx\config\xcara.sheepandcloth.cfg`.

## Main settings

| Section | Key | Default | Meaning |
|---|---|---|---|
| Sheepfold | Enabled / HerdMax / StartAnimals / PastureRadius / NewHerdSeconds | true / 12 / 2 / 14 / 60 | sheepfold and herd |
| Sheepfold | BreedingStock / HuntRule | 6 / true | who may hunt the herd |
| Weaver | Enabled / WoolSeconds / WeaveSeconds / GoodsPerShearing | true / 180 / 20 / 2 | weaver |
| Stockpile | WoollenGoodsPlaceholder / WoolStackRoof | 6 / crusader | placeholder look without the mod; palm (crusader) or straw (stronghold) roof |
| Prices | WoollenGoods | 60 | gold for 5 pieces (market and AI) |
| AI | FarmListSheepfold | true | value 7 in the farm list |

## License

MIT, see `LICENSE`. The images in `Grafik` were made from game screenshots and generated images: they contain game pixels but no original game asset files.

---

# Sheep & Cloth (Deutsch)

Wirtschaftsmod für **Stronghold Crusader: Definitive Edition**: Schäferei mit Herde, Weber und Wollwaren.
Braucht **xCara Core**. Läuft allein oder zusammen mit **Honey & Candles**. Nur Einzelspieler und Editor.

## Die Kette

1. **Schäferei** (Farmen-Seite, eigener Knopf): eine Jägerhütte auf Gras, deren Jäger Schäfer wird. Er jagt nicht und hütet eine Herde
   (2 Tiere zu Beginn, bis zu 12) auf der Weide um die Hütte. Fällt der Schäfer, wird die Herde wild.
   Fremde Jäger jagen eine gehütete Herde nie, eigene nur Tiere über dem Stamm (6).
2. **Weber** (Waffen-Seite, eigener Knopf): ein Gerber, der keine Kühe holt, sondern zur Herde der eigenen Schäferei geht, ein Tier
   schert und **2 Wollwaren** webt. Die Wolle wächst in 180 s nach.
3. **Wollwaren** sind eine Lagerware mit eigener Stapelgrafik (Palm- oder Strohdach), stehen im Lager-Panel, lassen sich am Markt
   handeln und werden vom **Basar** aus xCara Core verteilt.

**KI:** Wert `7` in der AIC-Farmliste baut eine Schäferei wie eine Farm (zählt nicht gegen max_farms); AIV-Mapper `174` (Schäferei)
und `188` (Weber). KI-Spieler mit Markt verkaufen überschüssige Wollwaren.

## Voraussetzungen und Installation

Spiel 2.8.0.2 (Build 24816905), Script Extender 2.14+, APIShared 0.87.0+ mit Lagerwaren und Herden, **xCara Core 1.0.0**.
`xCara_Core` und `xCara_SheepAndCloth` nach `BepInEx\plugins` kopieren. Einstellungen: `BepInEx\config\xcara.sheepandcloth.cfg`
(Tabelle oben; jede Einstellung hat eine Beschreibung in der Datei).

## Lizenz

MIT, siehe `LICENSE`. Die Bilder in `Grafik` entstanden aus Spiel-Screenshots und erzeugten Bildern: Sie enthalten Spielpixel, aber keine originalen Spiel-Asset-Dateien.
