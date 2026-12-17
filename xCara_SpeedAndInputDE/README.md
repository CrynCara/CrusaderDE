# Speed & Input

*Deutsch weiter unten.*

Mod for **Stronghold Crusader: Definitive Edition** in two parts:

- **Speed:** a game speed above 90 really arrives (up to about 1200 simulation steps per second), and large maps run lighter at every
  speed (minimap drawn only as often as it can change, an empty Script Extender pass left out).
- **Input:** clicks and keys take effect faster (the next step starts at the click, short frame queue, NVIDIA Reflex).

It replaces the two earlier mods **True Game Speed** and **Responsive Input**. Remove their folders (`xCara_TrueGameSpeedDE`,
`xCara_ResponsiveInputDE`) before installing; with one of them still there this mod does not load. Settings are in
`BepInEx\config\xcara.speedandinputde.cfg`, sections `[Speed]` and `[Input]` (same keys as before).

## Speed

### Why

The Script Extender lets you raise the game speed far above 90 (`MaxGameSpeed`, up to 1500). But the game does not follow: at "speed 400"
or "speed 1200" only about 140–170 simulation steps per second run, hardly more than at speed 150. Four things hold it back:

1. The game timer queues one step per tick and is imprecise.
2. Every step needs one of six picture buffers; the game frees at most three per frame and drops the step when none is free.
3. Every step redraws the whole minimap and exports everything in view, although only one picture per frame can be shown.
4. Every step builds a large game state object and the main thread processes every step separately.

### What it does

Above speed 90 the mod removes these four brakes. The simulation itself is not changed: every step is still computed, in the same order.
Only work for pictures that nobody would ever see is left out.

Measured in a spectator game with four AI lords and about 30 other mods (steps per real second; 40 steps = one game second):

| Speed set | Without the mod | With the mod |
|---|---|---|
| 90 | 90 | 90 |
| 300 | 140–170 | 300 |
| 500 | 135–175 | 470–500 |
| 800 | 115–165 | 780–800 |
| 1200 | 165 | 1080–1190 with the PC at 37 % CPU load, 550–1020 at 43–72 % (other programs running) |

The limit is now the simulation itself: one step takes about 0.7 ms, so about 1300 steps per second is the most one game can do; late
in a game with big armies it is less. Settings above 1200 bring nothing.

**At speed 90 and below** the speed part only draws the minimap every 16 steps instead of on every step (single player;
`MinimapDecoupleUpTo90`) and leaves out the empty Script Extender pass. **In multiplayer** it does nothing.

### What you should know

- At high speed, units and tiles are refreshed once per frame. Things that appear and vanish between two frames are never drawn. The
  minimap is drawn as often as your screen shows pictures, at most 60 times per second (a running knight moves one minimap pixel every
  14 ms at speed 1200).
- In a game you play yourself (not spectator), the full display export stays on for every step, because the game takes the data under
  the mouse pointer from it. The gain is then smaller. Playing by mouse above speed 90 was not tested by hand.
- **Saving at high speed works with this mod.** Without it the game silently skips the save when steps are waiting, which is always the
  case at a high speed the PC cannot keep up with.
- Parts of the mod change calls inside `CrusaderDE.dll` in memory (nothing on disk). They check the original bytes first; after a game
  update they switch themselves off and say so in the log, and the rest keeps working.

### Settings

File `BepInEx\config\xcara.speedandinputde.cfg`, section `[Speed]`. The defaults are the measured best; you normally need none
of them.

| Setting | Default | What it does |
|---|---|---|
| Enabled | true | Master switch. false = the game runs as without the mod. |
| ClockCredit | true | Steps are credited by the clock instead of one per timer tick. |
| DrainAllBuffers | true | The main thread takes all finished picture buffers per frame, not only three. |
| NoDrop | true | When no buffer is free the step waits instead of being dropped. |
| ExtraBuffers | 10 | Additional picture buffers (about 33 MB each), created at the first speed above 90. 0 measured the same speed and saves about 330 MB. |
| MergeSteps | 128 | Display records of up to this many steps are merged into one buffer. 1 = off. |
| ExportOnDemand | true | The full display export runs only for steps that are shown, one per frame. |
| ExportOnDemandOnlySpectator | true | ...only in spectator games. In a played game every step keeps its export (mouse pointer data). |
| MaxHiddenMs | 50 | A full export at the latest after this many milliseconds. |
| MinimapDecouple | true | The minimap is not redrawn on every step. |
| MinimapMaxFps | 60 | Above speed 90: minimap at most this many times per second, never more often than the screen's refresh rate (0 = use `MinimapEveryMs`). |
| MinimapEveryMs | 50 | Only with MinimapMaxFps = 0: minimap at most every this many milliseconds. |
| MinimapDecoupleUpTo90 | true | At speed 90 and below, single player only: draw the minimap every `MinimapEveryTicksUpTo90` (16) steps instead of on every step. On large maps a step takes about a third of the time. |
| SkipIdleTriggerScan | true | Leave out the Script Extender's search for units in trigger zones while there is no zone (skirmish). Same result. |
| LeanState | true | The game state object is built only for shown steps and when a watched value changed. Set to false if a message, speech line or video ever seems to be missing at high speed. |
| ThinSound | false | Leave out sound effects of steps that are not shown. |
| UiOncePerFrame | true | The HUD is updated once per frame instead of once per buffer. |
| MinUnityFps / GapEveryMs | 20 / 15 | Short pauses of the simulation so that the picture keeps 50–60 frames per second. |
| TimerResolution1ms / NoPowerThrottling | true / true | Windows timing for this game while the speed is above 90; reset afterwards. |
| SimSelfCredit, SimThreadPriority, FreeBufferGate, FrameBudgetMs, MaxBuffersPerFrame, BacklogMs, WaitMs, LazyBuffers, MinTimerMs | – | Fine tuning; measured without gain or only for experiments. Leave as they are. |

Section `[Diagnostics]`: `Enabled` (default false) writes a line with counters to the log every `Seconds`; `FreezeGuard` (default true)
frees picture buffers that an error while drawing left locked (once for both parts, setting `[Diagnostics] FreezeGuard`).

### Requirements, installation

Game 2.8.0.2 (build 24816905), BepInEx 5, Script Extender 2.14 or newer. APIShared is not needed.
Copy `xCara_SpeedAndInputDE.dll` and `info.json` to `BepInEx\plugins\xCara_SpeedAndInputDE\`.
Set the highest speed in the Script Extender (`BepInEx\config\000shcdese.cfg`, `MaxGameSpeed`).

Tested next to Bugfixes and QoL 1.0.246 and Pathfinding 0.1.17; use
0.4.3 or newer with them (with 0.4.0 the game could stand still or show less than one picture per second at high speed).

---


## Input

### Why

The game's simulation runs on its own thread and reads the mouse only when a simulation step starts, so a click first waits for the next
step. The game also draws before it reads the mouse, so the result shows one frame later. And the wait for the frame rate limit sits in the
middle of each frame: the minimap upload (`GameMap.ApplyRadarMap`, `Texture2D.Apply`) blocks there for about 13 ms until the previous
picture has been shown, so everything after it in the frame - including reading the click - is that much older.

### What it does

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
| FreezeGuard | true | If drawing a picture buffer throws an error (seen with a modded unit sprite), the game never gives that buffer back. After six such errors the picture freezes. The guard frees such buffers. Since Speed & Input it is in section `[Diagnostics]` and works for both parts. |

Settings are in `BepInEx\config\xcara.speedandinputde.cfg`, section `[Input]`.
In multiplayer only MaxQueuedFrames, NvidiaReflex, WaitAtFrameStart and FreezeGuard are active; the simulation is left alone.
Game speeds above 90 (spectator) get no early step and no early click.

### How it works (hooks)

- `EditorDirector.Update` postfix: click/key read by the game, no step queued → queue one step now (EarlyTick), wait for it (SameFrameMs) and
  call `Director.Update` once more so the result is drawn in this frame.
- `Director.MyFixedUpdate` prefix: the next timer step after an early one is left out (steps per second unchanged).
- PlayerLoop `EarlyUpdate` system: early click hand-over (`updateLeftMouseStateForEngine(1)`, queued step), then the minimap upload.
- `GameMap.ApplyRadarMap` prefix: skipped inside `Director.Update`, done at the next frame start instead.
- `EditorDirector.updateLeftMouseStateForEngine` prefix: ignores the duplicate click after an early hand-over.
- `Director.Update` prefixes: FreezeGuard (orphaned buffers: locked, not being filled, seen twice), wait for the step of an early click.
- `WH_MOUSE_LL` hook thread: left button down in the game window (foreground, not covered) → early hand-over.
- NVAPI (`nvapi64.dll`): low latency mode and sleep before the frame reads input.

### Requirements, installation

Game 2.8.0.2 (build 24816905), BepInEx 5, Script Extender 2.14+. APIShared is not needed.
Installed together with the speed part (see above).

### Measured (2026-12-12, version 0.3.0)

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

### Measured (2026-12-11, version 0.1.0)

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


---

# Speed & Input (Deutsch)

Mod für **Stronghold Crusader: Definitive Edition** in zwei Teilen:

- **Tempo:** Ein Spieltempo über 90 kommt wirklich an (bis etwa 1200 Simulationsschritte je Sekunde), und große Karten laufen bei jedem
  Tempo leichter (Minikarte nur so oft gezeichnet, wie sie sich ändern kann; ein leerer Durchlauf des Script Extenders entfällt).
- **Eingabe:** Klicks und Tasten wirken schneller (der nächste Spieltakt startet beim Klick, kurze Bild-Warteschlange, NVIDIA Reflex).

Ersetzt die beiden früheren Mods **True Game Speed** und **Responsive Input**. Deren Ordner (`xCara_TrueGameSpeedDE`,
`xCara_ResponsiveInputDE`) vor der Installation entfernen; ist einer davon noch da, lädt dieser Mod nicht. Einstellungen in
`BepInEx\config\xcara.speedandinputde.cfg`, Abschnitte `[Speed]` und `[Input]` (gleiche Schlüssel wie bisher).

## Tempo

### Warum

Mit dem Script Extender lässt sich das Spieltempo weit über 90 stellen (`MaxGameSpeed`, bis 1500). Das Spiel kommt aber nicht mit: Bei
„Tempo 400“ oder „Tempo 1200“ laufen nur etwa 140–170 Simulationsschritte je Sekunde, kaum mehr als bei Tempo 150. Vier Dinge bremsen:

1. Der Zeitgeber des Spiels reiht je Takt einen Schritt ein und ist ungenau.
2. Jeder Schritt braucht einen von sechs Bildpuffern; das Spiel gibt höchstens drei je Bild frei und verwirft den Schritt, wenn keiner
   frei ist.
3. Jeder Schritt zeichnet die ganze Minikarte neu und exportiert alles im Bildausschnitt, obwohl je Bild nur ein Stand gezeigt werden
   kann.
4. Jeder Schritt baut ein großes Zustandsobjekt, und der Hauptthread verarbeitet jeden Schritt einzeln.

### Was der Mod tut

Über Tempo 90 nimmt der Mod diese vier Bremsen weg. Die Simulation selbst bleibt unverändert: Jeder Schritt wird berechnet, in
derselben Reihenfolge. Ausgelassen wird nur Arbeit für Bilder, die nie jemand sehen würde.

Gemessen in einem Zuschauerspiel mit vier KI-Lords und rund 30 weiteren Mods (Schritte je echter Sekunde; 40 Schritte = eine
Spielsekunde):

| Eingestelltes Tempo | Ohne den Mod | Mit dem Mod |
|---|---|---|
| 90 | 90 | 90 |
| 300 | 140–170 | 300 |
| 500 | 135–175 | 470–500 |
| 800 | 115–165 | 780–800 |
| 1200 | 165 | 1080–1190 bei 37 % CPU-Last des PCs, 550–1020 bei 43–72 % (andere Programme laufen mit) |

Die Grenze ist jetzt die Simulation selbst: Ein Schritt dauert etwa 0,7 ms, mehr als rund 1300 Schritte je Sekunde schafft ein Spiel
nicht; spät im Spiel mit großen Heeren sind es weniger. Einstellungen über 1200 bringen nichts.

**Bei Tempo 90 und darunter** zeichnet der Tempo-Teil die Minikarte nur alle 16 Schritte statt bei jedem (Einzelspieler;
`MinimapDecoupleUpTo90`) und lässt den leeren Durchlauf des Script Extenders weg. **Im Mehrspieler** tut er nichts.

### Was man wissen sollte

- Bei hohem Tempo werden Einheiten und Kacheln einmal je Bild aufgefrischt. Was zwischen zwei Bildern entsteht und wieder verschwindet,
  wird nie gezeichnet. Die Minikarte wird so oft gezeichnet, wie der Bildschirm Bilder zeigt, höchstens 60-mal je Sekunde.
- In einem selbst gespielten Spiel (kein Zuschauer) bleibt der volle Anzeige-Export bei jedem Schritt an, weil das Spiel daraus die
  Daten unter dem Mauszeiger nimmt. Der Gewinn ist dann kleiner. Spielen mit der Maus über Tempo 90 ist nicht von Hand getestet.
- **Speichern bei hohem Tempo funktioniert mit diesem Mod.** Ohne ihn lässt das Spiel das Speichern stumm ausfallen, wenn Schritte
  anstehen – und das ist bei einem Tempo, das der PC nicht schafft, immer so.
- Teile des Mods ändern Aufrufe in `CrusaderDE.dll` im Arbeitsspeicher (nichts auf der Festplatte). Sie prüfen vorher die
  Originalbytes; nach einem Spiel-Update schalten sie sich ab und melden das im Log, der Rest läuft weiter.

### Einstellungen

Datei `BepInEx\config\xcara.speedandinputde.cfg`, Abschnitt `[Speed]`. Die Standardwerte sind die gemessen besten;
normalerweise braucht man keine davon.

| Einstellung | Standard | Wirkung |
|---|---|---|
| Enabled | true | Hauptschalter. false = das Spiel läuft wie ohne den Mod. |
| ClockCredit | true | Schritte werden nach der Uhr gutgeschrieben statt einer je Zeitgeber-Takt. |
| DrainAllBuffers | true | Der Hauptthread holt je Bild alle fertigen Bildpuffer ab, nicht nur drei. |
| NoDrop | true | Ist kein Puffer frei, wartet der Schritt, statt zu verfallen. |
| ExtraBuffers | 10 | Zusätzliche Bildpuffer (je etwa 33 MB), angelegt beim ersten Tempo über 90. 0 war in der Messung gleich schnell und spart etwa 330 MB. |
| MergeSteps | 128 | Anzeige-Daten von bis zu so vielen Schritten werden in einen Puffer zusammengeführt. 1 = aus. |
| ExportOnDemand | true | Der volle Anzeige-Export läuft nur für gezeigte Schritte, einer je Bild. |
| ExportOnDemandOnlySpectator | true | ...nur in Zuschauerspielen. Im gespielten Spiel behält jeder Schritt seinen Export (Daten unter dem Mauszeiger). |
| MaxHiddenMs | 50 | Spätestens nach so vielen Millisekunden wieder ein voller Export. |
| MinimapDecouple | true | Die Minikarte wird nicht bei jedem Schritt neu gezeichnet. |
| MinimapMaxFps | 60 | Über Tempo 90: Minikarte höchstens so oft je Sekunde, nie öfter als die Bildwiederholrate des Bildschirms (0 = `MinimapEveryMs`). |
| MinimapEveryMs | 50 | Nur bei MinimapMaxFps = 0: Minikarte höchstens alle so viele Millisekunden. |
| MinimapDecoupleUpTo90 | true | Bei Tempo 90 und darunter, nur Einzelspieler: Minikarte alle `MinimapEveryTicksUpTo90` (16) Schritte statt bei jedem. Auf großen Karten dauert ein Schritt dann etwa ein Drittel. |
| SkipIdleTriggerScan | true | Die Suche des Script Extenders nach Einheiten in Auslösezonen weglassen, solange es keine Zone gibt (Gefecht). Gleiches Ergebnis. |
| LeanState | true | Das Zustandsobjekt wird nur für gezeigte Schritte gebaut und wenn sich ein beobachteter Wert geändert hat. Auf false stellen, falls bei hohem Tempo je eine Meldung, ein Sprachsatz oder ein Video zu fehlen scheint. |
| ThinSound | false | Geräusche nicht gezeigter Schritte auslassen. |
| UiOncePerFrame | true | Das HUD wird einmal je Bild statt einmal je Puffer aufgefrischt. |
| MinUnityFps / GapEveryMs | 20 / 15 | Kurze Pausen der Simulation, damit das Bild bei 50–60 Bildern je Sekunde bleibt. |
| TimerResolution1ms / NoPowerThrottling | true / true | Windows-Zeitverhalten für dieses Spiel, solange das Tempo über 90 liegt; danach zurückgesetzt. |
| SimSelfCredit, SimThreadPriority, FreeBufferGate, FrameBudgetMs, MaxBuffersPerFrame, BacklogMs, WaitMs, LazyBuffers, MinTimerMs | – | Feineinstellung; ohne messbaren Gewinn oder nur für Versuche. So lassen. |

Abschnitt `[Diagnostics]`: `Enabled` (Standard false) schreibt alle `Seconds` eine Zeile mit Zählern ins Log; `FreezeGuard` (Standard
true) gibt Bildpuffer frei, die ein Fehler beim Zeichnen gesperrt zurückgelassen hat (einmal für beide Teile, Einstellung `[Diagnostics] FreezeGuard`).

### Voraussetzungen, Installation

Spiel 2.8.0.2 (Build 24816905), BepInEx 5, Script Extender 2.14 oder neuer. APIShared wird nicht gebraucht.
`xCara_SpeedAndInputDE.dll` und `info.json` nach `BepInEx\plugins\xCara_SpeedAndInputDE\` kopieren.
Das Höchsttempo im Script Extender einstellen (`BepInEx\config\000shcdese.cfg`, `MaxGameSpeed`).

Getestet neben Bugfixes and QoL 1.0.246 und Pathfinding 0.1.17; dort bitte
0.4.3 oder neuer nehmen (mit 0.4.0 konnte das Spiel stehen bleiben oder bei hohem Tempo weniger als ein Bild je Sekunde zeigen).

## Eingabe

### Deutsch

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
  Bild ein. Der Schutz gibt solche Puffer frei (seit Speed & Input im Abschnitt `[Diagnostics]`, für beide Teile).

Im Mehrspieler wirken nur MaxQueuedFrames, NvidiaReflex, WaitAtFrameStart und FreezeGuard.

**Voraussetzungen:** Spielversion 2.8.0.2, BepInEx 5, Script Extender ab 2.14. APIShared wird nicht gebraucht.
**Installation:** zusammen mit dem Tempo-Teil (siehe oben).
**Einstellungen:** `BepInEx\config\xcara.speedandinputde.cfg`.

**Gemessen** (Tabelle oben, 0.3.0): ab dem Bildanfang, an dem das Spiel den Klick liest, bis zum Ende von `Director.Update` mit dem Ergebnis
im Mittel 2–3 ms (ohne Mod 36–49 ms, 0.2.0 10–18 ms); ab dem Klick in Windows 10–11 ms. Bildrate 0,3–0,5 FPS niedriger, Spieltempo gleich.
**Nicht getestet:** Mehrspieler, Grafikkarten von AMD und Intel, die Mod allein. Flackert oder springt beim Klicken etwas, `SameFrameMs = 0` setzen.


## License / Lizenz

MIT, see [LICENSE](../LICENSE). Author: xCara. / MIT, siehe [LICENSE](../LICENSE). Autor: xCara.
