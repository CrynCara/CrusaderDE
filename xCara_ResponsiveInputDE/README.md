# Responsive Input

*Deutsch weiter unten.*

Mod for **Stronghold Crusader: Definitive Edition**: selecting, ordering and building respond faster to the mouse.

## Why

The game's simulation runs on its own thread and reads the mouse only when a simulation step starts, so a click first waits for the next
step. The game also draws before it reads the mouse, so the result shows one frame later.

## What it does

| Setting | Default | What it does |
|---|---|---|
| EarlyTick | true | The next simulation step starts at the click. The step after it is left out, so the game speed stays the same. |
| SameFrameMs | 8 | After a click the game waits up to this many milliseconds for the result and draws it in the same frame. 0 = off. |
| MaxQueuedFrames | 1 | Frames Unity may prepare ahead of the graphics card (Unity: 2). 0 = leave it. |
| NvidiaReflex | On | NVIDIA low latency mode, for this game only and while it runs. Your driver settings stay untouched. Off, On, Boost. No effect on other graphics cards. |

Settings are in `BepInEx\config\xcara.responsiveinputde.cfg`, section `[Responsive Input]`.
In multiplayer only MaxQueuedFrames and NvidiaReflex are active; the simulation is left alone.

## Requirements, installation

Game 2.8.0.2 (build 24816905), BepInEx 5, Script Extender 2.14+. APIShared is not needed.
Copy `xCara_ResponsiveInputDE.dll` and `info.json` to `BepInEx\plugins\xCara_ResponsiveInputDE\`.

## Measured (2026-12-11)

Skirmish with four AI lords at 59 fps, Script Extender 2.15.2, GeForce RTX 2080 Ti, 240 simulated clicks per figure. Time from the click
until its result is in the drawn frame, without graphics card and monitor:

| Game speed | Without | With |
|---|---|---|
| 40 | 23.6 ms | 5.8 ms |
| 60 | 19.4 ms | 5.7 ms |
| 90 | 15.3 ms | 6.5 ms |

"Without" already has MaxQueuedFrames and Reflex switched on; their own gain was not measured. Game speed and frame rate stayed the same,
no errors.

**Not tested:** multiplayer, AMD and Intel graphics cards, the mod on its own. If something flickers or jumps at a click, set
`SameFrameMs = 0`.

---

## Deutsch

Mod für **Stronghold Crusader: Definitive Edition**: Auswählen, Befehle und Bauen reagieren schneller auf die Maus.

Das Spiel liest die Maus nur zu Beginn eines Spieltakts und zeichnet, bevor es sie liest. Ein Klick wartet also erst auf den nächsten Takt
und dann noch auf das nächste Bild.

- **EarlyTick:** Der nächste Spieltakt startet beim Klick, der folgende entfällt dafür. Das Spieltempo bleibt gleich.
- **SameFrameMs:** Nach einem Klick wartet das Spiel höchstens so viele Millisekunden auf das Ergebnis und zeigt es im selben Bild. 0 = aus.
- **MaxQueuedFrames:** kürzere Bild-Warteschlange. 0 = nicht ändern.
- **NvidiaReflex:** NVIDIA-Modus für geringe Latenz, nur für dieses Spiel und nur solange es läuft. Der Treiber bleibt unverändert.
  Auf anderen Grafikkarten ohne Wirkung.

Im Mehrspieler wirken nur die letzten beiden Punkte.

**Voraussetzungen:** Spielversion 2.8.0.2, BepInEx 5, Script Extender ab 2.14. APIShared wird nicht gebraucht.
**Installation:** `xCara_ResponsiveInputDE.dll` und `info.json` nach `BepInEx\plugins\xCara_ResponsiveInputDE\`.
**Einstellungen:** `BepInEx\config\xcara.responsiveinputde.cfg`.

**Gemessen** (Tabelle oben): Bei Spieltempo 60 sinkt die Zeit vom Klick bis ins Bild von 19 auf 6 ms, ohne Grafikkarte und Monitor.
**Nicht getestet:** Mehrspieler, Grafikkarten von AMD und Intel, die Mod allein. Flackert oder springt beim Klicken etwas, `SameFrameMs = 0` setzen.

## License / Lizenz

MIT, see [LICENSE](../LICENSE). Author: xCara. / MIT, siehe [LICENSE](../LICENSE). Autor: xCara.
