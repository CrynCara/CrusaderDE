# Changelog

## 0.6.0

- Wait for a pending minimap upload when compatible with other refresh requests.
  At low frame rates, normal singleplayer can drain more than three pictures per
  frame and wait for free buffers. Early clicks borrow one due tick. A slow
  Unity frame no longer requests an extra pause on every simulation step.
- Requires APIShared 0.102.6 or newer (the first public release with this API and the singleplayer input fix) and its matching patcher. Use the six original buffers.
  APIShared owns the singleplayer clock, save gate, buffer recovery and minimap.
  The normal-speed tick interval and high-speed display cap remain configurable.
  The default 60 FPS limit respects active minimap throttling from other mods.
  Other values request a specific cadence through the shared scheduler.
  Singleplayer minimap presses on a stale layout during rotation or resizing
  are ignored until the matching picture reaches the screen.
- EarlyTick uses accepted mouse input. SameFrameMs limits the wait for a late
  buffer pass. No second Director.Update or synthetic Windows input is issued.
  Keys, ClickAtFrameStart, ClickFromWindows, WaitAtFrameStart and the separate
  FreezeGuard switch no longer control this path.
- ExtraBuffers, LazyBuffers, WaitMs, FrameBudgetMs, FreeBufferGate, SimSelfCredit,
  MinUnityFps, MinTimerMs, SimThreadPriority and the old diagnostics profiles do
  not control shared scheduling. GapEveryMs defaults to 35 ms on fresh installs.
  Existing values are preserved. Set it to 35 to use the new interval on upgrade.

## 0.5.0 (2026-12)

- **New: one mod instead of two.** Speed & Input combines True Game Speed and Responsive Input; remove those two before installing.
  One settings file `xcara.speedandinputde.cfg` with the sections `[Speed]` and `[Input]` (same keys as before). / **Neu: ein Mod
  statt zwei.** Speed & Input vereint True Game Speed und Responsive Input; die beiden vorher entfernen. Eine Einstellungsdatei mit
  den Abschnitten `[Speed]` und `[Input]` (gleiche Schlüssel wie bisher).
- Faster on large maps at every speed: the Script Extender's search for units in trigger zones is skipped while the game has no
  trigger zone (skirmish), with the same result (`SkipIdleTriggerScan`). / Schneller auf großen Karten bei jedem Tempo: Die Suche
  des Script Extenders nach Einheiten in Auslösezonen entfällt, solange das Spiel keine solche Zone hat (Gefecht).
- Minimap: above speed 90 drawn as often as the screen shows pictures (at most 60 per second); at speed 90 and below only every 16
  steps instead of every step (a unit moves one minimap pixel per 16 steps), so a step takes about a third of the time on large maps.
  Scrolling redraws it at once. / Minikarte: über Tempo 90 so oft wie der Bildschirm Bilder zeigt (höchstens 60 pro Sekunde), bis
  Tempo 90 nur alle 16 Schritte statt bei jedem; Scrollen zeichnet sofort neu.

## Earlier versions of True Game Speed

### 0.4.3 (2026-12-16)

- **Fixed: the game could stand still for good at the first speed above 90.** The extra picture buffers are added while the simulation
  reads the same list; an entry that was not written yet ended the simulation thread. / Behoben: Beim ersten Tempo über 90 konnte das
  Spiel endgültig stehen bleiben.
- **Fixed: almost no pictures (below 1 per second) at high speed next to mods that change the step loop**, for example BugfixesAndQoL.
  The short pauses for the display were skipped there. / Behoben: fast kein Bild mehr bei hohem Tempo neben Mods, die die
  Schrittschleife ändern, z. B. BugfixesAndQoL.
- If another mod leaves out a minimap redraw we asked for, the previous picture stays instead of an older one. / Lässt ein anderer Mod
  einen Minikarten-Aufbau aus, bleibt das vorige Bild stehen statt eines älteren.

### 0.4.2 (not released on its own)

- The minimap is redrawn at once after a map rotation. With the minimap decoupled, a click on it up to about 50 ms longer after the turn
  could still refer to the old picture. / Nach einer Kartendrehung wird die Minikarte sofort neu gezeichnet. Bei entkoppelter Minikarte
  konnte ein Klick darauf bis zu etwa 50 ms länger nach dem Drehen noch zum alten Bild gehören.
- The patch of the buffer loop in `Director.Update` only replaces the comparison it is meant for, not any other constant 3. / Der
  Eingriff in die Pufferschleife ersetzt nur noch genau den gemeinten Vergleich.

### 0.4.1 (not released on its own)

- **MinimapDecoupleUpTo90 (off by default):** the minimap is no longer redrawn on every step at speed 90 and below either. Helps on
  large maps with a zoomed-out minimap. Single player only. / Die Minikarte wird auch bei Tempo bis 90 nicht mehr bei jedem Schritt
  neu gezeichnet. Hilft auf großen Karten mit herausgezoomter Minikarte. Nur Einzelspieler, standardmäßig aus.
- The minimap is redrawn at once after a zoom change. / Nach einer Zoom-Änderung wird die Minikarte sofort neu gezeichnet.

### 0.4.0 (2026-12)

First public version (earlier versions were private experiments under other names).

- Steps are credited by the clock, more picture buffers, no dropped steps, HUD once per frame, 1 ms timer resolution. /
  Schritte nach der Uhr, mehr Bildpuffer, keine verworfenen Schritte, HUD einmal je Bild, 1-ms-Zeitauflösung.
- The minimap is no longer redrawn on every simulation step. / Die Minikarte wird nicht mehr bei jedem Schritt neu gezeichnet.
- **MergeSteps:** the display records of steps that are never shown are merged into one buffer. / Anzeige-Daten nicht gezeigter
  Schritte werden zusammengeführt.
- **ExportOnDemand:** the full display export runs once per frame instead of once per step (spectator games). / Der volle
  Anzeige-Export läuft einmal je Bild statt je Schritt (Zuschauerspiele).
- **LeanState:** the game state object is built only when it is shown or when it changed. / Das Zustandsobjekt wird nur gebaut, wenn
  es gezeigt wird oder sich geändert hat.
- **Saving works at high speed.** Without the mod the game silently skips saving when steps are queued, which is always the case at a
  saturated high speed. / Speichern funktioniert bei hohem Tempo; ohne den Mod fällt es dort stumm aus.
- Freeze guard shared with Responsive Input 0.4.0. / Einfrierschutz gemeinsam mit Responsive Input 0.4.0.


## Earlier versions of Responsive Input

### 0.4.2 (2026-12-16)

- A press that the game itself ignores (double click in the load/save window) is no longer handed over early. / Ein Klick, den das Spiel
  selbst verwirft (Doppelklick im Lade-/Speicherfenster), wird nicht mehr vorab weitergegeben.
- A press right after a rejected one is no longer lost. / Ein Klick direkt nach einem verworfenen geht nicht mehr verloren.
- ClickAtFrameStart and ClickFromWindows switch themselves off when another mod handles left clicks itself (it patches
  `updateLeftMouseStateForEngine`), for example "place buildings by dragging" of BugfixesAndQoL. / Beide schalten sich ab, wenn ein
  anderer Mod Linksklicks selbst behandelt, z. B. „Gebäude durch Ziehen setzen“ von BugfixesAndQoL.

### 0.4.0 (2026-12)

- One mod for input latency: the two private experiments SofortTaktDE and KlickSofortDE are superseded; everything from them that measurably
  helped is already in here. / Ein Mod gegen Eingabeverzögerung; die privaten Versuche SofortTaktDE und KlickSofortDE sind abgelöst.
- **Diagnostics** (default off): a short summary in the log every five minutes (early steps, same-frame redraws, early clicks, freed
  buffers, fps). / Kurze Zusammenfassung im Log alle fünf Minuten.
- Warning in the log if one of those experiments is also active, because they patch the same places. / Warnung, wenn einer der Versuche
  zusätzlich aktiv ist.
- No public test hooks any more (the mouse source delegates of 0.3.0 are gone); measuring tools patch the input calls themselves.

### 0.3.0 (2026-12)

- **WaitAtFrameStart** (default on): the game uploads the minimap in the middle of each frame, and that upload waits about 13 ms for the
  previous picture to be shown. The upload now happens at the start of the frame, so the frame's own work runs right before the picture
  is shown. The minimap is one frame later. / Der Minikarten-Upload (wartet ~13 ms auf das Vorbild) liegt jetzt am Bildanfang statt in der
  Bildmitte; die Minikarte ist ein Bild später.
- **ClickAtFrameStart** (default on): a left click (select, place building) is given to the game at the start of the frame and its
  simulation step runs while the frame waits. / Linksklick schon am Bildanfang an das Spiel geben.
- **ClickFromWindows** (default on): the left click is taken already when Windows reports it (low level mouse hook, mouse only), so the
  result is often drawn before the game would even have read the click. / Linksklick schon übernehmen, wenn Windows ihn meldet.
- **FreezeGuard** (default on): an error while drawing a picture buffer left the buffer locked; after six such errors the picture froze.
  Such buffers are freed now. The same guard is in TempoKombi; only one of them checks per frame. / Behebt ein Einfrieren nach sechs
  Fehlern beim Zeichnen.

### 0.2.0 (2026-12)

- Key presses (hotkeys, building shortcuts) now also start the next simulation step at once, not only mouse clicks. Setting `Keys` (default on).

### 0.1.0 (2026-12)

- First public release.

