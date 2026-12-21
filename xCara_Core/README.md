# xCara Core

> **Requires APIShared 0.87.0 or newer. The current public APIShared release is 0.84.1, so this mod does not load yet. It will work as soon as APIShared 0.87 is published.**
>
> **Benötigt APIShared 0.87.0 oder neuer. Die aktuelle öffentliche APIShared-Version ist 0.84.1, deshalb lädt diese Mod noch nicht. Sie funktioniert, sobald APIShared 0.87 veröffentlicht ist.**

*Deutsch weiter unten.*

Shared base of the xCara economy mods for **Stronghold Crusader: Definitive Edition**. On its own it changes nothing in the game.
Install it together with at least one chain:

- **Honey & Candles** – beehive, honey, wax, candle maker, candles for the church
- **Sheep & Cloth** – sheepfold with a herd, weaver, woollen goods

Single player and editor only. Multiplayer is not supported.

![xCara Core](docs/core.png)

## What Core provides

| Part | For the player |
|---|---|
| Bazaar | Marked inn without innkeeper (button on the food-processing page). Hands out the luxury goods of the installed chains (candles, woollen goods) to your citizens and gives popularity: coverage share plus a bonus per offered good. Own row in the popularity report. Without a chain the button stays hidden. |
| Own stockpile goods | Goods of the chains lie on stockpile sectors with their own stack graphics, appear in the stockpile panel and can be bought and sold in the resources tab of the market. |
| AI | AI players with a market sell surplus own goods over their AIC limit; chains can add farm-list values and AI castle-plan mappers (e.g. 173 = bazaar). Optional fix: AI hop farms count as farms (from UCP3). |
| Build menu | Every extra build button of the chains is put on one grid per page, with own button images. |
| Languages | German and English, following the game language (`[General] Language = auto|de|en`). |

## Requirements

- Game version 2.8.0.2 (build 24816905). Native parts check the hash of `CrusaderDE.dll` and stay off for any other build.
- Script Extender 2.14 or newer (BepInEx 5)
- APIShared 0.87.0 or newer **with stockpile goods** (`NativeStockpileGood`)

## Installation

Copy the folder `xCara_Core` into `BepInEx\plugins` of the game, then one or both chain folders. Settings are in
`BepInEx\config\xcara.core.cfg` (created at the first start).

## Settings (xcara.core.cfg)

| Section | Key | Default | Meaning |
|---|---|---|---|
| General | Language | auto | auto, de or en |
| Bazaar | Enabled | true | bazaar button and function |
| Bazaar | StockMax / CitizensPerBazaar / ConsumeSeconds / MaxCoverage / PerSort | 20 / 60 / 30 / 4 / 1 | stock per good, supplied citizens, consumption, popularity |
| Market | Enabled / BuyFactor | true / 2 | own goods in the market; buy price = sell price × factor |
| Stockpile | PanelX / PanelY / StackArt | 190 / 20 / true | position of the own-goods lines in the stockpile panel; own stack graphics |
| AI | Sell / SellSeconds | true / 20 | AI sells surplus own goods |
| AI | HopsCountAsFarm | true | AI hop farms count against max_farms |
| AI | FarmListMaxFailures | 2 | the AI skips a farm-list value of a chain after so many failed placements |

## For mod authors

Core is meant to be reused by further chains. A chain announces itself in `Awake`:

```csharp
CorePlugin.AddChain(Guid, onLibraryLoaded: module => { /* own native sites */ }, onApiReady: () => { /* goods, variants, ticks */ });
CoreGoods.Declare(new CoreGood(Guid, "my_good", () => Texts.Get("my.good"), stackSize: 48, lookGood: 6) { SellPrice = 50, BazaarGood = true });
var v = new BuildingVariant(Guid, "My variant", eStructs.STRUCT_TANNERS_WORKSHOP, "my-table", "Mod.Save.Id");
new VariantUi(v, "MyXamlButton", icon, row, "ButtonBuildTanner", "STRUCT_TANNERS_WORKSHOP", 85, title, line1, line2, "ButtonBuildArmourer", 10f, folder, "image");
AiFarmList.Register(value, mapper, costStub, countsAsFarm, name);   AivMappers.Register(mapper, templateMapper, name);
GroundRules.Register(eMappers.X, size, minOasis, aiEdge);
```

Native sites are registered in APIShared's `NativeSiteRegistry` (groups `xCara.AivMappers`, `xCara.AiFarmList`, `xCara.HopCount`).

## License

MIT, see `LICENSE`. The images in `Grafik` were made from game screenshots and generated images: they contain game pixels but no original game asset files.

---

# xCara Core (Deutsch)

Gemeinsame Grundlage der xCara-Wirtschaftsmods für **Stronghold Crusader: Definitive Edition**. Allein ändert Core nichts am Spiel.
Installiere es zusammen mit mindestens einer Kette:

- **Honey & Candles** – Bienenstock, Honig, Wachs, Kerzenzieher, Kerzen für die Kirche
- **Sheep & Cloth** – Schäferei mit Herde, Weber, Wollwaren

Nur Einzelspieler und Editor. Mehrspieler wird nicht unterstützt.

## Was Core bereitstellt

| Teil | Für den Spieler |
|---|---|
| Basar | Markiertes Gasthaus ohne Wirt (Knopf auf der Seite Nahrungsverarbeitung). Verteilt die Luxuswaren der installierten Ketten (Kerzen, Wollwaren) an die Bürger und gibt Beliebtheit: Anteil der versorgten Bürger plus Zuschlag je angebotener Ware. Eigene Zeile im Beliebtheitsbericht. Ohne Kette bleibt der Knopf verborgen. |
| Eigene Lagerwaren | Waren der Ketten liegen mit eigener Stapelgrafik auf Lagerfeldern, stehen im Lager-Panel und lassen sich im Ressourcen-Reiter des Markts kaufen und verkaufen. |
| KI | KI-Spieler mit Markt verkaufen überschüssige eigene Waren über ihrer AIC-Grenze; Ketten können Farmlisten-Werte und KI-Bauplan-Mapper anmelden (z. B. 173 = Basar). Wahlweise zählen KI-Hopfenfarmen als Farm (aus UCP3). |
| Baumenü | Alle zusätzlichen Knöpfe der Ketten stehen je Seite auf einem gemeinsamen Raster, mit eigenen Knopfbildern. |
| Sprachen | Deutsch und Englisch, je nach Spielsprache (`[General] Language = auto|de|en`). |

## Voraussetzungen

- Spielversion 2.8.0.2 (Build 24816905). Die nativen Teile prüfen den Hash von `CrusaderDE.dll` und bleiben bei jedem anderen Build aus.
- Script Extender 2.14 oder neuer (BepInEx 5)
- APIShared 0.87.0 oder neuer **mit Lagerwaren** (`NativeStockpileGood`)

## Installation

Den Ordner `xCara_Core` nach `BepInEx\plugins` des Spiels kopieren, dann einen oder beide Ketten-Ordner. Die Einstellungen stehen in
`BepInEx\config\xcara.core.cfg` (wird beim ersten Start angelegt). Die Bedeutung der Schlüssel steht in der englischen Tabelle oben
und als Beschreibung in der Datei.

## Lizenz

MIT, siehe `LICENSE`. Die Bilder in `Grafik` entstanden aus Spiel-Screenshots und erzeugten Bildern: Sie enthalten Spielpixel, aber keine originalen Spiel-Asset-Dateien.
