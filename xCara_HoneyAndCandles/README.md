# Honey & Candles

> **Requires APIShared 0.87.0 or newer. The current public APIShared release is 0.84.1, so this mod does not load yet. It will work as soon as APIShared 0.87 is published.**
>
> **Benötigt APIShared 0.87.0 oder neuer. Die aktuelle öffentliche APIShared-Version ist 0.84.1, deshalb lädt diese Mod noch nicht. Sie funktioniert, sobald APIShared 0.87 veröffentlicht ist.**

*Deutsch weiter unten.*

Economy mod for **Stronghold Crusader: Definitive Edition**: beehives, honey, wax, the candle maker and candles for the church.
Needs **xCara Core**. Works alone or together with **Sheep & Cloth**. Single player and editor only.

![Honey & Candles](docs/honey_and_candles.png)

## The chain

1. **Beehive** (farm page, own graphic). Only on fertile ground: all 9 tiles grass, at least 5 of them oasis or thick grass.
   Flower beds (good things) of the owner within 8 tiles raise the yield by 10 % each, up to 50 %.
2. A visible **beekeeper** alternately carries **honey** to the granary and **wax** to the stockpile.
3. **Honey** is the fifth food: eaten in turn with bread, cheese, meat and apples, counts for variety (five sorts +1 popularity).
   The granary panel and the food report show it; you can stop eating honey like any other food.
4. **Candle maker** (button next to the brewery, own graphic): a brewery whose brewer fetches wax and brings **candles** to the stockpile.
5. **Candles in chapel, church and cathedral**: the priest fetches candles from the stockpile. A church building with candles
   lengthens the blessing (125 / 150 / 200 %) and raises the blessed share (+10 / +15 / +20 points). Candles burn down over time.
6. With **xCara Core**: wax and candles in the market (buy/sell), in the stockpile panel and with own stack graphics; the **bazaar**
   takes candles (only while more than 10 lie in the stockpile – the church goes first).

**AI:** value `102` in the AIC farm list builds a beehive like a farm; AIV mapper `172` builds a candle maker. AI beehives deliver
wax while the AI has a candle maker; AI with a market sells surplus wax and candles; AI priests fetch candles.

## Requirements and installation

Game 2.8.0.2 (build 24816905), Script Extender 2.14+, APIShared 0.87.0+ with stockpile goods, **xCara Core 1.0.0**.
Copy `xCara_Core` and `xCara_HoneyAndCandles` into `BepInEx\plugins`. Settings: `BepInEx\config\xcara.honeyandcandles.cfg`.

## Main settings

| Section | Key | Default | Meaning |
|---|---|---|---|
| General | Enabled | true | beehive and honey (off = beehive stays Vanilla) |
| Honey | Production / Beekeeper / Edible | true | honey, visible beekeeper, honey as fifth food |
| Honey | HoneyPerLoad / WaxPerLoad / HoneySeconds / WaxSeconds | 7 / 2 / 43 / 42 | yield of the beekeeper |
| Ground | FertileOnly / MinOasisOrThickGrass / AiEdge | true / 5 / 1 | ground rule of the beehive |
| FlowerBeds | Bonus / Radius / PercentPerBed / MaxPercent / FlowerGround | true / 8 / 10 / 50 / true | flower-bed bonus, flowers around beehives (look only) |
| CandleMaker | Enabled / CandlesPerWax | true / 1 | candle maker |
| Chain | Enabled | true | wax and candles as stockpile goods |
| Church | Enabled, DurationPercent*, Bonus*, BurnSeconds*, StockMax*, PriestFetches, FetchBelowPercent | | candles in church buildings |
| Prices | Wax / Candles | 40 / 60 | gold for 5 pieces (market and AI) |
| Bazaar | CandleReserve | 10 | candles that stay for the church |
| AI | FarmListBeehive, BeehiveCountsAsFarm, AivMapper172, CandleChain, WaxMax, CandleMax | | AI behaviour |

Every key has a description in the config file. Most changes need a restart of the game.

## License

MIT, see `LICENSE` in the repository. Graphics are own work (generated images, no game pixels); the stockpile ground under the stacks
is taken from your own game at runtime.

---

# Honey & Candles (Deutsch)

Wirtschaftsmod für **Stronghold Crusader: Definitive Edition**: Bienenstock, Honig, Wachs, Kerzenzieher und Kerzen für die Kirche.
Braucht **xCara Core**. Läuft allein oder zusammen mit **Sheep & Cloth**. Nur Einzelspieler und Editor.

## Die Kette

1. **Bienenstock** (Farmen-Seite, eigene Grafik). Nur auf fruchtbarem Boden: alle 9 Felder Gras, mindestens 5 davon Oase oder dichtes Gras.
   Blumenbeete (Schöne Dinge) des Besitzers im Umkreis von 8 Feldern erhöhen den Ertrag um je 10 %, höchstens 50 %.
2. Ein sichtbarer **Imker** bringt abwechselnd **Honig** in den Kornspeicher und **Wachs** ins Lager.
3. **Honig** ist die fünfte Nahrung: wird im Wechsel mit Brot, Käse, Fleisch und Äpfeln gegessen und zählt für die Vielfalt
   (fünf Sorten +1 Beliebtheit). Kornspeicher-Panel und Nahrungsbericht zeigen ihn; Honig lässt sich wie jede Nahrung sperren.
4. **Kerzenzieher** (Knopf neben der Brauerei, eigene Grafik): eine Brauerei, deren Brauer Wachs holt und **Kerzen** ins Lager bringt.
5. **Kerzen in Kapelle, Kirche und Kathedrale**: der Priester holt Kerzen aus dem Lager. Ein Kirchengebäude mit Kerzen verlängert den
   Segen (125 / 150 / 200 %) und erhöht den Anteil Gesegneter (+10 / +15 / +20 Punkte). Kerzen brennen mit der Zeit ab.
6. Mit **xCara Core**: Wachs und Kerzen am Markt (kaufen/verkaufen), im Lager-Panel und mit eigener Stapelgrafik; der **Basar**
   nimmt Kerzen (nur solange mehr als 10 im Lager liegen – die Kirche geht vor).

**KI:** Wert `102` in der AIC-Farmliste baut einen Bienenstock wie eine Farm; AIV-Mapper `172` baut einen Kerzenzieher. KI-Bienenstöcke
liefern Wachs, solange die KI einen Kerzenzieher hat; KI mit Markt verkauft überschüssiges Wachs und Kerzen; KI-Priester holen Kerzen.

## Voraussetzungen und Installation

Spiel 2.8.0.2 (Build 24816905), Script Extender 2.14+, APIShared 0.87.0+ mit Lagerwaren, **xCara Core 1.0.0**.
`xCara_Core` und `xCara_HoneyAndCandles` nach `BepInEx\plugins` kopieren. Einstellungen: `BepInEx\config\xcara.honeyandcandles.cfg`
(Tabelle oben; jede Einstellung hat eine Beschreibung in der Datei, die meisten wirken erst nach einem Neustart).

## Lizenz

MIT, siehe `LICENSE`. Die Bilder in `Grafik` entstanden aus Spiel-Screenshots und erzeugten Bildern: Sie enthalten Spielpixel, aber keine originalen Spiel-Asset-Dateien.
Stapeln nimmt der Mod zur Laufzeit aus deinem Spiel.
