# Responsive Input

> **Archived (2026-12-17):** replaced by [Speed & Input](../../xCara_SpeedAndInputDE) (its input part, same code). Do not install both. / **Archiviert:** ersetzt durch Speed & Input.

*Deutsch weiter unten.*

Mod for **Stronghold Crusader: Definitive Edition**: selecting, ordering and building respond faster to the mouse.

## Why

The game's simulation runs on its own thread and reads the mouse only when a simulation step starts, so a click first waits for the next
step. The game also draws before it reads the mouse, so the result shows one frame later. And the wait for the frame rate limit sits in the
middle of each frame: the minimap upload (`GameMap.ApplyRadarMap`, `Texture2D.Apply`) blocks there for about 13 ms until the previous
picture has been shown, so everything after it in the frame - including reading the click - is that much older.

## What it does

| Setting | Default | What it does |
|---|---|---|
| EarlyTick | true | The next simulation step starts at the click. The step after it is left out, so the game speed stays the same. |
| SameFrameMs | 8 | After a click the game waits up to this many milliseconds for the result and draws it in the same frame. 0 = off. |
| MaxQueuedFrames | 1 | Frames Unity may prepare ahead of the graphics card (Unity: 2). 0 = leave it. |
| NvidiaReflex | On | NVIDIA low latency mode, for this game only and while it runs. Your driver settings stay untouched. Off, On, Boost. No effect on other graphics cards. |
| Keys | true | Key presses (hotkeys, building shortcuts) also start the next step at once. |
| WaitAtFrameStart | true | The minimap upload, and with it the frame rate wait, moves from the middle of the frame to its start. The frame's own work then runs right before the picture is shown. The minimap is one frame later. |
| ClickAtFrameStart | true | A left click (select, place building) is given to the game at the start of the frame, so its step runs while the frame waits. Only when the mouse did not move since the last frame and is not over the interface. |
| ClickFromWindows | true | The left click is taken already when Windows reports it (low level mouse hook on its own thread; mouse buttons only, nothing is recorded or stored). The step is often finished before the game would even read the click. Needs a restart to switch. |
| Diagnostics | false | Writes a short summary to the log every five minutes (early steps, same-frame redraws, early clicks, freed buffers, fps). |
| FreezeGuard | true | If drawing a picture buffer throws an error (seen with a modded unit sprite), the game never gives that buffer back. After six such errors the picture freezes. The guard frees such buffers. |

Settings are in `BepInEx\config\xcara.responsiveinputde.cfg`, section `[Responsive Input]`.
In multiplayer only MaxQueuedFrames, NvidiaReflex, WaitAtFrameStart and FreezeGuard are active; the simulation is left alone.
Game speeds above 90 (spectator) get no early step and no early click.
If another mod handles left clicks itself (for example Bugfixes and QoL), ClickAtFrameStart and ClickFromWindows switch themselves off and
say so in the log; everything else stays active.

## How it works (hooks)

- `EditorDirector.Update` postfix: click/key read by the game, no step queued → queue one step now (EarlyTick), wait for it (SameFrameMs) and
  call `Director.Update` once more so the result is drawn in this frame.
- `Director.MyFixedUpdate` prefix: the next timer step after an early one is left out (steps per second unchanged).
- PlayerLoop `EarlyUpdate` system: early click hand-over (`updateLeftMouseStateForEngine(1)`, queued step), then the minimap upload.
- `GameMap.ApplyRadarMap` prefix: skipped inside `Director.Update`, done at the next frame start instead.
- `EditorDirector.updateLeftMouseStateForEngine` prefix: ignores the duplicate click after an early hand-over.
- `Director.Update` prefixes: FreezeGuard (orphaned buffers: locked, not being filled, seen twice), wait for the step of an early click.
- `WH_MOUSE_LL` hook thread: left button down in the game window (foreground, not covered) → early hand-over.
- NVAPI (`nvapi64.dll`): low latency mode and sleep before the frame reads input.

## Requirements, installation

Game 2.8.0.2 (build 24816905), BepInEx 5, Script Extender 2.14+. APIShared is not needed.
Copy `xCara_ResponsiveInputDE.dll` and `info.json` to `BepInEx\plugins\xCara_ResponsiveInputDE\`.

## Measured (2026-12-12, version 0.3.0)

Skirmish against three AI lords at about 58 fps (frame limit 59), 105 simulated clicks at random times per figure, mean / median / p95 in ms.
Start = the frame start at which the game reads the click; end = end of the `Director.Update` that draws the result (E1) and end of that
frame (E2). Reflex off in this series (it cannot work while the window is in the background).

| Game speed | Without E1 | 0.2.0 E1 | 0.3.0 E1 | 0.3.0 E2 |
|---|---|---|---|---|
| 40 | 49 / 50 / 69 | 10 / 7 / 26 | 2.0 / 0.6 / 6.4 | 3.8 / 2.4 / 8.5 |
| 60 | 40 / 34 / 69 | 15 / 8 / 49 | 2.1 / 0.5 / 6.6 | 3.8 / 2.0 / 11.2 |
| 90 | 36 / 34 / 50 | 18 / 9 / 75 | 3.0 / 0.5 / 12.0 | 5.3 / 1.9 / 18.9 |

From the moment Windows reports the click: without 43-56 ms, 0.3.0 10-11 ms (E1). Frame rate 0.3-0.5 fps lower, game speed unchanged,
no errors; the freeze guard caught 2-8 orphaned buffers per 20-minute run that would otherwise have frozen the picture.

## Measured (2026-12-11, version 0.1.0)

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
- **Keys:** auch Tastendrücke starten den nächsten Takt sofort.
- **WaitAtFrameStart:** Die Bildraten-Wartezeit (Minikarten-Upload wartet ~13 ms auf das Vorbild) liegt am Bildanfang statt in der
  Bildmitte. Das Bild arbeitet dann direkt vor dem Zeigen mit der neuesten Eingabe. Minikarte ein Bild später.
- **ClickAtFrameStart:** Linksklick (Auswahl, Gebäude setzen) schon am Bildanfang an das Spiel geben; nur wenn die Maus still steht und
  nicht über der Oberfläche ist.
- **ClickFromWindows:** Linksklick schon übernehmen, wenn Windows ihn meldet (Low-Level-Maus-Hook, nur Maustasten, nichts wird
  gespeichert). Umschalten wirkt nach Neustart.
- **Diagnostics:** alle fünf Minuten eine kurze Zusammenfassung im Log (aus).
- **FreezeGuard:** Wirft das Zeichnen eines Bildpuffers einen Fehler, bleibt der Puffer gesperrt; nach sechs solchen Fehlern friert das
  Bild ein. Der Schutz gibt solche Puffer frei.

Im Mehrspieler wirken nur MaxQueuedFrames, NvidiaReflex, WaitAtFrameStart und FreezeGuard.
Behandelt ein anderer Mod Linksklicks selbst (z. B. Bugfixes and QoL), schalten sich ClickAtFrameStart und ClickFromWindows ab und melden
das im Log; alles andere bleibt aktiv.

**Voraussetzungen:** Spielversion 2.8.0.2, BepInEx 5, Script Extender ab 2.14. APIShared wird nicht gebraucht.
**Installation:** `xCara_ResponsiveInputDE.dll` und `info.json` nach `BepInEx\plugins\xCara_ResponsiveInputDE\`.
**Einstellungen:** `BepInEx\config\xcara.responsiveinputde.cfg`.

**Gemessen** (Tabelle oben, 0.3.0): ab dem Bildanfang, an dem das Spiel den Klick liest, bis zum Ende von `Director.Update` mit dem Ergebnis
im Mittel 2–3 ms (ohne Mod 36–49 ms, 0.2.0 10–18 ms); ab dem Klick in Windows 10–11 ms. Bildrate 0,3–0,5 FPS niedriger, Spieltempo gleich.
**Nicht getestet:** Mehrspieler, Grafikkarten von AMD und Intel, die Mod allein. Flackert oder springt beim Klicken etwas, `SameFrameMs = 0` setzen.

## License / Lizenz

MIT, see [LICENSE](../LICENSE). Author: xCara. / MIT, siehe [LICENSE](../LICENSE). Autor: xCara.
